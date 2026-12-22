namespace Sandcastle.Mods.Runtime;

/// <summary>In-memory preview navigation. No game settings, profile or save writes.</summary>
public sealed class UiPreviewState
{
    private int? currentScene;
    private bool activated;
    public bool Visible { get; private set; }
    public bool Dismissed { get; private set; }
    public bool CompatibilityPage { get; private set; }

    // Permit the launcher during initial boot scenes; never reopen after the
    // operator has opened the panel and the active scene subsequently changes.
    public void ObserveScene(int handle)
    {
        if (currentScene.HasValue && currentScene.Value != handle && activated)
            Dismiss();
        currentScene = handle;
    }

    public void Open()
    {
        if (Dismissed) return;
        activated = true;
        Visible = true;
        CompatibilityPage = false;
    }
    public void Close()
    {
        Visible = false;
        CompatibilityPage = false;
    }
    public void ShowCompatibility(bool value)
    {
        if (Visible) CompatibilityPage = value;
    }
    public void Dismiss()
    {
        Close();
        Dismissed = true;
    }
}
