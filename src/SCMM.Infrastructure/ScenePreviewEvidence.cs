using System.Text.Json;
using Sandcastle.Mods.Runtime;
using Sandcastle.Mods.Sdk;

namespace Sandcastle.Mods.Infrastructure;

public sealed record ScenePreviewReport(string Status, bool EvidenceMatched, string RunId, string SceneName,
    int SceneHandle, string RuntimeVersion, string SampleSha256, string[] Issues)
{
    public bool RuntimeEnabled => false;
    public bool GameplayModsEnabled => false;
    public bool InstallAuthorized => false;
}

public static class ScenePreviewEvidence
{
    private const int MaxLogBytes = 8 * 1024 * 1024;

    public static ScenePreviewReport Verify(string stage, string game, string catalogPath, string logPath)
    {
        var observation = ManagedPreviewEvidence.InspectStage(stage);
        if (!observation.ScenePreviewAvailable) throw new InvalidDataException("Stage does not include the scene observation preview.");
        var candidate = DiagnosticStage.Inspect(stage);
        var catalog = RuntimeCatalogReader.Read(CatalogCache.ReadBounded(catalogPath, 1024 * 1024));
        var probe = InstallationProbe.Inspect(game, catalog);
        string log = CatalogCache.ReadBounded(logPath, MaxLogBytes);
        var preflight = RuntimeEvidence.Evaluate(candidate, probe, log);
        var managed = ManagedPreviewEvidence.Evaluate(preflight, observation, log);
        return Evaluate(preflight, managed, observation, log);
    }

    internal static ManagedPreviewEvidence.ExpectedEvent[] ExpectedEvents(string name)
    {
        var prior = ManagedPreviewEvidence.ExpectedEvents();
        string c = ManagedPreviewContract.CoreId, e = ManagedPreviewContract.ExtensionId;
        var additions = new ManagedPreviewEvidence.ExpectedEvent[]
        {
            new(c, "scene-observed", "begin:1"),
            new(c, "log:Information", "Core observed scene: " + name),
            new(c, "scene-observed", "complete:1"),
            new(e, "scene-observed", "begin:1"),
            new(e, "log:Information", "Extension observed scene: " + name),
            new(e, "scene-observed", "complete:1")
        };
        return prior.Take(11).Concat(additions).Concat(prior.Skip(11)).ToArray();
    }

    internal static ScenePreviewReport Evaluate(RuntimeEvidenceReport preflight, ManagedPreviewReport managed,
        ManagedSampleObservation observation, string log)
    {
        if (log.Length > MaxLogBytes) throw new InvalidDataException("Scene evidence log exceeds limit.");
        string? record = null;
        using (var lines = new StringReader(log))
        {
            string? line;
            while ((line = lines.ReadLine()) is not null)
            {
                if (!line.Contains(ScenePreviewContract.EventName, StringComparison.Ordinal)) continue;
                int start = line.IndexOf('{');
                if (record is not null || start < 0 || line.Length - start > 16384)
                    throw new InvalidDataException("Expected one bounded scene observation record.");
                record = line[start..].TrimEnd();
            }
        }
        if (record is null) throw new InvalidDataException("No scene observation record; press F1 within the open preview.");
        using var doc = JsonDocument.Parse(record, new JsonDocumentOptions { MaxDepth = 5 });
        var r = doc.RootElement;
        ManifestReader.RejectDuplicateProperties(r);
        DiagnosticStage.RequireFields(r, "schemaVersion", "eventName", "runId", "buildId", "runtimeVersion", "adapterSha256",
            "sampleSha256", "threadId", "trigger", "sceneName", "sceneHandle", "sequence", "origin", "succeeded", "events", "errors",
            "gameplayModsEnabled", "externalPackagesLoaded", "runtimeEnabled");
        string Text(string key) => UiLibraryViewReader.Text(r.GetProperty(key), 512);
        string runId = Text("runId"), build = Text("buildId"), version = Text("runtimeVersion");
        string name = Text("sceneName"), sample = r.GetProperty("sampleSha256").GetString() ?? "";
        if (sample.Length > 64 || name.Length > 128) throw new InvalidDataException("Invalid scene evidence values.");
        int handle = r.GetProperty("sceneHandle").GetInt32();
        var issues = new List<string>();
        if (!observation.ScenePreviewAvailable || !preflight.EvidenceMatched || !managed.EvidenceMatched ||
            runId != preflight.RunId || runId != managed.RunId || build != ManagedPreviewContract.Build ||
            preflight.BuildId != build || managed.BuildId != build)
            issues.Add("Scene evidence does not match the preflight and original lifecycle exercise.");
        if (r.GetProperty("schemaVersion").GetInt32() != 1 || Text("eventName") != ScenePreviewContract.EventName ||
            Text("trigger") != ScenePreviewContract.Trigger || r.GetProperty("sequence").GetInt32() != 1 ||
            Text("origin") != "UnityGui" || r.GetProperty("threadId").GetInt32() <= 0 ||
            !Version.TryParse(version, out var host) || host.Major != 6 || version != managed.RuntimeVersion)
            issues.Add("Unexpected scene observation trigger or CLR.");
        if (Text("adapterSha256") != observation.AdapterSha256 || sample != observation.SampleSha256 ||
            sample != managed.SampleSha256)
            issues.Add("Scene report sample or adapter digest differs.");
        if (!r.GetProperty("succeeded").GetBoolean() || r.GetProperty("gameplayModsEnabled").GetBoolean() ||
            r.GetProperty("externalPackagesLoaded").GetBoolean() || r.GetProperty("runtimeEnabled").GetBoolean() ||
            UiLibraryViewReader.Array(r.GetProperty("errors"), 32).Any())
            issues.Add("Scene exercise failed or claims forbidden activation.");
        var events = UiLibraryViewReader.Array(r.GetProperty("events"), 64).Select(item =>
        {
            DiagnosticStage.RequireFields(item, "modId", "phase", "message");
            return new ManagedPreviewEvidence.ExpectedEvent(UiLibraryViewReader.Text(item.GetProperty("modId"), 80),
                UiLibraryViewReader.Text(item.GetProperty("phase"), 32), UiLibraryViewReader.Text(item.GetProperty("message"), 512));
        }).ToArray();
        if (!events.SequenceEqual(ExpectedEvents(name))) issues.Add("Scene subscriber order or reported data differs.");
        bool ok = issues.Count == 0;
        return new(ok ? "matching-read-only-scene-observation" : "scene-observation-rejected", ok,
            runId, name, handle, version, sample, issues.ToArray());
    }
}
