using Sandcastle.Mods.Sdk;
using Sandcastle.Mods.Core;

internal static class FrameTests
{
    private sealed class Probe(List<string> calls, bool fail = false) : IModPlugin
    {
        public IModFrameContext Context = null!;
        public IDisposable Token = null!;
        public void Initialize(IModContext ctx)
        {
            Context = (IModFrameContext)ctx;
            Token = Context.SubscribeFrame(frame =>
            {
                calls.Add($"{ctx.ModId}/{frame.Sequence}/{frame.Elapsed.Ticks}");
                if (fail) throw new InvalidOperationException("fixture");
            });
        }
        public void Start() { }
        public void Stop() { calls.Add("stop/" + Context.ModId); Token.Dispose(); }
    }

    public static void Run(Action<string, Action> test)
    {
        static void Check(bool ok) { if (!ok) throw new Exception("Unexpected frame dispatch."); }
        static PersistentLifecycle Start(Probe a, Probe b)
        {
            ModManifest Plugin(string id) => new() { SchemaVersion = 1, Id = id, Name = id, Version = "1.0.0",
                ApiVersion = "*", GameBuilds = new[] { "42" } };
            var core = Plugin("demo.core");
            var child = Plugin("demo.child");
            child.Dependencies = new[] { new Dependency { Id = core.Id, Version = "*" } };
            var plan = DependencyPlanner.Plan(new[] { child, core }, "42", SdkInfo.ApiVersion);
            return PersistentLifecycle.Start(plan, new Dictionary<string, IModPlugin> { [core.Id] = a, [child.Id] = b },
                new Dictionary<string, IReadOnlyDictionary<string, string>>(), (_, _, _) => { });
        }

        test("frame subscribers run in dependency order and can unsubscribe", () =>
        {
            List<string> calls = new();
            Probe a = new(calls), b = new(calls);
            using var session = Start(a, b);
            session.Frame(TimeSpan.Zero);
            a.Token.Dispose();
            session.Frame(TimeSpan.FromTicks(45));
            session.Dispose();
            session.Frame(TimeSpan.Zero);
            Check(calls.SequenceEqual(new[] { "demo.core/1/0", "demo.child/1/0", "demo.child/2/45",
                "stop/demo.child", "stop/demo.core" }));
        });
        test("frame failure terminates dispatch and cleans up once in reverse order", () =>
        {
            List<string> calls = new();
            using var session = Start(new(calls, true), new(calls));
            try { session.Frame(TimeSpan.Zero); throw new Exception("Expected callback failure."); }
            catch (InvalidOperationException) { }
            session.Dispose();
            Check(!session.Running && calls.SequenceEqual(new[] { "demo.core/1/0", "stop/demo.child", "stop/demo.core" }));
        });
        test("frame subscriptions close after startup and reject cross-thread dispatch", () =>
        {
            List<string> calls = new();
            Probe a = new(calls);
            using var session = Start(a, new(calls));
            try { a.Context.SubscribeFrame(_ => { }); throw new Exception("Late registration."); }
            catch (InvalidOperationException) { }
            var other = new Thread(() =>
            {
                try { session.Frame(TimeSpan.Zero); }
                catch (InvalidOperationException) { calls.Add("blocked"); }
            });
            other.Start(); other.Join();
            Check(session.Running && calls.SequenceEqual(new[] { "blocked" }));
        });
    }
}
