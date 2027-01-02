namespace Sandcastle.Mods.Runtime;

/// <summary>In-memory preview navigation. No game settings, profile or save writes.</summary>
public enum UiPreviewPage { Library, Profiles, Compatibility, Launch }

public sealed class UiPreviewState
{
    private int? currentScene;
    public bool Visible { get; private set; }
    public bool Dismissed { get; private set; }
    public UiPreviewPage Page { get; private set; }
    public bool CompatibilityPage => Page == UiPreviewPage.Compatibility;
    public int Offset { get; private set; }
    public int FocusIndex { get; private set; }

    // Close on a scene transition. Only an explicit dismissal hides the launcher.
    public void ObserveScene(int handle)
    {
        if (currentScene.HasValue && currentScene.Value != handle)
            Close();
        currentScene = handle;
    }

    public void Open()
    {
        if (Dismissed) return;
        Visible = true;
        Page = UiPreviewPage.Library;
        ResetPage();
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
        ResetPage();
    }
    public void ShowCompatibility(bool value)
    {
        SelectPage(value ? UiPreviewPage.Compatibility : UiPreviewPage.Library);
    }
    public void SelectPage(UiPreviewPage page)
    {
        if (!Visible || Page == page) return;
        Page = page;
        ResetPage();
    }
    public void MovePage(int direction, int count, int pageSize)
    {
        if (!Visible || count < 0 || pageSize < 1 || (direction != 1 && direction != -1)) return;
        int last = count == 0 ? 0 : ((count - 1) / pageSize) * pageSize;
        Offset = Math.Max(0, Math.Min(last, Offset + direction * pageSize));
        FocusIndex = Offset;
    }
    public void MoveFocus(int direction, int count, int pageSize)
    {
        if (!Visible || count <= 0 || pageSize < 1 || (direction != 1 && direction != -1)) return;
        FocusIndex = Math.Max(0, Math.Min(count - 1, FocusIndex + direction));
        Offset = FocusIndex / pageSize * pageSize;
    }
    public void FocusRow(int visibleIndex, int count)
    {
        if (Visible && visibleIndex is >= 0 and < 6 && Offset + visibleIndex < count)
            FocusIndex = Offset + visibleIndex;
    }
    public void ResetPage() { Offset = 0; FocusIndex = 0; }
    public void Dismiss()
    {
        Close();
        Dismissed = true;
    }
}
