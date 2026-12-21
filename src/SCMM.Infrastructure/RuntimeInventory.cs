using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using Sandcastle.Mods.Runtime;

namespace Sandcastle.Mods.Infrastructure;

public sealed record RuntimeInventoryFile(string Path, long Bytes, string Sha256);
public sealed record RuntimeInventoryManifest(int SchemaVersion, string BuildId, DateTimeOffset CapturedUtc,
    string[] Directories, RuntimeInventoryFile[] Files);
public sealed record RuntimeInventoryDiff(string BuildId, bool ObservationMatches, string[] AddedFiles, string[] RemovedFiles,
    string[] ChangedFiles, string[] AddedDirectories, string[] RemovedDirectories)
{
    public bool Unchanged => ObservationMatches && AddedFiles.Length + RemovedFiles.Length + ChangedFiles.Length +
        AddedDirectories.Length + RemovedDirectories.Length == 0;
    public bool RuntimeEnabled => false;
}

/// <summary>Private read-only whole-install inventory, distinct from the five-file observation catalog.
/// No Game files copied, no installer/restore capability.</summary>
public static class RuntimeInventory
{
    private const int MaxEntries = 20000;
    private const long MaxBytes = 64L * 1024 * 1024 * 1024;
    private const int MaxManifest = 12 * 1024 * 1024;
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase, UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        RespectRequiredConstructorParameters = true, WriteIndented = true, MaxDepth = 8
    };

    private static void Closed()
    {
        var processes = Process.GetProcessesByName("Sandcastle");
        try { if (processes.Length != 0) throw new InvalidDataException("Close Sandcastle before scanning the installation."); }
        finally { foreach (var process in processes) process.Dispose(); }
    }

    private static RuntimeInventoryManifest Scan(string game, string buildId)
    {
        Closed();
        var root = Path.GetFullPath(game);
        DiagnosticStage.CheckAncestors(root);
        var files = new List<RuntimeInventoryFile>();
        var dirs = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        long total = 0;
        void Walk(string folder, int depth)
        {
            DiagnosticStage.CheckAncestors(folder);
            if (depth > 24) throw new InvalidDataException("Game tree depth limit exceeded.");
            foreach (var path in Directory.EnumerateFileSystemEntries(folder))
            {
                var relative = Path.GetRelativePath(root, path).Replace(Path.DirectorySeparatorChar, '/');
                if (!ValidPath(relative) || !seen.Add(relative) || seen.Count > MaxEntries)
                    throw new InvalidDataException("Installation path collision or entry limit.");
                var attrs = File.GetAttributes(path);
                if ((attrs & FileAttributes.ReparsePoint) != 0) throw new InvalidDataException("Redirected installation entry.");
                if ((attrs & FileAttributes.Directory) != 0)
                {
                    dirs.Add(relative);
                    Walk(path, depth + 1);
                }
                else
                {
                    using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
                    long bytes = stream.Length;
                    var stamp = File.GetLastWriteTimeUtc(path);
                    if (bytes < 0 || bytes > MaxBytes - total) throw new InvalidDataException("Installation inventory byte limit exceeded.");
                    using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                    var buffer = new byte[128 * 1024];
                    int n;
                    long read = 0;
                    while ((n = stream.Read(buffer, 0, buffer.Length)) != 0)
                    {
                        read += n;
                        if (read > bytes) throw new InvalidDataException("Installation file grew during read.");
                        hash.AppendData(buffer, 0, n);
                    }
                    if (read != bytes || stream.Length != bytes || File.GetLastWriteTimeUtc(path) != stamp)
                        throw new InvalidDataException("Installation file changed during read.");
                    total += bytes;
                    files.Add(new(relative, bytes, Convert.ToHexString(hash.GetHashAndReset())));
                }
            }
        }
        Walk(root, 0);
        Closed();
        return new RuntimeInventoryManifest(1, buildId, DateTimeOffset.UtcNow, dirs.OrderBy(x => x, StringComparer.Ordinal).ToArray(),
            files.OrderBy(x => x.Path, StringComparer.Ordinal).ToArray());
    }

    private static bool ValidPath(string? path) => path is not null && path.Length is > 0 and <= 512 &&
        path.Split('/').All(s => s.Length is > 0 and <= 255 && s != "." && s != ".." &&
            !s.EndsWith('.') && !s.EndsWith(' ') && !s.Any(c => char.IsControl(c) || "<>:\"\\|?*".Contains(c)));

    private static IReadOnlyList<ObservedBuild> Catalog(string path) =>
        RuntimeCatalogReader.Read(CatalogCache.ReadBounded(path, 1024 * 1024));

    public static RuntimeInventoryManifest Capture(string game, string catalogPath, string stage, string destination)
    {
        var candidate = DiagnosticStage.Inspect(stage);
        if (candidate.LoaderSha256 != DiagnosticContract.ObservedLoaderSha256 || candidate.ProductVersion != Sandcastle.Mods.Sdk.SdkInfo.ProductVersion)
            throw new InvalidDataException("Only the current observed loader candidate can be prepared for test.");
        if (!DiagnosticStage.Plan(stage, game).NoCollisions) throw new InvalidDataException("Installation contains loader target collisions.");
        var catalog = Catalog(catalogPath);
        var before = InstallationProbe.Inspect(game, catalog);
        if (!before.BaselineMatches || before.BuildId is null) throw new InvalidDataException("Observed installation mismatch.");
        var directory = DiagnosticStage.LocalRoot(Path.GetDirectoryName(Path.GetFullPath(destination))!);
        DiagnosticStage.CheckAncestors(directory);
        if (DiagnosticStage.IsWithin(directory, Path.GetFullPath(stage))) throw new InvalidDataException("Inventory must be outside stage.");
        var inventory = Scan(game, before.BuildId);
        var repeat = Scan(game, before.BuildId);
        var after = InstallationProbe.Inspect(game, catalog);
        if (!after.BaselineMatches || after.BuildId != before.BuildId || !DiagnosticStage.Plan(stage, game).NoCollisions ||
            !inventory.Files.SequenceEqual(repeat.Files) || !inventory.Directories.SequenceEqual(repeat.Directories))
            throw new InvalidDataException("Installation changed while capturing baseline.");
        var json = JsonSerializer.SerializeToUtf8Bytes(inventory, Json);
        if (json.Length > MaxManifest) throw new InvalidDataException("Inventory manifest exceeds limit.");
        using var output = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        output.Write(json); output.Flush(true);
        return inventory;
    }

    public static RuntimeInventoryDiff Compare(string game, string catalogPath, string inventoryPath)
    {
        var original = Read(inventoryPath);
        var catalog = Catalog(catalogPath);
        var before = InstallationProbe.Inspect(game, catalog);
        // Even an updated/unknown build can be compared, but never marked unchanged or approved.
        // Refuse arbitrary non-Steam paths by requiring a parsed Steam build ID.
        if (before.BuildId is null) throw new InvalidDataException("Game manifest could not be read.");
        var current = Scan(game, before.BuildId);
        var after = InstallationProbe.Inspect(game, catalog);
        return Difference(original, current, before.BaselineMatches && after.BaselineMatches &&
            before.BuildId == after.BuildId && before.BuildId == original.BuildId);
    }

    private static RuntimeInventoryManifest Read(string path)
    {
        var json = CatalogCache.ReadBounded(path, MaxManifest);
        using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 8 });
        ManifestReader.RejectDuplicateProperties(doc.RootElement);
        var m = JsonSerializer.Deserialize<RuntimeInventoryManifest>(json, Json) ?? throw new InvalidDataException("Inventory missing.");
        Validate(m);
        return m;
    }

    private static void Validate(RuntimeInventoryManifest m)
    {
        if (m.SchemaVersion != 1 || string.IsNullOrEmpty(m.BuildId) || m.BuildId.Length > 20 ||
            !m.BuildId.All(c => c is >= '0' and <= '9') || m.CapturedUtc.Offset != TimeSpan.Zero ||
            m.Directories is null || m.Files is null || (long)m.Directories.Length + m.Files.Length > MaxEntries ||
            m.Files.Length == 0) throw new InvalidDataException("Invalid installation inventory.");
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        long total = 0;
        foreach (var d in m.Directories)
            if (!ValidPath(d) || !names.Add(d)) throw new InvalidDataException("Invalid inventory directory.");
        foreach (var f in m.Files)
        {
            if (f is null || !ValidPath(f.Path) || !names.Add(f.Path) || f.Bytes < 0 || f.Bytes > MaxBytes - total ||
                PackageInspector.NormalizeHash(f.Sha256) != f.Sha256) throw new InvalidDataException("Invalid inventory file.");
            total += f.Bytes;
        }
    }

    internal static RuntimeInventoryDiff Difference(RuntimeInventoryManifest original, RuntimeInventoryManifest current, bool observationMatches)
    {
        Validate(original); Validate(current);
        var old = original.Files.ToDictionary(x => x.Path, StringComparer.Ordinal);
        var now = current.Files.ToDictionary(x => x.Path, StringComparer.Ordinal);
        string[] Sorted(IEnumerable<string> items) => items.OrderBy(x => x, StringComparer.Ordinal).ToArray();
        return new RuntimeInventoryDiff(current.BuildId, observationMatches && original.BuildId == current.BuildId,
            Sorted(now.Keys.Except(old.Keys, StringComparer.Ordinal)), Sorted(old.Keys.Except(now.Keys, StringComparer.Ordinal)),
            Sorted(old.Keys.Intersect(now.Keys, StringComparer.Ordinal).Where(k => old[k] != now[k])),
            Sorted(current.Directories.Except(original.Directories, StringComparer.Ordinal)),
            Sorted(original.Directories.Except(current.Directories, StringComparer.Ordinal)));
    }
}
