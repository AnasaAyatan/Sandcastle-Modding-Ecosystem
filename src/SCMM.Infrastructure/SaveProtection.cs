using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Sandcastle.Mods.Infrastructure;

// This is a planning fingerprint, not metadata obtained from a saved world.
public sealed record PlannedMod(string Id, string Version, string ArchiveSha256, string SettingsSha256);
public sealed record SavePlanContext(string BuildId, string ApiVersion, string Profile, long Revision, PlannedMod[] Mods);
public sealed record SavePlanComparison(string Status, string[] Warnings)
{
    public bool RuntimeEnabled => false;
}
public sealed record SaveFile(string Path, long Bytes, string Sha256);
public sealed record SaveSnapshotManifest(int SchemaVersion, string SnapshotId, DateTimeOffset CreatedUtc,
    string[] Directories, SaveFile[] Files, SavePlanContext? Plan);
public sealed record SaveSnapshotReport(string Directory, string SnapshotId, int FileCount, long Bytes,
    DateTimeOffset CreatedUtc, SavePlanContext? Plan, string Status)
{
    public bool RuntimeEnabled => false;
}

/// <summary>
/// Byte-verified save-tree copies. The source and existing destinations are never written.
/// Recovery produces a new offline copy only; this is not an in-game restore.
/// </summary>
public static class SaveProtection
{
    internal static string SettingsDigest(IEnumerable<KeyValuePair<string,string>> settings)
    {
        var canonical = settings.OrderBy(s => s.Key,StringComparer.Ordinal)
            .Select(s => new { key = s.Key, value = s.Value }).ToArray();
        return Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(canonical)));
    }

    // Describe the approved selection for the next start, including changes made
    // through F1. Do not infer which plugins created or last wrote a world.
    public static SavePlanContext NextLaunch(string vault, string build, long? expectedRevision = null)
    {
        var active = RuntimeActivationPublisher.Verify(vault,build);
        if (expectedRevision.HasValue && active.Document.Revision != expectedRevision.Value)
            throw new InvalidDataException("Refresh the vault before checking the next launch.");
        return CaptureLaunch(active);
    }

    internal static SavePlanContext CaptureLaunch(ActivatedManagedPlan effective)
    {
        var doc = effective.Document;
        var mods = effective.Code.Select(code =>
        {
            var item = doc.Plugins.Single(p => p.Manifest.Id == code.Id);
            return new PlannedMod(code.Id, item.Manifest.Version, item.ArchiveSha256, SettingsDigest(code.Settings));
        }).ToArray();
        var plan = new SavePlanContext(doc.BuildId,doc.ApiVersion,doc.Profile,doc.Revision,mods);
        ValidatePlan(plan);
        return plan;
    }

    public const string ManifestName = "scmm-save.json";
    public const string PayloadName = "files";
    private const int MaxEntries = 4096;
    private const int MaxManifest = 4 * 1024 * 1024;
    private const long MaxFile = 1024L * 1024 * 1024;
    private const long MaxBytes = 4L * MaxFile;
    private static readonly Regex BuildId = new(@"\A[1-9][0-9]{0,19}\z", RegexOptions.CultureInvariant);
    private static readonly Regex Name = new(@"\A[a-z0-9][a-z0-9._-]{0,79}\z", RegexOptions.CultureInvariant);
    private static readonly Regex Device = new(@"\A(CON|PRN|AUX|NUL|COM[0-9¹²³]|LPT[0-9¹²³])(?:\.|\z)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase, UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        RespectRequiredConstructorParameters = true, WriteIndented = true, MaxDepth = 12
    };
    private sealed record Tree(string[] Directories, SaveFile[] Files);

    private static string Full(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
    private static bool Within(string path, string parent) => string.Equals(path, parent, StringComparison.OrdinalIgnoreCase) ||
        path.StartsWith(parent + (Path.EndsInDirectorySeparator(parent) ? "" : Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase);
    private static void Disjoint(string a, string b)
    {
        if (Within(a, b) || Within(b, a)) throw new InvalidDataException("Source and destination must be disjoint.");
    }

    private static void CheckDirectory(string path, bool source = false, bool snapshot = false)
    {
        var info = new DirectoryInfo(path);
        if (info.Parent is null) throw new InvalidDataException("A dedicated folder is required.");
        if (source && !WorkspaceSafety.IsKnownSaveDirectory(info))
            throw new InvalidDataException("Choose the observed BubblebirdStudio/Sandcastle save directory itself.");
        for (DirectoryInfo? d = info; d is not null; d = d.Parent)
        {
            if (!d.Exists) throw new InvalidDataException("Folder or ancestor not found.");
            if ((d.Attributes & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException("Reparse point in directory path.");
            if ((!source && WorkspaceSafety.IsKnownSaveDirectory(d)) ||
                string.Equals(d.Name, "steamapps", StringComparison.OrdinalIgnoreCase) ||
                new[] { "Sandcastle.exe", "UnityPlayer.dll", ".scmm-vault", ".scmm-lab", ".scmm-catalog", "deployment.json" }
                    .Any(n => File.Exists(Path.Combine(d.FullName, n))) ||
                (!(snapshot && d.FullName == info.FullName) && File.Exists(Path.Combine(d.FullName, ManifestName))))
                throw new InvalidDataException("Folder overlaps a protected game, save or SCMM workspace.");
        }
    }

    private static void FreshTarget(string destination)
    {
        if (File.Exists(destination) || Directory.Exists(destination))
            throw new InvalidDataException("Destination must not exist; existing files are never overwritten.");
        var parent = Path.GetDirectoryName(destination) ?? throw new InvalidDataException("Destination parent missing.");
        CheckDirectory(parent);
        // Check the final name as well, even before creating it.
        if (WorkspaceSafety.IsKnownSaveDirectory(new DirectoryInfo(destination)) ||
            string.Equals(Path.GetFileName(destination), "steamapps", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Destination cannot be a live game or save folder.");
        CheckSegment(Path.GetFileName(destination));
    }

    private static void RequireGameClosed()
    {
        var processes = Process.GetProcessesByName("Sandcastle");
        try
        {
            if (processes.Length != 0) throw new InvalidDataException("Close Sandcastle before snapshotting saves.");
        }
        finally { foreach (var p in processes) p.Dispose(); }
    }

    private static void CheckSegment(string segment)
    {
        if (segment.Length is < 1 or > 200 || segment is "." or ".." ||
            segment.EndsWith('.') || segment.EndsWith(' ') || Device.IsMatch(segment) ||
            segment.Any(c => char.IsControl(c) || "<>:\"/\\|?*".Contains(c)))
            throw new InvalidDataException("Unsafe or non-portable save path.");
    }

    private static void Regular(string path, bool directory)
    {
        var flags = File.GetAttributes(path);
        if ((flags & FileAttributes.ReparsePoint) != 0 || ((flags & FileAttributes.Directory) != 0) != directory)
            throw new InvalidDataException("Reparse point or unexpected file type in save tree.");
    }

    private static string Local(string root, string relative) => Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar));

    private static Tree Scan(string root)
    {
        var dirs = new List<string>();
        var files = new List<SaveFile>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        long total = 0;
        void Walk(string folder, string prefix, int depth)
        {
            Regular(folder, true);
            if (depth > 16) throw new InvalidDataException("Save tree depth limit exceeded.");
            foreach (var path in Directory.EnumerateFileSystemEntries(folder))
            {
                string name = Path.GetFileName(path);
                CheckSegment(name);
                string rel = prefix + name;
                if (rel.Length > 512 || !seen.Add(rel) || seen.Count > MaxEntries)
                    throw new InvalidDataException("Save tree path collision or entry limit exceeded.");
                var attr = File.GetAttributes(path);
                if ((attr & FileAttributes.ReparsePoint) != 0) throw new InvalidDataException("Save tree contains a reparse point.");
                if ((attr & FileAttributes.Directory) != 0)
                {
                    dirs.Add(rel);
                    Walk(path, rel + "/", depth + 1);
                }
                else
                {
                    using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
                    long length = input.Length;
                    if (length > MaxFile || length < 0 || total + length > MaxBytes)
                        throw new InvalidDataException("Save snapshot byte limit exceeded.");
                    string digest = HashBounded(input, length, null);
                    total += length;
                    files.Add(new SaveFile(rel, length, digest));
                }
            }
        }
        Walk(root, "", 0);
        if (files.Count == 0) throw new InvalidDataException("Save folder contains no files.");
        return new Tree(dirs.OrderBy(d => d, StringComparer.Ordinal).ToArray(),
            files.OrderBy(f => f.Path, StringComparer.Ordinal).ToArray());
    }

    private static string HashBounded(Stream input, long length, Stream? output)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[64 * 1024];
        long count = 0;
        int n;
        while ((n = input.Read(buffer, 0, buffer.Length)) != 0)
        {
            count += n;
            if (count > length) throw new InvalidDataException("Save file grew during read.");
            hash.AppendData(buffer, 0, n);
            output?.Write(buffer, 0, n);
        }
        if (count != length) throw new InvalidDataException("Save file length changed during read.");
        return Convert.ToHexString(hash.GetHashAndReset());
    }

    private static void Same(Tree first, Tree second)
    {
        if (!first.Directories.SequenceEqual(second.Directories) || !first.Files.SequenceEqual(second.Files))
            throw new InvalidDataException("Save file inventory, length or SHA-256 differs; no snapshot or recovery published.");
    }

    private static void CopyTree(string source, string destination, Tree tree)
    {
        Directory.CreateDirectory(destination);
        foreach (var dir in tree.Directories) Directory.CreateDirectory(Local(destination, dir));
        foreach (var entry in tree.Files)
        {
            var from = Local(source, entry.Path);
            Regular(from, false);
            using var input = new FileStream(from, FileMode.Open, FileAccess.Read, FileShare.Read);
            using var output = new FileStream(Local(destination, entry.Path), FileMode.CreateNew, FileAccess.Write, FileShare.None);
            if (input.Length != entry.Bytes || HashBounded(input, entry.Bytes, output) != entry.Sha256)
                throw new InvalidDataException("Save file changed while copying.");
            output.Flush(flushToDisk: true);
        }
        Same(tree, Scan(destination));
    }

    internal static void ValidatePlan(SavePlanContext? plan)
    {
        if (plan is null) return;
        if (plan.BuildId is null || !BuildId.IsMatch(plan.BuildId) || plan.ApiVersion is null ||
            !Sandcastle.Mods.Core.StableVersions.TryVersion(plan.ApiVersion, out _) ||
            plan.Profile is null || !Name.IsMatch(plan.Profile) || plan.Profile.Length > 48 || plan.Revision < 0 ||
            plan.Mods is null || plan.Mods.Length > 1000)
            throw new InvalidDataException("Invalid offline save planning context.");
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var m in plan.Mods)
            if (m is null || m.Id is null || !Name.IsMatch(m.Id) || m.Id.Length < 3 || !ids.Add(m.Id) ||
                !Sandcastle.Mods.Core.StableVersions.TryVersion(m.Version, out _) ||
                PackageInspector.NormalizeHash(m.ArchiveSha256) != m.ArchiveSha256 ||
                PackageInspector.NormalizeHash(m.SettingsSha256) != m.SettingsSha256)
                throw new InvalidDataException("Invalid planned mod fingerprint.");
    }

    public static SaveSnapshotReport Create(string source, string destination, SavePlanContext? plan = null)
    {
        source = Full(source); destination = Full(destination);
        Disjoint(source, destination);
        CheckDirectory(source, source: true); FreshTarget(destination);
        ValidatePlan(plan);
        RequireGameClosed();
        var tree = Scan(source);
        string id = Guid.NewGuid().ToString("N");
        var temp = Path.Combine(Path.GetDirectoryName(destination)!, ".scmm-save-partial-" + id);
        FreshTarget(temp);
        Directory.CreateDirectory(temp);
        // An interrupted copy stays in its uniquely named partial folder, not at the requested destination.
        CopyTree(source, Path.Combine(temp, PayloadName), tree);
        Same(tree, Scan(source));
        RequireGameClosed();
        var manifest = new SaveSnapshotManifest(1, id, DateTimeOffset.UtcNow, tree.Directories, tree.Files, plan);
        byte[] json = JsonSerializer.SerializeToUtf8Bytes(manifest, Json);
        if (json.Length > MaxManifest) throw new InvalidDataException("Save manifest too large.");
        using (var stream = new FileStream(Path.Combine(temp, ManifestName), FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            stream.Write(json);
            stream.Flush(flushToDisk: true);
        }
        _ = ReadVerified(temp);
        FreshTarget(destination);
        Directory.Move(temp, destination);
        return Report(destination, manifest);
    }

    private static SaveSnapshotManifest ReadVerified(string path)
    {
        CheckDirectory(path, snapshot: true);
        var names = Directory.EnumerateFileSystemEntries(path).Select(p => Path.GetFileName(p)).OrderBy(n => n, StringComparer.Ordinal).ToArray();
        if (!names.SequenceEqual(new[] { PayloadName, ManifestName }.OrderBy(n => n, StringComparer.Ordinal)))
            throw new InvalidDataException("Unexpected snapshot root contents.");
        var manifestPath = Path.Combine(path, ManifestName);
        Regular(manifestPath, false);
        var json = CatalogCache.ReadBounded(manifestPath, MaxManifest);
        using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 12 });
        ManifestReader.RejectDuplicateProperties(doc.RootElement);
        var m = JsonSerializer.Deserialize<SaveSnapshotManifest>(json, Json)
            ?? throw new InvalidDataException("Snapshot manifest missing.");
        if (m.SchemaVersion != 1 || !Guid.TryParseExact(m.SnapshotId, "N", out _) || m.CreatedUtc.Offset != TimeSpan.Zero ||
            m.Directories is null || m.Files is null || m.Directories.Length + (long)m.Files.Length > MaxEntries)
            throw new InvalidDataException("Snapshot manifest invalid.");
        ValidatePlan(m.Plan);
        // Never use paths supplied by the untrusted manifest to open files.
        var actual = Scan(Path.Combine(path, PayloadName));
        Same(new Tree(m.Directories, m.Files), actual);
        return m;
    }

    private static SaveSnapshotReport Report(string directory, SaveSnapshotManifest m) =>
        new(directory, m.SnapshotId, m.Files.Length, m.Files.Sum(f => f.Bytes), m.CreatedUtc, m.Plan, "verified-byte-copy");

    public static SaveSnapshotReport Verify(string path)
    {
        path = Full(path);
        return Report(path, ReadVerified(path));
    }

    // The trial gate checks a recent snapshot still matches the live source, not just its own payload.
    internal static void VerifyCurrent(string source, string snapshot)
    {
        source = Full(source); snapshot = Full(snapshot);
        Disjoint(source, snapshot);
        RequireGameClosed();
        CheckDirectory(source, source: true);
        var m = ReadVerified(snapshot);
        Same(new Tree(m.Directories, m.Files), Scan(source));
        RequireGameClosed();
    }

    public static SaveSnapshotReport Recover(string snapshot, string destination)
    {
        snapshot = Full(snapshot); destination = Full(destination);
        Disjoint(snapshot, destination);
        FreshTarget(destination);
        var m = ReadVerified(snapshot);
        var tree = Scan(Path.Combine(snapshot, PayloadName));
        Same(new Tree(m.Directories, m.Files), tree);
        var temp = Path.Combine(Path.GetDirectoryName(destination)!, ".scmm-recovery-partial-" + Guid.NewGuid().ToString("N"));
        FreshTarget(temp);
        CopyTree(Path.Combine(snapshot, PayloadName), temp, tree);
        Same(tree, Scan(Path.Combine(snapshot, PayloadName)));
        _ = ReadVerified(snapshot);
        FreshTarget(destination);
        Directory.Move(temp, destination);
        return Report(destination, m) with { Status = "verified-offline-recovery-copy" };
    }

    public static SavePlanComparison Compare(SavePlanContext? recorded, SavePlanContext? current)
    {
        ValidatePlan(recorded); ValidatePlan(current);
        if (recorded is null || current is null)
            return new("unknown", new[] { "No comparable offline plan recorded. Actual world compatibility is unknown." });
        var warnings = new List<string>();
        if (recorded.BuildId != current.BuildId) warnings.Add("Planning game build differs.");
        if (recorded.ApiVersion != current.ApiVersion) warnings.Add("SCSE API version differs.");
        var previous = recorded.Mods.ToDictionary(m => m.Id, StringComparer.Ordinal);
        var next = current.Mods.ToDictionary(m => m.Id, StringComparer.Ordinal);
        foreach (var mod in recorded.Mods)
        {
            if (!next.TryGetValue(mod.Id, out var other)) warnings.Add("Missing selected mod: " + mod.Id);
            else if (other.ArchiveSha256 != mod.ArchiveSha256 || other.Version != mod.Version)
                warnings.Add("Different mod version or archive: " + mod.Id);
            else if (other.SettingsSha256 != mod.SettingsSha256) warnings.Add("Different effective settings: " + mod.Id);
        }
        foreach (var mod in current.Mods)
            if (!previous.ContainsKey(mod.Id)) warnings.Add("New selected mod: " + mod.Id);
        if (!recorded.Mods.Select(m => m.Id).SequenceEqual(current.Mods.Select(m => m.Id))) warnings.Add("Selected load order differs.");
        if (warnings.Count != 0) return new("different-offline-plan", warnings.ToArray());
        return new("same-offline-plan", new[] { "Planning fingerprints match; actual save compatibility and runtime support remain unverified." });
    }
}
