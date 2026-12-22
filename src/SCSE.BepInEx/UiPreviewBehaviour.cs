#if SCMM_UI_PREVIEW
extern alias UnityInterop;
using BepInEx.Logging;
using Sandcastle.Mods.Runtime;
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
    private UiPreviewState? state;
    private bool failed;
    private int? loggedScene;
    private bool drew;
    public UiPreviewBehaviour(IntPtr pointer) : base(pointer) { }

    public void OnGUI()
    {
        if (failed) return;
        try
        {
            var nav = state ??= new UiPreviewState();
            var scene = SceneManager.GetActiveScene();
            int handle = scene.handle;
            nav.ObserveScene(handle);
            if (loggedScene != handle)
            {
                loggedScene = handle;
                UiPreviewLog.Sink?.LogInfo("scmm.ui-preview.scene: " + scene.name);
            }
            if (nav.Dismissed) return;
            int width = Screen.width, height = Screen.height;
            if (width < 540 || height < 340) return;
            if (!drew)
            {
                drew = true;
                UiPreviewLog.Sink?.LogInfo("scmm.ui-preview.gui-callback");
            }
            if (!nav.Visible)
            {
                if (GUI.Button(new Rect(width - 136, 16, 120, 36), "Mods"))
                {
                    nav.Open();
                    UiPreviewLog.Sink?.LogInfo("scmm.ui-preview.opened");
                }
                return;
            }

            float w = Math.Min(520, width - 32);
            float h = Math.Min(300, height - 32);
            float x = (width - w) / 2, y = (height - h) / 2;
            GUI.Box(new Rect(x, y, w, h), "Sandcastle Mod Manager — Preview");
            if (GUI.Button(new Rect(x + 12, y + 34, (w - 36) / 2, 32), "Overview"))
                nav.ShowCompatibility(false);
            if (GUI.Button(new Rect(x + 24 + (w - 36) / 2, y + 34, (w - 36) / 2, 32), "Compatibility"))
                nav.ShowCompatibility(true);

            string[] lines = nav.CompatibilityPage
                ? new[] {
                    "Steam build: 27471280 (observed match)",
                    "Reviewed loader: BepInEx " + DiagnosticContract.ObservedLoaderBuild,
                    "SCSE API: " + SdkInfo.ApiVersion,
                    "Gameplay hooks: disabled"
                }
                : new[] {
                    "SCSE / SCMM " + SdkInfo.ProductVersion,
                    "Read-only developer preview",
                    "Mod activation and installation are disabled.",
                    "No save, construction or physics modifications."
                };
            for (int i = 0; i < lines.Length; i++)
                GUI.Label(new Rect(x + 16, y + 80 + 24 * i, w - 32, 22), lines[i]);

            if (GUI.Button(new Rect(x + 12, y + h - 44, (w - 36) / 2, 32), "Close"))
            {
                nav.Close();
                UiPreviewLog.Sink?.LogInfo("scmm.ui-preview.closed");
            }
            if (GUI.Button(new Rect(x + 24 + (w - 36) / 2, y + h - 44, (w - 36) / 2, 32), "Hide for this launch"))
            {
                nav.Dismiss();
                UiPreviewLog.Sink?.LogInfo("scmm.ui-preview.dismissed");
            }
        }
        catch (Exception e)
        {
            failed = true;
            UiPreviewLog.Sink?.LogWarning("scmm.ui-preview.failed: " + e.GetType().Name);
        }
    }
}
#endif
