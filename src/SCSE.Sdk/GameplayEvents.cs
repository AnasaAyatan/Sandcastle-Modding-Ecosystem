using System.Numerics;

namespace Sandcastle.Mods.Sdk;

/// <summary>Read-only values sampled on the game thread. A missing controls object
/// leaves the interaction, item and cursor fields empty.</summary>
public sealed class GameplaySnapshot
{
    public string Phase { get; }
    public bool IsPaused { get; }
    public string? ActiveItemType { get; }
    public string? ActionPhase { get; }
    public string? DragPhase { get; }
    public Vector3? CursorPosition { get; }

    public GameplaySnapshot(string phase, bool isPaused, string? activeItemType,
        string? actionPhase, string? dragPhase, Vector3? cursorPosition)
    {
        Phase = phase;
        IsPaused = isPaused;
        ActiveItemType = activeItemType;
        ActionPhase = actionPhase;
        DragPhase = dragPhase;
        CursorPosition = cursorPosition;
    }
}

/// <summary>Optional, sampled game state. Register during Initialize or Start.
/// A subscription receives the first reading and changes while the session runs.</summary>
public interface IModGameplayContext : IModContext
{
    IDisposable SubscribeGameplay(Action<GameplaySnapshot> handler);
}
