namespace Sandcastle.Mods.Runtime;

/// <summary>Evidence and fixed identities for the original developer sample
/// exercise. This contract never grants runtime compatibility or code trust.</summary>
public static class ManagedPreviewContract
{
    public const string EventName = "scse.managed-preview.v1";
    public const string ResourceName = "SCSE.OriginalManagedSample.dll";
    public const string BridgeType = "Sandcastle.Mods.BepInExAdapter.ManagedPreviewBridge";
    public const string Build = "27471280";
    public const string SampleAssembly = "SCSE.Example.Managed";
    public const string CoreId = "example.managed-core";
    public const string ExtensionId = "example.managed-extension";
    public const string CoreEntry = "Sandcastle.Mods.Example.Managed.CorePlugin";
    public const string ExtensionEntry = "Sandcastle.Mods.Example.Managed.ExtensionPlugin";
    public const string Greeting = "Hello from the embedded SCSE sample";
    public const string Trigger = "F2-IMGUI-KeyUp";
}
