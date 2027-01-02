using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Runtime.InteropServices;
using System.Runtime.Loader;
using System.Security.Cryptography;
using Sandcastle.Mods.Core;
using Sandcastle.Mods.Sdk;

namespace Sandcastle.Mods.ManagedHost;

public sealed record ManagedAssemblyInfo(string Name, string EntryType, string Sha256, string[] References);
public sealed record ManagedCode(string Id, string EntryType, byte[] Bytes, IReadOnlyDictionary<string, string> Settings);

/// <summary>Developer-only managed code exercise. This is not a sandbox or
/// a live game adapter; approved code executes with the CLI's OS permissions.</summary>
public static class ManagedPlugins
{
    public const int MaxAssemblyBytes = 4 * 1024 * 1024;
    public const int MaxPlugins = 32;
    private static readonly Assembly Sdk = typeof(IModPlugin).Assembly;
    private static readonly AssemblyName SdkName = Sdk.GetName();
    private static readonly HashSet<string> FrameworkNames = FrameworkAssemblies();

    private static HashSet<string> FrameworkAssemblies()
    {
        var runtime = Path.TrimEndingDirectorySeparator(RuntimeEnvironment.GetRuntimeDirectory());
        var paths = (AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") as string ?? "")
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries);
        return paths.Where(p => string.Equals(Path.GetDirectoryName(p), runtime, StringComparison.OrdinalIgnoreCase))
            .Select(p => Path.GetFileNameWithoutExtension(p)).ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    private static bool SdkIdentity(AssemblyName name) =>
        string.Equals(name.Name, SdkName.Name, StringComparison.Ordinal) &&
        name.Version == SdkName.Version &&
        (name.GetPublicKeyToken() ?? Array.Empty<byte>()).SequenceEqual(SdkName.GetPublicKeyToken() ?? Array.Empty<byte>()) &&
        string.IsNullOrEmpty(name.CultureName);

    // Inspect PE metadata without loading the assembly or invoking any code.
    public static ManagedAssemblyInfo Inspect(byte[] bytes, string entryType)
    {
        if (bytes.Length == 0 || bytes.Length > MaxAssemblyBytes)
            throw new InvalidDataException("Managed assembly size exceeds limits.");
        using var stream = new MemoryStream(bytes, writable: false);
        using var pe = new PEReader(stream);
        var cor = pe.PEHeaders.CorHeader;
        if (!pe.HasMetadata || cor is null || !cor.Flags.HasFlag(CorFlags.ILOnly) ||
            (cor.Flags & (CorFlags.Requires32Bit | CorFlags.NativeEntryPoint)) != 0 ||
            cor.ManagedNativeHeaderDirectory.Size != 0)
            throw new InvalidDataException("Expected a portable managed IL assembly.");
        var md = pe.GetMetadataReader();
        if (!md.IsAssembly || md.AssemblyFiles.Count != 0 || md.GetTableRowCount(TableIndex.ModuleRef) != 0)
            throw new InvalidDataException("Multi-module or native module-dependent assemblies are unsupported.");
        var def = md.GetAssemblyDefinition();
        string name = md.GetString(def.Name);
        if (string.IsNullOrWhiteSpace(name) || name.Length > 128 ||
            string.Equals(name, SdkName.Name, StringComparison.OrdinalIgnoreCase) || FrameworkNames.Contains(name))
            throw new InvalidDataException("Reserved or invalid managed assembly name.");
        var references = new List<string>();
        bool sdk = false;
        foreach (var handle in md.AssemblyReferences)
        {
            var r = md.GetAssemblyReference(handle);
            string n = md.GetString(r.Name);
            if (string.Equals(n, SdkName.Name, StringComparison.Ordinal))
            {
                if (r.Version != SdkName.Version || (!r.Culture.IsNil && md.GetString(r.Culture).Length != 0) ||
                    (!r.PublicKeyOrToken.IsNil && md.GetBlobBytes(r.PublicKeyOrToken).Length != 0))
                    throw new InvalidDataException("Managed plugin SDK identity mismatch; rebuild against this SDK.");
                sdk = true;
            }
            else if (!FrameworkNames.Contains(n))
                throw new InvalidDataException("Unsupported assembly reference: " + n);
            if (references.Contains(n, StringComparer.OrdinalIgnoreCase))
                throw new InvalidDataException("Duplicate assembly reference.");
            references.Add(n);
        }
        if (!sdk) throw new InvalidDataException("Managed assembly must reference SCSE.Sdk.");
        foreach (var handle in md.MethodDefinitions)
        {
            var m = md.GetMethodDefinition(handle);
            if ((m.Attributes & MethodAttributes.PinvokeImpl) != 0)
                throw new InvalidDataException("P/Invoke is unsupported by this exercise format.");
        }
        int matches = 0;
        foreach (var handle in md.TypeDefinitions)
        {
            var type = md.GetTypeDefinition(handle);
            string simple = md.GetString(type.Name), ns = md.GetString(type.Namespace);
            if (simple == "<Module>" && type.GetMethods().Any(m => md.GetString(md.GetMethodDefinition(m).Name) == ".cctor"))
                throw new InvalidDataException("Module initializers are unsupported.");
            if (ns + "." + simple != entryType) continue;
            matches++;
            if ((type.Attributes & TypeAttributes.VisibilityMask) != TypeAttributes.Public ||
                (type.Attributes & (TypeAttributes.Abstract | TypeAttributes.Interface)) != 0 ||
                type.GetGenericParameters().Count != 0)
                throw new InvalidDataException("Entry must be a public, concrete, non-generic top-level type.");
            bool implements = type.GetInterfaceImplementations().Any(i =>
            {
                var iface = md.GetInterfaceImplementation(i).Interface;
                if (iface.Kind != HandleKind.TypeReference) return false;
                var r = md.GetTypeReference((TypeReferenceHandle)iface);
                return md.GetString(r.Namespace) == typeof(IModPlugin).Namespace &&
                    md.GetString(r.Name) == nameof(IModPlugin) && r.ResolutionScope.Kind == HandleKind.AssemblyReference &&
                    md.GetString(md.GetAssemblyReference((AssemblyReferenceHandle)r.ResolutionScope).Name) == SdkName.Name;
            });
            bool ctor = type.GetMethods().Any(m =>
            {
                var method = md.GetMethodDefinition(m);
                if (md.GetString(method.Name) != ".ctor" ||
                    (method.Attributes & MethodAttributes.MemberAccessMask) != MethodAttributes.Public ||
                    (method.Attributes & MethodAttributes.Static) != 0) return false;
                var signature = md.GetBlobReader(method.Signature);
                var header = signature.ReadSignatureHeader();
                return !header.IsGeneric && signature.ReadCompressedInteger() == 0;
            });
            if (!implements || !ctor)
                throw new InvalidDataException("Entry must directly implement IModPlugin and declare a public parameterless constructor.");
        }
        if (matches != 1) throw new InvalidDataException("Declared managed entry type is not uniquely present.");
        return new(name, entryType, Convert.ToHexString(SHA256.HashData(bytes)), references.OrderBy(x => x, StringComparer.Ordinal).ToArray());
    }

    private sealed class PluginContext : AssemblyLoadContext
    {
        public PluginContext() : base(isCollectible: true) { }

        protected override Assembly? Load(AssemblyName name)
        {
            if (SdkIdentity(name)) return Sdk;
            if (name.Name is { } n && FrameworkNames.Contains(n))
                return Default.LoadFromAssemblyName(name);
            throw new FileNotFoundException("Unsupported plugin assembly reference.", name.Name);
        }

        protected override IntPtr LoadUnmanagedDll(string unmanagedDllName) =>
            throw new DllNotFoundException("Native libraries are unsupported by the managed exercise format.");
    }

    /// <summary>Retains approved SDK plugins until Stop or owner-thread disposal.</summary>
    public sealed class RuntimeSession : IDisposable
    {
        private readonly List<PluginContext> contexts;
        private readonly PersistentLifecycle lifecycle;
        private bool disposed;
        internal RuntimeSession(PersistentLifecycle lifecycle, List<AssemblyLoadContext> contexts)
        {
            this.lifecycle = lifecycle;
            this.contexts = contexts.Cast<PluginContext>().ToList();
        }
        public bool Running => !disposed && lifecycle.Running;
        public int Count => Running ? lifecycle.Count : 0;
        public bool WantsGameplay => lifecycle.WantsGameplay;
        public void ObserveGameplay(GameplaySnapshot snapshot) => lifecycle.ObserveGameplay(snapshot);
        public void ObserveGameplayUnavailable() => lifecycle.ObserveGameplayUnavailable();
        public void Frame(TimeSpan elapsed) => lifecycle.Frame(elapsed);
        public void Observe(int handle, string name) => lifecycle.Observe(handle, name, SceneObservationOrigin.UnityGui);
        public void Dispose()
        {
            if (disposed) return;
            lifecycle.Dispose();
            disposed = true;
            foreach (var context in contexts) context.Unload();
            contexts.Clear();
        }
    }

    public static RuntimeSession Start(LoadPlan plan, IReadOnlyList<ManagedCode> code, Action<string,string,string> log)
    {
        if (!plan.IsValid || code.Count is < 1 or > MaxPlugins ||
            !plan.Order.SequenceEqual(code.Select(p=>p.Id),StringComparer.Ordinal) ||
            code.Any(c=>c.Bytes.Length is <= 0 or > MaxAssemblyBytes) ||
            code.Sum(c=>(long)c.Bytes.Length)>32*1024*1024)
            throw new InvalidDataException("Invalid managed runtime plan.");
        var copies=code.Select(c=>c with { Bytes=(byte[])c.Bytes.Clone(),
            Settings=c.Settings.ToDictionary(p=>p.Key,p=>p.Value,StringComparer.Ordinal) }).ToArray();
        foreach(var c in copies) _=Inspect(c.Bytes,c.EntryType);
        var contexts=new List<AssemblyLoadContext>();
        var plugins=new Dictionary<string,IModPlugin>(StringComparer.Ordinal);
        var types=new List<Type>();
        try
        {
            foreach(var c in copies)
            {
                var context=new PluginContext(); contexts.Add(context);
                using var stream=new MemoryStream(c.Bytes,false);
                var type=context.LoadFromStream(stream).GetType(c.EntryType,true,false)!;
                if(!typeof(IModPlugin).IsAssignableFrom(type) || !type.IsPublic || type.IsAbstract ||
                    type.ContainsGenericParameters || type.GetConstructor(Type.EmptyTypes) is null)
                    throw new InvalidDataException("Invalid runtime entry type.");
                types.Add(type);
            }
            for(int i=0;i<copies.Length;i++)
                plugins.Add(copies[i].Id,(IModPlugin)(Activator.CreateInstance(types[i]) ??
                    throw new InvalidDataException("Runtime plugin construction failed.")));
            var lifecycle=PersistentLifecycle.Start(plan,plugins,copies.ToDictionary(c=>c.Id,c=>c.Settings,StringComparer.Ordinal),log);
            return new RuntimeSession(lifecycle,contexts);
        }
        catch
        {
            plugins.Clear(); types.Clear();
            foreach(var context in contexts) context.Unload();
            throw;
        }
    }

    public static SimulationReport Exercise(LoadPlan plan, IReadOnlyList<ManagedCode> code,
        IReadOnlyList<SceneObservation>? sceneObservations = null)
    {
        if (!plan.IsValid || code.Count is < 1 or > MaxPlugins ||
            !plan.Order.SequenceEqual(code.Select(p => p.Id), StringComparer.Ordinal))
            throw new InvalidDataException("Managed inputs do not exactly match a valid ordered plan.");

        if (sceneObservations is not null && ((sceneObservations.Count is < 1 or > 16) ||
            sceneObservations.Where((value, index) => value is null || value.Sequence != index + 1).Any()))
            throw new InvalidDataException("Invalid scene observation sequence.");
        if (code.Any(c => c.Bytes.Length is <= 0 or > MaxAssemblyBytes) ||
            code.Sum(c => (long)c.Bytes.Length) > 32 * 1024 * 1024)
            throw new InvalidDataException("Managed assembly set exceeds limits.");
        // Clone buffers before validation so the bytes inspected are the bytes loaded.
        var copies = code.Select(c => c with { Bytes = (byte[])c.Bytes.Clone(),
            Settings = new System.Collections.ObjectModel.ReadOnlyDictionary<string, string>(
                c.Settings.ToDictionary(k => k.Key, v => v.Value, StringComparer.Ordinal)) }).ToArray();
        foreach (var c in copies) _ = Inspect(c.Bytes, c.EntryType);
        var contexts = new List<PluginContext>();
        var types = new List<Type>();
        var plugins = new Dictionary<string, IModPlugin>(StringComparer.Ordinal);
        try
        {
            // Resolve all entries before constructing any plugin.
            foreach (var c in copies)
            {
                var context = new PluginContext();
                contexts.Add(context);
                using var stream = new MemoryStream(c.Bytes, writable: false);
                var assembly = context.LoadFromStream(stream);
                var type = assembly.GetType(c.EntryType, throwOnError: true, ignoreCase: false)!;
                if (!typeof(IModPlugin).IsAssignableFrom(type) || !type.IsPublic || type.IsAbstract ||
                    type.ContainsGenericParameters || type.GetConstructor(Type.EmptyTypes) is null)
                    throw new InvalidDataException("Entry must implement IModPlugin and have a public parameterless constructor: " + c.Id);
                types.Add(type);
            }
            for (int i = 0; i < types.Count; i++)
            {
                try
                {
                    var plugin = (IModPlugin?)Activator.CreateInstance(types[i])
                        ?? throw new InvalidDataException("Plugin construction failed.");
                    plugins.Add(copies[i].Id, plugin);
                }
                catch (TargetInvocationException error)
                {
                    throw new InvalidDataException($"{copies[i].Id}: constructor failed ({error.InnerException?.GetType().Name ?? error.GetType().Name}); no lifecycle invoked.");
                }
            }
            return LifecycleSimulator.Run(plan, plugins, copies.ToDictionary(c => c.Id, c => c.Settings, StringComparer.Ordinal), sceneObservations);
        }
        finally
        {
            // Collectible contexts request unloading; arbitrary trusted plugin
            // threads/static roots can prevent collection. No guarantee of sandboxing.
            plugins.Clear();
            types.Clear();
            foreach (var context in contexts) context.Unload();
        }
    }
}
