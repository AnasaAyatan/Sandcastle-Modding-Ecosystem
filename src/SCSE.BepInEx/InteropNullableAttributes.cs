#if SCMM_UI_PREVIEW || SCMM_TEST_NULLABLE_SHIM
// The .NET C# compiler must emit CLR nullability metadata, not use wrapper
// attributes generated for the native IL2CPP runtime. These local definitions
// have the compiler-required CLR signatures. Only the optional UI build needs
// them; the ordinary diagnostic build uses the normal compiler defaults.
namespace System.Runtime.CompilerServices;

[AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct | AttributeTargets.Property |
    AttributeTargets.Event | AttributeTargets.Field | AttributeTargets.Parameter |
    AttributeTargets.ReturnValue | AttributeTargets.GenericParameter,
    AllowMultiple = false, Inherited = false)]
internal sealed class NullableAttribute : Attribute
{
    public readonly byte[] NullableFlags;
    public NullableAttribute(byte flag) => NullableFlags = new[] { flag };
    public NullableAttribute(byte[] flags) => NullableFlags = flags;
}

[AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct | AttributeTargets.Method |
    AttributeTargets.Interface | AttributeTargets.Delegate, AllowMultiple = false, Inherited = false)]
internal sealed class NullableContextAttribute : Attribute
{
    public readonly byte Flag;
    public NullableContextAttribute(byte flag) => Flag = flag;
}
#endif
