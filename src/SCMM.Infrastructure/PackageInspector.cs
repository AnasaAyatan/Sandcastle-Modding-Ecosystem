using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Sandcastle.Mods.Core;

namespace Sandcastle.Mods.Infrastructure;

public sealed record PackageInfo(string ArchiveSha256, ModManifest Manifest, int FileCount, long ExpandedBytes)
{
    internal string? Declaration { get; init; }
    public IReadOnlyList<ModSettingDefinition> Settings { get; init; } = Array.Empty<ModSettingDefinition>();
}

/// <summary>Read-only ZIP inspection. Never extracts or executes a payload.</summary>
public static class PackageInspector
{
    public const long MaxArchive = 256L * 1024 * 1024;
    private const long MaxExpanded = 256L * 1024 * 1024;
    private const long MaxFile = 64L * 1024 * 1024;
    private const int MaxEntries = 512;
    private static readonly Regex HashPattern = new(@"\A[0-9a-fA-F]{64}\z", RegexOptions.CultureInvariant);
    private static readonly Regex Segment = new(@"\A[A-Za-z0-9][A-Za-z0-9._-]{0,99}\z", RegexOptions.CultureInvariant);
    private static readonly Regex ModId = new(@"\A[a-z0-9][a-z0-9._-]{2,79}\z", RegexOptions.CultureInvariant);
    private static readonly Regex BuildId = new(@"\A[1-9][0-9]{0,19}\z", RegexOptions.CultureInvariant);
    private static readonly Regex Device = new(@"\A(CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])\z",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public static string NormalizeHash(string? value)
    {
        if (value is null || !HashPattern.IsMatch(value)) throw new InvalidDataException("Expected a SHA-256 hex digest.");
        return value.ToUpperInvariant();
    }

    public static PackageInfo Inspect(string path, string expectedHash)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        return Inspect(stream, expectedHash);
    }

    internal static PackageInfo Inspect(Stream stream, string expectedHash)
    {
        expectedHash = NormalizeHash(expectedHash);
        stream.Position = 0;
        if (stream.Length == 0 || stream.Length > MaxArchive) throw new InvalidDataException("Invalid package archive size.");
        var actualHash = Convert.ToHexString(SHA256.HashData(stream));
        if (!string.Equals(actualHash, expectedHash, StringComparison.Ordinal))
            throw new InvalidDataException("Package SHA-256 mismatch.");
        stream.Position = 0;
        using var zip = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true);
        if (zip.Entries.Count == 0 || zip.Entries.Count > MaxEntries)
            throw new InvalidDataException("Invalid archive entry count.");

        var names = new Dictionary<string, (string Exact, bool IsDirectory)>(StringComparer.OrdinalIgnoreCase);
        var explicitNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        ModManifest? manifest = null;
        string? declaration = null;
        IReadOnlyList<ModSettingDefinition> settings = Array.Empty<ModSettingDefinition>();
        long total = 0;
        int files = 0, payloadFiles = 0;
        foreach (var entry in zip.Entries)
        {
            var name = entry.FullName;
            var directory = name.EndsWith("/", StringComparison.Ordinal);
            if (directory) name = name[..^1];
            var segments = name.Split('/');
            if (name.Length > 240 || segments.Length > 12 ||
                segments.Any(s => !Segment.IsMatch(s) || s.EndsWith(".", StringComparison.Ordinal) ||
                    Device.IsMatch(s.Split('.')[0])))
                throw new InvalidDataException("Unsafe or unsupported archive path.");
            if (!(name == "manifest.json" && !directory) &&
                !(segments[0] == "payload" && (segments.Length > 1 || directory)))
                throw new InvalidDataException("Only root manifest.json and payload/ entries are allowed.");

            var attributes = entry.ExternalAttributes;
            var mode = (attributes >> 16) & 0xF000;
            if ((attributes & (int)FileAttributes.ReparsePoint) != 0 ||
                (mode != 0 && mode != (directory ? 0x4000 : 0x8000)))
                throw new InvalidDataException("Link or non-regular archive entry rejected.");
            if (!explicitNames.Add(name)) throw new InvalidDataException("Duplicate or case-colliding archive entry.");
            for (var i = 1; i <= segments.Length; i++)
            {
                var prefix = string.Join("/", segments.Take(i));
                var isDir = i < segments.Length || directory;
                if (names.TryGetValue(prefix, out var previous))
                {
                    if (previous.Exact != prefix || previous.IsDirectory != isDir)
                        throw new InvalidDataException("Archive path collision.");
                }
                else names.Add(prefix, (prefix, isDir));
            }
            if ((string.Equals(name, ModSettings.ArchivePath, StringComparison.OrdinalIgnoreCase) &&
                (name != ModSettings.ArchivePath || directory)) ||
                name.StartsWith(ModSettings.ArchivePath + "/", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Reserved settings path must be a canonically named file.");
            if (directory)
            {
                if (entry.Length != 0) throw new InvalidDataException("Directory contains data.");
                continue;
            }

            var isManifest = name == "manifest.json";
            var isSettings = name == ModSettings.ArchivePath;
            var limit = isManifest ? 64 * 1024 : isSettings ? ModSettings.MaxDeclarationBytes : MaxFile;
            if (entry.Length > limit || entry.Length < 0 || total + entry.Length > MaxExpanded)
                throw new InvalidDataException("Expanded package size exceeds limit.");
            using var data = entry.Open();
            using var manifestBytes = isManifest || isSettings ? new MemoryStream() : null;
            var buffer = new byte[64 * 1024];
            long readTotal = 0;
            int count;
            while ((count = data.Read(buffer, 0, buffer.Length)) != 0)
            {
                readTotal += count;
                if (readTotal > limit || total + readTotal > MaxExpanded || readTotal > entry.Length)
                    throw new InvalidDataException("Entry expands beyond declared limits.");
                manifestBytes?.Write(buffer, 0, count);
            }
            if (readTotal != entry.Length) throw new InvalidDataException("Entry length mismatch.");
            total += readTotal;
            files++;
            if (isManifest)
            {
                var bytes = manifestBytes!.ToArray();
                var offset = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF ? 3 : 0;
                manifest = ManifestReader.ReadJson(new UTF8Encoding(false, true).GetString(bytes, offset, bytes.Length - offset));
            }
            else
            {
                payloadFiles++;
                if (isSettings)
                {
                    var bytes = manifestBytes!.ToArray();
                    var offset = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF ? 3 : 0;
                    declaration = new UTF8Encoding(false, true).GetString(bytes, offset, bytes.Length - offset);
                    settings = ModSettings.Read(declaration);
                }
            }
        }
        if (manifest is null || payloadFiles == 0)
            throw new InvalidDataException("Package needs a root manifest.json and at least one payload file.");
        ValidateManifest(manifest);
        return new PackageInfo(actualHash, manifest, files, total) { Settings = settings, Declaration = declaration };
    }

    private static bool ValidId(string? value) => value is not null && ModId.IsMatch(value);
    private static void ValidateManifest(ModManifest m)
    {
        if (m.SchemaVersion != 1 || !ValidId(m.Id) || string.IsNullOrWhiteSpace(m.Name) ||
            m.Name.Length > 120 || !StableVersions.TryVersion(m.Version, out _) ||
            !StableVersions.TrySatisfies(m.ApiVersion, new Version(0, 1, 0), out _) ||
            m.GameBuilds is null || m.GameBuilds.Length == 0 || m.GameBuilds.Any(x => x is null || !BuildId.IsMatch(x)) ||
            m.GameBuilds.Distinct(StringComparer.Ordinal).Count() != m.GameBuilds.Length ||
            m.Dependencies is null || m.Conflicts is null)
            throw new InvalidDataException("Package manifest has invalid metadata.");
        var deps = new HashSet<string>(StringComparer.Ordinal);
        foreach (var d in m.Dependencies)
            if (d is null || !ValidId(d.Id) || d.Id == m.Id || !deps.Add(d.Id) ||
                !StableVersions.TrySatisfies(d.Version, new Version(0, 1, 0), out _))
                throw new InvalidDataException("Package manifest has invalid dependencies.");
        var conflicts = new HashSet<string>(StringComparer.Ordinal);
        foreach (var c in m.Conflicts)
            if (!ValidId(c) || c == m.Id || !conflicts.Add(c))
                throw new InvalidDataException("Package manifest has invalid conflicts.");
    }
}
