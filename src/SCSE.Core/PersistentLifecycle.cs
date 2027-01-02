using Sandcastle.Mods.Sdk;

namespace Sandcastle.Mods.Core;

/// <summary>One owner-thread plugin session. Trusted code only, not a sandbox.</summary>
public sealed class PersistentLifecycle : IDisposable
{
    private readonly int owner = Environment.CurrentManagedThreadId;
    private readonly List<(IModPlugin Plugin, Context Context)> attempted = new();
    private readonly List<Subscription<SceneObservation>> subscriptions = new();
    private readonly List<Subscription<FrameUpdate>> frames = new();
    private readonly List<Subscription<GameplaySnapshot>> gameplay = new();
    private readonly List<Subscription<GameplayTransition>> interactions = new();
    private GameplaySnapshot? lastGameplay;
    public bool WantsGameplay => Running && (gameplay.Exists(item => item.Handler != null) ||
        interactions.Exists(item => item.Handler != null));
    private long frameSequence;
    private readonly Action<string, string, string> log;
    private bool registrationOpen = true, stopping;
    private int sequence;
    public bool Running { get; private set; }
    public int Count => Running ? attempted.Count : 0;

    private PersistentLifecycle(Action<string, string, string> log) => this.log = log;
    private void CheckThread()
    {
        if (Environment.CurrentManagedThreadId != owner) throw new InvalidOperationException("Lifecycle requires the owning thread.");
    }
    private void Log(string id, string phase, string message)
    {
        // A logging sink failure must not prevent cleanup.
        try { log(id, phase, message); } catch { }
    }

    public static PersistentLifecycle Start(LoadPlan plan, IReadOnlyDictionary<string, IModPlugin> plugins,
        IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> settings, Action<string, string, string> log)
    {
        if (!plan.IsValid || plan.Order.Count != plugins.Count || plan.Order.Any(id => !plugins.ContainsKey(id)) ||
            plugins.Values.Any(p => p is null) || plugins.Values.Any(p => plugins.Values.Count(q => ReferenceEquals(p,q)) != 1))
            throw new InvalidDataException("Plugin instances must match a valid load plan.");
        var session = new PersistentLifecycle(log);
        try
        {
            foreach (var id in plan.Order)
            {
                var plugin = plugins[id];
                var context = new Context(session, id, settings.TryGetValue(id, out var values) ? values : null);
                session.attempted.Add((plugin, context));
                session.Log(id,"initialize","begin");
                plugin.Initialize(context);
                session.Log(id,"start","begin");
                plugin.Start();
                session.Log(id,"start","complete");
            }
            session.SortByDependency(session.subscriptions);
            session.SortByDependency(session.frames);
            session.SortByDependency(session.gameplay);
            session.SortByDependency(session.interactions);
            session.registrationOpen = false;
            session.Running = true;
            return session;
        }
        catch
        {
            session.Dispose();
            throw;
        }
    }

    /// <summary>Read-only scene snapshots supplied by owner. A failed handler ends this session.</summary>
    public void Observe(int handle, string name, SceneObservationOrigin origin)
    {
        CheckThread();
        if (!Running || stopping) return;
        var observation = new SceneObservation(checked(++sequence), handle, name, origin);
        try
        {
            foreach (var item in subscriptions)
                if (item.Handler is { } handler) handler(observation);
        }
        catch (Exception error)
        {
            Log("scse", "scene-error", error.GetType().Name);
            Dispose();
            throw;
        }
    }

    public void Frame(TimeSpan elapsed)
    {
        CheckThread();
        if (!Running || stopping || frames.Count == 0) return;
        Dispatch(frames, new FrameUpdate(checked(++frameSequence), elapsed), "frame-error");
    }

    public void ObserveGameplay(GameplaySnapshot snapshot)
    {
        CheckThread();
        if (!Running || stopping) return;
        var transition = GameplayTransition.Between(lastGameplay, snapshot);
        lastGameplay = snapshot;
        Dispatch(gameplay, snapshot, "gameplay-error");
        if (transition is not null && Running)
            Dispatch(interactions, transition, "interaction-error");
    }

    /// <summary>Invalidate the previous sample after loss of the game or scene/binding changes.</summary>
    public void ObserveGameplayUnavailable()
    {
        CheckThread();
        if (!Running || stopping) return;
        var transition = GameplayTransition.Between(lastGameplay, null);
        lastGameplay = null;
        if (transition is not null) Dispatch(interactions, transition, "interaction-error");
    }

    private void SortByDependency<T>(List<Subscription<T>> callbacks)
    {
        var ordered = callbacks.OrderBy(s => attempted.FindIndex(p => p.Context.ModId == s.Id)).ToArray();
        callbacks.Clear();
        callbacks.AddRange(ordered);
    }

    private void Dispatch<T>(List<Subscription<T>> callbacks, T value, string phase)
    {
        // Registration ends before dispatch. Tokens only clear their own callback.
        foreach (var subscription in callbacks)
        {
            try { subscription.Handler?.Invoke(value); }
            catch (Exception error)
            {
                Log(subscription.Id, phase, error.GetType().Name);
                Dispose();
                throw;
            }
        }
    }

    private sealed class Subscription<T> : IDisposable
    {
        private readonly PersistentLifecycle owner;
        public string Id { get; }
        public Action<T>? Handler { get; private set; }
        public Subscription(PersistentLifecycle owner, string id, Action<T> handler)
        { this.owner = owner; Id = id; Handler = handler; }
        public void Dispose() { owner.CheckThread(); Handler = null; }
    }

    public void Dispose()
    {
        CheckThread();
        if (stopping) return;
        stopping = true;
        registrationOpen = false;
        Running = false;
        for (int i = attempted.Count-1; i >= 0; i--)
        {
            var (plugin, context) = attempted[i];
            Log(context.ModId,"stop","begin");
            try { plugin.Stop(); Log(context.ModId,"stop","complete"); }
            catch (Exception error) { Log(context.ModId,"stop-error",error.GetType().Name); }
            finally { context.Closed = true; }
        }
        foreach (var subscription in subscriptions) subscription.Dispose();
        subscriptions.Clear();
        foreach (var frame in frames) frame.Dispose();
        frames.Clear();
        foreach (var subscription in gameplay) subscription.Dispose();
        gameplay.Clear();
        foreach (var interaction in interactions) interaction.Dispose();
        interactions.Clear();
        lastGameplay = null;
        attempted.Clear();
    }

    private sealed class Context : IModConfigurationContext, IModSceneContext, IModFrameContext, IModGameplayContext, IModInteractionContext
    {
        private readonly PersistentLifecycle owner;
        private readonly IReadOnlyDictionary<string,string> settings;
        private int logs;
        public bool Closed { get; set; }
        public string ModId { get; }
        public string ApiVersion => SdkInfo.ApiVersion;
        public Context(PersistentLifecycle owner,string id,IReadOnlyDictionary<string,string>? values)
        {
            this.owner=owner; ModId=id;
            settings=values?.ToDictionary(p=>p.Key,p=>p.Value,StringComparer.Ordinal) ?? new Dictionary<string,string>();
        }
        public bool TryGetSetting(string key,out string? value) => settings.TryGetValue(key,out value);
        public IDisposable SubscribeSceneObserved(Action<SceneObservation> handler) =>
            Register(owner.subscriptions, handler);

        public IDisposable SubscribeFrame(Action<FrameUpdate> handler) =>
            Register(owner.frames, handler);

        public IDisposable SubscribeGameplay(Action<GameplaySnapshot> handler) =>
            Register(owner.gameplay, handler);

        public IDisposable SubscribeInteraction(Action<GameplayTransition> handler) =>
            Register(owner.interactions, handler);

        private IDisposable Register<T>(List<Subscription<T>> callbacks, Action<T> handler)
        {
            owner.CheckThread();
            if (Closed || !owner.registrationOpen || handler is null ||
                callbacks.Count >= 256 || callbacks.Count(s => s.Id == ModId) >= 8)
                throw new InvalidOperationException("Registration closed or subscription limit reached.");
            var token = new Subscription<T>(owner, ModId, handler);
            callbacks.Add(token);
            return token;
        }
        public void Log(ModLogLevel level,string message)
        {
            if (Closed || Environment.CurrentManagedThreadId != owner.owner || logs++ >= 1000) return;
            string text=message??"";
            owner.Log(ModId,"log:"+level,text.Length>512?text.Substring(0,512):text);
        }
    }
}
