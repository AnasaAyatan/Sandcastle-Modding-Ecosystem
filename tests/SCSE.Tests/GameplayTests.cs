using System.Numerics;
using Sandcastle.Mods.BepInExAdapter;
using Sandcastle.Mods.Core;
using Sandcastle.Mods.Sdk;

internal static class GameplayTests
{
    // Synthetic public properties and fields mimic the shape of generated wrappers.
    private sealed class World
    {
        public static World? Instance { get; set; }
        public string phase = "Title";
        public bool IsPaused { get; set; }
        public Controls? playerControls { get; set; }
    }

    private sealed class Controls
    {
        public Tool? ActiveItem { get; set; }
        public string actionPhase => "Idle";
        public string dragPhase => "Idle";
        public Point cursorPosition { get; } = new();
    }

    private sealed class Point
    {
        public float x = 1;
        public float y => 2;
        public float z => 3;
    }

    private sealed class Tool
    {
        public Type GetIl2CppType() => typeof(Tool);
    }

    private sealed class Listener(List<string> log, bool fail = false) : IModPlugin
    {
        public IModGameplayContext Context = null!;
        public IDisposable Subscription = null!;
        public void Initialize(IModContext context)
        {
            Context = (IModGameplayContext)context;
            Subscription = Context.SubscribeGameplay(value =>
            {
                log.Add(context.ModId + "/" + value.Phase);
                if (fail) throw new InvalidOperationException("callback");
            });
        }
        public void Start() { }
        public void Stop() => log.Add("stop/" + Context.ModId);
    }

    private static void Check(bool ok)
    {
        if (!ok) throw new Exception("Unexpected gameplay state.");
    }

    private static PersistentLifecycle Start(Listener first, Listener second)
    {
        ModManifest Mod(string id) => new()
        {
            SchemaVersion = 1, Id = id, Name = id, Version = "1.0.0",
            ApiVersion = "*", GameBuilds = new[] { "42" }
        };
        var core = Mod("demo.core");
        var child = Mod("demo.child");
        child.Dependencies = new[] { new Dependency { Id = core.Id, Version = "*" } };
        var plan = DependencyPlanner.Plan(new[] { child, core }, "42", SdkInfo.ApiVersion);
        return PersistentLifecycle.Start(plan, new Dictionary<string, IModPlugin>
            { [child.Id] = second, [core.Id] = first },
            new Dictionary<string, IReadOnlyDictionary<string, string>>(), (_, _, _) => { });
    }

    public static void Run(Action<string, Action> test)
    {
        test("gameplay reader waits for a world, samples changes and drops stale values", () =>
        {
            var reader = new GameplayReader(typeof(World));
            World.Instance = null;
            Check(reader.ReadChange() == null);
            var world = World.Instance = new World();
            Check(reader.ReadChange() is { Phase: "Title", CursorPosition: null, ActiveItemType: null });
            Check(reader.ReadChange() == null);
            var controls = world.playerControls = new Controls { ActiveItem = new Tool() };
            world.phase = "Playing";
            var state = reader.ReadChange();
            Check(state is { Phase: "Playing", ActiveItemType: "Tool", ActionPhase: "Idle", DragPhase: "Idle" }
                && state.CursorPosition == new Vector3(1, 2, 3));
            Check(reader.ReadChange() == null);
            controls.cursorPosition.x = 10;
            Check(reader.ReadChange()?.CursorPosition?.X == 10 && state?.CursorPosition?.X == 1);
            world.IsPaused = true;
            Check(reader.ReadChange()?.IsPaused == true);
            controls.ActiveItem = null;
            Check(reader.ReadChange() is { ActiveItemType: null });
            controls.cursorPosition.x = float.NaN;
            Check(reader.ReadChange() is { CursorPosition: null });
            World.Instance = null;
            Check(reader.ReadChange() == null && reader.Current == null);
            World.Instance = world;
            Check(reader.ReadChange() != null);
            World.Instance = null;
        });
        test("missing gameplay binding rejects the reading", () =>
        {
            try { new GameplayReader(typeof(Controls)).ReadChange(); }
            catch (MissingMemberException) { return; }
            throw new Exception("Accepted missing Game.Instance.");
        });
        var snapshot = new GameplaySnapshot("Playing", false, null, null, null, null);
        test("gameplay delivery follows dependencies and tokens cancel callbacks", () =>
        {
            var log = new List<string>();
            var a = new Listener(log);
            var b = new Listener(log);
            using var session = Start(a, b);
            Check(session.WantsGameplay);
            session.ObserveGameplay(snapshot);
            a.Subscription.Dispose();
            session.ObserveGameplay(snapshot);
            b.Subscription.Dispose();
            Check(!session.WantsGameplay);
            session.Dispose();
            session.ObserveGameplay(snapshot);
            Check(log.SequenceEqual(new[] { "demo.core/Playing", "demo.child/Playing", "demo.child/Playing",
                "stop/demo.child", "stop/demo.core" }));
        });
        test("gameplay failure stops the session and cleans up once", () =>
        {
            var log = new List<string>();
            using var session = Start(new Listener(log, true), new Listener(log));
            try { session.ObserveGameplay(snapshot); }
            catch (InvalidOperationException e) when (e.Message == "callback") { }
            Check(!session.Running && !session.WantsGameplay);
            session.Dispose();
            Check(log.SequenceEqual(new[] { "demo.core/Playing", "stop/demo.child", "stop/demo.core" }));
        });
    }
}
