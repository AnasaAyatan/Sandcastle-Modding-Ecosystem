using Sandcastle.Mods.Sdk;

namespace Sandcastle.Mods.Example.Managed;

// Original, trusted developer fixtures. No Unity/game dependencies or I/O.
public sealed class CorePlugin : IModPlugin
{
    private IModContext? context;
    public void Initialize(IModContext value)
    {
        context = value;
        if (value is IModConfigurationContext configuration &&
            configuration.TryGetSetting("greeting", out var greeting))
            value.Log(ModLogLevel.Information, "Configured greeting: " + greeting);
    }
    public void Start() => context?.Log(ModLogLevel.Information, "Managed core started.");
    public void Stop() => context?.Log(ModLogLevel.Information, "Managed core stopped.");
}

public sealed class ExtensionPlugin : IModPlugin
{
    private IModContext? context;
    public void Initialize(IModContext value) => context = value;
    public void Start() => context?.Log(ModLogLevel.Information, "Managed extension started.");
    public void Stop() => context?.Log(ModLogLevel.Information, "Managed extension stopped.");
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
