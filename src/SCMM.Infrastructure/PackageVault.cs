using System.Text.Json;
using System.Text.RegularExpressions;
using System.Text.Json.Serialization;
using Sandcastle.Mods.Core;
using Sandcastle.Mods.Sdk;

namespace Sandcastle.Mods.Infrastructure;

public sealed class VaultProfileState
{
    public string Name { get; set; } = "";
    public string[] Enabled { get; set; } = Array.Empty<string>();
}

public sealed class VaultState
{
    public int SchemaVersion { get; set; } = 2;
    public long Revision { get; set; }
    public string[] Installed { get; set; } = Array.Empty<string>();
    public string ActiveProfile { get; set; } = "default";
    public VaultProfileState[] Profiles { get; set; } = new[] { new VaultProfileState { Name = "default" } };
    [JsonIgnore]
    public string[] Enabled => Profiles.Single(p => p.Name == ActiveProfile).Enabled;
    public bool RuntimeEnabled => false;
}

internal sealed class LegacyVaultState
{
    public LegacyVaultState() { }
    public int SchemaVersion { get; set; }
    public long Revision { get; set; }
    public string[] Installed { get; set; } = Array.Empty<string>();
    public string[] Enabled { get; set; } = Array.Empty<string>();
}

public sealed record VaultPackage(string Hash, string Id, string Version, bool Enabled);
public sealed record VaultProfile(string Name, int EnabledCount, bool Active);
public sealed record VaultInventory(long Revision, IReadOnlyList<VaultPackage> Packages, bool RuntimeEnabled = false)
{
    public string ActiveProfile { get; init; } = "default";
    public IReadOnlyList<VaultProfile> Profiles { get; init; } = Array.Empty<VaultProfile>();
}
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
    private const int MaxProfiles = 32;
    private const int MaxStateBytes = 4 * 1024 * 1024;
    private static readonly Regex ProfileName = new(@"\A[a-z0-9][a-z0-9._-]{0,47}\z", RegexOptions.CultureInvariant);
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

    private static void Fields(JsonElement obj, params string[] names)
    {
        if (obj.ValueKind != JsonValueKind.Object) throw new InvalidDataException("Expected vault object.");
        var fields = new HashSet<string>(names, StringComparer.Ordinal);
        foreach (var property in obj.EnumerateObject())
            if (!fields.Remove(property.Name)) throw new InvalidDataException("Unexpected vault state field.");
        if (fields.Count != 0) throw new InvalidDataException("Missing vault state field.");
    }

    private static string ValidateName(string? name)
    {
        if (name is null || !ProfileName.IsMatch(name))
            throw new InvalidDataException("Profile name must be 1–48 lowercase letters, numbers, dots, underscores or hyphens, beginning with a letter or number.");
        return name;
    }

    private static VaultState ReadState(string path)
    {
        RequireRegular(path);
        var json = CatalogCache.ReadBounded(path, MaxStateBytes);
        using var document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 8 });
        var root = document.RootElement;
        ManifestReader.RejectDuplicateProperties(root);
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("schemaVersion", out var schema) ||
            schema.ValueKind != JsonValueKind.Number || !schema.TryGetInt32(out var version))
            throw new InvalidDataException("Missing or invalid vault schema.");
        VaultState state;
        if (version == 1)
        {
            Fields(root, "schemaVersion", "revision", "installed", "enabled");
            var legacy = JsonSerializer.Deserialize<LegacyVaultState>(json, StateJson)
                ?? throw new InvalidDataException("Missing legacy vault state.");
            // In-memory migration only; reading a legacy vault never rewrites its state.
            state = new VaultState { Revision = legacy.Revision, Installed = legacy.Installed,
                Profiles = new[] { new VaultProfileState { Name = "default", Enabled = legacy.Enabled } } };
        }
        else if (version == 2)
        {
            Fields(root, "schemaVersion", "revision", "installed", "activeProfile", "profiles");
            var profiles = root.GetProperty("profiles");
            if (profiles.ValueKind != JsonValueKind.Array || profiles.GetArrayLength() > MaxProfiles)
                throw new InvalidDataException("Invalid profile array.");
            foreach (var profile in profiles.EnumerateArray()) Fields(profile, "name", "enabled");
            state = JsonSerializer.Deserialize<VaultState>(json, StateJson)
                ?? throw new InvalidDataException("Missing vault state.");
        }
        else throw new InvalidDataException("Unsupported vault state schema.");
        ValidateState(state);
        return state;
    }

    private static void ValidateState(VaultState state)
    {
        if (state.SchemaVersion != 2 || state.Revision < 0 || state.Installed is null ||
            state.Installed.Length > MaxPackages || state.Profiles is null || state.Profiles.Length is < 1 or > MaxProfiles)
            throw new InvalidDataException("Invalid vault state.");
        var installed = new HashSet<string>(StringComparer.Ordinal);
        foreach (var hash in state.Installed)
            if (PackageInspector.NormalizeHash(hash) != hash || !installed.Add(hash))
                throw new InvalidDataException("Invalid or duplicate installed digest.");
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var profile in state.Profiles)
        {
            if (profile is null || !names.Add(ValidateName(profile.Name)) || profile.Enabled is null || profile.Enabled.Length > MaxPackages)
                throw new InvalidDataException("Invalid or duplicate profile.");
            var selected = new HashSet<string>(StringComparer.Ordinal);
            foreach (var hash in profile.Enabled)
                if (hash is null || !installed.Contains(hash) || !selected.Add(hash))
                    throw new InvalidDataException("Profile digest missing or duplicated.");
        }
        if (!names.Contains("default") || !names.Contains(ValidateName(state.ActiveProfile)))
            throw new InvalidDataException("Missing default or active profile.");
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

    private void Commit(VaultState current, string[] installed, string[] enabled) =>
        CommitProfiles(current, installed, current.ActiveProfile, current.Profiles.Select(p => p.Name == current.ActiveProfile
            ? new VaultProfileState { Name = p.Name, Enabled = enabled } : p).ToArray());

    private void CommitProfiles(VaultState current, string[] installed, string active, VaultProfileState[] profiles)
    {
        var next = new VaultState { Revision = checked(current.Revision + 1), Installed = installed,
            ActiveProfile = active, Profiles = profiles };
        ValidateState(next);
        var json = JsonSerializer.Serialize(next, StateJson);
        if (System.Text.Encoding.UTF8.GetByteCount(json) > MaxStateBytes) throw new InvalidDataException("Vault state too large.");
        var temp = Path.Combine(_root, ".state-" + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            WriteNew(temp, json);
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
        return new VaultInventory(current.Revision, packages)
        {
            ActiveProfile = current.ActiveProfile,
            Profiles = current.Profiles.OrderBy(p => p.Name, StringComparer.Ordinal)
                .Select(p => new VaultProfile(p.Name, p.Enabled.Length, p.Name == current.ActiveProfile)).ToArray()
        };
    }

    public PackageInfo Install(string source, string expectedHash, long? expectedRevision = null)
    {
        var hash = PackageInspector.NormalizeHash(expectedHash);
        using var guard = Lock();
        var current = ReadState(_state);
        RequireRevision(current, expectedRevision);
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

    private static void RequireRevision(VaultState state, long? expectedRevision)
    {
        if (expectedRevision.HasValue && state.Revision != expectedRevision.Value)
            throw new InvalidDataException("Vault changed since it was displayed. Refresh before modifying the selection.");
    }

    private static void RequireValid(LoadPlan plan)
    {
        if (!plan.IsValid) throw new InvalidDataException("Profile change rejected: " + string.Join("; ", plan.Errors));
    }

    public LoadPlan SetEnabled(string digest, bool enabled, string build, long? expectedRevision = null)
    {
        var hash = PackageInspector.NormalizeHash(digest);
        using var guard = Lock();
        var current = ReadState(_state);
        RequireRevision(current, expectedRevision);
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

    public void CreateProfile(string name, bool cloneActive, long? expectedRevision = null)
    {
        name = ValidateName(name);
        using var guard = Lock();
        var current = ReadState(_state);
        RequireRevision(current, expectedRevision);
        if (current.Profiles.Any(p => p.Name == name)) throw new InvalidDataException("Profile already exists.");
        if (current.Profiles.Length >= MaxProfiles) throw new InvalidDataException("Profile limit exceeded.");
        var selected = cloneActive ? current.Enabled.ToArray() : Array.Empty<string>();
        CommitProfiles(current, current.Installed, current.ActiveProfile,
            current.Profiles.Append(new VaultProfileState { Name = name, Enabled = selected }).ToArray());
    }

    public LoadPlan SwitchProfile(string name, string build, long? expectedRevision = null)
    {
        name = ValidateName(name);
        using var guard = Lock();
        var current = ReadState(_state);
        RequireRevision(current, expectedRevision);
        var target = current.Profiles.SingleOrDefault(p => p.Name == name)
            ?? throw new InvalidDataException("Profile not found.");
        var plan = ValidateSelection(target.Enabled, build);
        RequireValid(plan);
        if (current.ActiveProfile != name) CommitProfiles(current, current.Installed, name, current.Profiles);
        return plan;
    }

    public void DeleteProfile(string name, long? expectedRevision = null)
    {
        name = ValidateName(name);
        using var guard = Lock();
        var current = ReadState(_state);
        RequireRevision(current, expectedRevision);
        if (name == "default" || name == current.ActiveProfile)
            throw new InvalidDataException("Cannot delete the default or active profile.");
        if (!current.Profiles.Any(p => p.Name == name)) throw new InvalidDataException("Profile not found.");
        CommitProfiles(current, current.Installed, current.ActiveProfile,
            current.Profiles.Where(p => p.Name != name).ToArray());
    }

    /// <summary>Atomically replace one enabled package with an explicitly installed different version
    /// of the same mod in the active profile. Other profiles retain their selected digests.</summary>
    public LoadPlan ReplaceVersion(string oldDigest, string newDigest, string build, long? expectedRevision = null)
    {
        var oldHash = PackageInspector.NormalizeHash(oldDigest);
        var newHash = PackageInspector.NormalizeHash(newDigest);
        using var guard = Lock();
        var current = ReadState(_state);
        RequireRevision(current, expectedRevision);
        if (oldHash == newHash || !current.Enabled.Contains(oldHash, StringComparer.Ordinal) ||
            current.Enabled.Contains(newHash, StringComparer.Ordinal) || !current.Installed.Contains(newHash, StringComparer.Ordinal))
            throw new InvalidDataException("Choose an enabled source and a different installed, disabled replacement.");
        var oldPackage = ReadPackage(oldHash).Manifest;
        var newPackage = ReadPackage(newHash).Manifest;
        if (oldPackage.Id != newPackage.Id || oldPackage.Version == newPackage.Version)
            throw new InvalidDataException("Replacement must be a different version of the same mod.");
        var next = current.Enabled.Select(h => h == oldHash ? newHash : h).OrderBy(h => h, StringComparer.Ordinal).ToArray();
        var plan = ValidateSelection(next, build);
        RequireValid(plan);
        Commit(current, current.Installed, next);
        return plan;
    }

    public void DisableAll(long? expectedRevision = null)
    {
        using var guard = Lock();
        var current = ReadState(_state);
        RequireRevision(current, expectedRevision);
        if (current.Enabled.Length != 0) Commit(current, current.Installed, Array.Empty<string>());
    }

    public void Uninstall(string digest, long? expectedRevision = null)
    {
        var hash = PackageInspector.NormalizeHash(digest);
        using var guard = Lock();
        var current = ReadState(_state);
        RequireRevision(current, expectedRevision);
        if (current.Profiles.Any(p => p.Enabled.Contains(hash, StringComparer.Ordinal)))
            throw new InvalidDataException("Disable package in every profile before uninstalling.");
        if (current.Installed.Contains(hash, StringComparer.Ordinal))
            Commit(current, current.Installed.Where(x => x != hash).ToArray(), current.Enabled);
        // No archive deletion. Removed content is retained for rollback.
    }

    public LoadPlan Plan(string build)
    {
        using var guard = Lock();
        return ValidateSelection(ReadState(_state).Enabled, build);
    }

    public LoadPlan Rollback(string build, long? expectedRevision = null)
    {
        using var guard = Lock();
        var current = ReadState(_state);
        RequireRevision(current, expectedRevision);
        if (!File.Exists(_previous)) throw new InvalidDataException("No previous successful state.");
        var prior = ReadState(_previous);
        foreach (var hash in prior.Installed) ReadPackage(hash);
        var plan = ValidateSelection(prior.Enabled, build);
        RequireValid(plan);
        CommitProfiles(current, prior.Installed, prior.ActiveProfile, prior.Profiles);
        return plan;
    }
}
