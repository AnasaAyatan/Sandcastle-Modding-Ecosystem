namespace Sandcastle.Mods.Sdk;

/// <summary>One update on the Unity thread. Elapsed time is wall time, independent of game speed.</summary>
public readonly struct FrameUpdate
{
    public long Sequence { get; }
    public TimeSpan Elapsed { get; }
    public FrameUpdate(long sequence, TimeSpan elapsed)
    {
        if (sequence < 1 || elapsed < TimeSpan.Zero) throw new ArgumentOutOfRangeException();
        Sequence = sequence;
        Elapsed = elapsed;
    }
}

/// <summary>Optional host capability. Subscribe at startup and keep callbacks short and synchronous.</summary>
public interface IModFrameContext : IModContext
{
    IDisposable SubscribeFrame(Action<FrameUpdate> handler);
}
