using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text.Json;
using Sandcastle.Mods.ManagedHost;
using Sandcastle.Mods.Runtime;

namespace Sandcastle.Mods.Infrastructure;

public sealed record ManagedSampleObservation(string SampleSha256, string AdapterSha256, string AssemblyName, string[] EntryTypes)
{
    public bool RuntimeEnabled => false;
    public bool InstallAuthorized => false;
    public bool ScenePreviewAvailable { get; init; }
}
public sealed record ManagedPreviewReport(string Status, bool EvidenceMatched, string RunId, string? BuildId,
    string RuntimeVersion, string SampleSha256, string[] Issues)
{
    public bool RuntimeEnabled => false;
    public bool GameplayModsEnabled => false;
    public bool InstallAuthorized => false;
}

public static class ManagedPreviewEvidence
{
    private const string AdapterPath = "diagnostic/BepInEx/plugins/SCSE/SCSE.BepInEx.dll";
    private const int MaxLogBytes = 8 * 1024 * 1024;

    // Read the actual embedded bytes by PE resource offsets, without loading
    // either the adapter or its resource into the CLI's assembly contexts.
    internal static ManagedAssemblyInfo ReadEmbeddedSample(string adapter)
    {
        try
        {
            using var input = DiagnosticStage.OpenRead(adapter, 128 * 1024 * 1024);
            using var pe = new PEReader(input);
            if (!pe.HasMetadata || pe.PEHeaders.CorHeader is not { } cor)
                throw new InvalidDataException("Missing managed adapter metadata.");
            var md = pe.GetMetadataReader();
            if (!md.IsAssembly || md.GetString(md.GetAssemblyDefinition().Name) != "SCSE.BepInEx")
                throw new InvalidDataException("Unexpected adapter identity.");
            var resources = md.ManifestResources.Select(md.GetManifestResource)
                .Where(r => md.GetString(r.Name) == ManagedPreviewContract.ResourceName).ToArray();
            if (resources.Length != 1 || !resources[0].Implementation.IsNil)
                throw new InvalidDataException("Expected one embedded original sample.");
            int offset = checked((int)resources[0].Offset);
            var directory = cor.ResourcesDirectory;
            if (offset < 0 || directory.Size < 4 || offset > directory.Size - 4)
                throw new InvalidDataException("Invalid managed resource offset.");
            var block = pe.GetSectionData(directory.RelativeVirtualAddress);
            if (block.Length < directory.Size) throw new InvalidDataException("Truncated managed resource directory.");
            var reader = block.GetReader(offset, directory.Size - offset);
            int length = reader.ReadInt32();
            if (length <= 0 || length > ManagedPlugins.MaxAssemblyBytes || length > reader.RemainingBytes)
                throw new InvalidDataException("Invalid embedded sample size.");
            byte[] sample = reader.ReadBytes(length);
            var a = ManagedPlugins.Inspect(sample, ManagedPreviewContract.CoreEntry);
            var b = ManagedPlugins.Inspect(sample, ManagedPreviewContract.ExtensionEntry);
            if (a.Name != ManagedPreviewContract.SampleAssembly || b.Name != a.Name)
                throw new InvalidDataException("Incorrect original sample identity.");
            return a;
        }
        catch (BadImageFormatException e) { throw new InvalidDataException("Invalid embedded sample metadata.", e); }
        catch (OverflowException e) { throw new InvalidDataException("Invalid managed resource offset.", e); }
    }

    public static ManagedSampleObservation InspectStage(string stage)
    {
        var candidate = DiagnosticStage.Inspect(stage);
        var adapter = DiagnosticStage.Combine(stage, AdapterPath);
        if (!UiInteropAudit.IsPreviewAdapter(adapter) || !UiInteropAudit.IsManagedPreviewAdapter(adapter))
            throw new InvalidDataException("Stage is not the explicit embedded sample preview.");
        var sample = ReadEmbeddedSample(adapter);
        string adapterHash = candidate.Files.Single(f => f.Phase == "diagnostic" && f.Path == "BepInEx/plugins/SCSE/SCSE.BepInEx.dll").Sha256;
        return new(sample.Sha256, adapterHash, sample.Name,
            new[] { ManagedPreviewContract.CoreEntry, ManagedPreviewContract.ExtensionEntry })
            { ScenePreviewAvailable = UiInteropAudit.IsScenePreviewAdapter(adapter) };
    }

    public static ManagedPreviewReport Verify(string stage, string game, string catalogPath, string logPath)
    {
        var observation = InspectStage(stage);
        var candidate = DiagnosticStage.Inspect(stage);
        var catalog = RuntimeCatalogReader.Read(CatalogCache.ReadBounded(catalogPath, 1024 * 1024));
        var probe = InstallationProbe.Inspect(game, catalog);
        string log = CatalogCache.ReadBounded(logPath, MaxLogBytes);
        var preflight = RuntimeEvidence.Evaluate(candidate, probe, log);
        return Evaluate(preflight, observation, log);
    }

    internal sealed record ExpectedEvent(string ModId, string Phase, string Message);
    internal static ExpectedEvent[] ExpectedEvents()
    {
        string c = ManagedPreviewContract.CoreId, e = ManagedPreviewContract.ExtensionId;
        return new ExpectedEvent[]
        {
            new ExpectedEvent(c,"initialize","begin"), new(c,"log:Information","Configured greeting: " + ManagedPreviewContract.Greeting),
            new(c,"initialize","complete"), new(c,"start","begin"), new(c,"log:Information","Managed core started."), new(c,"start","complete"),
            new(e,"initialize","begin"), new(e,"initialize","complete"), new(e,"start","begin"),
            new(e,"log:Information","Managed extension started."), new(e,"start","complete"),
            new(e,"stop","begin"), new(e,"log:Information","Managed extension stopped."), new(e,"stop","complete"),
            new(c,"stop","begin"), new(c,"log:Information","Managed core stopped."), new(c,"stop","complete")
        };
    }

    internal static ManagedPreviewReport Evaluate(RuntimeEvidenceReport preflight, ManagedSampleObservation observation, string log)
    {
        if (log.Length > MaxLogBytes) throw new InvalidDataException("Managed preview log exceeds evidence limit.");
        string? record = null;
        using (var lines = new StringReader(log))
        {
            string? line;
            while ((line = lines.ReadLine()) is not null)
            {
                if (!line.Contains(ManagedPreviewContract.EventName, StringComparison.Ordinal)) continue;
                int start = line.IndexOf('{');
                if (record is not null || start < 0 || line.Length - start > 16384)
                    throw new InvalidDataException("Expected a single bounded embedded sample record.");
                record = line[start..].TrimEnd();
            }
        }
        if (record is null) throw new InvalidDataException("No embedded sample evidence; open the Mods panel and press F2 during the trial.");
        using var doc = JsonDocument.Parse(record, new JsonDocumentOptions { MaxDepth = 5 });
        var r = doc.RootElement;
        ManifestReader.RejectDuplicateProperties(r);
        DiagnosticStage.RequireFields(r, "schemaVersion", "eventName", "runId", "buildId", "runtimeVersion", "adapterSha256",
            "sampleSha256", "threadId", "trigger", "succeeded", "events", "errors", "gameplayModsEnabled", "externalPackagesLoaded", "runtimeEnabled");
        string Text(string key) => UiLibraryViewReader.Text(r.GetProperty(key), 512);
        string runId = Text("runId"), build = Text("buildId"), version = Text("runtimeVersion");
        string sample = r.GetProperty("sampleSha256").GetString() ?? "";
        if (sample.Length > 64) throw new InvalidDataException("Invalid sample digest length.");
        var issues = new List<string>();
        if (!preflight.EvidenceMatched || preflight.BuildId != build || build != ManagedPreviewContract.Build || runId != preflight.RunId)
            issues.Add("Embedded sample does not correlate with the verified diagnostic run.");
        if (r.GetProperty("schemaVersion").GetInt32() != 1 || Text("eventName") != ManagedPreviewContract.EventName ||
            Text("trigger") != ManagedPreviewContract.Trigger || r.GetProperty("threadId").GetInt32() <= 0 ||
            !Version.TryParse(version, out var host) || host.Major != 6)
            issues.Add("Unexpected trigger or CLR runtime.");
        if (Text("adapterSha256") != observation.AdapterSha256 || sample != observation.SampleSha256)
            issues.Add("Reported adapter or embedded sample digest differs from stage.");
        if (!r.GetProperty("succeeded").GetBoolean() || r.GetProperty("gameplayModsEnabled").GetBoolean() ||
            r.GetProperty("externalPackagesLoaded").GetBoolean() || r.GetProperty("runtimeEnabled").GetBoolean())
            issues.Add("Exercise failed or reported a forbidden runtime activation.");
        if (UiLibraryViewReader.Array(r.GetProperty("errors"), 32).Any())
            issues.Add("Embedded sample report contains errors.");
        var events = UiLibraryViewReader.Array(r.GetProperty("events"), 64).Select(item =>
        {
            DiagnosticStage.RequireFields(item, "modId", "phase", "message");
            return new ExpectedEvent(UiLibraryViewReader.Text(item.GetProperty("modId"), 80),
                UiLibraryViewReader.Text(item.GetProperty("phase"), 32), UiLibraryViewReader.Text(item.GetProperty("message"), 512));
        }).ToArray();
        if (!events.SequenceEqual(ExpectedEvents())) issues.Add("Lifecycle event sequence differs from the original sample.");
        bool ok = issues.Count == 0;
        return new(ok ? "matching-embedded-sample-evidence-unverified-gameplay" : "embedded-sample-evidence-rejected",
            ok, runId, build, version, sample, issues.ToArray());
    }
}
