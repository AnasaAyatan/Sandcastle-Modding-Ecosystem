namespace Sandcastle.Mods.Core;

public sealed class Dependency
{
    public string Id { get; set; } = "";
    public string Version { get; set; } = "";
}

// Version 1 is deliberately data-only. No assembly loading or game access.
public sealed class ModManifest
{
    public int SchemaVersion { get; set; }
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Version { get; set; } = "";
    public string ApiVersion { get; set; } = "";
    public string[] GameBuilds { get; set; } = Array.Empty<string>();
    public Dependency[] Dependencies { get; set; } = Array.Empty<Dependency>();
    public string[] Conflicts { get; set; } = Array.Empty<string>();
}

public sealed class LoadPlan
{
    public IReadOnlyList<string> Order { get; }
    public IReadOnlyList<string> Errors { get; }
    public bool IsValid => Errors.Count == 0;

    internal LoadPlan(IEnumerable<string> order, IEnumerable<string> errors)
    {
        Order = Array.AsReadOnly(order.ToArray());
        Errors = Array.AsReadOnly(errors.ToArray());
    }
}
