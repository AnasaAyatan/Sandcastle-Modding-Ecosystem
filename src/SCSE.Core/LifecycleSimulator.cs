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
        IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>? settings = null)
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

        var attempted = new List<string>();
        try
        {
            foreach (var id in plan.Order)
            {
                attempted.Add(id);
                events.Add(new LifecycleEvent(id, "initialize", "begin"));
                try
                {
                    selected[id].Initialize(new Context(id, events, settings is not null && settings.TryGetValue(id, out var values) ? values : null));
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
        }
        finally
        {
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
        }
        return new SimulationReport(events, errors);
    }

    private sealed class Context : IModConfigurationContext
    {
        private readonly List<LifecycleEvent> _events;
        private int _logCount;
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
            if (_logCount >= 100) return;
            _logCount++;
            var text = message ?? "";
            if (text.Length > 512) text = text.Substring(0, 512);
            _events.Add(new LifecycleEvent(ModId, "log:" + level, text));
        }
    }
}
