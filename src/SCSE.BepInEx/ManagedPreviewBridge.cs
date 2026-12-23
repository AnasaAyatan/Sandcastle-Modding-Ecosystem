#if SCSE_MANAGED_PREVIEW
using System.Security.Cryptography;
using System.Text.Json;
using BepInEx.Logging;
using Sandcastle.Mods.ManagedHost;
using Sandcastle.Mods.Runtime;

namespace Sandcastle.Mods.BepInExAdapter;

// Opt-in developer build only. Never reads the vault, AppData, saves or
// external package paths. F2 in the visible preview runs the original embedded
// sample exactly once from the Unity IMGUI callback, immediately cleans up.
internal static class ManagedPreviewBridge
{
    private static string? runId, adapterSha256;
    private static int attempted;
    internal static string Status { get; private set; } = "Embedded sample unavailable.";

    internal static void Arm(string diagnosticRunId, string build, string adapterHash, ManualLogSource log)
    {
        if (build != ManagedPreviewContract.Build || Environment.Version.Major != 6) return;
        runId = diagnosticRunId;
        adapterSha256 = adapterHash;
        Status = "F1: Scene observation | F2: Lifecycle sample";
        ScenePreviewBridge.Arm(diagnosticRunId, adapterHash);
        log.LogInfo("scse.managed-preview.armed");
    }

    internal static void RunOnce(ManualLogSource? log)
    {
        if (log is null || runId is null || adapterSha256 is null ||
            System.Threading.Interlocked.Exchange(ref attempted, 1) != 0) return;
        string sampleHash = "";
        try
        {
            var sample = ReadSample();
            sampleHash = Convert.ToHexString(SHA256.HashData(sample));
            var report = EmbeddedSampleExercise.Run(sample);
            Status = report.Succeeded ? "F2 lifecycle completed. F1: Read-only scene observation." : "Embedded sample failed; see BepInEx log.";
            Write(log, sampleHash, report.Succeeded, report.Events.Select(e => new { modId = e.ModId, phase = e.Phase, message = e.Message }).ToArray(),
                report.Errors.ToArray());
        }
        catch (Exception e)
        {
            Status = "Embedded sample failed; see BepInEx log.";
            Write(log, sampleHash, false, Array.Empty<object>(), new[] { e.GetType().Name });
        }
    }

    internal static byte[] ReadSample()
    {
        using var resource = typeof(ManagedPreviewBridge).Assembly.GetManifestResourceStream(ManagedPreviewContract.ResourceName)
            ?? throw new InvalidDataException("Original sample resource missing.");
        if (resource.Length is <= 0 or > ManagedPlugins.MaxAssemblyBytes)
            throw new InvalidDataException("Original sample resource size invalid.");
        var sample = new byte[(int)resource.Length];
        int read = 0;
        while (read < sample.Length)
        {
            int n = resource.Read(sample, read, sample.Length - read);
            if (n == 0) throw new InvalidDataException("Incomplete embedded sample.");
            read += n;
        }
        if (resource.ReadByte() != -1) throw new InvalidDataException("Unexpected embedded sample length.");
        return sample;
    }

    private static void Write(ManualLogSource log, string sampleHash, bool succeeded, object events, string[] errors)
    {
        log.LogInfo(JsonSerializer.Serialize(new
        {
            schemaVersion = 1, eventName = ManagedPreviewContract.EventName, runId,
            buildId = ManagedPreviewContract.Build, runtimeVersion = Environment.Version.ToString(),
            adapterSha256, sampleSha256 = sampleHash, threadId = Environment.CurrentManagedThreadId,
            trigger = ManagedPreviewContract.Trigger, succeeded, events, errors,
            gameplayModsEnabled = false, externalPackagesLoaded = false, runtimeEnabled = false
        }));
    }
}
#endif
