#if SCSE_MANAGED_PREVIEW
using System.Security.Cryptography;
using System.Text.Json;
using BepInEx.Logging;
using Sandcastle.Mods.ManagedHost;
using Sandcastle.Mods.Runtime;
using Sandcastle.Mods.Sdk;

namespace Sandcastle.Mods.BepInExAdapter;

// Read-only snapshot obtained on the observed Unity IMGUI key-release route.
// This does not subscribe to native scene-loaded or construction events.
internal static class ScenePreviewBridge
{
    private static string? runId, adapterHash;
    private static int attempted;
    internal static string? Status { get; private set; }

    internal static void Arm(string diagnosticRunId, string hash)
    {
        runId = diagnosticRunId;
        adapterHash = hash;
    }

    internal static void RunOnce(ManualLogSource? log, string name, int handle)
    {
        if (log is null || runId is null || adapterHash is null ||
            System.Threading.Interlocked.Exchange(ref attempted, 1) != 0) return;
        string sampleHash = "";
        try
        {
            var observation = new SceneObservation(1, handle, name, SceneObservationOrigin.UnityGui);
            byte[] sample = ManagedPreviewBridge.ReadSample();
            sampleHash = Convert.ToHexString(SHA256.HashData(sample));
            var report = EmbeddedSampleExercise.Run(sample, new[] { observation });
            Status = report.Succeeded ? "F1: Read-only scene observation completed." : "Scene observation failed; see log.";
            Write(log, name, handle, sampleHash, report.Succeeded,
                report.Events.Select(e => new { modId = e.ModId, phase = e.Phase, message = e.Message }).ToArray(), report.Errors.ToArray());
        }
        catch (Exception e)
        {
            Status = "Scene observation failed; see log.";
            Write(log, string.IsNullOrWhiteSpace(name) || name.Length > 128 || name.Any(char.IsControl) ? "(unavailable)" : name,
                handle, sampleHash, false, Array.Empty<object>(), new[] { e.GetType().Name });
        }
    }

    private static void Write(ManualLogSource log, string name, int handle, string sampleHash, bool succeeded, object events, string[] errors)
    {
        log.LogInfo(JsonSerializer.Serialize(new
        {
            schemaVersion = 1, eventName = ScenePreviewContract.EventName, runId,
            buildId = ManagedPreviewContract.Build, runtimeVersion = Environment.Version.ToString(),
            adapterSha256 = adapterHash, sampleSha256 = sampleHash, threadId = Environment.CurrentManagedThreadId,
            trigger = ScenePreviewContract.Trigger, sceneName = name, sceneHandle = handle, sequence = 1,
            origin = "UnityGui", succeeded, events, errors,
            gameplayModsEnabled = false, externalPackagesLoaded = false, runtimeEnabled = false
        }));
    }
}
#endif
