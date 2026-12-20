using System.Collections.ObjectModel;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Sandcastle.Mods.Runtime;

/// <summary>Observed metadata, not an adapter authorization or runtime support claim.</summary>
public sealed class ObservedBuild
{
    public ObservedBuild(string buildId, string unityVersion, IReadOnlyDictionary<string, string> fingerprints)
    {
        BuildId = buildId;
        UnityVersion = unityVersion;
        Fingerprints = new ReadOnlyDictionary<string, string>(fingerprints.ToDictionary(x => x.Key, x => x.Value, StringComparer.Ordinal));
    }
    public string BuildId { get; }
    public string UnityVersion { get; }
    public IReadOnlyDictionary<string, string> Fingerprints { get; }
}

public sealed class ProbeResult
{
    internal ProbeResult(string? buildId, bool matches, string reason)
    {
        BuildId = buildId; BaselineMatches = matches; Reason = reason;
    }
    public string? BuildId { get; }
    public bool BaselineMatches { get; }
    public string Status => BaselineMatches ? "disabled-unverified" : "disabled";
    public bool RuntimeEnabled => false;
    public string Reason { get; }
}

/// <summary>
/// Reads the current manifest and five fixed game files; no code loading, saves,
/// game mutation, network, or trust promotion. A fingerprint match is observational.
/// </summary>
public static class InstallationProbe
{
    private static readonly string[] Files =
    {
        "Sandcastle.exe", "UnityPlayer.dll", "GameAssembly.dll",
        @"Sandcastle_Data\il2cpp_data\Metadata\global-metadata.dat",
        @"Sandcastle_Data\globalgamemanagers"
    };
    public static IReadOnlyList<string> RequiredFiles { get; } = Array.AsReadOnly(Files);
    private const int ManifestLimit = 1024 * 1024;
    private const long FileLimit = 8L * 1024 * 1024 * 1024;

    public static ProbeResult Inspect(string gameDirectory, IReadOnlyList<ObservedBuild> catalog)
    {
        string? buildId = null;
        try
        {
            var root = new DirectoryInfo(Path.GetFullPath(gameDirectory));
            var common = root.Parent;
            var steam = common?.Parent;
            if (common is null || steam is null ||
                !string.Equals(common.Name, "common", StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(steam.Name, "steamapps", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Expected a Steam steamapps/common game directory.");
            CheckDirectory(root);
            var manifest = Path.Combine(steam.FullName, "appmanifest_3216520.acf");
            var before = ReadManifest(manifest);
            buildId = SteamManifest.ReadBuild(before, root.Name);
            var matches = catalog.Where(x => x.BuildId == buildId).ToArray();
            if (matches.Length != 1) return new ProbeResult(buildId, false, "Game build not uniquely observed in catalog.");
            var observed = matches[0];
            if (observed.Fingerprints.Count != Files.Length) throw new InvalidDataException("Invalid fingerprint set.");
            foreach (var name in Files)
            {
                if (!observed.Fingerprints.TryGetValue(name, out var expected) ||
                    !Regex.IsMatch(expected, @"\A[0-9a-fA-F]{64}\z", RegexOptions.CultureInvariant))
                    throw new InvalidDataException("Invalid expected fingerprint.");
                var path = Path.Combine(root.FullName, name.Replace('\\', Path.DirectorySeparatorChar));
                CheckDirectory(new FileInfo(path).Directory!);
                using var stream = OpenRegular(path, FileLimit);
                if (Array.IndexOf(Files, name) < 3) VerifyAmd64(stream, name);
                var initialLength = stream.Length;
                var initialTime = File.GetLastWriteTimeUtc(path);
                stream.Position = 0;
                using var sha = SHA256.Create();
                var actual = BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "");
                if (stream.Length != initialLength || File.GetLastWriteTimeUtc(path) != initialTime)
                    throw new InvalidDataException($"File changed during read: {name}");
                if (!string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase))
                    return new ProbeResult(buildId, false, $"Fingerprint mismatch: {name}");
            }
            if (!string.Equals(before, ReadManifest(manifest), StringComparison.Ordinal))
                return new ProbeResult(buildId, false, "Steam manifest changed during inspection.");
            return new ProbeResult(buildId, true, "Current files match an observed catalog entry; no runtime support verified.");
        }
        catch (Exception e) when (e is IOException || e is InvalidDataException || e is UnauthorizedAccessException ||
            e is ArgumentException || e is CryptographicException || e is System.Security.SecurityException || e is NotSupportedException)
        {
            // Do not expose absolute paths or raw manifest content in game logs.
            var detail = e is InvalidDataException ? e.Message : $"Read-only inspection failed ({e.GetType().Name}).";
            return new ProbeResult(buildId, false, detail);
        }
    }

    private static void CheckDirectory(DirectoryInfo directory)
    {
        for (DirectoryInfo? current = directory; current != null; current = current.Parent)
        {
            if (!current.Exists || (current.Attributes & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException("Missing or redirected installation directory.");
        }
    }

    private static FileStream OpenRegular(string path, long maximum)
    {
        var attrs = File.GetAttributes(path);
        if ((attrs & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0)
            throw new InvalidDataException("Expected a regular installation file.");
        var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (stream.Length <= 0 || stream.Length > maximum)
        {
            stream.Dispose();
            throw new InvalidDataException("Installation file has unexpected size.");
        }
        return stream;
    }

    private static string ReadManifest(string path)
    {
        using var stream = OpenRegular(path, ManifestLimit);
        using var output = new MemoryStream();
        var buffer = new byte[4096];
        int count;
        while ((count = stream.Read(buffer, 0, buffer.Length)) != 0)
        {
            if (output.Length + count > ManifestLimit) throw new InvalidDataException("Steam manifest too large.");
            output.Write(buffer, 0, count);
        }
        return new UTF8Encoding(false, true).GetString(output.ToArray());
    }

    private static void VerifyAmd64(Stream stream, string name)
    {
        using var r = new BinaryReader(stream, Encoding.UTF8, true);
        if (stream.Length < 64 || r.ReadUInt16() != 0x5A4D)
            throw new InvalidDataException($"Missing PE header: {name}");
        stream.Position = 0x3C;
        var offset = r.ReadInt32();
        if (offset < 64 || offset > stream.Length - 26)
            throw new InvalidDataException($"Invalid PE offset: {name}");
        stream.Position = offset;
        if (r.ReadUInt32() != 0x00004550 || r.ReadUInt16() != 0x8664)
            throw new InvalidDataException($"Not AMD64 PE: {name}");
        stream.Position = offset + 20;
        var optionalSize = r.ReadUInt16();
        stream.Position = offset + 24;
        if (optionalSize < 2 || offset + 24L + optionalSize > stream.Length || r.ReadUInt16() != 0x20B)
            throw new InvalidDataException($"Not PE32+: {name}");
    }
}
