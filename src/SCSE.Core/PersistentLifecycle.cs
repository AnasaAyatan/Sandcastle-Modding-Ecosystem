using Sandcastle.Mods.Sdk;

namespace Sandcastle.Mods.Core;

/// <summary>One owner-thread plugin session. Trusted code only, not a sandbox.</summary>
public sealed class PersistentLifecycle : IDisposable
{
    private readonly int owner = Environment.CurrentManagedThreadId;
    private readonly List<(IModPlugin Plugin, Context Context)> attempted = new();
    private readonly List<Subscription> subscriptions = new();
    private readonly List<FrameSubscription> frames = new();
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
            var orderedFrames = session.frames.OrderBy(s => session.attempted.FindIndex(p => p.Context.ModId == s.Id)).ToArray();
            session.frames.Clear();
            session.frames.AddRange(orderedFrames);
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
            foreach (var item in subscriptions.OrderBy(s => attempted.FindIndex(p => p.Context.ModId == s.Id)))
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
        var frame = new FrameUpdate(checked(++frameSequence), elapsed);
        // Registration ends before dispatch. Tokens only clear their own callback.
        foreach (var subscription in frames)
        {
            try { subscription.Handler?.Invoke(frame); }
            catch (Exception error)
            {
                Log(subscription.Id, "frame-error", error.GetType().Name);
                Dispose();
                throw;
            }
        }
    }

    private sealed class FrameSubscription : IDisposable
    {
        private readonly PersistentLifecycle owner;
        public string Id { get; }
        public Action<FrameUpdate>? Handler { get; private set; }
        public FrameSubscription(PersistentLifecycle owner, string id, Action<FrameUpdate> handler)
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
        foreach (var subscription in subscriptions) subscription.Handler = null;
        subscriptions.Clear();
        foreach (var frame in frames) frame.Dispose();
        frames.Clear();
        attempted.Clear();
    }

    private IDisposable Subscribe(string id, Action<SceneObservation> handler)
    {
        CheckThread();
        if (!registrationOpen || handler is null || subscriptions.Count >= 256 || subscriptions.Count(s => s.Id == id) >= 8)
            throw new InvalidOperationException("Registration closed or subscription limit reached.");
        var subscription = new Subscription(this,id,handler);
        subscriptions.Add(subscription);
        return subscription;
    }
    private sealed class Subscription : IDisposable
    {
        private readonly PersistentLifecycle owner;
        public string Id { get; }
        public Action<SceneObservation>? Handler { get; set; }
        public Subscription(PersistentLifecycle owner,string id,Action<SceneObservation> handler)
        { this.owner=owner; Id=id; Handler=handler; }
        public void Dispose() { owner.CheckThread(); Handler=null; }
    }
    private sealed class Context : IModConfigurationContext, IModSceneContext, IModFrameContext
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
        public IDisposable SubscribeSceneObserved(Action<SceneObservation> handler)
        {
            if (Closed) throw new InvalidOperationException("Context closed.");
            return owner.Subscribe(ModId,handler);
        }
        public IDisposable SubscribeFrame(Action<FrameUpdate> handler)
        {
            owner.CheckThread();
            if (Closed || !owner.registrationOpen || handler is null ||
                owner.frames.Count >= 256 || owner.frames.Count(s => s.Id == ModId) >= 8)
                throw new InvalidOperationException("Frame registration closed or subscription limit reached.");
            var token = new FrameSubscription(owner, ModId, handler);
            owner.frames.Add(token);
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
