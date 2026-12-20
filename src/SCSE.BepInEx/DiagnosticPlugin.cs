using System.Text;
using System.Text.Json;
using BepInEx;
using BepInEx.Unity.IL2CPP;
using Sandcastle.Mods.Infrastructure;
using Sandcastle.Mods.Runtime;
using Sandcastle.Mods.Sdk;

namespace Sandcastle.Mods.BepInExAdapter;

/// <summary>Diagnostic entrypoint only. No Unity calls, patches, asset, save or plugin operations.</summary>
[BepInPlugin("org.sandcastlemodding.scse.diagnostics", "SCSE & SCMM Diagnostics", SdkInfo.ProductVersion)]
[BepInProcess("Sandcastle.exe")]
public sealed class DiagnosticPlugin : BasePlugin
{
    public override void Load()
    {
        try
        {
            using var catalog = typeof(DiagnosticPlugin).Assembly.GetManifestResourceStream("SCSE.ObservedBuilds.json")
                ?? throw new InvalidDataException("Embedded baseline missing.");
            using var reader = new StreamReader(catalog, new UTF8Encoding(false, true));
            var result = InstallationProbe.Inspect(Paths.GameRootPath, RuntimeCatalogReader.Read(reader.ReadToEnd()));
            Log.LogInfo(JsonSerializer.Serialize(new
            {
                eventName = "scse.diagnostic.preflight", productVersion = SdkInfo.ProductVersion,
                apiVersion = SdkInfo.ApiVersion, result.BuildId, result.BaselineMatches,
                result.Status, result.RuntimeEnabled, result.Reason
            }));
        }
        catch (Exception e)
        {
            Log.LogWarning($"SCSE diagnostic failed ({e.GetType().Name}); runtime disabled.");
        }
        Log.LogInfo("SCSE/SCMM diagnostic only: no hooks, gameplay mods, saves, or UI changes activated.");
    }
}
