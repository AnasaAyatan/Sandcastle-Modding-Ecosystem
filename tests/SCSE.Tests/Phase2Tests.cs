using Sandcastle.Mods.Core;
using Sandcastle.Mods.Infrastructure;
using Sandcastle.Mods.Sdk;

internal static class Phase2Tests
{
    private const string Build = "27471280";
    private static ModManifest Mod(string id, params Dependency[] dependencies) => new()
    {
        SchemaVersion = 1, Id = id, Name = id, Version = "1.0.0",
        ApiVersion = ">=0.1.0 <0.2.0", GameBuilds = new[] { Build },
        Dependencies = dependencies
    };
    private static Dependency Dep(string id) => new() { Id = id, Version = "*" };
    private static LoadPlan Plan(params ModManifest[] mods) => DependencyPlanner.Plan(mods, Build, SdkInfo.ApiVersion);
    private static ModProfile Profile(params string[] enabled) => new() { SchemaVersion = 1, Id = "profile.test", Enabled = enabled };
    private static LoadPlan Selected(ModProfile profile, params ModManifest[] mods) =>
        ProfilePlanner.Plan(profile, mods, Build, SdkInfo.ApiVersion);
    private static Dictionary<string, IModPlugin> Plugins(params (string Id, IModPlugin Plugin)[] items) =>
        items.ToDictionary(x => x.Id, x => x.Plugin, StringComparer.Ordinal);
    private static void Check(bool ok, string reason = "assertion failed")
    {
        if (!ok) throw new InvalidOperationException(reason);
    }

    public static void Run(Action<string, Action> test)
    {
        test("profile selects only explicitly enabled mods", () =>
        {
            var result = Selected(Profile("example.a"), Mod("example.a"), Mod("example.b"));
            Check(result.IsValid && result.Order.SequenceEqual(new[] { "example.a" }));
        });
        test("vanilla profile permits zero selected mods", () =>
        {
            var result = Selected(Profile(), Mod("example.a"));
            Check(result.IsValid && result.Order.Count == 0);
        });
        test("disabled dependency is not silently enabled", () =>
        {
            var result = Selected(Profile("example.b"), Mod("example.a"), Mod("example.b", Dep("example.a")));
            Check(!result.IsValid && result.Order.Count == 0);
        });
        test("enabled dependency sorted first", () =>
        {
            var result = Selected(Profile("example.b", "example.a"), Mod("example.a"), Mod("example.b", Dep("example.a")));
            Check(result.IsValid && result.Order.SequenceEqual(new[] { "example.a", "example.b" }));
        });
        test("missing enabled ID rejects profile", () =>
        {
            Check(!Selected(Profile("example.missing"), Mod("example.a")).IsValid);
        });
        test("duplicate enabled ID rejects profile", () =>
        {
            Check(!Selected(Profile("example.a", "example.a"), Mod("example.a")).IsValid);
        });
        test("ambiguous selected inventory rejects profile", () =>
        {
            Check(!Selected(Profile("example.a"), Mod("example.a"), Mod("example.a")).IsValid);
        });
        test("profile parser rejects duplicate field", () =>
        {
            ProfileFixture("""{"schemaVersion":1,"id":"example.default","id":"example.other","enabled":[]}""", p =>
            {
                try { ProfileReader.Read(p); throw new Exception("duplicate accepted"); }
                catch (InvalidDataException) { }
            });
        });
        test("profile parser rejects non-string entries", () =>
        {
            ProfileFixture("""{"schemaVersion":1,"id":"example.default","enabled":[null]}""", p =>
            {
                try { ProfileReader.Read(p); throw new Exception("non-string accepted"); }
                catch (InvalidDataException) { }
            });
        });
        test("profile parser reads valid explicit selection", () =>
        {
            ProfileFixture("""{"schemaVersion":1,"id":"example.default","enabled":["example.a"]}""",
                p => Check(Selected(ProfileReader.Read(p), Mod("example.a")).IsValid));
        });
        test("trusted lifecycle respects dependency order and reverse cleanup", () =>
        {
            var calls = new List<string>();
            var result = LifecycleSimulator.Run(Plan(Mod("example.a"), Mod("example.b", Dep("example.a"))),
                Plugins(("example.a", new Fake("a", calls)), ("example.b", new Fake("b", calls))));
            Check(result.Succeeded && !result.RuntimeEnabled);
            Check(calls.SequenceEqual(new[] { "a:init", "a:start", "b:init", "b:start", "b:stop", "a:stop" }));
        });
        test("failed initialization rolls back attempted plugins before dependents start", () =>
        {
            var calls = new List<string>();
            var result = LifecycleSimulator.Run(Plan(Mod("example.a"), Mod("example.b", Dep("example.a")), Mod("example.c", Dep("example.b"))),
                Plugins(("example.a", new Fake("a", calls)), ("example.b", new Fake("b", calls, fail: "init")),
                    ("example.c", new Fake("c", calls))));
            Check(!result.Succeeded && !result.RuntimeEnabled);
            Check(calls.SequenceEqual(new[] { "a:init", "a:start", "b:init", "b:stop", "a:stop" }));
        });
        test("failed start rolls back including failed plugin", () =>
        {
            var calls = new List<string>();
            var result = LifecycleSimulator.Run(Plan(Mod("example.a"), Mod("example.b", Dep("example.a"))),
                Plugins(("example.a", new Fake("a", calls)), ("example.b", new Fake("b", calls, fail: "start"))));
            Check(!result.Succeeded && calls.SequenceEqual(new[] { "a:init", "a:start", "b:init", "b:start", "b:stop", "a:stop" }));
        });
        test("cleanup failure does not skip earlier plugin", () =>
        {
            var calls = new List<string>();
            var result = LifecycleSimulator.Run(Plan(Mod("example.a"), Mod("example.b", Dep("example.a"))),
                Plugins(("example.a", new Fake("a", calls)), ("example.b", new Fake("b", calls, fail: "stop"))));
            Check(!result.Succeeded && calls[^1] == "a:stop");
        });
        test("invalid plan never invokes plugins", () =>
        {
            var calls = new List<string>();
            var result = LifecycleSimulator.Run(Plan(Mod("example.a", Dep("example.missing"))),
                Plugins(("example.a", new Fake("a", calls))));
            Check(!result.Succeeded && calls.Count == 0);
        });
        test("missing and extra registrations rejected before invocation", () =>
        {
            var calls = new List<string>();
            var plan = Plan(Mod("example.a"));
            var missing = LifecycleSimulator.Run(plan, Plugins());
            var extra = LifecycleSimulator.Run(plan, Plugins(("example.a", new Fake("a", calls)), ("example.b", new Fake("b", calls))));
            Check(!missing.Succeeded && !extra.Succeeded && calls.Count == 0);
        });
        test("same instance under two IDs rejected", () =>
        {
            var calls = new List<string>();
            var one = new Fake("same", calls);
            var result = LifecycleSimulator.Run(Plan(Mod("example.a"), Mod("example.b")),
                Plugins(("example.a", one), ("example.b", one)));
            Check(!result.Succeeded && calls.Count == 0);
        });
        test("SDK context identifies mod and API and tags logs", () =>
        {
            var calls = new List<string>();
            var plugin = new Fake("a", calls);
            var result = LifecycleSimulator.Run(Plan(Mod("example.a")), Plugins(("example.a", plugin)));
            Check(result.Succeeded && plugin.ContextId == "example.a" && plugin.Api == SdkInfo.ApiVersion);
            Check(result.Events.Any(e => e.ModId == "example.a" && e.Phase == "log:Information" && e.Message == "hello"));
        });
    }

    private static void ProfileFixture(string json, Action<string> test)
    {
        var folder = Path.Combine(Path.GetTempPath(), "scse-profile-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            var path = Path.Combine(folder, "profile.json");
            File.WriteAllText(path, json);
            test(path);
        }
        finally { Directory.Delete(folder, recursive: true); }
    }

    private sealed class Fake : IModPlugin
    {
        private readonly string _id;
        private readonly List<string> _calls;
        private readonly string? _fail;
        public string? ContextId { get; private set; }
        public string? Api { get; private set; }
        public Fake(string id, List<string> calls, string? fail = null) { _id = id; _calls = calls; _fail = fail; }
        private void Call(string phase)
        {
            _calls.Add(_id + ":" + phase);
            if (_fail == phase) throw new InvalidOperationException("simulated failure");
        }
        public void Initialize(IModContext context)
        {
            ContextId = context.ModId; Api = context.ApiVersion;
            context.Log(ModLogLevel.Information, "hello");
            Call("init");
        }
        public void Start() => Call("start");
        public void Stop() => Call("stop");
    }
}
