using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using Sandcastle.Mods.Core;
using Sandcastle.Mods.ManagedHost;

namespace Sandcastle.Mods.Infrastructure;

// A smaller selection of an approved profile. No DLL, path, entry type or new
// permission can originate here. The original desktop approval remains immutable.
internal sealed class LaunchOptions
{
    private sealed record Setting(string Hash, string Key, string Value);
    private sealed record Selection(Guid ApprovalId, string[] Enabled, Setting[] Settings);
    private const int MaxBytes = 2 * 1024 * 1024;
    private readonly ActivatedManagedPlan approved;
    private readonly Dictionary<string, RuntimeActivationItem> packages;
    private readonly Dictionary<string, IReadOnlyList<ModSettingDefinition>> definitions;
    private readonly Dictionary<(string Hash, string Key), string> overrides = new();
    private readonly HashSet<string> enabled = new(StringComparer.Ordinal);
    private string previous = "";
    private byte[] lastSaved = Array.Empty<byte>();
    public bool Dirty { get; private set; }
    public string ViewDigest => approved.Document.ViewSha256;
    public int Count => enabled.Count;
    private string Filename => "launch-" + approved.Document.ApprovalId.ToString("N") + ".json";
    private static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));

    public static IReadOnlyList<ModSettingDefinition> Definitions(RuntimeActivationItem item) =>
        item.Declaration is null ? Array.Empty<ModSettingDefinition>() : ModSettings.Read(item.Declaration);

    private LaunchOptions(ActivatedManagedPlan source)
    {
        approved = source;
        packages = source.Document.Plugins.ToDictionary(p => p.ArchiveSha256, StringComparer.Ordinal);
        definitions = packages.ToDictionary(p => p.Key, p => Definitions(p.Value), StringComparer.Ordinal);
    }

    public bool Approved(string hash) => packages.ContainsKey(hash);
    public bool Enabled(string hash) => enabled.Contains(hash);
    public IReadOnlyList<ModSettingDefinition> Settings(string hash) =>
        definitions.TryGetValue(hash, out var result) ? result : Array.Empty<ModSettingDefinition>();
    public string Value(string hash, string key) => overrides.TryGetValue((hash,key), out var value)
        ? value : packages[hash].Settings[key];

    public void Toggle(string hash)
    {
        if (!Approved(hash)) throw new InvalidDataException("Approve this package on the desktop first.");
        if (!enabled.Add(hash)) enabled.Remove(hash);
        Dirty = true;
    }

    public void Set(string hash, string key, string value)
    {
        var def = Settings(hash).SingleOrDefault(d => d.Key == key);
        if (def is null || !def.IsValidValue(value))
            throw new InvalidDataException("Setting is outside its declared range.");
        if (value == packages[hash].Settings[key]) overrides.Remove((hash,key));
        else overrides[(hash,key)] = value;
        Dirty = true;
    }

    public void Step(string hash, int index, int direction)
    {
        if (direction != -1 && direction != 1) throw new ArgumentOutOfRangeException(nameof(direction));
        var def = Settings(hash)[index];
        string value = Value(hash,def.Key);
        string next;
        switch (def.Kind)
        {
            case "boolean": next = value == "true" ? "false" : "true"; break;
            case "integer":
                int n = int.Parse(value,CultureInfo.InvariantCulture);
                next = Math.Clamp(n + direction, def.Min!.Value, def.Max!.Value).ToString(CultureInfo.InvariantCulture);
                break;
            case "choice":
                var choices = def.Choices!;
                int current = choices.ToList().IndexOf(value);
                next = choices[(current + direction + choices.Count) % choices.Count];
                break;
            case "text":
                next = direction < 0 ? def.Default : packages[hash].Settings[def.Key];
                break;
            default: throw new InvalidDataException("Unknown setting.");
        }
        Set(hash,def.Key,next);
    }

    public void Undo()
    {
        var saved = Parse(approved, lastSaved);
        enabled.Clear();
        enabled.UnionWith(saved.enabled);
        overrides.Clear();
        foreach (var pair in saved.overrides) overrides.Add(pair.Key,pair.Value);
        Dirty = false;
    }

    public void Defaults()
    {
        overrides.Clear();
        enabled.Clear();
        enabled.UnionWith(packages.Keys);
        Dirty = true;
    }

    public ActivatedManagedPlan Effective()
    {
        var doc = approved.Document;
        var selected = packages.Values.Where(p => enabled.Contains(p.ArchiveSha256))
            .ToDictionary(p => p.Manifest.Id, StringComparer.Ordinal);
        var plan = DependencyPlanner.Plan(selected.Values.Select(p => p.Manifest), doc.BuildId, doc.ApiVersion);
        if (!plan.IsValid) throw new InvalidDataException(plan.Errors.First());
        var code = plan.Order.Select(id =>
        {
            var item = selected[id];
            return new ManagedCode(id, item.EntryType, item.Assembly,
                item.Settings.Keys.ToDictionary(k => k, k => Value(item.ArchiveSha256,k), StringComparer.Ordinal));
        }).ToArray();
        return new(plan, code, doc);
    }

    private byte[] Encode()
    {
        _ = Effective();
        var values = overrides.OrderBy(k => k.Key.Hash, StringComparer.Ordinal).ThenBy(k => k.Key.Key, StringComparer.Ordinal)
            .Select(x => new Setting(x.Key.Hash, x.Key.Key, x.Value)).ToArray();
        byte[] data = JsonSerializer.SerializeToUtf8Bytes(new Selection(approved.Document.ApprovalId,
            enabled.OrderBy(h => h,StringComparer.Ordinal).ToArray(), values));
        if (data.Length > MaxBytes) throw new InvalidDataException("Launch selection is too large.");
        return data;
    }

    internal static LaunchOptions Parse(ActivatedManagedPlan approved, byte[] data)
    {
        if (data.Length is 0 or > MaxBytes) throw new InvalidDataException("Invalid launch selection size.");
        using var json = JsonDocument.Parse(data, new JsonDocumentOptions { MaxDepth = 5 });
        var root = json.RootElement;
        UiLibraryViewReader.Fields(root, "ApprovalId","Enabled","Settings");
        if (root.GetProperty("ApprovalId").GetGuid() != approved.Document.ApprovalId)
            throw new InvalidDataException("Approval changed. Review the new profile.");
        var result = new LaunchOptions(approved);
        foreach (var item in UiLibraryViewReader.Array(root.GetProperty("Enabled"), ManagedPlugins.MaxPlugins))
        {
            var hash = UiLibraryViewReader.Text(item,64);
            if (!result.Approved(hash) || !result.enabled.Add(hash))
                throw new InvalidDataException("Unknown or duplicate selection.");
        }
        var seen = new HashSet<(string,string)>();
        foreach (var entry in UiLibraryViewReader.Array(root.GetProperty("Settings"), ManagedPlugins.MaxPlugins * ModSettings.MaxSettings))
        {
            UiLibraryViewReader.Fields(entry,"Hash","Key","Value");
            string hash = UiLibraryViewReader.Text(entry.GetProperty("Hash"),64);
            string key = UiLibraryViewReader.Text(entry.GetProperty("Key"),48);
            if (!seen.Add((hash,key)) || entry.GetProperty("Value").GetString() is not string value)
                throw new InvalidDataException("Invalid setting override.");
            result.Set(hash,key,value);
        }
        _ = result.Effective();
        result.previous = Hash(data);
        result.lastSaved = data;
        result.Dirty = false;
        return result;
    }

    internal static LaunchOptions Load(string root, ActivatedManagedPlan source)
    {
        string path = Path.Combine(root, "launch-" + source.Document.ApprovalId.ToString("N") + ".json");
        return Parse(source, UiLibraryViewReader.ReadRegular(path, MaxBytes));
    }

    internal static void Create(string root, ActivatedManagedPlan source)
    {
        var result = new LaunchOptions(source);
        result.Defaults();
        UiLibraryViewReader.CheckParents(root);
        using var f = new FileStream(Path.Combine(root,result.Filename),FileMode.CreateNew,FileAccess.Write,FileShare.None);
        f.Write(result.Encode());
        f.Flush(true);
    }

    public void Save()
    {
        var root = UiLibraryViewReader.UserRoot();
        var current = RuntimeActivation.ReadUser(approved.Document.BuildId);
        SaveTo(root, current.Document.ApprovalId);
    }

    internal void SaveTo(string root, Guid currentApproval)
    {
        if (currentApproval != approved.Document.ApprovalId)
            throw new InvalidDataException("Approval changed. Restart before editing.");
        byte[] bytes = Encode();
        string path = Path.Combine(root,Filename);
        UiLibraryViewReader.CheckParents(root);
        string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        using var guard = new FileStream(path + ".lock",FileMode.CreateNew,FileAccess.Write,FileShare.None,
            1, FileOptions.DeleteOnClose);
        if (Hash(UiLibraryViewReader.ReadRegular(path,MaxBytes)) != previous)
            throw new InvalidDataException("Another session saved changes. Restart to refresh.");
        bool created = false;
        try
        {
            using (var file = new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            {
                created = true;
                file.Write(bytes);
                file.Flush(true);
            }
            File.Move(temp,path,true);
            previous = Hash(bytes);
            lastSaved = bytes;
            Dirty = false;
        }
        finally { if (created && File.Exists(temp)) File.Delete(temp); }
    }
}
