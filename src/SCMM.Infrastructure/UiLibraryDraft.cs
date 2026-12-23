using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Sandcastle.Mods.Infrastructure;

// No paths, commands, package payloads, settings values or execution authority.
public sealed record UiLibraryDraft(int SchemaVersion, string ViewSha256, string Kind,
    string Profile, string[] SelectedHashes);
public sealed record UiDraftFile(string Id, string Sha256, UiLibraryDraft Draft);

public static class UiLibraryDraftStore
{
    public const int MaxBytes = 128 * 1024;
    private static readonly Regex Digest = new(@"\A[A-F0-9]{64}\z", RegexOptions.CultureInvariant);
    private static readonly Regex Profile = new(@"\A[a-z0-9][a-z0-9._-]{0,47}\z", RegexOptions.CultureInvariant);
    private static readonly Regex Id = new(@"\A[a-f0-9]{32}\z", RegexOptions.CultureInvariant);

    public static UiLibraryDraft Parse(byte[] bytes)
    {
        if (bytes.Length == 0 || bytes.Length > MaxBytes) throw new InvalidDataException("Invalid draft size.");
        using var doc = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 4 });
        var r = doc.RootElement;
        UiLibraryViewReader.Fields(r, "SchemaVersion", "ViewSha256", "Kind", "Profile", "SelectedHashes");
        if (r.GetProperty("SchemaVersion").GetInt32() != 1) throw new InvalidDataException("Invalid draft schema.");
        string view = UiLibraryViewReader.Text(r.GetProperty("ViewSha256"), 64);
        string kind = UiLibraryViewReader.Text(r.GetProperty("Kind"), 32);
        string profile = UiLibraryViewReader.Text(r.GetProperty("Profile"), 48);
        var hashes = UiLibraryViewReader.Array(r.GetProperty("SelectedHashes"), 1000)
            .Select(x => UiLibraryViewReader.Text(x, 64)).ToArray();
        if (!Digest.IsMatch(view) || !Profile.IsMatch(profile) || kind is not ("selection" or "switch-profile") ||
            hashes.Any(h => !Digest.IsMatch(h)) || hashes.Distinct(StringComparer.Ordinal).Count() != hashes.Length ||
            (kind == "switch-profile" && hashes.Length != 0))
            throw new InvalidDataException("Invalid draft contents.");
        return new(1, view, kind, profile, hashes);
    }

    public static UiLibraryDraft Validate(UiLibraryDraft draft) => Parse(JsonSerializer.SerializeToUtf8Bytes(draft));

    private static void RequireFolder(string root)
    {
        string marker = System.Text.Encoding.UTF8.GetString(UiLibraryViewReader.ReadRegular(
            Path.Combine(root, UiLibraryViewReader.MarkerName), 128));
        if (marker != UiLibraryViewReader.MarkerText) throw new InvalidDataException("Invalid SCMM view folder.");
    }

    private static string PathFor(string root, string id)
    {
        if (!Id.IsMatch(id)) throw new InvalidDataException("Expected a draft ID, not a path.");
        return Path.Combine(root, "ui-draft-" + id + ".json");
    }

    public static UiDraftFile PublishUserDraft(UiLibraryDraft draft, string build) =>
        Publish(UiLibraryViewReader.UserRoot(), draft, build);

    internal static UiDraftFile Publish(string root, UiLibraryDraft draft, string build)
    {
        draft = Validate(draft);
        var view = UiLibraryViewReader.Read(root, build);
        if (view.SchemaVersion != 2 || view.VaultKey is null || UiLibraryViewReader.Digest(view) != draft.ViewSha256)
            throw new InvalidDataException("Published library changed; refresh before staging a draft.");
        string id = Guid.NewGuid().ToString("N");
        var bytes = JsonSerializer.SerializeToUtf8Bytes(draft);
        var temp = Path.Combine(root, ".ui-draft-" + id + ".tmp");
        var path = PathFor(root, id);
        RequireFolder(root);
        bool created = false;
        try
        {
            using (var f = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                created = true;
                f.Write(bytes);
                f.Flush(true);
            }
            File.Move(temp, path);
        }
        finally { if (created && File.Exists(temp)) File.Delete(temp); }
        return new(id, Convert.ToHexString(SHA256.HashData(bytes)), draft);
    }

    public static UiDraftFile ReadUserDraft(string id) => Read(UiLibraryViewReader.UserRoot(), id);
    internal static UiDraftFile Read(string root, string id)
    {
        RequireFolder(root);
        byte[] bytes = UiLibraryViewReader.ReadRegular(PathFor(root, id), MaxBytes);
        return new(id, Convert.ToHexString(SHA256.HashData(bytes)), Parse(bytes));
    }
}

// In-memory edits only. Switching profiles and editing a selection must be
// separate drafts, so no change can be applied to the wrong profile.
public sealed class UiLibraryEditor
{
    private readonly UiLibraryView source;
    private readonly HashSet<string> initial, selected;
    private string? target;
    public UiLibraryEditor(UiLibraryView view)
    {
        if (view.SchemaVersion != 2 || view.VaultKey is null)
            throw new InvalidDataException("Publish a fresh editable library view.");
        source = view;
        initial = view.Packages.Where(p => p.Selected).Select(p => p.Hash).ToHashSet(StringComparer.Ordinal);
        selected = new(initial, StringComparer.Ordinal);
    }
    public bool SelectionChanged => !initial.SetEquals(selected);
    public bool Dirty => target is not null || SelectionChanged;
    public string? Target => target;
    public bool Selected(string hash) => selected.Contains(hash);
    public int SelectedCount => selected.Count;
    public void Reset()
    {
        selected.Clear();
        selected.UnionWith(initial);
        target = null;
    }
    public void Toggle(int index)
    {
        if (target is not null) throw new InvalidDataException("Reset staged profile switch before editing selection.");
        if (index < 0 || index >= source.Packages.Length) throw new InvalidDataException("No package selected.");
        var hash = source.Packages[index].Hash;
        if (!selected.Add(hash)) selected.Remove(hash);
    }
    public void ChooseProfile(int index)
    {
        if (SelectionChanged) throw new InvalidDataException("Reset staged package changes before switching profile.");
        if (index < 0 || index >= source.Profiles.Length) throw new InvalidDataException("No profile selected.");
        string name = source.Profiles[index].Name;
        target = name == source.ActiveProfile ? null : name;
    }
    public UiLibraryDraft Draft()
    {
        if (!Dirty) throw new InvalidDataException("No pending changes.");
        return new(1, UiLibraryViewReader.Digest(source), target is null ? "selection" : "switch-profile",
            target ?? source.ActiveProfile, target is null ? selected.OrderBy(x => x, StringComparer.Ordinal).ToArray() : System.Array.Empty<string>());
    }
}
