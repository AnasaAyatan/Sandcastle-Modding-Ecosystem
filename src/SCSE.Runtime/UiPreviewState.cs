namespace Sandcastle.Mods.Runtime;

/// <summary>In-memory preview navigation. No game settings, profile or save writes.</summary>
public enum UiPreviewPage { Library, Profiles, Compatibility }

public sealed class UiPreviewState
{
    private int? currentScene;
    private bool activated;
    public bool Visible { get; private set; }
    public bool Dismissed { get; private set; }
    public UiPreviewPage Page { get; private set; }
    public bool CompatibilityPage => Page == UiPreviewPage.Compatibility;
    public int Offset { get; private set; }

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
        Page = UiPreviewPage.Library;
        Offset = 0;
    }
    public void Toggle()
    {
        if (Visible) Close();
        else Open();
    }
    public void Close()
    {
        Visible = false;
        Page = UiPreviewPage.Library;
        Offset = 0;
    }
    public void ShowCompatibility(bool value)
    {
        SelectPage(value ? UiPreviewPage.Compatibility : UiPreviewPage.Library);
    }
    public void SelectPage(UiPreviewPage page)
    {
        if (!Visible) return;
        Page = page;
        Offset = 0;
    }
    public void MovePage(int direction, int count, int pageSize)
    {
        if (!Visible || count < 0 || pageSize < 1 || (direction != 1 && direction != -1)) return;
        int last = count == 0 ? 0 : ((count - 1) / pageSize) * pageSize;
        Offset = Math.Max(0, Math.Min(last, Offset + direction * pageSize));
    }
    public void ResetPage() => Offset = 0;
    public void Dismiss()
    {
        Close();
        Dismissed = true;
    }
}
