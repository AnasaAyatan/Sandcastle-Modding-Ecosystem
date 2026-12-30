using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Collections.Immutable;

// Compare only the dependencies of our own adapters. Never load either DLL.
static SortedSet<string> ReadCalls(string path)
{
    using var stream = File.OpenRead(path);
    using var pe = new PEReader(stream);
    var md = pe.GetMetadataReader();
    var calls = new SortedSet<string>(StringComparer.Ordinal);
    var names = new TypeNames();
    foreach (var h in md.MemberReferences)
    {
        var m = md.GetMemberReference(h);
        if (m.Parent.Kind != HandleKind.TypeReference) continue;
        var t = md.GetTypeReference((TypeReferenceHandle)m.Parent);
        if (!md.GetString(t.Namespace).StartsWith("UnityEngine", StringComparison.Ordinal)) continue;
        var qualified = names.GetTypeFromReference(md,(TypeReferenceHandle)m.Parent,0) + "." + md.GetString(m.Name);
        if (m.GetKind() == MemberReferenceKind.Field)
            calls.Add(qualified + " : " + m.DecodeFieldSignature(names,0));
        else
        {
            var sig = m.DecodeMethodSignature(names,0);
            calls.Add(qualified + "(" + string.Join(",",sig.ParameterTypes) + ") " +
                sig.ReturnType + (sig.Header.IsInstance ? " instance" : " static"));
        }
    }
    if (calls.Count < 20) throw new InvalidDataException("Expected the in-game adapter.");
    return calls;
}
var known = ReadCalls(args[0]);
var current = ReadCalls(args[1]);
foreach (var s in known.Except(current)) Console.WriteLine("Previous: " + s);
foreach (var s in current.Except(known)) Console.WriteLine("Unverified: " + s);
if (!current.IsSubsetOf(known)) throw new InvalidDataException("Unknown Unity references.");
Console.WriteLine($"Checked {current.Count} adapter references against the previous release.");

sealed class TypeNames : ISignatureTypeProvider<string,int>
{
    public string GetTypeFromReference(MetadataReader md, TypeReferenceHandle handle, byte kind)
    {
        var t = md.GetTypeReference(handle);
        var a = md.GetAssemblyReference((AssemblyReferenceHandle)t.ResolutionScope);
        return $"[{md.GetString(a.Name)}/{a.Version}/{kind}]{md.GetString(t.Namespace)}.{md.GetString(t.Name)}";
    }
    public string GetPrimitiveType(PrimitiveTypeCode code) => code.ToString();
    public string GetByReferenceType(string type) => type + "&";
    public string GetSZArrayType(string type) => type + "[]";
    public string GetGenericMethodParameter(int c,int i) => "!!"+i;
    public string GetGenericTypeParameter(int c,int i) => "!"+i;
    public string GetArrayType(string t,ArrayShape s) => throw new NotSupportedException();
    public string GetFunctionPointerType(MethodSignature<string> s) => throw new NotSupportedException();
    public string GetGenericInstantiation(string t,ImmutableArray<string> a) => throw new NotSupportedException();
    public string GetModifiedType(string m,string t,bool required) => throw new NotSupportedException();
    public string GetPinnedType(string t) => throw new NotSupportedException();
    public string GetPointerType(string t) => throw new NotSupportedException();
    public string GetTypeFromDefinition(MetadataReader m,TypeDefinitionHandle h,byte k) => throw new NotSupportedException();
    public string GetTypeFromSpecification(MetadataReader m,int c,TypeSpecificationHandle h,byte k) => throw new NotSupportedException();
}
