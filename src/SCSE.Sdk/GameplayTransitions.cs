namespace Sandcastle.Mods.Sdk;

/// <summary>Differences between sampled states, not confirmed game actions.</summary>
[Flags]
public enum GameplayChangeKind
{
    None = 0,
    Available = 1,
    Unavailable = 2,
    Phase = 4,
    Pause = 8,
    ActiveItem = 16,
    ActionPhase = 32,
    DragPhase = 64
}

/// <summary>Immutable sampled transition. Previous or Current is null at feed boundaries.</summary>
public sealed class GameplayTransition
{
    public GameplaySnapshot? Previous { get; }
    public GameplaySnapshot? Current { get; }
    public GameplayChangeKind Changes { get; }

    private GameplayTransition(GameplaySnapshot? previous, GameplaySnapshot? current, GameplayChangeKind changes)
    {
        Previous = previous;
        Current = current;
        Changes = changes;
    }

    /// <summary>Returns null for unchanged states or cursor-only motion. No action completion is inferred.</summary>
    public static GameplayTransition? Between(GameplaySnapshot? previous, GameplaySnapshot? current)
    {
        if (previous is null)
            return current is null ? null : new GameplayTransition(null, current, GameplayChangeKind.Available);
        if (current is null)
            return new GameplayTransition(previous, null, GameplayChangeKind.Unavailable);

        var changes = GameplayChangeKind.None;
        if (previous.Phase != current.Phase) changes |= GameplayChangeKind.Phase;
        if (previous.IsPaused != current.IsPaused) changes |= GameplayChangeKind.Pause;
        if (previous.ActiveItemType != current.ActiveItemType) changes |= GameplayChangeKind.ActiveItem;
        if (previous.ActionPhase != current.ActionPhase) changes |= GameplayChangeKind.ActionPhase;
        if (previous.DragPhase != current.DragPhase) changes |= GameplayChangeKind.DragPhase;
        return changes == GameplayChangeKind.None ? null : new GameplayTransition(previous, current, changes);
    }
}

/// <summary>Optional sampled gameplay transition feed. Register during Initialize or Start.</summary>
public interface IModInteractionContext : IModContext
{
    IDisposable SubscribeInteraction(Action<GameplayTransition> handler);
}
