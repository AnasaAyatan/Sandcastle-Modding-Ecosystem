using System.Text.Json;
using System.Text.RegularExpressions;
using System.Text.Json.Serialization;
using Sandcastle.Mods.Core;
using Sandcastle.Mods.Sdk;
using Sandcastle.Mods.ManagedHost;

namespace Sandcastle.Mods.Infrastructure;

public sealed class VaultSettingOverride
{
    public string Hash { get; set; } = "";
    public string Key { get; set; } = "";
    public string Value { get; set; } = "";
}

public sealed class VaultProfileState
{
    public string Name { get; set; } = "";
    public string[] Enabled { get; set; } = Array.Empty<string>();
    public VaultSettingOverride[] Settings { get; set; } = Array.Empty<VaultSettingOverride>();
}

public sealed class VaultState
{
    public int SchemaVersion { get; set; } = 3;
    public long Revision { get; set; }
    public string[] Installed { get; set; } = Array.Empty<string>();
    public string ActiveProfile { get; set; } = "default";
    public VaultProfileState[] Profiles { get; set; } = new[] { new VaultProfileState { Name = "default" } };
    [JsonIgnore]
    public string[] Enabled => Profiles.Single(p => p.Name == ActiveProfile).Enabled;
    [JsonIgnore]
    public VaultProfileState Active => Profiles.Single(p => p.Name == ActiveProfile);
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
public sealed record UiDraftReview(long SourceRevision, long ResultRevision, string CurrentProfile, string TargetProfile,
    string Kind, VaultPackage[] Selected, bool PlanValid, string[] LoadOrder, string[] Errors, bool Applied, bool RuntimeEnabled);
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
    private const int MaxOverrides = 4096;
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
                File.Exists(Path.Combine(current.FullName, SaveProtection.ManifestName)) ||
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
        else if (version is 2 or 3)
        {
            Fields(root, "schemaVersion", "revision", "installed", "activeProfile", "profiles");
            var profiles = root.GetProperty("profiles");
            if (profiles.ValueKind != JsonValueKind.Array || profiles.GetArrayLength() > MaxProfiles)
                throw new InvalidDataException("Invalid profile array.");
            foreach (var profile in profiles.EnumerateArray())
            {
                if (version == 2) Fields(profile, "name", "enabled");
                else
                {
                    Fields(profile, "name", "enabled", "settings");
                    var overrides = profile.GetProperty("settings");
                    if (overrides.ValueKind != JsonValueKind.Array || overrides.GetArrayLength() > MaxOverrides)
                        throw new InvalidDataException("Invalid settings override list.");
                    foreach (var item in overrides.EnumerateArray()) Fields(item, "hash", "key", "value");
                }
            }
            state = JsonSerializer.Deserialize<VaultState>(json, StateJson)
                ?? throw new InvalidDataException("Missing vault state.");
            state.SchemaVersion = 3; // schema 2 is read-only migration until a commit
        }
        else throw new InvalidDataException("Unsupported vault state schema.");
        ValidateState(state);
        return state;
    }

    private static void ValidateState(VaultState state)
    {
        if (state.SchemaVersion != 3 || state.Revision < 0 || state.Installed is null ||
            state.Installed.Length > MaxPackages || state.Profiles is null || state.Profiles.Length is < 1 or > MaxProfiles)
            throw new InvalidDataException("Invalid vault state.");
        var installed = new HashSet<string>(StringComparer.Ordinal);
        foreach (var hash in state.Installed)
            if (PackageInspector.NormalizeHash(hash) != hash || !installed.Add(hash))
                throw new InvalidDataException("Invalid or duplicate installed digest.");
        var names = new HashSet<string>(StringComparer.Ordinal);
        int totalOverrides = 0;
        foreach (var profile in state.Profiles)
        {
            if (profile is null || !names.Add(ValidateName(profile.Name)) || profile.Enabled is null || profile.Enabled.Length > MaxPackages)
                throw new InvalidDataException("Invalid or duplicate profile.");
            var selected = new HashSet<string>(StringComparer.Ordinal);
            foreach (var hash in profile.Enabled)
                if (hash is null || !installed.Contains(hash) || !selected.Add(hash))
                    throw new InvalidDataException("Profile digest missing or duplicated.");
            if (profile.Settings is null || profile.Settings.Length > MaxOverrides || (totalOverrides += profile.Settings.Length) > MaxOverrides)
                throw new InvalidDataException("Vault settings override limit exceeded.");
            var settingKeys = new HashSet<(string Hash, string Key)>();
            foreach (var setting in profile.Settings)
                if (setting is null || setting.Hash is null || !installed.Contains(setting.Hash) ||
                    !ModSettings.ValidKey(setting.Key) || !ModSettings.ValidStoredValue(setting.Value) ||
                    !settingKeys.Add((setting.Hash, setting.Key)))
                    throw new InvalidDataException("Invalid or duplicate settings override.");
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
        CommitProfiles(current, installed, current.ActiveProfile, current.Profiles.Select(p => new VaultProfileState
        {
            Name = p.Name, Enabled = p.Name == current.ActiveProfile ? enabled : p.Enabled,
            Settings = p.Settings.Where(setting => installed.Contains(setting.Hash, StringComparer.Ordinal)).ToArray()
        }).ToArray());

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
            ? null : ValidateSelection(current.Enabled, build, current.Active));
    }

    private string UiVaultKey() => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
        System.Text.Encoding.UTF8.GetBytes(OperatingSystem.IsWindows() ? _root.ToUpperInvariant() : _root)));

    private UiLibraryView UiView(VaultState current, string build) =>
        UiLibraryExporter.CreateView(new VaultSnapshot(InventoryFromState(current),
            ValidateSelection(current.Enabled, build, current.Active)), build, UiVaultKey());

    public UiLibraryView UiView(string build)
    {
        using var guard = Lock();
        return UiView(ReadState(_state), build);
    }

    // Review and application both recompute the exact source view under the
    // existing vault lock. A stale/mismatched proposal never commits.
    public UiDraftReview ReviewUiDraft(UiLibraryDraft draft, string build, bool apply = false)
    {
        draft = UiLibraryDraftStore.Validate(draft);
        using var guard = Lock();
        var current = ReadState(_state);
        var view = UiView(current, build);
        if (UiLibraryViewReader.Digest(view) != draft.ViewSha256)
            throw new InvalidDataException("Draft source vault, build or revision changed. Export a fresh view.");
        var target = current.Profiles.SingleOrDefault(p => p.Name == draft.Profile)
            ?? throw new InvalidDataException("Draft profile is missing.");
        string[] selection;
        if (draft.Kind == "selection")
        {
            if (draft.Profile != current.ActiveProfile) throw new InvalidDataException("Draft is not for the active profile.");
            selection = draft.SelectedHashes.OrderBy(x => x, StringComparer.Ordinal).ToArray();
            if (selection.Any(h => !current.Installed.Contains(h, StringComparer.Ordinal)))
                throw new InvalidDataException("Draft references an uninstalled archive.");
            if (selection.ToHashSet(StringComparer.Ordinal).SetEquals(current.Enabled))
                throw new InvalidDataException("Draft has no changes.");
        }
        else
        {
            if (draft.Profile == current.ActiveProfile) throw new InvalidDataException("Profile is already active.");
            selection = target.Enabled.ToArray();
        }
        var plan = ValidateSelection(selection, build, target);
        var selected = view.Packages.Where(p => selection.Contains(p.Hash, StringComparer.Ordinal))
            .Select(p => new VaultPackage(p.Hash,p.Id,p.Version,true)).ToArray();
        if (apply)
        {
            RequireValid(plan);
            if (draft.Kind == "selection") Commit(current,current.Installed,selection);
            else CommitProfiles(current,current.Installed,target.Name,current.Profiles);
        }
        return new(current.Revision, apply ? checked(current.Revision + 1) : current.Revision,
            current.ActiveProfile,target.Name,draft.Kind,selected,plan.IsValid,
            plan.Order.ToArray(),plan.Errors.ToArray(),apply,false);
    }

    internal PreparedManagedExercise CaptureManagedExercise(string build)
    {
        using var guard = Lock();
        var current = ReadState(_state);
        if (current.Enabled.Length is < 1 or > ManagedPlugins.MaxPlugins)
            throw new InvalidDataException("Select 1–32 explicitly trusted managed packages in a dedicated offline profile.");
        var packages = new List<ManagedPackage>();
        long bytes = 0;
        foreach (var hash in current.Enabled)
        {
            string path = ArchivePath(hash);
            RequireRegular(path);
            var package = ManagedPackageReader.Read(path, hash);
            bytes += package.Bytes.Length;
            if (bytes > 32 * 1024 * 1024) throw new InvalidDataException("Managed assembly set exceeds 32 MiB.");
            packages.Add(package);
        }
        var plan = DependencyPlanner.Plan(packages.Select(p => p.Package.Manifest), build, SdkInfo.ApiVersion);
        RequireValid(plan);
        var items = new List<ManagedRunItem>();
        var code = new List<ManagedCode>();
        foreach (var id in plan.Order)
        {
            var p = packages.Single(p => p.Package.Manifest.Id == id);
            var settings = EffectiveValues(current.Active, p.Package).OrderBy(s => s.Definition.Key, StringComparer.Ordinal)
                .ToDictionary(s => s.Definition.Key, s => s.Value, StringComparer.Ordinal);
            items.Add(new(id, p.Package.Manifest.Version, p.Package.ArchiveSha256, p.Assembly,
                ManagedExercise.Digest(settings)));
            code.Add(new(id, p.Assembly.EntryType, p.Bytes, settings));
        }
        // Bind review to the exact host build, active profile, package bytes,
        // configuration, order and selected vault. This conveys no game authority.
        var hostHashes = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var assembly in new[] { typeof(ManagedPlugins).Assembly, typeof(PackageVault).Assembly,
            typeof(DependencyPlanner).Assembly, typeof(SdkInfo).Assembly, typeof(Sandcastle.Mods.Runtime.ManagedPreviewContract).Assembly })
        {
            using var host = File.OpenRead(assembly.Location);
            hostHashes.Add(assembly.GetName().Name!, Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(host)));
        }
        var review = new ManagedRunPlan(build, SdkInfo.ApiVersion, SdkInfo.ProductVersion, UiVaultKey(),
            current.ActiveProfile, current.Revision, Environment.Version.ToString(), hostHashes, items.ToArray());
        return new(new(ManagedExercise.Digest(review), review), plan, code.ToArray(), packages.Select(p=>p.Package.Manifest).ToArray(),
            packages.ToDictionary(p=>p.Package.Manifest.Id,p=>p.Package.Declaration,StringComparer.Ordinal));
    }

    public SavePlanContext CaptureSavePlan(string build, long? expectedRevision = null)
    {
        using var guard = Lock();
        var current = ReadState(_state);
        RequireRevision(current, expectedRevision);
        var packages = current.Enabled.Select(ReadPackage).ToArray();
        var plan = DependencyPlanner.Plan(packages.Select(p => p.Manifest), build, SdkInfo.ApiVersion);
        RequireValid(plan);
        var mods = plan.Order.Select(id =>
        {
            var package = packages.Single(p => p.Manifest.Id == id);
            // Hash only canonical effective configuration, not the raw plaintext values in the save manifest.
            var values = EffectiveValues(current.Active, package).OrderBy(s => s.Definition.Key, StringComparer.Ordinal)
                .Select(s => new { key = s.Definition.Key, value = s.Value }).ToArray();
            var digest = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(values)));
            return new PlannedMod(id, package.Manifest.Version, package.ArchiveSha256, digest);
        }).ToArray();
        var context = new SavePlanContext(build, SdkInfo.ApiVersion, current.ActiveProfile, current.Revision, mods);
        SaveProtection.ValidatePlan(context);
        return context;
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

    private LoadPlan ValidateSelection(IEnumerable<string> hashes, string build, VaultProfileState profile)
    {
        var packages = hashes.Select(ReadPackage).ToArray();
        foreach (var package in packages) _ = EffectiveValues(profile, package);
        return DependencyPlanner.Plan(packages.Select(p => p.Manifest), build, SdkInfo.ApiVersion);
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
        var plan = ValidateSelection(next, build, current.Active);
        RequireValid(plan);
        if (changed) Commit(current, current.Installed, next);
        return plan;
    }

    private static IReadOnlyList<EffectiveSetting> EffectiveValues(VaultProfileState profile, PackageInfo package)
    {
        var overrides = profile.Settings.Where(s => s.Hash == package.ArchiveSha256)
            .ToDictionary(s => s.Key, s => s.Value, StringComparer.Ordinal);
        foreach (var item in overrides)
        {
            var definition = package.Settings.SingleOrDefault(d => d.Key == item.Key);
            if (definition is null || !definition.IsValidValue(item.Value))
                throw new InvalidDataException("Stored setting does not match the package declaration; reset settings before use.");
        }
        return package.Settings.Select(d => overrides.TryGetValue(d.Key, out var value)
            ? new EffectiveSetting(d, value, true) : new EffectiveSetting(d, d.Default, false)).ToArray();
    }

    private PackageInfo InstalledPackage(VaultState state, string hash)
    {
        if (!state.Installed.Contains(hash, StringComparer.Ordinal)) throw new InvalidDataException("Package is not installed.");
        return ReadPackage(hash);
    }

    public ModSettingsView ReadSettings(string digest, long? expectedRevision = null)
    {
        var hash = PackageInspector.NormalizeHash(digest);
        using var guard = Lock();
        var current = ReadState(_state);
        RequireRevision(current, expectedRevision);
        var package = InstalledPackage(current, hash);
        return new ModSettingsView(current.Revision, current.ActiveProfile, hash, package.Manifest.Id,
            package.Manifest.Version, EffectiveValues(current.Active, package));
    }

    private void CommitSettings(VaultState current, VaultSettingOverride[] settings) =>
        CommitProfiles(current, current.Installed, current.ActiveProfile, current.Profiles.Select(p => p.Name == current.ActiveProfile
            ? new VaultProfileState { Name = p.Name, Enabled = p.Enabled, Settings = settings } : p).ToArray());

    public void SetSetting(string digest, string key, string value, long? expectedRevision = null)
    {
        var hash = PackageInspector.NormalizeHash(digest);
        using var guard = Lock();
        var current = ReadState(_state);
        RequireRevision(current, expectedRevision);
        var package = InstalledPackage(current, hash);
        var effective = EffectiveValues(current.Active, package).SingleOrDefault(d => d.Definition.Key == key)
            ?? throw new InvalidDataException("Setting key is not declared by this package.");
        if (!effective.Definition.IsValidValue(value)) throw new InvalidDataException("Setting value rejected by its declaration.");
        if (effective.Value == value) return;
        var next = current.Active.Settings.Where(s => s.Hash != hash || s.Key != key).ToList();
        if (value != effective.Definition.Default) next.Add(new VaultSettingOverride { Hash = hash, Key = key, Value = value });
        CommitSettings(current, next.ToArray());
    }

    public void ResetSettings(string digest, long? expectedRevision = null)
    {
        var hash = PackageInspector.NormalizeHash(digest);
        using var guard = Lock();
        var current = ReadState(_state);
        RequireRevision(current, expectedRevision);
        _ = InstalledPackage(current, hash);
        var next = current.Active.Settings.Where(s => s.Hash != hash).ToArray();
        if (next.Length != current.Active.Settings.Length) CommitSettings(current, next);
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
            current.Profiles.Append(new VaultProfileState { Name = name, Enabled = selected,
                Settings = cloneActive ? current.Active.Settings.ToArray() : Array.Empty<VaultSettingOverride>() }).ToArray());
    }

    public LoadPlan SwitchProfile(string name, string build, long? expectedRevision = null)
    {
        name = ValidateName(name);
        using var guard = Lock();
        var current = ReadState(_state);
        RequireRevision(current, expectedRevision);
        var target = current.Profiles.SingleOrDefault(p => p.Name == name)
            ?? throw new InvalidDataException("Profile not found.");
        var plan = ValidateSelection(target.Enabled, build, target);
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
        var plan = ValidateSelection(next, build, current.Active);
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
        var current = ReadState(_state);
        return ValidateSelection(current.Enabled, build, current.Active);
    }

    public LoadPlan Rollback(string build, long? expectedRevision = null)
    {
        using var guard = Lock();
        var current = ReadState(_state);
        RequireRevision(current, expectedRevision);
        if (!File.Exists(_previous)) throw new InvalidDataException("No previous successful state.");
        var prior = ReadState(_previous);
        foreach (var hash in prior.Installed) ReadPackage(hash);
        var plan = ValidateSelection(prior.Enabled, build, prior.Active);
        RequireValid(plan);
        CommitProfiles(current, prior.Installed, prior.ActiveProfile, prior.Profiles);
        return plan;
    }
}
