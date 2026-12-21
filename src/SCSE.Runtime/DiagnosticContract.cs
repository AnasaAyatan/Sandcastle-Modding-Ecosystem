namespace Sandcastle.Mods.Runtime;

/// <summary>Stable diagnostic evidence format, not a grant of runtime capability.</summary>
public static class DiagnosticContract
{
    public const int SchemaVersion = 2;
    public const string EventName = "scse.diagnostic.preflight.v2";
    public const string ObservedLoaderSha256 = "5B63D7D0E92A2448CCD13B738FF95FF1CC1026C6D718555D4DF8E6C824953AC4";
    public static IReadOnlyList<string> AssemblyNames { get; } = Array.AsReadOnly(new[]
    {
        "SCSE.BepInEx.dll", "SCSE.Runtime.dll", "SCSE.Sdk.dll", "BepInEx.Core.dll", "BepInEx.Unity.IL2CPP.dll"
    });
}
