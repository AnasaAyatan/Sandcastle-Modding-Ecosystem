using System.Security.Cryptography;
using System.Text.Json;
using Sandcastle.Mods.Infrastructure;
using Sandcastle.Mods.ManagedHost;
using Sandcastle.Mods.Runtime;

internal static class ManagedPreviewTests
{
    private static string FixtureAdapter => Path.Combine(AppContext.BaseDirectory, "SCSE.BepInEx.dll");
    private const string RunId = "0123456789abcdef0123456789abcdef";
    private static readonly string AdapterHash = new('A', 64);
    private static readonly string SampleHash = new('B', 64);
    private static RuntimeEvidenceReport Preflight(bool matched = true) =>
        new("synthetic", matched, RunId, ManagedPreviewContract.Build, "", Array.Empty<string>());
    private static ManagedSampleObservation Observation() => new(SampleHash, AdapterHash, ManagedPreviewContract.SampleAssembly,
        new[] { ManagedPreviewContract.CoreEntry, ManagedPreviewContract.ExtensionEntry });

    private static string Log(string? run = null, string? sample = null, string? host = null,
        bool success = true, bool runtime = false, bool external = false, bool gameplay = false,
        ManagedPreviewEvidence.ExpectedEvent[]? events = null, string[]? errors = null) =>
        "[Info   :SCSE] " + JsonSerializer.Serialize(new
        {
            schemaVersion = 1, eventName = ManagedPreviewContract.EventName, runId = run ?? RunId,
            buildId = ManagedPreviewContract.Build, runtimeVersion = host ?? "6.0.7",
            adapterSha256 = AdapterHash, sampleSha256 = sample ?? SampleHash, threadId = 4,
            trigger = ManagedPreviewContract.Trigger, succeeded = success,
            events = (events ?? ManagedPreviewEvidence.ExpectedEvents()).Select(e => new { modId = e.ModId, phase = e.Phase, message = e.Message }),
            errors = errors ?? Array.Empty<string>(), gameplayModsEnabled = gameplay,
            externalPackagesLoaded = external, runtimeEnabled = runtime
        });

    public static void Run(Action<string, Action> test)
    {
        test("embedded preview metadata extracts original sample without loading adapter", () =>
        {
            var item = ManagedPreviewEvidence.ReadEmbeddedSample(FixtureAdapter);
            string digest = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "SCSE.Example.Managed.dll"))));
            Check(item.Sha256 == digest && item.Name == ManagedPreviewContract.SampleAssembly &&
                UiInteropAudit.IsPreviewAdapter(FixtureAdapter) && UiInteropAudit.IsManagedPreviewAdapter(FixtureAdapter) &&
                !AppDomain.CurrentDomain.GetAssemblies().Any(a => a.GetName().Name == "SCSE.BepInEx"));
        });
        test("normal UI trial refuses the embedded managed preview adapter mode", () =>
        {
            string root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "scmm-managed-stage-" + Guid.NewGuid().ToString("N"))).FullName;
            try
            {
                string target = Path.Combine(root, "diagnostic", "BepInEx", "plugins", "SCSE", "SCSE.BepInEx.dll");
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Copy(FixtureAdapter, target);
                Reject(() => RuntimeLoaderTrial.CheckAdapterMode(root, true, true));
                Reject(() => RuntimeLoaderTrial.CheckAdapterMode(root, true, false, true));
                RuntimeLoaderTrial.CheckAdapterMode(root, true, true, true);
            }
            finally { Directory.Delete(root, true); }
        });
        test("fixed embedded sample exercise produces exact lifecycle and settings evidence", () =>
        {
            var sample = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "SCSE.Example.Managed.dll"));
            var run = EmbeddedSampleExercise.Run(sample);
            Check(run.Succeeded && !run.RuntimeEnabled && run.Events.Select(e =>
                new ManagedPreviewEvidence.ExpectedEvent(e.ModId, e.Phase, e.Message)).SequenceEqual(ManagedPreviewEvidence.ExpectedEvents()));
        });
        test("embedded evidence matches one diagnostic run but never authorizes gameplay", () =>
        {
            var report = ManagedPreviewEvidence.Evaluate(Preflight(), Observation(), Log());
            Check(report.EvidenceMatched && !report.RuntimeEnabled && !report.GameplayModsEnabled && !report.InstallAuthorized);
        });
        test("embedded evidence rejects mismatched run, hash or unverified preflight", () =>
        {
            Check(!ManagedPreviewEvidence.Evaluate(Preflight(), Observation(), Log(run: Guid.NewGuid().ToString("N"))).EvidenceMatched);
            Check(!ManagedPreviewEvidence.Evaluate(Preflight(), Observation(), Log(sample: new string('C', 64))).EvidenceMatched);
            Check(!ManagedPreviewEvidence.Evaluate(Preflight(false), Observation(), Log()).EvidenceMatched);
        });
        test("embedded evidence rejects wrong CLR, activation claims and reported failures", () =>
        {
            foreach (var log in new[] { Log(host: "10.0.15"), Log(success: false), Log(runtime: true),
                Log(external: true), Log(gameplay: true), Log(errors: new[] { "fixture" }) })
                Check(!ManagedPreviewEvidence.Evaluate(Preflight(), Observation(), log).EvidenceMatched);
        });
        test("embedded evidence rejects altered lifecycle and missing or repeated records", () =>
        {
            Check(!ManagedPreviewEvidence.Evaluate(Preflight(), Observation(), Log(events: ManagedPreviewEvidence.ExpectedEvents().Reverse().ToArray())).EvidenceMatched);
            Reject(() => ManagedPreviewEvidence.Evaluate(Preflight(), Observation(), "no sample"));
            Reject(() => ManagedPreviewEvidence.Evaluate(Preflight(), Observation(), Log() + "\n" + Log()));
        });
        test("embedded evidence rejects unexpected or duplicate JSON fields", () =>
        {
            var log = Log().Replace("\"schemaVersion\":1", "\"schemaVersion\":1,\"schemaVersion\":1", StringComparison.Ordinal);
            Reject(() => ManagedPreviewEvidence.Evaluate(Preflight(), Observation(), log));
        });
    }

    private static void Check(bool condition)
    {
        if (!condition) throw new InvalidOperationException("Managed preview assertion failed.");
    }
    private static void Reject(Action action)
    {
        try { action(); }
        catch (InvalidDataException) { return; }
        throw new InvalidOperationException("Invalid embedded preview accepted.");
    }
}
