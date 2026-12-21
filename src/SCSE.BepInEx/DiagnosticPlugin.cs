using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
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
    private static string Fingerprint(Assembly assembly)
    {
        var path = assembly.Location;
        if (string.IsNullOrEmpty(path)) throw new InvalidDataException("Assembly location unavailable.");
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (file.Length <= 0 || file.Length > 128L * 1024 * 1024) throw new InvalidDataException("Assembly size invalid.");
        return Convert.ToHexString(SHA256.HashData(file));
    }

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
            Log.LogInfo(JsonSerializer.Serialize(new
            {
                schemaVersion = DiagnosticContract.SchemaVersion, eventName = DiagnosticContract.EventName,
                runId = Guid.NewGuid().ToString("N"), observedUtc = DateTimeOffset.UtcNow.ToString("O", System.Globalization.CultureInfo.InvariantCulture),
                productVersion = SdkInfo.ProductVersion, apiVersion = SdkInfo.ApiVersion,
                buildId = result.BuildId, baselineMatches = result.BaselineMatches, status = result.Status,
                runtimeEnabled = false, reason = result.Reason,
                processArchitecture = RuntimeInformation.ProcessArchitecture.ToString(),
                operatingSystem = OperatingSystem.IsWindows() ? "windows" : "other",
                processId = Environment.ProcessId, assemblyHashes = hashes
            }));
        }
        catch (Exception e)
        {
            Log.LogWarning($"SCSE diagnostic failed ({e.GetType().Name}); runtime disabled.");
        }
        Log.LogInfo("SCSE/SCMM diagnostic only: no hooks, gameplay mods, saves, or UI changes activated.");
    }
}
