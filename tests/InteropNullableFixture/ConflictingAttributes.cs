// Synthetic metadata fixture, not a game/Unity DLL. Deliberately lacks the
// constructors the managed compiler needs for its own nullable annotations.
namespace System.Runtime.CompilerServices;

public sealed class NullableAttribute : Attribute { }
public sealed class NullableContextAttribute : Attribute { }
