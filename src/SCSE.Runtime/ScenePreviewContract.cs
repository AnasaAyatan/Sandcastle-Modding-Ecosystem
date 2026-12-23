namespace Sandcastle.Mods.Runtime;

public static class ScenePreviewContract
{
    public const string EventName = "scse.scene-observation.v1";
    public const string BridgeType = "Sandcastle.Mods.BepInExAdapter.ScenePreviewBridge";
    public const string Trigger = "F1-IMGUI-KeyUp";
}
