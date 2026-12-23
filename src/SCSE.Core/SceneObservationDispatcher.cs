using Sandcastle.Mods.Sdk;

namespace Sandcastle.Mods.Core;

/// <summary>One bounded synchronous dispatch session, no Unity references.
/// Subscriber errors abort dispatch and the owner performs reverse cleanup.</summary>
internal sealed class SceneObservationDispatcher
{
    private const int MaxSubscriptions = 8;
    private const int MaxGlobalSubscriptions = 256;
    private readonly int owner = Environment.CurrentManagedThreadId;
    private readonly List<Subscription> subscriptions = new();
    private readonly Dictionary<string, int> counts = new(StringComparer.Ordinal);
    private bool frozen, closed;
    private readonly Dictionary<string, int> order;

    internal SceneObservationDispatcher(IReadOnlyList<string> plannedOrder)
    {
        order = plannedOrder.Select((id, index) => (Id: id, Index: index))
            .ToDictionary(item => item.Id, item => item.Index, StringComparer.Ordinal);
    }

    private void RequireOwner()
    {
        if (Environment.CurrentManagedThreadId != owner)
            throw new InvalidOperationException("Scene subscriptions and dispatch require the owning thread.");
    }

    internal IDisposable Subscribe(string id, Action<SceneObservation> handler)
    {
        RequireOwner();
        if (closed || frozen) throw new InvalidOperationException("Scene registration has closed.");
        if (handler is null) throw new ArgumentNullException(nameof(handler));
        counts.TryGetValue(id, out int count);
        if (count >= MaxSubscriptions || subscriptions.Count >= MaxGlobalSubscriptions)
            throw new InvalidOperationException("Scene subscription limit reached.");
        counts[id] = count + 1;
        var entry = new Subscription(this, id, handler);
        subscriptions.Add(entry);
        return entry;
    }

    internal void Dispatch(IReadOnlyList<SceneObservation> observations, List<LifecycleEvent> events, List<string> errors)
    {
        RequireOwner();
        if (closed || frozen) throw new InvalidOperationException("Scene dispatch already completed.");
        frozen = true;
        foreach (var observation in observations)
        {
            foreach (var item in subscriptions.OrderBy(item => order[item.Id]))
            {
                var handler = item.Handler;
                if (handler is null) continue;
                string sequence = observation.Sequence.ToString(System.Globalization.CultureInfo.InvariantCulture);
                events.Add(new LifecycleEvent(item.Id, "scene-observed", "begin:" + sequence));
                try
                {
                    handler(observation);
                    events.Add(new LifecycleEvent(item.Id, "scene-observed", "complete:" + sequence));
                }
                catch (Exception error)
                {
                    errors.Add($"{item.Id}: Scene observation handler failed ({error.GetType().Name}).");
                    return;
                }
            }
        }
    }

    internal void Freeze()
    {
        RequireOwner();
        frozen = true;
    }

    internal void Close()
    {
        RequireOwner();
        closed = true;
        foreach (var item in subscriptions) item.Release();
        subscriptions.Clear();
        counts.Clear();
    }

    private sealed class Subscription : IDisposable
    {
        private readonly SceneObservationDispatcher owner;
        internal string Id { get; }
        internal Action<SceneObservation>? Handler { get; private set; }
        internal Subscription(SceneObservationDispatcher owner, string id, Action<SceneObservation> handler)
        { this.owner = owner; Id = id; Handler = handler; }
        public void Dispose() { owner.RequireOwner(); Release(); }
        internal void Release() => Handler = null;
    }
}
