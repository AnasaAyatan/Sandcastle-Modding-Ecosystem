#if SCMM_UI_PREVIEW && SCSE_RELEASE_RUNTIME
extern alias UnityInterop;
using Sandcastle.Mods.Runtime;
using Sandcastle.Mods.Infrastructure;
using UnityInterop::UnityEngine;
using C = Sandcastle.Mods.Runtime.UiPreviewControl;

namespace Sandcastle.Mods.BepInExAdapter;

// A tab for the next process only. Never constructs plugins or edits the running session.
internal sealed class LaunchPanel
{
    private LaunchOptions? Options => RuntimeBridge.Options;
    private string[] rows = Array.Empty<string>();
    private UiLibraryView? source;
    private int setting;
    private bool confirming;
    private string notice = "";
    private string Selected(UiPreviewState nav) => rows[nav.FocusIndex];
    private bool Ready => Options != null && rows.Length > 0;
    private static string Clip(string s, int n) =>
        (s.Length > n ? s.Substring(0,n-3) + "..." : s).Replace('<','[').Replace('>',']');

    internal void Refresh(UiLibraryView? view)
    {
        Cancel();
        source = view;
        var options = Options;
        rows = view != null && options != null && UiLibraryViewReader.Digest(view) == options.ViewDigest
            ? view.Packages.Where(p => options.Approved(p.Hash)).Select(p => p.Hash).ToArray()
            : Array.Empty<string>();
    }

    internal void Cancel()
    {
        confirming = false;
        setting = 0;
        notice = "";
    }

    internal bool Visible(C c, UiPreviewState nav)
    {
        if (!Ready) return false;
        if (c >= C.Row1 && c <= C.Row6) return nav.Offset + (c-C.Row1) < rows.Length;
        if (c == C.Earlier) return nav.Offset != 0;
        if (c == C.Later) return nav.Offset + 6 < rows.Length;
        if (c is C.NextSetting or C.Increase or C.Decrease)
            return Options!.Settings(Selected(nav)).Count > 0;
        return c is C.ToggleMod or C.Apply or C.Reset or C.Undo;
    }

    internal void Handle(UiPreviewState nav, C control)
    {
        var options = Options;
        if (options is null || !Ready) return;
        bool confirm = confirming;
        confirming = false;
        notice = "";
        try
        {
            var hash = Selected(nav);
            if (control >= C.Row1 && control <= C.Row6)
            {
                nav.FocusRow(control-C.Row1,rows.Length);
                setting = 0;
            }
            else switch (control)
            {
                case C.Earlier: case C.Later:
                    nav.MovePage(control == C.Earlier ? -1 : 1, rows.Length,6);
                    setting = 0;
                    break;
                case C.ToggleMod: options.Toggle(hash); break;
                case C.NextSetting:
                    setting = (setting + 1) % options.Settings(hash).Count;
                    break;
                case C.Decrease: case C.Increase:
                    options.Step(hash,setting,control == C.Decrease ? -1 : 1);
                    break;
                case C.Reset: options.Defaults(); break;
                case C.Undo: options.Undo(); break;
                case C.Apply:
                    if (!options.Dirty) { notice = "No changes to save."; break; }
                    var plan = options.Effective();
                    if (!confirm)
                    {
                        confirming = true;
                        notice = $"Next start: {plan.Code.Length} enabled. Back up saves before changing mods.";
                        break;
                    }
                    options.Save();
                    notice = "Saved for next launch. Restart Sandcastle to apply.";
                    UiPreviewLog.Sink?.LogInfo($"scmm.launch.saved count={options.Count}");
                    break;
            }
        }
        catch (Exception e)
        {
            notice = e is InvalidDataException ? e.Message : "Unable to save. Check the launch file and approval.";
            UiPreviewLog.Sink?.LogWarning("scmm.launch.rejected: " + e.GetType().Name);
        }
    }

    internal void Key(UiPreviewState nav, UiPreviewHotkey action)
    {
        if (!Ready) return;
        switch (action)
        {
            case UiPreviewHotkey.PreviousRow: case UiPreviewHotkey.NextRow:
                Cancel();
                nav.MoveFocus(action == UiPreviewHotkey.PreviousRow ? -1 : 1,rows.Length,6);
                return;
            case UiPreviewHotkey.EditRow: Handle(nav,C.ToggleMod); break;
            case UiPreviewHotkey.StageDraft: Handle(nav,C.Apply); break;
            case UiPreviewHotkey.ResetDraft: Handle(nav,C.Undo); break;
        }
    }

    internal C Draw(UiPreviewState nav, UiPreviewLayout layout)
    {
        float x = layout.X, y = layout.Y;
        if (!Ready || source == null || Options is not { } options)
        {
            GUI.Label(new Rect(x+20,y+175,705,30), "No matching desktop approval for this launch.");
            GUI.Label(new Rect(x+20,y+210,705,30), "Close Sandcastle. Open SCMM Desktop and choose In-game drafts > Approve runtime profile.");
            GUI.Label(new Rect(x+20,y+245,705,30), "Restart the game. Use this tab to change approved mods and their settings.");
            return C.None;
        }
        C clicked = C.None;
        void Button(C c, string title, bool accent = false)
        {
            if (Visible(c, nav) && UiPreviewRenderer.Button(layout,c,title,accent)) clicked = c;
        }
        GUI.Label(new Rect(x+20,y+122,710,24), $"Next launch    /    {source.ActiveProfile}    /    {options.Count} of {rows.Length} enabled" +
            (options.Dirty ? "    /    Unsaved changes" : "    /    Saved"));
        GUI.Label(new Rect(x+20,y+144,385,20),"Approved plugins    |    F3 / F4 to select");
        for (int i=nav.Offset; i<Math.Min(nav.Offset+6,rows.Length); i++)
        {
            var id = source.Packages.Single(p=>p.Hash==rows[i]).Id;
            Button(C.Row1+(i-nav.Offset), (options.Enabled(rows[i]) ? "ON    " : "OFF    ") + Clip(id,36), i==nav.FocusIndex);
        }
        Button(C.Earlier,"Previous");
        Button(C.Later,"Next");
        var hash = Selected(nav);
        var pkg = source.Packages.Single(p=>p.Hash==hash);
        GUI.Label(new Rect(x+430,y+150,310,26), Clip(pkg.Id,26) + "   v" + Clip(pkg.Version,9));
        Button(C.ToggleMod, options.Enabled(hash) ? "Disable next launch    F10" : "Enable next launch    F10");
        var list = options.Settings(hash);
        if (list.Count == 0)
            GUI.Label(new Rect(x+430,y+245,300,24), "No configurable settings.");
        else
        {
            var def = list[setting];
            GUI.Label(new Rect(x+430,y+212,310,22), $"Settings    /    {setting+1} of {list.Count}    /    Click to cycle");
            Button(C.NextSetting, Clip(def.Label,32) + "   >");
            Button(C.Decrease,def.Kind=="text" ? "Default" : "-");
            Button(C.Increase,def.Kind=="text" ? "Profile" : "+");
            string value = options.Value(hash,def.Key);
            GUI.Label(new Rect(x+510,y+278,158,24), def.Kind=="text" ?
                (value==def.Default ? "Default text" : "Profile text") : Clip(value,17));
            GUI.Label(new Rect(x+430,y+309,310,24), def.Kind=="text" ? "Edit custom text on the desktop." : Clip(def.Description,38));
        }
        GUI.Label(new Rect(x+20,y+347,392,24), rows.Length <= 6 ?
            "F11 saves after confirmation. F5 discards edits." : "");
        GUI.Label(new Rect(x+430,y+347,310,24),RuntimeBridge.IsActive(hash) ? "Currently running" : "Currently stopped");
        Button(C.Apply, confirming ? "Confirm and save   F11" : "Save for restart   F11", options.Dirty);
        Button(C.Reset,"Desktop defaults");
        Button(C.Undo,"Discard   F5");
        GUI.Label(new Rect(x+20,y+417,712,24), Clip(notice.Length > 0 ? notice :
            "Changing mods may affect saved worlds. Back up before testing.",96));
        GUI.Label(new Rect(x+20,y+446,570,24),"Changes take effect after a restart. Current gameplay stays unchanged.");
        return clicked;
    }
}
#endif
