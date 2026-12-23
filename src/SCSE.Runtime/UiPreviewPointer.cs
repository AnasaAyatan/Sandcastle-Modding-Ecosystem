namespace Sandcastle.Mods.Runtime;

// Only the four read-only navigation controls are routed here. No game
// input hooks, keyboard capture, save access or gameplay state.
public enum UiPreviewControl { None, Library, Profiles, Compatibility, Refresh }

public readonly struct UiPreviewRect
{
    public readonly float X, Y, Width, Height;
    public UiPreviewRect(float x, float y, float width, float height)
    {
        X = x; Y = y; Width = width; Height = height;
    }
    public bool Contains(float x, float y) =>
        x >= X && y >= Y && x < X + Width && y < Y + Height;
}

public readonly struct UiPreviewLayout
{
    public const float PanelWidth = 760, PanelHeight = 438;
    public readonly float Scale, X, Y;
    public UiPreviewLayout(int screenWidth, int screenHeight)
    {
        Scale = Math.Min(screenWidth / 960f, screenHeight / 540f);
        X = (screenWidth / Scale - PanelWidth) / 2;
        Y = (screenHeight / Scale - PanelHeight) / 2;
    }
    public UiPreviewRect Bounds(UiPreviewControl control) => control switch
    {
        UiPreviewControl.Library => new(X + 20, Y + 82, 166, 31),
        UiPreviewControl.Profiles => new(X + 194, Y + 82, 166, 31),
        UiPreviewControl.Compatibility => new(X + 368, Y + 82, 166, 31),
        UiPreviewControl.Refresh => new(X + PanelWidth - 108, Y + 82, 88, 31),
        _ => new(0, 0, 0, 0)
    };
    public UiPreviewControl Hit(float screenX, float screenY)
    {
        float x = screenX / Scale, y = screenY / Scale;
        foreach (var control in new[] { UiPreviewControl.Library, UiPreviewControl.Profiles,
            UiPreviewControl.Compatibility, UiPreviewControl.Refresh })
            if (Bounds(control).Contains(x, y)) return control;
        return UiPreviewControl.None;
    }
    public bool InPanel(float screenX, float screenY) =>
        new UiPreviewRect(X, Y, PanelWidth, PanelHeight).Contains(screenX / Scale, screenY / Scale);
}

public sealed class UiPreviewPointer
{
    private UiPreviewControl pressed;
    public bool Press(UiPreviewControl control)
    {
        pressed = control;
        return control != UiPreviewControl.None;
    }
    public UiPreviewControl Release(UiPreviewControl control)
    {
        var result = control == pressed ? pressed : UiPreviewControl.None;
        Cancel();
        return result;
    }
    public void Cancel() => pressed = UiPreviewControl.None;
}

// Function-key releases only; never select a tab while the panel is closed.
public enum UiPreviewHotkey { None, Toggle, Library, Profiles, Compatibility, PreviousRow, NextRow, ResetDraft, EditRow, StageDraft }

public static class UiPreviewHotkeys
{
    public static UiPreviewHotkey Resolve(int functionKey, bool visible, bool dismissed)
    {
        if (dismissed) return UiPreviewHotkey.None;
        if (functionKey == 9) return UiPreviewHotkey.Toggle;
        if (!visible) return UiPreviewHotkey.None;
        return functionKey switch
        {
            3 => UiPreviewHotkey.PreviousRow,
            4 => UiPreviewHotkey.NextRow,
            5 => UiPreviewHotkey.ResetDraft,
            6 => UiPreviewHotkey.Library,
            7 => UiPreviewHotkey.Profiles,
            8 => UiPreviewHotkey.Compatibility,
            10 => UiPreviewHotkey.EditRow,
            11 => UiPreviewHotkey.StageDraft,
            _ => UiPreviewHotkey.None
        };
    }
}
