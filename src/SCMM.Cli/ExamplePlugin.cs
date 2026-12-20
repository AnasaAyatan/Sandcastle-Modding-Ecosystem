using Sandcastle.Mods.Sdk;

namespace Sandcastle.Mods.Cli;

// Built-in demonstration only; never scans or loads any external executable.
internal sealed class ExamplePlugin : IModPlugin
{
    private IModContext? _context;
    public void Initialize(IModContext context)
    {
        _context = context;
        context.Log(ModLogLevel.Information, "Initialized offline example.");
    }
    public void Start() => _context?.Log(ModLogLevel.Information, "Started offline example.");
    public void Stop()
    {
        _context?.Log(ModLogLevel.Information, "Stopped offline example.");
        _context = null;
    }
}
