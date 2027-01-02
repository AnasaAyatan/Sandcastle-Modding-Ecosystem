#if SCMM_UI_PREVIEW
extern alias UnityInterop;
using BepInEx.Logging;
using Sandcastle.Mods.Runtime;
using Sandcastle.Mods.Infrastructure;
using Sandcastle.Mods.Sdk;
using UnityInterop::UnityEngine;
using UnityInterop::UnityEngine.SceneManagement;

namespace Sandcastle.Mods.BepInExAdapter;

internal static class UiPreviewLog
{
    internal static ManualLogSource? Sink;
}

// Only compiled into the explicitly opted-in, locally built preview adapter.
// Never instantiate manually: BasePlugin.AddComponent registers the IL2CPP type.
public sealed class UiPreviewBehaviour : MonoBehaviour
{
#if SCSE_RELEASE_RUNTIME
    private LaunchPanel? launch;
#endif
    private UiPreviewState? state;
    private bool failed;
    private int? loggedScene;
    private bool drew;
    private UiLibraryView? view;
    private UiLibraryEditor? editor;
    private string draftStatus = "";
    private UiPreviewPointer? pointer;
    private int pointerLogs;
    private bool pointerUnavailable, keyboardUnavailable;
    private string viewStatus = "No offline library view published.";
    public UiPreviewBehaviour(IntPtr pointer) : base(pointer) { }

    [Il2CppInterop.Runtime.Attributes.HideFromIl2Cpp]
    private void RefreshView(UiPreviewState nav)
    {
        nav.ResetPage();
        view = null;
        editor = null;
        draftStatus = "";
        try
        {
            view = UiLibraryViewReader.ReadUserView(ManagedPreviewContract.Build);
            editor = view.SchemaVersion == 2 ? new UiLibraryEditor(view) : null;
            if (editor is null) draftStatus = "Publish a fresh view to enable draft editing.";
            viewStatus = $"Profile: {view.ActiveProfile}  |  Snapshot revision: {view.Revision}  |  {view.Packages.Length} packages";
        }
        catch (Exception e)
        {
            view = null;
            editor = null;
            viewStatus = "Library view unavailable — publish it with the standalone manager.";
            UiPreviewLog.Sink?.LogInfo("scmm.ui-preview.view-unavailable: " + e.GetType().Name);
        }
#if SCSE_RELEASE_RUNTIME
        (launch ??= new LaunchPanel()).Refresh(view);
#endif
    }

    [Il2CppInterop.Runtime.Attributes.HideFromIl2Cpp]
    private void ActivateControl(UiPreviewState nav, UiPreviewControl control)
    {
        if (control is UiPreviewControl.Close or UiPreviewControl.Hide)
        {
            pointer?.Cancel();
            if (control == UiPreviewControl.Hide) nav.Dismiss();
            else nav.Close();
            UiPreviewLog.Sink?.LogInfo(nav.Dismissed ? "scmm.ui-preview.dismissed" : "scmm.ui-preview.closed");
            return;
        }
#if SCSE_RELEASE_RUNTIME
        if (control == UiPreviewControl.Launch)
        {
            if (nav.Page != UiPreviewPage.Launch)
                launch?.Cancel();
            nav.SelectPage(UiPreviewPage.Launch);
            UiPreviewLog.Sink?.LogInfo("scmm.ui-preview.page: NextLaunch");
            return;
        }
        if (nav.Page == UiPreviewPage.Launch && control >= UiPreviewControl.Row1)
        {
            launch?.Handle(nav,control);
            return;
        }
        launch?.Cancel();
#endif
        if (control == UiPreviewControl.Refresh)
        {
            RefreshView(nav);
            UiPreviewLog.Sink?.LogInfo("scmm.ui-preview.refreshed");
            return;
        }
        UiPreviewPage? page = control switch
        {
            UiPreviewControl.Library => UiPreviewPage.Library,
            UiPreviewControl.Profiles => UiPreviewPage.Profiles,
            UiPreviewControl.Compatibility => UiPreviewPage.Compatibility,
            _ => null
        };
        if (page.HasValue)
        {
            nav.SelectPage(page.Value);
            UiPreviewLog.Sink?.LogInfo("scmm.ui-preview.page: " + page.Value);
        }
    }

    [Il2CppInterop.Runtime.Attributes.HideFromIl2Cpp]
    private void RouteNavigation(UiPreviewState nav, UiPreviewLayout layout)
    {
        var input = pointer ??= new UiPreviewPointer();
        if (!nav.Visible || nav.Dismissed)
        {
            input.Cancel();
            return;
        }
        // Read the event with an unscaled GUI matrix, then test the same
        // virtual rectangles which are used to draw the navigation buttons.
        var evt = Event.current;
        if (evt is null) return;
        var raw = evt.rawType;
        if (raw != EventType.MouseDown && raw != EventType.MouseUp) return;
        if (evt.button != 0) return;
        var mouse = evt.mousePosition;
        var target = layout.Hit(mouse.x, mouse.y);
        if (target >= UiPreviewControl.Row1 && target < UiPreviewControl.Close)
        {
#if SCSE_RELEASE_RUNTIME
            if (nav.Page != UiPreviewPage.Launch || launch?.Visible(target,nav) != true)
#endif
                target = UiPreviewControl.None;
        }
#if !SCSE_RELEASE_RUNTIME
        if (target == UiPreviewControl.Launch) target = UiPreviewControl.None;
#endif
        var type = evt.type;
        if (pointerLogs < 32)
        {
            pointerLogs++;
            UiPreviewLog.Sink?.LogInfo($"scmm.ui-preview.pointer: raw={raw} type={type} target={target} inPanel={layout.InPanel(mouse.x, mouse.y)} x={mouse.x:F0} y={mouse.y:F0} scale={layout.Scale:F2}");
        }
        // Never act on an event that another handler has already consumed.
        if (type != raw)
        {
            input.Cancel();
            return;
        }
        if (type == EventType.MouseDown)
        {
            if (input.Press(target)) evt.Use();
        }
        else
        {
            var action = input.Release(target);
            if (action != UiPreviewControl.None)
            {
                evt.Use();
                ActivateControl(nav, action);
            }
        }
    }

    [Il2CppInterop.Runtime.Attributes.HideFromIl2Cpp]
    private void RouteKeyboard(UiPreviewState nav)
    {
        if (nav.Dismissed) return;
        var evt = Event.current;
        if (evt is null || evt.type != EventType.KeyUp || evt.rawType != EventType.KeyUp) return;
#if SCSE_RELEASE_RUNTIME
        if(evt.keyCode==KeyCode.F2 && nav.Visible)
        {
            evt.Use();
            RuntimeBridge.Stop();
            return;
        }
#endif
#if SCSE_MANAGED_PREVIEW
        if (evt.keyCode == KeyCode.F1 && nav.Visible)
        {
            evt.Use();
            pointer?.Cancel();
            var observed = SceneManager.GetActiveScene();
            ScenePreviewBridge.RunOnce(UiPreviewLog.Sink, observed.name ?? string.Empty, observed.handle);
            return;
        }
        if (evt.keyCode == KeyCode.F2 && nav.Visible)
        {
            evt.Use();
            pointer?.Cancel();
            UiPreviewLog.Sink?.LogInfo("scse.managed-preview.requested");
            ManagedPreviewBridge.RunOnce(UiPreviewLog.Sink);
            return;
        }
#endif
        int functionKey = evt.keyCode switch
        {
#if SCSE_RELEASE_RUNTIME
            KeyCode.F1 => 1,
#endif
            KeyCode.F3 => 3,
            KeyCode.F4 => 4,
            KeyCode.F5 => 5,
            KeyCode.F6 => 6,
            KeyCode.F7 => 7,
            KeyCode.F8 => 8,
            KeyCode.F9 => 9,
            KeyCode.F10 => 10,
            KeyCode.F11 => 11,
            _ => 0
        };
        var action = UiPreviewHotkeys.Resolve(functionKey, nav.Visible, nav.Dismissed);
        if (action == UiPreviewHotkey.None) return;
        bool edit = action is UiPreviewHotkey.PreviousRow or UiPreviewHotkey.NextRow or UiPreviewHotkey.ResetDraft
            or UiPreviewHotkey.EditRow or UiPreviewHotkey.StageDraft;
#if SCSE_RELEASE_RUNTIME
        if (edit && nav.Page == UiPreviewPage.Launch)
        {
            evt.Use();
            pointer?.Cancel();
            launch?.Key(nav,action);
            return;
        }
#endif
        if (edit && (editor is null || view is null || nav.CompatibilityPage)) return;
        evt.Use();
        pointer?.Cancel();
        UiPreviewLog.Sink?.LogInfo("scmm.ui-preview.hotkey: F" + functionKey);
        if (action == UiPreviewHotkey.Toggle)
        {
            nav.Toggle();
            if (nav.Visible)
            {
                RefreshView(nav);
                UiPreviewLog.Sink?.LogInfo("scmm.ui-preview.opened");
            }
            else UiPreviewLog.Sink?.LogInfo("scmm.ui-preview.closed");
            return;
        }
        if (edit)
        {
            EditDraft(nav, action);
            return;
        }
        ActivateControl(nav, action switch
        {
            UiPreviewHotkey.Launch => UiPreviewControl.Launch,
            UiPreviewHotkey.Library => UiPreviewControl.Library,
            UiPreviewHotkey.Profiles => UiPreviewControl.Profiles,
            UiPreviewHotkey.Compatibility => UiPreviewControl.Compatibility,
            _ => UiPreviewControl.None
        });
    }

    [Il2CppInterop.Runtime.Attributes.HideFromIl2Cpp]
    private void EditDraft(UiPreviewState nav, UiPreviewHotkey action)
    {
        if (editor is null || view is null || nav.CompatibilityPage) return;
        int count = nav.Page == UiPreviewPage.Library ? view.Packages.Length : view.Profiles.Length;
        try
        {
            switch (action)
            {
                case UiPreviewHotkey.PreviousRow: nav.MoveFocus(-1, count, 6); break;
                case UiPreviewHotkey.NextRow: nav.MoveFocus(1, count, 6); break;
                case UiPreviewHotkey.ResetDraft:
                    editor.Reset();
                    draftStatus = "Pending edits cleared.";
                    break;
                case UiPreviewHotkey.EditRow:
                    if (nav.Page == UiPreviewPage.Library) editor.Toggle(nav.FocusIndex);
                    else editor.ChooseProfile(nav.FocusIndex);
                    draftStatus = editor.Target is not null ? "Proposed profile: " + editor.Target :
                        $"Proposed selection: {editor.SelectedCount} packages";
                    break;
                case UiPreviewHotkey.StageDraft:
                    var file = UiLibraryDraftStore.PublishUserDraft(editor.Draft(), view.BuildId);
                    draftStatus = "Draft saved: " + file.Id;
                    UiPreviewLog.Sink?.LogInfo("scmm.ui-preview.draft-staged: " + file.Id);
                    editor.Reset();
                    break;
            }
        }
        catch (Exception error)
        {
            draftStatus = error is InvalidDataException ? error.Message : "Draft operation failed; see log.";
            UiPreviewLog.Sink?.LogWarning("scmm.ui-preview.draft-rejected: " + error.GetType().Name);
        }
    }

#if SCSE_RELEASE_RUNTIME
    public void Update() => RuntimeBridge.Frame(state is { Visible: true, Page: UiPreviewPage.Compatibility });
    public void OnApplicationQuit() => RuntimeBridge.Stop();
    public void OnDestroy() => RuntimeBridge.Stop();
#endif

    public void OnGUI()
    {
        if (failed) return;
        try
        {
            var nav = state ??= new UiPreviewState();
            var scene = SceneManager.GetActiveScene();
            int handle = scene.handle;
#if SCSE_RELEASE_RUNTIME
            RuntimeBridge.Tick(handle, scene.name ?? string.Empty);
#endif
            if (loggedScene != handle) pointer?.Cancel();
            nav.ObserveScene(handle);
            if (loggedScene != handle)
            {
                loggedScene = handle;
                UiPreviewLog.Sink?.LogInfo("scmm.ui-preview.scene: " + scene.name);
            }
            if (nav.Dismissed) return;
            int width = Screen.width, height = Screen.height;
            if (width < 640 || height < 360) return;
            if (!drew)
            {
                drew = true;
                UiPreviewLog.Sink?.LogInfo("scmm.ui-preview.gui-callback");
            }

            // Virtual 960x540 canvas. Restore global Unity GUI state even on errors.
            var oldMatrix = GUI.matrix;
            var oldColor = GUI.color;
            int oldDepth = GUI.depth;
            var layout = new UiPreviewLayout(width, height);
            float scale = layout.Scale;
            try
            {
                GUI.matrix = Matrix4x4.TRS(new Vector3(0, 0, 0), Quaternion.identity, new Vector3(1, 1, 1));
                // The optional input routes must not disable the working GUI.Button
                // launcher if a generated input wrapper fails at runtime.
                if (!keyboardUnavailable)
                {
                    try { RouteKeyboard(nav); }
                    catch (Exception e)
                    {
                        keyboardUnavailable = true;
                        UiPreviewLog.Sink?.LogWarning("scmm.ui-preview.keyboard-unavailable: " + e.GetType().Name);
                    }
                }
                if (nav.Visible && !pointerUnavailable)
                {
                    try { RouteNavigation(nav, layout); }
                    catch (Exception e)
                    {
                        pointerUnavailable = true;
                        pointer?.Cancel();
                        UiPreviewLog.Sink?.LogWarning("scmm.ui-preview.pointer-unavailable: " + e.GetType().Name);
                    }
                }
                GUI.matrix = Matrix4x4.TRS(new Vector3(0, 0, 0), Quaternion.identity, new Vector3(scale, scale, 1));
                GUI.depth = -1000;
                GUI.color = Color.white;
                float vw = width / scale;
                if (!nav.Visible)
                {
                    if (GUI.Button(new Rect(vw - 144, 16, 128, 32), keyboardUnavailable ? "Mods" : "Mods (F9)"))
                    {
                        nav.Open();
                        RefreshView(nav);
                        UiPreviewLog.Sink?.LogInfo("scmm.ui-preview.opened");
                    }
                    return;
                }

                float w = UiPreviewLayout.PanelWidth, h = UiPreviewLayout.PanelHeight, x = layout.X, y = layout.Y;
                UiPreviewRenderer.DrawBackground(x, y, w, h);
                // The observed generated interop exposes no GUIStyle copy constructor.
                // Keep the default label style; canvas scaling provides readable sizing
                // without mutating the global GUI skin.
                GUI.Label(new Rect(x + 20, y + 13, 500, 34), "Sandcastle Mod Manager");
#if SCSE_RELEASE_RUNTIME
                GUI.Label(new Rect(x + 20, y + 38, 710, 23), RuntimeBridge.Status);
#elif SCSE_MANAGED_PREVIEW
                GUI.Label(new Rect(x + 20, y + 38, 710, 23), ScenePreviewBridge.Status ?? ManagedPreviewBridge.Status);
#else
                GUI.Label(new Rect(x + 20, y + 38, 710, 23), "Offline draft editor  |  Gameplay changes disabled");
#endif
                if (!keyboardUnavailable)
                    GUI.Label(new Rect(x + 20, y + 60, 710, 20),
#if SCSE_RELEASE_RUNTIME
                        "F1 Next launch     F6 Library     F7 Profiles     F8 Compatibility     F9 Close");
#else
                        "F6 Library     F7 Profiles     F8 Compatibility     F9 Close");
#endif
                if (UiPreviewRenderer.Button(layout,UiPreviewControl.Close,"Close"))
                {
                    ActivateControl(nav,UiPreviewControl.Close);
                    return;
                }
                foreach (var control in UiPreviewRenderer.Tabs)
                {
                    var title = control == UiPreviewControl.Launch ? "Next launch" : control.ToString();
                    if (UiPreviewRenderer.Button(layout,control,title,control.ToString()==nav.Page.ToString()))
                    {
                        pointer?.Cancel();
                        ActivateControl(nav,control);
                    }
                }
                if (UiPreviewRenderer.Button(layout,UiPreviewControl.Hide,"Hide for launch"))
                {
                    ActivateControl(nav,UiPreviewControl.Hide);
                    return;
                }
#if SCSE_RELEASE_RUNTIME
                if (nav.Page == UiPreviewPage.Launch)
                {
                    if (launch is not null)
                    {
                        var clicked = launch.Draw(nav,layout);
                        if (clicked != UiPreviewControl.None)
                        {
                            pointer?.Cancel();
                            ActivateControl(nav,clicked);
                        }
                    }
                    return;
                }
#endif
                if (!nav.CompatibilityPage)
                    GUI.Label(new Rect(x + 20, y + 124, w - 40, 25), viewStatus);
                int count = UiPreviewRenderer.DrawContent(nav, view, editor, x, y, w);
                if (count > 6)
                {
                    if (GUI.Button(new Rect(x + 20, y + 330, 86, 29), "Previous")) nav.MovePage(-1, count, 6);
                    GUI.Label(new Rect(x + 116, y + 330, 180, 29), $"{nav.Offset + 1}-{Math.Min(count, nav.Offset + 6)} of {count}");
                    if (GUI.Button(new Rect(x + 302, y + 330, 86, 29), "Next")) nav.MovePage(1, count, 6);
                }
                if (editor is not null && !nav.CompatibilityPage)
                {
                    GUI.Label(new Rect(x + 20, y + 366, w - 40, 20),
                        "F3 / F4 select    F10 edit    F11 stage a desktop draft    F5 reset");
                    if (GUI.Button(new Rect(x+20,y+392,140,28),"Edit selection")) EditDraft(nav,UiPreviewHotkey.EditRow);
                    if (GUI.Button(new Rect(x+168,y+392,130,28),"Stage draft")) EditDraft(nav,UiPreviewHotkey.StageDraft);
                    if (GUI.Button(new Rect(x+306,y+392,86,28),"Reset")) EditDraft(nav,UiPreviewHotkey.ResetDraft);
                    GUI.Label(new Rect(x+403,y+396,330,24),editor.Dirty ? "Draft changed" : "No pending draft edits");
                }
                string status = draftStatus.Length > 78 ? draftStatus.Substring(0,75) + "..." : draftStatus;
                GUI.Label(new Rect(x + 20, y + h - 38, 575, 24),
                    status.Length == 0 ? "Drafts require desktop review; they do not load mods." : status);
            }
            finally
            {
                GUI.color = oldColor;
                GUI.matrix = oldMatrix;
                GUI.depth = oldDepth;
            }
        }
        catch (Exception e)
        {
            failed = true;
#if SCSE_RELEASE_RUNTIME
            RuntimeBridge.Stop();
#endif
            UiPreviewLog.Sink?.LogWarning("scmm.ui-preview.failed: " + e.GetType().Name);
        }
    }
}
internal static class UiPreviewRenderer
{
    internal static readonly UiPreviewControl[] Tabs = {
        UiPreviewControl.Library, UiPreviewControl.Profiles, UiPreviewControl.Compatibility,
#if SCSE_RELEASE_RUNTIME
        UiPreviewControl.Launch,
#endif
        UiPreviewControl.Refresh
    };

    internal static bool Button(UiPreviewLayout layout, UiPreviewControl control, string title, bool accent = false)
    {
        var b = layout.Bounds(control);
        if (accent)
        {
            GUI.color = new Color(.08f,.55f,.53f,1f);
            GUI.DrawTexture(new Rect(b.X,b.Y,b.Width,b.Height),Texture2D.whiteTexture);
            GUI.color = Color.white;
        }
        bool clicked = GUI.Button(new Rect(b.X,b.Y,b.Width,b.Height),title);
        if (accent)
        {
            GUI.color = new Color(.34f,.94f,.79f,1f);
            GUI.DrawTexture(new Rect(b.X,b.Y+b.Height-3,b.Width,3),Texture2D.whiteTexture);
            GUI.color = Color.white;
        }
        return clicked;
    }

    internal static void DrawBackground(float x, float y, float w, float h)
    {
        GUI.color = new Color(.07f, .12f, .16f, 1f);
        GUI.DrawTexture(new Rect(x, y, w, h), Texture2D.whiteTexture);
        GUI.color = new Color(.095f,.17f,.22f,1f);
        GUI.DrawTexture(new Rect(x,y,w,118),Texture2D.whiteTexture);
        GUI.DrawTexture(new Rect(x,y+h-50,w,50),Texture2D.whiteTexture);
        GUI.color = new Color(.17f, .62f, .61f, 1f);
        GUI.DrawTexture(new Rect(x, y, w, 4), Texture2D.whiteTexture);
        GUI.color = Color.white;
    }

    internal static int DrawContent(UiPreviewState nav, UiLibraryView? view, UiLibraryEditor? editor, float x, float y, float w)
    {
        if (nav.Page == UiPreviewPage.Compatibility)
        {
            var lines = new[] {
                "Steam build: 27471280 (reviewed fingerprint match)",
                "Reviewed loader: BepInEx " + DiagnosticContract.ObservedLoaderBuild,
                "SCSE / SCMM: " + SdkInfo.ProductVersion + "   |   SDK API: " + SdkInfo.ApiVersion,
                view is null ? "Published offline plan: unavailable" : (view.PlanValid ? "Published offline plan: valid (pending edits not included)" : "Published offline plan: blocked"),
#if SCSE_RELEASE_RUNTIME
                RuntimeBridge.Status,
                RuntimeBridge.GameplayStatus
#else
                "Runtime activation and mod installation: disabled"
#endif
            };
            for (int i = 0; i < lines.Length; i++) GUI.Label(new Rect(x + 20, y + 124 + i * 23, w - 40, 21), lines[i]);
            if (view is not null)
            {
                var items = view.PlanValid ? view.LoadOrder : view.Errors;
                string title = view.PlanValid ? "Published load order:" : "Published plan issues:";
                GUI.Label(new Rect(x + 20, y + 270, w - 40, 22), title);
                for (int i = 0; i < Math.Min(items.Length, 3); i++)
                {
                    string item = items[i].Length > 76 ? items[i].Substring(0, 73) + "..." : items[i];
                    GUI.Label(new Rect(x + 36, y + 292 + i * 23, w - 56, 22), (i + 1) + ". " + item);
                }
                if (items.Length > 3) GUI.Label(new Rect(x + 20, y + 364, w - 40, 22), "More entries available in the standalone manager.");
            }
            return 0;
        }
        if (view is null)
        {
            GUI.Label(new Rect(x + 20, y + 168, w - 40, 32), "No verified library snapshot. Use Refresh after publishing a view.");
            return 0;
        }
        if (nav.Page == UiPreviewPage.Library)
        {
            GUI.Label(new Rect(x + 20, y + 155, 345, 22), "Package");
            GUI.Label(new Rect(x + 380, y + 155, 150, 22), "Version");
            GUI.Label(new Rect(x + 535, y + 155, 180, 22), "Profile status");
            int count = view.Packages.Length;
            if (count == 0) GUI.Label(new Rect(x + 20, y + 184, w - 40, 26), "The offline library is empty.");
            for (int i = nav.Offset; i < Math.Min(nav.Offset + 6, count); i++)
            {
                var p = view.Packages[i];
                float row = y + 182 + (i - nav.Offset) * 24;
                string id = p.Id.Length > 39 ? p.Id.Substring(0,36) + "..." : p.Id;
                if (GUI.Button(new Rect(x + 20, row, 345, 23), (nav.FocusIndex == i ? "> " : "") + id))
                    nav.FocusRow(i-nav.Offset,count);
                GUI.Label(new Rect(x + 380, row, 150, 25), p.Version);
                bool selected = editor?.Selected(p.Hash) ?? p.Selected;
#if SCSE_RELEASE_RUNTIME
                var options = RuntimeBridge.Options;
                string status = RuntimeBridge.IsActive(p.Hash) ? "Running" : selected ? "Selected" : "Disabled";
                if (options != null && options.Approved(p.Hash)) status += options.Enabled(p.Hash) ? " / Next: on" : " / Next: off";
                GUI.Label(new Rect(x + 535, row, 210, 25), selected != p.Selected ?
                    (selected ? "Draft: enable" : "Draft: disable") : status);
#else
                GUI.Label(new Rect(x + 535, row, 180, 25), selected != p.Selected ?
                    (selected ? "Draft: enable" : "Draft: disable") : (selected ? "Selected (offline)" : "Disabled"));
#endif
            }
            return count;
        }
        int n = view.Profiles.Length;
        for (int i = nav.Offset; i < Math.Min(nav.Offset + 6, n); i++)
        {
            var p = view.Profiles[i];
            if (GUI.Button(new Rect(x + 20, y + 156 + (i - nav.Offset) * 27, w - 40, 26),
                (editor is not null && nav.FocusIndex == i ? "> " : "  ") + p.Name + "    |    " + p.SelectedCount + " selected" + (p.Active ? "    |    Active profile" : "") + (editor?.Target == p.Name ? "    |    Draft switch" : "")))
                nav.FocusRow(i-nav.Offset,n);
        }
        return n;
    }
}
#endif
