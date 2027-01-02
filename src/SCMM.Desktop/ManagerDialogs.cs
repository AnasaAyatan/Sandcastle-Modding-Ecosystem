namespace Sandcastle.Mods.Desktop;

// Separates native dialog interaction from real button handlers.
// Test answers are injected only by the isolated synthetic UI harness.
internal interface IManagerDialogs
{
    string? PickFolder(IWin32Window owner, string description, string? initial);
    string? PickFile(IWin32Window owner, string filter);
    bool Confirm(IWin32Window owner, string message);
    void Error(IWin32Window owner, string message);
}

internal sealed class NativeManagerDialogs : IManagerDialogs
{
    public string? PickFolder(IWin32Window owner, string description, string? initial)
    {
        using var dialog = new FolderBrowserDialog
        {
            Description = description,
            UseDescriptionForTitle = true,
            ShowNewFolderButton = false
        };
        string documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        if (!string.IsNullOrWhiteSpace(initial) && Directory.Exists(initial))
            dialog.SelectedPath = initial;
        else if (Directory.Exists(documents))
            dialog.SelectedPath = documents;
        return dialog.ShowDialog(owner) == DialogResult.OK ? dialog.SelectedPath : null;
    }

    public string? PickFile(IWin32Window owner, string filter)
    {
        using var dialog = new OpenFileDialog { Filter = filter, CheckFileExists = true, Multiselect = false };
        return dialog.ShowDialog(owner) == DialogResult.OK ? dialog.FileName : null;
    }

    public bool Confirm(IWin32Window owner, string message) =>
        MessageBox.Show(owner, message, "SCMM — Confirm offline action",
            MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) == DialogResult.Yes;

    public void Error(IWin32Window owner, string message) =>
        MessageBox.Show(owner, message, "SCMM operation failed", MessageBoxButtons.OK, MessageBoxIcon.Error);
}
