using Sandcastle.Mods.Sdk;

namespace Sandcastle.Mods.Example.Managed;

// Original, trusted developer fixtures. No Unity/game dependencies or I/O.
public sealed class CorePlugin : IModPlugin
{
    private IModContext? context;
    private IDisposable? sceneSubscription;
    public void Initialize(IModContext value)
    {
        context = value;
        if (value is IModSceneContext scene)
            sceneSubscription = scene.SubscribeSceneObserved(o => value.Log(ModLogLevel.Information, "Core observed scene: " + o.SceneName));
        if (value is IModConfigurationContext configuration &&
            configuration.TryGetSetting("greeting", out var greeting))
            value.Log(ModLogLevel.Information, "Configured greeting: " + greeting);
    }
    public void Start() => context?.Log(ModLogLevel.Information, "Managed core started.");
    public void Stop()
    {
        sceneSubscription?.Dispose();
        context?.Log(ModLogLevel.Information, "Managed core stopped.");
    }
}

public sealed class ExtensionPlugin : IModPlugin
{
    private IModContext? context;
    private IDisposable? sceneSubscription;
    private IDisposable? frameSubscription;
    private IDisposable? gameplaySubscription;
    private string? previousItem;
    public void Initialize(IModContext value)
    {
        context = value;
        if (value is IModGameplayContext gameplay)
            gameplaySubscription = gameplay.SubscribeGameplay(snapshot =>
            {
                string item = snapshot.ActiveItemType ?? "none";
                if (item == previousItem) return;
                previousItem = item;
                value.Log(ModLogLevel.Information, "Active item: " + item);
            });
        if (value is IModFrameContext frames)
            frameSubscription = frames.SubscribeFrame(frame =>
            {
                if (frame.Sequence == 1) value.Log(ModLogLevel.Information, "Extension received first update.");
            });
        if (value is IModSceneContext scene)
            sceneSubscription = scene.SubscribeSceneObserved(o => value.Log(ModLogLevel.Information, "Extension observed scene: " + o.SceneName));
    }
    public void Start() => context?.Log(ModLogLevel.Information, "Managed extension started.");
    public void Stop()
    {
        sceneSubscription?.Dispose();
        gameplaySubscription?.Dispose();
        frameSubscription?.Dispose();
        context?.Log(ModLogLevel.Information, "Managed extension stopped.");
    }
}

// Regression fixtures; not distributed as active example packages.
public sealed class FailingPlugin : IModPlugin
{
    private IModContext? context;
    public void Initialize(IModContext value) => context = value;
    public void Start() => throw new InvalidOperationException("Expected sample failure.");
    public void Stop() => context?.Log(ModLogLevel.Information, "Failed extension cleaned up.");
}
public sealed class NotAPlugin { }

public sealed class ThrowingConstructor : IModPlugin
{
    public ThrowingConstructor() => throw new InvalidOperationException("Expected constructor failure.");
    public void Initialize(IModContext value) { }
    public void Start() { }
    public void Stop() { }
}
