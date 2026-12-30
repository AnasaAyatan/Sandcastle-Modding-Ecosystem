using System.Reflection;
using System.Runtime.InteropServices;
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
    private static string Fingerprint(Assembly assembly) =>
        DiagnosticContract.FingerprintAssemblyFile(assembly.Location);

    public override void Load()
    {
        try
        {
            using var catalog = typeof(DiagnosticPlugin).Assembly.GetManifestResourceStream("SCSE.ObservedBuilds.json")
                ?? throw new InvalidDataException("Embedded baseline missing.");
            using var reader = new StreamReader(catalog, new UTF8Encoding(false, true));
            var result = InstallationProbe.Inspect(Paths.GameRootPath, RuntimeCatalogReader.Read(reader.ReadToEnd()));
            var hashes = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["SCSE.BepInEx.dll"] = Fingerprint(typeof(DiagnosticPlugin).Assembly),
                ["SCSE.Runtime.dll"] = Fingerprint(typeof(InstallationProbe).Assembly),
                ["SCSE.Sdk.dll"] = Fingerprint(typeof(SdkInfo).Assembly),
                ["BepInEx.Core.dll"] = Fingerprint(typeof(BepInPlugin).Assembly),
                ["BepInEx.Unity.IL2CPP.dll"] = Fingerprint(typeof(BasePlugin).Assembly)
            };
            string runId = Guid.NewGuid().ToString("N");
            Log.LogInfo(JsonSerializer.Serialize(new
            {
                schemaVersion = DiagnosticContract.SchemaVersion, eventName = DiagnosticContract.EventName,
                runId, observedUtc = DateTimeOffset.UtcNow.ToString("O", System.Globalization.CultureInfo.InvariantCulture),
                productVersion = SdkInfo.ProductVersion, apiVersion = SdkInfo.ApiVersion,
                buildId = result.BuildId, baselineMatches = result.BaselineMatches, status = result.Status,
                runtimeEnabled = false, reason = result.Reason,
                processArchitecture = RuntimeInformation.ProcessArchitecture.ToString(),
                operatingSystem = OperatingSystem.IsWindows() ? "windows" : "other",
                processId = Environment.ProcessId, assemblyHashes = hashes
            }));
#if SCMM_UI_PREVIEW
            // Build-specific preview, not gameplay runtime activation.
            if (result.BaselineMatches && result.BuildId == ManagedPreviewContract.Build &&
                DiagnosticContract.MatchesLoader(hashes["BepInEx.Core.dll"],hashes["BepInEx.Unity.IL2CPP.dll"]) &&
                OperatingSystem.IsWindows() && RuntimeInformation.ProcessArchitecture == Architecture.X64)
            {
                UiPreviewLog.Sink = Log;
#if SCSE_RELEASE_RUNTIME
                RuntimeBridge.Arm(result.BuildId!, Log);
#endif
#if SCSE_MANAGED_PREVIEW
                ManagedPreviewBridge.Arm(runId, result.BuildId!, hashes["SCSE.BepInEx.dll"], Log);
#endif
                try
                {
                    AddComponent<UiPreviewBehaviour>();
                    Log.LogInfo("scmm.ui-preview.registered");
                }
                catch (Exception error)
                {
                    Log.LogWarning("scmm.ui-preview.registration-failed: " + error.GetType().Name);
                }
            }
            else Log.LogWarning("scmm.ui-preview.blocked: check game build, x64 and loader 794. " + result.Reason);
#endif
        }
        catch (Exception e)
        {
            Log.LogWarning($"SCSE diagnostic failed ({e.GetType().Name}); runtime disabled.");
        }
#if SCSE_RELEASE_RUNTIME
        Log.LogInfo("SCSE/SCMM runtime candidate: loads an explicitly approved profile only after matching preflight.");
#elif SCSE_MANAGED_PREVIEW
        Log.LogInfo("SCSE/SCMM embedded original sample preview only; F2 is explicit. No external code or gameplay enabled.");
#elif SCMM_UI_PREVIEW
        Log.LogInfo("SCSE/SCMM developer preview only: no gameplay hooks, mods or save writes activated.");
#else
        Log.LogInfo("SCSE/SCMM diagnostic only: no hooks, gameplay mods, saves, or UI changes activated.");
#endif
    }
}
