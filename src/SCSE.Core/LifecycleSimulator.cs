using Sandcastle.Mods.Sdk;

namespace Sandcastle.Mods.Core;

public sealed class LifecycleEvent
{
    public string ModId { get; }
    public string Phase { get; }
    public string Message { get; }
    internal LifecycleEvent(string modId, string phase, string message)
    {
        ModId = modId; Phase = phase; Message = message;
    }
}

public sealed class SimulationReport
{
    public bool Succeeded { get; }
    public IReadOnlyList<LifecycleEvent> Events { get; }
    public IReadOnlyList<string> Errors { get; }
    // A simulation can never grant runtime authority.
    public bool RuntimeEnabled => false;
    internal SimulationReport(IEnumerable<LifecycleEvent> events, IEnumerable<string> errors)
    {
        Events = Array.AsReadOnly(events.ToArray());
        Errors = Array.AsReadOnly(errors.ToArray());
        Succeeded = Errors.Count == 0;
    }
}

/// <summary>
/// In-process exercise of preconstructed, trusted examples only. Never loads a DLL or a game.
/// Always attempts reverse-order cleanup, including the plugin that failed during startup.
/// </summary>
public static class LifecycleSimulator
{
    public static SimulationReport Run(LoadPlan plan, IReadOnlyDictionary<string, IModPlugin> plugins,
        IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>? settings = null,
        IReadOnlyList<SceneObservation>? sceneObservations = null)
    {
        if (plan is null) throw new ArgumentNullException(nameof(plan));
        if (plugins is null) throw new ArgumentNullException(nameof(plugins));
        var events = new List<LifecycleEvent>();
        var errors = new List<string>();
        if (!plan.IsValid)
            return new SimulationReport(events, new[] { "Invalid load plan; no plugins invoked." });

        // Bind every planned ID to exactly one supplied instance before any lifecycle call.
        var selected = new Dictionary<string, IModPlugin>(StringComparer.Ordinal);
        foreach (var pair in plugins)
        {
            if (pair.Value is null || !selected.TryAdd(pair.Key, pair.Value))
                errors.Add("Invalid plugin instance registration.");
        }
        if (selected.Count != plan.Order.Count ||
            plan.Order.Any(id => !selected.ContainsKey(id)))
            errors.Add("Supplied plugin IDs do not exactly match the planned IDs.");
        var instances = new List<IModPlugin>();
        foreach (var plugin in selected.Values)
        {
            if (instances.Any(x => ReferenceEquals(x, plugin)))
                errors.Add("A plugin object is registered under more than one ID.");
            instances.Add(plugin);
        }
        if (errors.Count > 0) return new SimulationReport(events, errors);

        if (sceneObservations is not null && (sceneObservations.Count is < 1 or > 16))
            return new SimulationReport(events, new[] { "Invalid scene observation sequence; no plugins invoked." });
        SceneObservation[]? observations = sceneObservations?.ToArray();
        if (observations is not null && (observations.Length is < 1 or > 16 ||
            observations.Where((value, index) => value is null || value.Sequence != index + 1).Any()))
            return new SimulationReport(events, new[] { "Invalid scene observation sequence; no plugins invoked." });
        var dispatcher = observations is null ? null : new SceneObservationDispatcher(plan.Order);
        var attempted = new List<string>();
        var contexts = new List<Context>();
        try
        {
            foreach (var id in plan.Order)
            {
                attempted.Add(id);
                events.Add(new LifecycleEvent(id, "initialize", "begin"));
                try
                {
                    var values = settings is not null && settings.TryGetValue(id, out var supplied) ? supplied : null;
                    Context context = dispatcher is null ? new Context(id, events, values) :
                        new SceneContext(id, events, values, dispatcher);
                    contexts.Add(context);
                    selected[id].Initialize(context);
                    events.Add(new LifecycleEvent(id, "initialize", "complete"));
                }
                catch (Exception e)
                {
                    errors.Add($"{id}: Initialize failed ({e.GetType().Name}).");
                    break;
                }
                events.Add(new LifecycleEvent(id, "start", "begin"));
                try
                {
                    selected[id].Start();
                    events.Add(new LifecycleEvent(id, "start", "complete"));
                }
                catch (Exception e)
                {
                    errors.Add($"{id}: Start failed ({e.GetType().Name}).");
                    break;
                }
            }
            if (errors.Count == 0 && dispatcher is not null && observations is not null)
                dispatcher.Dispatch(observations, events, errors);
        }
        finally
        {
            dispatcher?.Freeze();
            for (var i = attempted.Count - 1; i >= 0; i--)
            {
                var id = attempted[i];
                events.Add(new LifecycleEvent(id, "stop", "begin"));
                try
                {
                    selected[id].Stop();
                    events.Add(new LifecycleEvent(id, "stop", "complete"));
                }
                catch (Exception e)
                {
                    errors.Add($"{id}: Stop failed ({e.GetType().Name}).");
                }
            }
            dispatcher?.Close();
            foreach (var context in contexts) context.Close();
        }
        return new SimulationReport(events, errors);
    }

    private class Context : IModConfigurationContext
    {
        private readonly List<LifecycleEvent> _events;
        private int _logCount;
        private readonly int _owner = Environment.CurrentManagedThreadId;
        private bool _closed;
        public void Close() => _closed = true;
        public string ModId { get; }
        public string ApiVersion => SdkInfo.ApiVersion;
        private readonly IReadOnlyDictionary<string, string> _settings;
        public Context(string id, List<LifecycleEvent> events, IReadOnlyDictionary<string, string>? values)
        {
            ModId = id;
            _events = events;
            _settings = values is null ? new Dictionary<string, string>(StringComparer.Ordinal) :
                values.ToDictionary(x => x.Key, x => x.Value, StringComparer.Ordinal);
        }
        public bool TryGetSetting(string key, out string? value) => _settings.TryGetValue(key, out value);

        public void Log(ModLogLevel level, string message)
        {
            // Limit synchronous context logging; log data is not interpreted as a command.
            if (_closed || Environment.CurrentManagedThreadId != _owner || _logCount >= 100) return;
            _logCount++;
            var text = message ?? "";
            if (text.Length > 512) text = text.Substring(0, 512);
            _events.Add(new LifecycleEvent(ModId, "log:" + level, text));
        }
    }
    private sealed class SceneContext : Context, IModSceneContext
    {
        private readonly SceneObservationDispatcher dispatcher;
        public SceneContext(string id, List<LifecycleEvent> events, IReadOnlyDictionary<string, string>? values,
            SceneObservationDispatcher dispatcher) : base(id, events, values) => this.dispatcher = dispatcher;
        public IDisposable SubscribeSceneObserved(Action<SceneObservation> handler) => dispatcher.Subscribe(ModId, handler);
    }

}
