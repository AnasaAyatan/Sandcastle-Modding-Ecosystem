extern alias UnityInterop;

namespace Sandcastle.Mods.Tests;

// Build-only regression: verify the alias resolves the simulated conflicting
// attribute while nullable annotations on ordinary CLR types still compile.
public sealed class NullableConsumer
{
    public Type GeneratedAttributeType => typeof(UnityInterop::System.Runtime.CompilerServices.NullableAttribute);
    public string? OptionalText { get; set; }
    public string TextOrFallback(string? text) => text ?? "fallback";
    public string?[]? OptionalItems { get; set; }
}
