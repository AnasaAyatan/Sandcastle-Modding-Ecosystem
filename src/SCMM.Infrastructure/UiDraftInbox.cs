using System.Text;
using System.Text.RegularExpressions;

namespace Sandcastle.Mods.Infrastructure;

public sealed record ReviewedUiDraft(string Id, string Sha256, UiDraftReview Review);

/// <summary>Offline bridge between the published UI view and a selected vault.
/// Listing never parses or executes proposals. A review is bound to exact bytes,
/// and application always revalidates the source under the vault lock.</summary>
public sealed class UiDraftInbox
{
    private const int MaxDrafts = 1000;
    private static readonly Regex Name = new(@"\Aui-draft-([a-f0-9]{32})\.json\z", RegexOptions.CultureInvariant);
    private readonly string root;

    internal UiDraftInbox(string root) => this.root = root;
    public static UiDraftInbox ForCurrentUser() => new(UiLibraryViewReader.UserRoot());

    public static void RequireGameClosed()
    {
        var processes = System.Diagnostics.Process.GetProcessesByName("Sandcastle");
        try
        {
            if (processes.Length != 0) throw new InvalidDataException("Close Sandcastle before applying an offline draft or publishing a view.");
        }
        finally { foreach (var process in processes) process.Dispose(); }
    }

    public string[] List()
    {
        if (!DiagnosticStage.Exists(root)) return Array.Empty<string>();
        UiLibraryViewReader.CheckParents(root);
        var marker = UiLibraryViewReader.ReadRegular(Path.Combine(root, UiLibraryViewReader.MarkerName), 128);
        if (Encoding.UTF8.GetString(marker) != UiLibraryViewReader.MarkerText)
            throw new InvalidDataException("Invalid SCMM view folder.");

        var ids = new List<string>();
        foreach (var path in Directory.EnumerateFileSystemEntries(root, "ui-draft-*.json", SearchOption.TopDirectoryOnly))
        {
            var match = Name.Match(Path.GetFileName(path));
            if (!match.Success) continue;
            if (ids.Count >= MaxDrafts) throw new InvalidDataException("Draft inbox exceeds 1000 proposals.");
            ids.Add(match.Groups[1].Value);
        }
        return ids.OrderBy(id => id, StringComparer.Ordinal).ToArray();
    }

    public string Publish(string vault, string build)
    {
        RequireGameClosed();
        return UiLibraryExporter.Publish(root, PackageVault.Open(vault).UiView(build));
    }

    public ReviewedUiDraft Review(string vault, string build, string id)
    {
        var file = UiLibraryDraftStore.Read(root, id);
        return new(file.Id, file.Sha256, PackageVault.Open(vault).ReviewUiDraft(file.Draft, build));
    }

    public ReviewedUiDraft Apply(string vault, string build, string id, string reviewedDigest)
    {
        RequireGameClosed();
        var file = UiLibraryDraftStore.Read(root, id);
        if (file.Sha256 != reviewedDigest)
            throw new InvalidDataException("Draft digest changed or not reviewed.");
        RequireGameClosed();
        return new(file.Id, file.Sha256, PackageVault.Open(vault).ReviewUiDraft(file.Draft, build, apply: true));
    }
}
