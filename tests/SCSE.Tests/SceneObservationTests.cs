using System.Text.Json;
using Sandcastle.Mods.Core;
using Sandcastle.Mods.Infrastructure;
using Sandcastle.Mods.ManagedHost;
using Sandcastle.Mods.Runtime;
using Sandcastle.Mods.Sdk;

internal static class SceneObservationTests
{
    private const string Build = "27471280";
    private const string Core = "example.core", Ext = "example.extra";
    private const string RunId = "0123456789abcdef0123456789abcdef";
    private static readonly string Hash = new('A', 64);
    private static SceneObservation Scene(int sequence = 1) => new(sequence, -42, "Beach", SceneObservationOrigin.Synthetic);
    private static LoadPlan Plan() => DependencyPlanner.Plan(new[]
    {
        new ModManifest { SchemaVersion = 1, Id = Core, Name = Core, Version = "1.0.0", ApiVersion = "*", GameBuilds = new[] { Build } },
        new ModManifest { SchemaVersion = 1, Id = Ext, Name = Ext, Version = "1.0.0", ApiVersion = "*", GameBuilds = new[] { Build },
            Dependencies = new[] { new Dependency { Id = Core, Version = "*" } } }
    }, Build, SdkInfo.ApiVersion);
    private sealed class Observer : IModPlugin
    {
        private readonly string id;
        private readonly List<string> calls;
        private readonly Action<IModSceneContext, SceneObservation>? callback;
        private readonly bool cancelOnStart;
        private IDisposable? token;
        internal IModSceneContext? Context { get; private set; }
        public Observer(string id, List<string> calls, Action<IModSceneContext, SceneObservation>? callback = null,
            bool cancelOnStart = false) { this.id = id; this.calls = calls; this.callback = callback; this.cancelOnStart = cancelOnStart; }
        public void Initialize(IModContext context)
        {
            calls.Add(id + ":init");
            Context = context as IModSceneContext;
            if (Context is { } scenes)
                token = scenes.SubscribeSceneObserved(o =>
                {
                    calls.Add(id + ":scene:" + o.Sequence + ":" + o.SceneName);
                    callback?.Invoke(scenes, o);
                });
        }
        public void Start() { calls.Add(id + ":start"); if (cancelOnStart) token?.Dispose(); }
        public void Stop() { calls.Add(id + ":stop"); token?.Dispose(); }
    }

    private static Dictionary<string, IModPlugin> Plugins(IModPlugin a, IModPlugin b) =>
        new(StringComparer.Ordinal) { [Core] = a, [Ext] = b };
    public static void Run(Action<string, Action> test)
    {
        test("scene capability absent during ordinary lifecycle exercise", () =>
        {
            var calls = new List<string>();
            var a = new Observer("a", calls); var b = new Observer("b", calls);
            Check(LifecycleSimulator.Run(Plan(), Plugins(a,b)).Succeeded && a.Context is null && b.Context is null);
        });
        test("scene observations dispatch after all starts in dependency order and reverse cleanup", () =>
        {
            var calls = new List<string>();
            var report = LifecycleSimulator.Run(Plan(), Plugins(new Observer("a", calls), new Observer("b", calls)),
                sceneObservations: new[] { Scene(), Scene(2) });
            Check(report.Succeeded && calls.SequenceEqual(new[]
            {
                "a:init", "a:start", "b:init", "b:start", "a:scene:1:Beach", "b:scene:1:Beach",
                "a:scene:2:Beach", "b:scene:2:Beach", "b:stop", "a:stop"
            }));
        });
        test("scene callback exception stops dispatch and still cleans up all attempted plugins", () =>
        {
            var calls = new List<string>();
            var report = LifecycleSimulator.Run(Plan(), Plugins(new Observer("a", calls, (_,_) => throw new InvalidOperationException()), new Observer("b", calls)),
                sceneObservations: new[] { Scene(), Scene(2) });
            Check(!report.Succeeded && report.Errors.Single().Contains("Scene observation handler failed") &&
                calls.SequenceEqual(new[] { "a:init", "a:start", "b:init", "b:start", "a:scene:1:Beach", "b:stop", "a:stop" }));
        });
        test("disposed subscription is never invoked and late registration fails", () =>
        {
            var calls = new List<string>();
            var a = new Observer("a", calls, cancelOnStart: true);
            var b = new Observer("b", calls, (ctx,_) => Reject(() => ctx.SubscribeSceneObserved(_ => { })));
            var report = LifecycleSimulator.Run(Plan(), Plugins(a,b), sceneObservations: new[] { Scene() });
            Check(report.Succeeded && !calls.Any(c => c.StartsWith("a:scene", StringComparison.Ordinal)) &&
                calls.Contains("b:scene:1:Beach"));
            Reject(() => b.Context!.SubscribeSceneObserved(_ => { }));
        });
        test("scene registration from a foreign thread fails without affecting owner dispatch", () =>
        {
            var calls = new List<string>();
            bool rejected = false;
            var a = new Observer("a", calls, (ctx,_) =>
            {
                var task = System.Threading.Tasks.Task.Run(() =>
                {
                    try { ctx.SubscribeSceneObserved(_ => { }); } catch (InvalidOperationException) { return true; }
                    return false;
                });
                rejected = task.GetAwaiter().GetResult();
            });
            Check(LifecycleSimulator.Run(Plan(), Plugins(a,new Observer("b",calls)), sceneObservations: new[] { Scene() }).Succeeded && rejected);
        });
        test("invalid observation sequence never invokes any plugins", () =>
        {
            foreach (var sequence in new[] { Array.Empty<SceneObservation>(), new[] { Scene(2) },
                new[] { Scene(), Scene() }, Enumerable.Range(1,17).Select(Scene).ToArray() })
            {
                var calls = new List<string>();
                Check(!LifecycleSimulator.Run(Plan(), Plugins(new Observer("a",calls), new Observer("b",calls)),
                    sceneObservations: sequence).Succeeded && calls.Count == 0);
            }
        });
        test("SDK scene values reject control characters, invalid origin and empty names", () =>
        {
            Reject(() => new SceneObservation(0, 1, "Beach", SceneObservationOrigin.Synthetic));
            Reject(() => new SceneObservation(1, 1, "bad\nname", SceneObservationOrigin.Synthetic));
            Reject(() => new SceneObservation(1, 1, "", SceneObservationOrigin.UnityGui));
            Reject(() => new SceneObservation(1, 1, "Beach", (SceneObservationOrigin)99));
        });
        test("real embedded sample DLL delivers read-only scene events to both mods", () =>
        {
            var sample = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "SCSE.Example.Managed.dll"));
            var report = EmbeddedSampleExercise.Run(sample, new[] { Scene() });
            Check(report.Succeeded && report.Events.Select(e => new ManagedPreviewEvidence.ExpectedEvent(e.ModId,e.Phase,e.Message))
                .SequenceEqual(ScenePreviewEvidence.ExpectedEvents("Beach")));
        });
        test("scene evidence correlates preflight and original sample lifecycle", () =>
        {
            var report = ScenePreviewEvidence.Evaluate(Preflight(), Managed(), Observation(), Log());
            Check(report.EvidenceMatched && report.SceneName == "Beach" && report.SceneHandle == -42 &&
                !report.RuntimeEnabled && !report.GameplayModsEnabled && !report.InstallAuthorized);
        });
        test("scene evidence rejects wrong scene payload, trigger, hash, run, and activation", () =>
        {
            foreach (var log in new[] { Log(name:"Different"), Log(trigger:"other"), Log(hash:new string('B',64)),
                Log(run:Guid.NewGuid().ToString("N")), Log(activation:true), Log(success:false) })
                Check(!ScenePreviewEvidence.Evaluate(Preflight(), Managed(), Observation(), log).EvidenceMatched);
            Check(!ScenePreviewEvidence.Evaluate(Preflight(), Managed() with { EvidenceMatched = false }, Observation(), Log()).EvidenceMatched);
        });
        test("scene evidence rejects unadvertised scene preview and repeated records", () =>
        {
            Check(!ScenePreviewEvidence.Evaluate(Preflight(), Managed(), Observation() with { ScenePreviewAvailable = false }, Log()).EvidenceMatched);
            Reject(() => ScenePreviewEvidence.Evaluate(Preflight(), Managed(), Observation(), Log() + "\n" + Log()));
            Reject(() => ScenePreviewEvidence.Evaluate(Preflight(), Managed(), Observation(), "missing record"));
        });
    }

    private static RuntimeEvidenceReport Preflight() => new("synthetic", true, RunId, Build, "", Array.Empty<string>());
    private static ManagedPreviewReport Managed() => new("synthetic", true, RunId, Build, "6.0.7", Hash, Array.Empty<string>());
    private static ManagedSampleObservation Observation() => new(Hash, Hash, ManagedPreviewContract.SampleAssembly,
        new[] { ManagedPreviewContract.CoreEntry, ManagedPreviewContract.ExtensionEntry }) { ScenePreviewAvailable = true };
    private static string Log(string name = "Beach", string? trigger = null, string? hash = null, string? run = null,
        bool activation = false, bool success = true) => "[Info] " + JsonSerializer.Serialize(new
    {
        schemaVersion = 1, eventName = ScenePreviewContract.EventName, runId = run ?? RunId,
        buildId = Build, runtimeVersion = "6.0.7", adapterSha256 = Hash, sampleSha256 = hash ?? Hash,
        threadId = 4, trigger = trigger ?? ScenePreviewContract.Trigger, sceneName = name, sceneHandle = -42,
        sequence = 1, origin = "UnityGui", succeeded = success,
        events = ScenePreviewEvidence.ExpectedEvents("Beach").Select(e => new { modId = e.ModId, phase = e.Phase, message = e.Message }),
        errors = Array.Empty<string>(), gameplayModsEnabled = activation, externalPackagesLoaded = false, runtimeEnabled = false
    });

    private static void Check(bool condition)
    { if (!condition) throw new InvalidOperationException("Scene observation assertion failed."); }
    private static void Reject(Action action)
    {
        try { action(); }
        catch (Exception e) when (e is InvalidOperationException or InvalidDataException or ArgumentException) { return; }
        throw new Exception("Invalid scene action accepted.");
    }
}
