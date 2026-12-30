using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using Sandcastle.Mods.Sdk;

namespace Sandcastle.Mods.Infrastructure;

public sealed record DeploymentFile(string Phase, string Path, long Bytes, string Sha256);
public sealed record DeploymentStage(int SchemaVersion, string ProductVersion, string LoaderSha256, DeploymentFile[] Files);
public sealed record DeploymentPlan(bool NoCollisions, string[] Collisions, int LoaderFiles, int DiagnosticFiles)
{
    public bool RuntimeEnabled => false;
    public bool InstallAuthorized => false;
}
public sealed record RehearsalResult(int InstalledFiles, int RemovedFiles, bool OriginalPreserved, bool RuntimeEnabled = false);

/// <summary>
/// Prepares an offline local candidate, not an installer. The only mutation of a target
/// is the internal rehearsal in a freshly created, synthetic temporary directory.
/// </summary>
public static class DiagnosticStage
{
    private const long MaxArchive = 256L * 1024 * 1024;
    private const long MaxTotal = 512L * 1024 * 1024;
    private const long MaxFile = 128L * 1024 * 1024;
    private const int MaxEntries = 4096;
    private const int MaxManifest = 2 * 1024 * 1024;
    private const string ManifestFile = "deployment.json";
    private static readonly string[] PluginNames = { "SCSE.BepInEx.dll", "SCSE.Runtime.dll", "SCSE.Sdk.dll" };
    private static readonly string[] RequiredLoader =
    {
        "winhttp.dll", "doorstop_config.ini", "BepInEx/core/BepInEx.Core.dll", "BepInEx/core/BepInEx.Unity.IL2CPP.dll"
    };
    private static readonly Regex Segment = new(@"\A[A-Za-z0-9._+-]{1,120}\z", RegexOptions.CultureInvariant);
    private static readonly Regex Device = new(@"\A(CON|PRN|AUX|NUL|COM[0-9]|LPT[0-9])\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase, PropertyNameCaseInsensitive = false,
        UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow,
        WriteIndented = true, MaxDepth = 12
    };

    public static DeploymentStage Create(string archivePath, string expectedHash, string pluginDirectory, string stageDirectory)
    {
        expectedHash = PackageInspector.NormalizeHash(expectedHash);
        var stage = LocalRoot(stageDirectory);
        if (Directory.Exists(stage) || File.Exists(stage)) throw new InvalidDataException("Stage requires a new directory.");
        CheckAncestors(Path.GetDirectoryName(stage)!);
        using var archive = OpenRead(archivePath, MaxArchive);
        if (Digest(archive) != expectedHash) throw new InvalidDataException("Loader archive digest mismatch.");
        archive.Position = 0;
        using var zip = new ZipArchive(archive, ZipArchiveMode.Read);
        if (zip.Entries.Count == 0 || zip.Entries.Count > MaxEntries) throw new InvalidDataException("Unexpected loader archive entry count.");
        var paths = new Dictionary<string, (string Exact, bool Directory)>(StringComparer.OrdinalIgnoreCase);
        var explicitPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var files = new List<(ZipArchiveEntry Entry, string Name)>();
        long total = 0;
        foreach (var entry in zip.Entries)
        {
            bool directory = entry.FullName.EndsWith("/", StringComparison.Ordinal);
            var name = directory ? entry.FullName[..^1] : entry.FullName;
            ValidatePath(name);
            if (!LoaderPath(name, directory)) throw new InvalidDataException($"Unreviewed loader archive path: {name}");
            var mode = (entry.ExternalAttributes >> 16) & 0xF000;
            if ((entry.ExternalAttributes & (int)FileAttributes.ReparsePoint) != 0 ||
                (mode != 0 && mode != (directory ? 0x4000 : 0x8000)))
                throw new InvalidDataException("Archive link or non-regular file rejected.");
            if (!explicitPaths.Add(name)) throw new InvalidDataException("Duplicate archive path.");
            Register(paths, name, directory);
            if (directory)
            {
                if (entry.Length != 0) throw new InvalidDataException("Directory contains data.");
                continue;
            }
            if (entry.Length < 0 || entry.Length > MaxFile || (total += entry.Length) > MaxTotal)
                throw new InvalidDataException("Loader archive exceeds limits.");
            files.Add((entry, name));
        }
        if (RequiredLoader.Any(r => !files.Any(f => f.Name == r)))
            throw new InvalidDataException("Required IL2CPP loader files missing.");
        // Keep all plugin files open read-only while making the local staging copy.
        var plugins = new List<(string Name, FileStream Stream)>();
        try
        {
            foreach (var name in PluginNames)
                plugins.Add((name, OpenRead(Path.Combine(pluginDirectory, name), MaxFile)));
            if (total + plugins.Sum(x => x.Stream.Length) > MaxTotal)
                throw new InvalidDataException("Combined staging size exceeds limit.");
            Directory.CreateDirectory(stage);
            CheckAncestors(stage);
            var manifest = new List<DeploymentFile>();
            foreach (var (entry, name) in files.OrderBy(x => x.Name, StringComparer.Ordinal))
            {
                using var input = entry.Open();
                manifest.Add(WriteStaged(stage, "loader", name, input, entry.Length));
            }
            foreach (var (name, stream) in plugins.OrderBy(x => x.Name, StringComparer.Ordinal))
                manifest.Add(WriteStaged(stage, "diagnostic", "BepInEx/plugins/SCSE/" + name, stream, stream.Length));
            var result = new DeploymentStage(1, SdkInfo.ProductVersion, expectedHash, manifest.ToArray());
            // A missing final manifest makes interrupted staging unusable, never silently complete.
            using var output = new FileStream(Path.Combine(stage, ManifestFile), FileMode.CreateNew, FileAccess.Write, FileShare.None);
            JsonSerializer.Serialize(output, result, Json);
            output.Flush(true);
            return result;
        }
        finally { foreach (var (_, stream) in plugins) stream.Dispose(); }
    }

    public static DeploymentStage Inspect(string stageDirectory)
    {
        var stage = LocalRoot(stageDirectory);
        CheckAncestors(stage);
        var json = CatalogCache.ReadBounded(Path.Combine(stage, ManifestFile), MaxManifest);
        using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 12 });
        ManifestReader.RejectDuplicateProperties(doc.RootElement);
        var manifest = ParseManifest(doc.RootElement);
        var expected = new HashSet<string>(StringComparer.Ordinal) { ManifestFile };
        foreach (var f in manifest.Files)
        {
            var relative = f.Phase + "/" + f.Path;
            expected.Add(relative);
            using var stream = OpenRead(Combine(stage, relative), MaxFile, allowEmpty: true);
            if (stream.Length != f.Bytes || Digest(stream) != f.Sha256)
                throw new InvalidDataException($"Staged file modified: {f.Path}");
        }
        // No unlisted payload or reparse points anywhere in stage.
        var encountered = new HashSet<string>(StringComparer.Ordinal);
        foreach (var file in WalkRegular(stage))
            encountered.Add(Path.GetRelativePath(stage, file).Replace(Path.DirectorySeparatorChar, '/'));
        if (!encountered.SetEquals(expected)) throw new InvalidDataException("Unexpected or missing staged files.");
        return manifest;
    }

    // Reviewed stage schema revisions are accepted for non-executing lab inspection only.
    internal static DeploymentStage ParseManifest(JsonElement element)
    {
        ManifestReader.RejectDuplicateProperties(element);
        RequireFields(element, "schemaVersion", "productVersion", "loaderSha256", "files");
        foreach (var item in element.GetProperty("files").EnumerateArray())
            RequireFields(item, "phase", "path", "bytes", "sha256");
        var manifest = element.Deserialize<DeploymentStage>(Json) ?? throw new InvalidDataException("Invalid deployment manifest.");
        if (manifest.SchemaVersion != 1 || (manifest.ProductVersion != SdkInfo.ProductVersion && manifest.ProductVersion != "0.5.1" && manifest.ProductVersion != "0.5.2" && manifest.ProductVersion != "0.6.0" && manifest.ProductVersion != "0.6.1" && manifest.ProductVersion != "0.7.0" && manifest.ProductVersion != "0.8.0" && manifest.ProductVersion != "0.9.0" && manifest.ProductVersion != "0.10.0") ||
            PackageInspector.NormalizeHash(manifest.LoaderSha256) != manifest.LoaderSha256 ||
            manifest.Files is null || manifest.Files.Length == 0 || manifest.Files.Length > MaxEntries + PluginNames.Length)
            throw new InvalidDataException("Unexpected deployment manifest metadata.");
        var names = new Dictionary<string, (string Exact, bool Directory)>(StringComparer.OrdinalIgnoreCase);
        long total = 0;
        foreach (var f in manifest.Files)
        {
            if (f is null || f.Path is null || f.Bytes < 0 || f.Bytes > MaxFile || (total += f.Bytes) > MaxTotal ||
                PackageInspector.NormalizeHash(f.Sha256) != f.Sha256)
                throw new InvalidDataException("Invalid staged file metadata.");
            ValidatePath(f.Path);
            if (f.Phase == "loader")
            {
                if (!LoaderPath(f.Path, false)) throw new InvalidDataException("Invalid loader path.");
            }
            else if (f.Phase != "diagnostic" || !PluginNames.Any(n => f.Path == "BepInEx/plugins/SCSE/" + n))
                throw new InvalidDataException("Invalid diagnostic path.");
            if (names.ContainsKey(f.Path)) throw new InvalidDataException("Duplicate deployment path.");
            Register(names, f.Path, false);
        }
        if (RequiredLoader.Any(r => !manifest.Files.Any(f => f.Phase == "loader" && f.Path == r)) ||
            PluginNames.Any(n => !manifest.Files.Any(f => f.Phase == "diagnostic" && f.Path == "BepInEx/plugins/SCSE/" + n)))
            throw new InvalidDataException("Incomplete candidate.");
        return manifest;
    }

    public static DeploymentPlan Plan(string stageDirectory, string targetDirectory)
    {
        var manifest = Inspect(stageDirectory);
        var target = Path.GetFullPath(targetDirectory);
        CheckAncestors(target);
        var stage = Path.GetFullPath(stageDirectory);
        if (IsWithin(target, stage) || IsWithin(stage, target))
            throw new InvalidDataException("Stage and target must be separate.");
        var collisions = manifest.Files.Select(f => f.Path.Split('/')[0]).Distinct(StringComparer.OrdinalIgnoreCase)
            .Where(root => Exists(Combine(target, root))).OrderBy(x => x, StringComparer.Ordinal).ToArray();
        return new DeploymentPlan(collisions.Length == 0, collisions,
            manifest.Files.Count(f => f.Phase == "loader"), manifest.Files.Count(f => f.Phase == "diagnostic"));
    }

    // Only a new synthetic target created here is mutable. Never accepts a target path.
    public static RehearsalResult Rehearse(string stageDirectory)
    {
        var manifest = Inspect(stageDirectory);
        var stage = Path.GetFullPath(stageDirectory);
        var root = Path.Combine(Path.GetTempPath(), "scmm-rehearsal-" + Guid.NewGuid().ToString("N"));
        if (Directory.Exists(root) || File.Exists(root)) throw new InvalidDataException("Rehearsal target collision.");
        Directory.CreateDirectory(root);
        try
        {
            var sentinel = Path.Combine(root, "original-game-fixture.txt");
            File.WriteAllText(sentinel, "Synthetic original file (not a game binary).");
            string original;
            using (var input = OpenRead(sentinel, MaxFile)) original = Digest(input);
            foreach (var f in manifest.Files)
            {
                var dest = Combine(root, f.Path);
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                using var src = OpenRead(Combine(stage, f.Phase + "/" + f.Path), MaxFile, allowEmpty: true);
                if (src.Length != f.Bytes || Digest(src) != f.Sha256)
                    throw new InvalidDataException("Stage changed during rehearsal.");
                src.Position = 0;
                using var dst = new FileStream(dest, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                src.CopyTo(dst);
            }
            // All files verified before any rollback removal. Never remove changed content.
            foreach (var f in manifest.Files)
            {
                using var file = OpenRead(Combine(root, f.Path), MaxFile, allowEmpty: true);
                if (file.Length != f.Bytes || Digest(file) != f.Sha256)
                    throw new InvalidDataException("Rehearsal rollback refused modified file.");
            }
            foreach (var f in manifest.Files.Reverse()) File.Delete(Combine(root, f.Path));
            using var after = OpenRead(sentinel, MaxFile);
            bool preserved = Digest(after) == original && WalkRegular(root).SequenceEqual(new[] { sentinel });
            if (!preserved) throw new InvalidDataException("Original synthetic file not preserved.");
            return new RehearsalResult(manifest.Files.Length, manifest.Files.Length, preserved);
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    internal static void RequireFields(JsonElement item, params string[] fields)
    {
        if (item.ValueKind != JsonValueKind.Object) throw new InvalidDataException("Expected manifest object.");
        var pending = new HashSet<string>(fields, StringComparer.Ordinal);
        foreach (var property in item.EnumerateObject())
            if (!pending.Remove(property.Name)) throw new InvalidDataException("Unexpected manifest field.");
        if (pending.Count > 0) throw new InvalidDataException("Missing manifest field.");
    }

    private static DeploymentFile WriteStaged(string stage, string phase, string name, Stream input, long length)
    {
        var destination = Combine(stage, phase + "/" + name);
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        using var digest = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        using var output = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        var buffer = new byte[65536];
        long total = 0;
        int n;
        while ((n = input.Read(buffer, 0, buffer.Length)) > 0)
        {
            if ((total += n) > length) throw new InvalidDataException("Entry exceeds declared size.");
            digest.AppendData(buffer, 0, n);
            output.Write(buffer, 0, n);
        }
        if (total != length) throw new InvalidDataException("Entry length mismatch.");
        output.Flush(true);
        return new DeploymentFile(phase, name, length, Convert.ToHexString(digest.GetHashAndReset()));
    }

    internal static string Digest(Stream stream) => Convert.ToHexString(SHA256.HashData(stream));
    internal static FileStream OpenRead(string path, long limit, bool allowEmpty = false)
    {
        CheckAncestors(Path.GetDirectoryName(Path.GetFullPath(path))!);
        var attributes = File.GetAttributes(path);
        if ((attributes & (FileAttributes.ReparsePoint | FileAttributes.Directory)) != 0)
            throw new InvalidDataException("Expected regular file.");
        var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if ((!allowEmpty && stream.Length == 0) || stream.Length > limit)
        { stream.Dispose(); throw new InvalidDataException("Unexpected file size."); }
        return stream;
    }

    internal static bool Exists(string path)
    {
        try { _ = File.GetAttributes(path); return true; }
        catch (FileNotFoundException) { return false; }
        catch (DirectoryNotFoundException) { return false; }
    }

    internal static string LocalRoot(string path)
    {
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        var info = new DirectoryInfo(root);
        if (info.Parent is null) throw new InvalidDataException("Choose a dedicated local staging directory.");
        for (DirectoryInfo? d = info; d is not null; d = d.Parent)
            if (WorkspaceSafety.IsKnownSaveDirectory(d) ||
                File.Exists(Path.Combine(d.FullName, SaveProtection.ManifestName)) ||
                string.Equals(d.Name, "steamapps", StringComparison.OrdinalIgnoreCase) ||
                File.Exists(Path.Combine(d.FullName, "Sandcastle.exe")) ||
                File.Exists(Path.Combine(d.FullName, "UnityPlayer.dll")) ||
                File.Exists(Path.Combine(d.FullName, ".scmm-vault")) ||
                File.Exists(Path.Combine(d.FullName, ".scmm-catalog")) ||
                (!string.Equals(d.FullName, root, StringComparison.OrdinalIgnoreCase) && File.Exists(Path.Combine(d.FullName, ".scmm-lab"))))
                throw new InvalidDataException("Stage must be outside game, Steam, known saves, vault, catalog and nested lab directories.");
        return root;
    }

    internal static void CheckAncestors(string directory)
    {
        for (DirectoryInfo? d = new DirectoryInfo(directory); d is not null; d = d.Parent)
            if (!d.Exists || (d.Attributes & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException("Missing or redirected parent directory.");
    }

    internal static bool IsWithin(string path, string ancestor) =>
        path.Equals(ancestor, StringComparison.OrdinalIgnoreCase) ||
        path.StartsWith(Path.TrimEndingDirectorySeparator(ancestor) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

    internal static string Combine(string root, string relative) => Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar));

    private static void ValidatePath(string path)
    {
        if (string.IsNullOrEmpty(path) || path.Length > 240) throw new InvalidDataException("Unsafe deployment path.");
        var segments = path.Split('/');
        if (segments.Length > 16 || segments.Any(s => !Segment.IsMatch(s) || s == "." || s == ".." ||
            s.EndsWith(".", StringComparison.Ordinal) || Device.IsMatch(s.Split('.')[0])))
            throw new InvalidDataException("Unsafe deployment path.");
    }

    private static bool LoaderPath(string path, bool directory)
    {
        var first = path.Split('/')[0];
        if (first == "BepInEx" || first == "dotnet")
        {
            // Never allow loader ZIP to supply our plugin or arbitrary already-installed plugins.
            var parts = path.Split('/');
            if (first == "BepInEx" && parts.Length >= 2 &&
                string.Equals(parts[1], "plugins", StringComparison.OrdinalIgnoreCase))
                return directory && parts.Length == 2 && parts[1] == "plugins";
            return directory || parts.Length > 1;
        }
        return !directory && path == first && first is "winhttp.dll" or "doorstop_config.ini" or
            ".doorstop_version" or "changelog.txt" or "doorstop_license.txt" or "LICENSE" or "LICENSE.txt" or "README.md";
    }

    private static void Register(Dictionary<string, (string Exact, bool Directory)> paths, string path, bool isDirectory)
    {
        var segments = path.Split('/');
        for (int i = 1; i <= segments.Length; i++)
        {
            var prefix = string.Join("/", segments.Take(i));
            var directory = i < segments.Length || isDirectory;
            if (paths.TryGetValue(prefix, out var previous))
            {
                if (previous.Exact != prefix || previous.Directory != directory)
                    throw new InvalidDataException("Case or file-directory collision.");
            }
            else paths.Add(prefix, (prefix, directory));
        }
    }

    internal static IEnumerable<string> WalkRegular(string root)
    {
        var queue = new Stack<string>();
        queue.Push(root);
        int count = 0;
        while (queue.Count > 0)
        {
            var directory = queue.Pop();
            foreach (var path in Directory.EnumerateFileSystemEntries(directory))
            {
                if (++count > MaxEntries * 4) throw new InvalidDataException("Stage tree too large.");
                var attributes = File.GetAttributes(path);
                if ((attributes & FileAttributes.ReparsePoint) != 0) throw new InvalidDataException("Stage reparse point.");
                if ((attributes & FileAttributes.Directory) != 0) queue.Push(path);
                else yield return path;
            }
        }
    }
}
