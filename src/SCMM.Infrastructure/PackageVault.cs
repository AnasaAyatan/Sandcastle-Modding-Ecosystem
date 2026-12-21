using System.Text.Json;
using System.Text.Json.Serialization;
using Sandcastle.Mods.Core;
using Sandcastle.Mods.Sdk;

namespace Sandcastle.Mods.Infrastructure;

public sealed class VaultState
{
    public int SchemaVersion { get; set; } = 1;
    public long Revision { get; set; }
    public string[] Installed { get; set; } = Array.Empty<string>();
    public string[] Enabled { get; set; } = Array.Empty<string>();
    public bool RuntimeEnabled => false;
}

public sealed record VaultPackage(string Hash, string Id, string Version, bool Enabled);
public sealed record VaultInventory(long Revision, IReadOnlyList<VaultPackage> Packages, bool RuntimeEnabled = false);
public sealed record VaultSnapshot(VaultInventory Inventory, LoadPlan? Plan)
{
    public bool RuntimeEnabled => false;
}

/// <summary>
/// Local offline archive vault. No game paths, payload extraction, network, or assembly loading.
/// All mutations are serialized with an exclusive lock; active state is replaced atomically.
/// Removed archives are retained so the previous state can be restored.
/// </summary>
public sealed class PackageVault
{
    private const string MarkerText = "SCMM_OFFLINE_VAULT_V1";
    private readonly string _root;
    private readonly string _archives;
    private readonly string _state;
    private readonly string _previous;
    private const int MaxPackages = 1000;
    private static readonly JsonSerializerOptions StateJson = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        IgnoreReadOnlyProperties = true,
        WriteIndented = true,
        MaxDepth = 8
    };

    private PackageVault(string root)
    {
        _root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        _archives = Path.Combine(_root, "archives");
        _state = Path.Combine(_root, "state.json");
        _previous = Path.Combine(_root, "previous.json");
    }

    public static PackageVault Initialize(string path)
    {
        var v = new PackageVault(path);
        v.CheckLocation();
        if (Directory.Exists(v._root) && Directory.EnumerateFileSystemEntries(v._root).Any())
            throw new InvalidDataException("Vault initialization requires an empty directory.");
        Directory.CreateDirectory(v._root);
        Directory.CreateDirectory(v._archives);
        // CreateNew prevents overwriting an existing marker or state.
        v.WriteNew(Path.Combine(v._root, ".scmm-vault"), MarkerText);
        v.WriteNew(v._state, JsonSerializer.Serialize(new VaultState(), StateJson));
        return v;
    }

    public static PackageVault Open(string path)
    {
        var v = new PackageVault(path);
        v.CheckLocation();
        v.CheckVault();
        return v;
    }

    // Refuse reparse points on existing ancestors and recognized Steam/game trees.
    private void CheckLocation()
    {
        var dir = new DirectoryInfo(_root);
        if (dir.Parent is null) throw new InvalidDataException("Choose a dedicated vault folder.");
        for (DirectoryInfo? current = dir; current is not null; current = current.Parent)
        {
            if (current.Exists && (current.Attributes & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException("Vault path traverses a reparse point.");
            if (WorkspaceSafety.IsKnownSaveDirectory(current) ||
                string.Equals(current.Name, "steamapps", StringComparison.OrdinalIgnoreCase) ||
                File.Exists(Path.Combine(current.FullName, "Sandcastle.exe")) ||
                File.Exists(Path.Combine(current.FullName, "UnityPlayer.dll")) ||
                File.Exists(Path.Combine(current.FullName, ".scmm-lab")) ||
                File.Exists(Path.Combine(current.FullName, ".scmm-catalog")) ||
                File.Exists(Path.Combine(current.FullName, "deployment.json")) ||
                (!string.Equals(current.FullName, _root, StringComparison.OrdinalIgnoreCase) && File.Exists(Path.Combine(current.FullName, ".scmm-vault"))))
                throw new InvalidDataException("Vault must be outside game, Steam, known saves and other SCMM workspace directories.");
        }
    }

    private static void RequireRegular(string path)
    {
        var attributes = File.GetAttributes(path);
        if ((attributes & (FileAttributes.ReparsePoint | FileAttributes.Directory)) != 0)
            throw new InvalidDataException("Expected a regular vault file.");
    }

    private void CheckVault()
    {
        var marker = Path.Combine(_root, ".scmm-vault");
        RequireRegular(marker);
        if (new FileInfo(marker).Length > 64 || File.ReadAllText(marker) != MarkerText)
            throw new InvalidDataException("Vault marker mismatch.");
        RequireRegular(_state);
        if (!Directory.Exists(_archives) ||
            (File.GetAttributes(_archives) & FileAttributes.ReparsePoint) != 0)
            throw new InvalidDataException("Vault archive directory missing or unsafe.");
        if (File.Exists(_previous)) RequireRegular(_previous);
    }

    private FileStream Lock()
    {
        CheckLocation();
        CheckVault();
        var path = Path.Combine(_root, ".lock");
        if (File.Exists(path)) RequireRegular(path);
        return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
    }

    private static VaultState ReadState(string path)
    {
        RequireRegular(path);
        if (new FileInfo(path).Length > 256 * 1024) throw new InvalidDataException("Vault state too large.");
        var json = File.ReadAllText(path);
        using var document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 8 });
        ManifestReader.RejectDuplicateProperties(document.RootElement);
        if (document.RootElement.ValueKind != JsonValueKind.Object || document.RootElement.EnumerateObject().Count() != 4)
            throw new InvalidDataException("Unexpected vault state fields.");
        foreach (var field in new[] { "schemaVersion", "revision", "installed", "enabled" })
            if (!document.RootElement.TryGetProperty(field, out _)) throw new InvalidDataException("Missing vault state field.");
        var state = JsonSerializer.Deserialize<VaultState>(json, StateJson)
            ?? throw new InvalidDataException("Missing vault state.");
        if (state.SchemaVersion != 1 || state.Revision < 0 || state.Installed is null || state.Enabled is null ||
            state.Installed.Length > MaxPackages || state.Enabled.Length > MaxPackages)
            throw new InvalidDataException("Invalid vault state.");
        var installed = new HashSet<string>(StringComparer.Ordinal);
        foreach (var hash in state.Installed)
            if (PackageInspector.NormalizeHash(hash) != hash || !installed.Add(hash))
                throw new InvalidDataException("Invalid or duplicate installed digest.");
        var enabled = new HashSet<string>(StringComparer.Ordinal);
        foreach (var hash in state.Enabled)
            if (!installed.Contains(hash) || !enabled.Add(hash))
                throw new InvalidDataException("Enabled digest missing or duplicated.");
        return state;
    }

    private void WriteNew(string path, string contents)
    {
        using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        var bytes = System.Text.Encoding.UTF8.GetBytes(contents);
        file.Write(bytes);
        file.Flush(flushToDisk: true);
    }

    private string ArchivePath(string hash) => Path.Combine(_archives, PackageInspector.NormalizeHash(hash) + ".zip");
    private PackageInfo ReadPackage(string hash)
    {
        var path = ArchivePath(hash);
        RequireRegular(path);
        return PackageInspector.Inspect(path, hash);
    }

    private void Commit(VaultState current, string[] installed, string[] enabled)
    {
        if (installed.Length > MaxPackages || enabled.Length > MaxPackages)
            throw new InvalidDataException("Vault package limit exceeded.");
        var next = new VaultState { Revision = checked(current.Revision + 1), Installed = installed, Enabled = enabled };
        var temp = Path.Combine(_root, ".state-" + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            WriteNew(temp, JsonSerializer.Serialize(next, StateJson));
            if (File.Exists(_previous)) RequireRegular(_previous);
            File.Replace(temp, _state, _previous, ignoreMetadataErrors: false);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    public VaultInventory Inventory()
    {
        using var guard = Lock();
        return InventoryFromState(ReadState(_state));
    }

    // Inventory and plan are derived from the same locked revision.
    public VaultSnapshot Snapshot(string? build)
    {
        using var guard = Lock();
        var current = ReadState(_state);
        var inventory = InventoryFromState(current);
        return new VaultSnapshot(inventory, string.IsNullOrWhiteSpace(build)
            ? null : ValidateSelection(current.Enabled, build));
    }

    private VaultInventory InventoryFromState(VaultState current)
    {
        var enabled = current.Enabled.ToHashSet(StringComparer.Ordinal);
        var packages = current.Installed.Select(hash =>
        {
            var p = ReadPackage(hash);
            return new VaultPackage(hash, p.Manifest.Id, p.Manifest.Version, enabled.Contains(hash));
        }).ToArray();
        return new VaultInventory(current.Revision, packages);
    }

    public PackageInfo Install(string source, string expectedHash)
    {
        var hash = PackageInspector.NormalizeHash(expectedHash);
        using var guard = Lock();
        var current = ReadState(_state);
        if (!current.Installed.Contains(hash, StringComparer.Ordinal) && current.Installed.Length >= MaxPackages)
            throw new InvalidDataException("Vault package limit exceeded.");
        var stage = Path.Combine(_archives, ".stage-" + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            using (var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read))
            using (var output = new FileStream(stage, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                if (input.Length <= 0 || input.Length > PackageInspector.MaxArchive)
                    throw new InvalidDataException("Invalid package archive size.");
                var buffer = new byte[64 * 1024];
                long total = 0;
                int count;
                while ((count = input.Read(buffer, 0, buffer.Length)) != 0)
                {
                    total += count;
                    if (total > PackageInspector.MaxArchive) throw new InvalidDataException("Package too large.");
                    output.Write(buffer, 0, count);
                }
                output.Flush(flushToDisk: true);
            }
            var package = PackageInspector.Inspect(stage, hash);
            var stored = ArchivePath(hash);
            if (File.Exists(stored)) ReadPackage(hash);
            else File.Move(stage, stored);
            if (!current.Installed.Contains(hash, StringComparer.Ordinal))
                Commit(current, current.Installed.Append(hash).ToArray(), current.Enabled);
            return package;
        }
        finally { if (File.Exists(stage)) File.Delete(stage); }
    }

    private LoadPlan ValidateSelection(IEnumerable<string> hashes, string build)
    {
        return DependencyPlanner.Plan(hashes.Select(h => ReadPackage(h).Manifest), build, SdkInfo.ApiVersion);
    }

    private static void RequireValid(LoadPlan plan)
    {
        if (!plan.IsValid) throw new InvalidDataException("Profile change rejected: " + string.Join("; ", plan.Errors));
    }

    public LoadPlan SetEnabled(string digest, bool enabled, string build)
    {
        var hash = PackageInspector.NormalizeHash(digest);
        using var guard = Lock();
        var current = ReadState(_state);
        if (!current.Installed.Contains(hash, StringComparer.Ordinal))
            throw new InvalidDataException("Package is not installed.");
        var selected = current.Enabled.ToHashSet(StringComparer.Ordinal);
        var changed = enabled ? selected.Add(hash) : selected.Remove(hash);
        var next = selected.OrderBy(x => x, StringComparer.Ordinal).ToArray();
        var plan = ValidateSelection(next, build);
        RequireValid(plan);
        if (changed) Commit(current, current.Installed, next);
        return plan;
    }

    public void DisableAll()
    {
        using var guard = Lock();
        var current = ReadState(_state);
        if (current.Enabled.Length != 0) Commit(current, current.Installed, Array.Empty<string>());
    }

    public void Uninstall(string digest)
    {
        var hash = PackageInspector.NormalizeHash(digest);
        using var guard = Lock();
        var current = ReadState(_state);
        if (current.Enabled.Contains(hash, StringComparer.Ordinal))
            throw new InvalidDataException("Disable package before uninstalling.");
        if (current.Installed.Contains(hash, StringComparer.Ordinal))
            Commit(current, current.Installed.Where(x => x != hash).ToArray(), current.Enabled);
        // No archive deletion. Removed content is retained for rollback.
    }

    public LoadPlan Plan(string build)
    {
        using var guard = Lock();
        return ValidateSelection(ReadState(_state).Enabled, build);
    }

    public LoadPlan Rollback(string build)
    {
        using var guard = Lock();
        var current = ReadState(_state);
        if (!File.Exists(_previous)) throw new InvalidDataException("No previous successful state.");
        var prior = ReadState(_previous);
        foreach (var hash in prior.Installed) ReadPackage(hash);
        var plan = ValidateSelection(prior.Enabled, build);
        RequireValid(plan);
        Commit(current, prior.Installed, prior.Enabled);
        return plan;
    }
}
