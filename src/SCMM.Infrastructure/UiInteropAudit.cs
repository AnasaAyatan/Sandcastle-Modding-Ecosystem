using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using Sandcastle.Mods.Runtime;

namespace Sandcastle.Mods.Infrastructure;

public sealed record UiTypeObservation(string Type, bool Present, string[] PublicMethods, string[] MissingMethods);
public sealed record UiModuleObservation(string Module, bool Present, UiTypeObservation[] Types);
public sealed record MenuTypeObservation(string Type, bool Present, string[] BaseChain, string[] LifecycleMethods,
    int MatchingMethodCount, string[] UiFields, int MatchingFieldCount);
public sealed record MenuInteropReport(string Status, MenuTypeObservation[] Candidates, UiModuleObservation[] VisualApis)
{
    public bool RuntimeEnabled => false;
    public bool InstallAuthorized => false;
}
public sealed record UiInteropReport(string Status, UiModuleObservation[] Modules,
    string[] GameMenuCandidates, int GameMenuCandidateCount, bool GameAssemblyPresent)
{
    public bool RuntimeEnabled => false;
    public bool InstallAuthorized => false;
}

/// <summary>Private generated-interop metadata audit. Does not execute, resolve, load or copy assemblies.
/// Type/method names are hints for later testing, not evidence that a Unity call succeeds.</summary>
public static class UiInteropAudit
{
    private const long MaxAssemblyBytes = 128 * 1024 * 1024;
    private const int MaxTypes = 100_000;
    private const int MaxMethods = 500_000;
    private const int MaxCandidates = 60;
    private static readonly string[] MenuTargets = { "LayoutMainMenu", "MainMenuTools", "Game", "GameMenu" };
    private static readonly (string Module, (string Type, string[] Methods)[] Types)[] VisualTargets =
    {
        ("UnityEngine.CoreModule", new[] {
            ("UnityEngine.Texture2D", new[] {"get_whiteTexture"}),
            ("UnityEngine.Color", Array.Empty<string>()),
            ("UnityEngine.Matrix4x4", new[] {"TRS"}),
            ("UnityEngine.Vector3", Array.Empty<string>()),
            ("UnityEngine.Quaternion", new[] {"get_identity"})
        }),
        ("UnityEngine.IMGUIModule", new[] {
            ("UnityEngine.GUI", new[] {"DrawTexture","get_color","set_color","get_matrix","set_matrix","get_skin","get_depth","set_depth"}),
            ("UnityEngine.GUIStyle", new[] {"get_fontSize","set_fontSize","get_normal","set_alignment"}),
            ("UnityEngine.GUIUtility", new[] {"ScaleAroundPivot"})
        })
    };
    private static readonly (string Module, (string Type, string[] Methods)[] Types)[] Targets =
    {
        ("UnityEngine.CoreModule", new[] {
            ("UnityEngine.MonoBehaviour", Array.Empty<string>()),
            ("UnityEngine.GameObject", new[] {"AddComponent", "SetActive"}),
            ("UnityEngine.Object", new[] {"Destroy", "DontDestroyOnLoad"}),
            ("UnityEngine.Rect", Array.Empty<string>()),
            ("UnityEngine.Screen", new[] {"get_width","get_height"}),
            ("UnityEngine.SceneManagement.SceneManager", new[] {"GetActiveScene"}),
        }),
        ("UnityEngine.IMGUIModule", new[] {
            ("UnityEngine.GUI", new[] {"Button","Label","Box"}),
            ("UnityEngine.GUILayout", new[] {"Button","Label"}),
            ("UnityEngine.Event", new[] {"get_current","get_type","get_rawType","get_button","get_mousePosition","get_keyCode","Use"})
        }),
        ("UnityEngine.UIModule", new[] { ("UnityEngine.Canvas", Array.Empty<string>()) }),
        ("UnityEngine.UI", new[] {
            ("UnityEngine.UI.Button", Array.Empty<string>()),
            ("UnityEngine.UI.Text", Array.Empty<string>()),
            ("UnityEngine.UI.GraphicRaycaster", Array.Empty<string>()),
            ("UnityEngine.EventSystems.EventSystem", new[] {"get_current"})
        }),
        ("UnityEngine.UIElementsModule", new[] {
            ("UnityEngine.UIElements.UIDocument", new[] {"get_rootVisualElement"}),
            ("UnityEngine.UIElements.VisualElement", new[] {"Add","RemoveFromHierarchy"}),
            ("UnityEngine.UIElements.Button", Array.Empty<string>())
        }),
        ("UnityEngine.TextRenderingModule", new[] { ("UnityEngine.Font", Array.Empty<string>()) }),
        ("Unity.TextMeshPro", new[] { ("TMPro.TextMeshProUGUI", Array.Empty<string>()) }),
        ("UnityEngine.InputLegacyModule", new[] { ("UnityEngine.Input", new[] {"GetKeyDown"}) }),
        ("Unity.InputSystem", new[] { ("UnityEngine.InputSystem.Keyboard", new[] {"get_current"}) })
    };

    private static T ReadMetadata<T>(string path, string expectedName, Func<MetadataReader,T> inspect)
    {
        try
        {
            using var stream = DiagnosticStage.OpenRead(path, MaxAssemblyBytes);
            using var pe = new PEReader(stream);
            if (!pe.HasMetadata) throw new InvalidDataException("Expected managed PE metadata.");
            var reader = pe.GetMetadataReader();
            if (!reader.IsAssembly || reader.GetString(reader.GetAssemblyDefinition().Name) != expectedName ||
                reader.TypeDefinitions.Count > MaxTypes || reader.MethodDefinitions.Count > MaxMethods)
                throw new InvalidDataException("Unexpected interop assembly identity or metadata size.");
            return inspect(reader);
        }
        catch (BadImageFormatException e) { throw new InvalidDataException("Invalid managed interop metadata.", e); }
    }

    internal static bool IsPreviewAdapter(string path) => ReadMetadata(path, "SCSE.BepInEx", reader =>
        reader.TypeDefinitions.Any(h => TypeName(reader, reader.GetTypeDefinition(h)) ==
            "Sandcastle.Mods.BepInExAdapter.UiPreviewBehaviour"));

    internal static bool IsManagedPreviewAdapter(string path) => ReadMetadata(path, "SCSE.BepInEx", reader =>
    {
        bool bridge = reader.TypeDefinitions.Any(h => TypeName(reader, reader.GetTypeDefinition(h)) == ManagedPreviewContract.BridgeType);
        bool resource = reader.ManifestResources.Any(h => reader.GetString(reader.GetManifestResource(h).Name) == ManagedPreviewContract.ResourceName);
        if (bridge != resource) throw new InvalidDataException("Incomplete managed sample preview marker.");
        return bridge;
    });

    internal static bool IsReleaseRuntimeAdapter(string path) => ReadMetadata(path, "SCSE.BepInEx", reader =>
        reader.TypeDefinitions.Any(h => TypeName(reader, reader.GetTypeDefinition(h)) == RuntimeActivation.BridgeType));

    internal static bool IsScenePreviewAdapter(string path) => ReadMetadata(path, "SCSE.BepInEx", reader =>
        reader.TypeDefinitions.Any(h => TypeName(reader, reader.GetTypeDefinition(h)) == ScenePreviewContract.BridgeType));

    private static string TypeName(MetadataReader reader, TypeDefinition type)
    {
        var ns = reader.GetString(type.Namespace);
        var name = reader.GetString(type.Name);
        return ns.Length == 0 ? name : ns + "." + name;
    }

    internal static UiModuleObservation InspectModule(string root, string module, (string Type, string[] Methods)[] targets)
    {
        var path = Path.Combine(root, module + ".dll");
        if (!DiagnosticStage.Exists(path))
            return new(module, false, targets.Select(t => new UiTypeObservation(t.Type, false, Array.Empty<string>(), t.Methods)).ToArray());
        return ReadMetadata(path, module, reader =>
        {
            var results = new Dictionary<string, UiTypeObservation>(StringComparer.Ordinal);
            foreach (var handle in reader.TypeDefinitions)
            {
                var type = reader.GetTypeDefinition(handle);
                var name = TypeName(reader, type);
                var target = targets.SingleOrDefault(x => x.Type == name);
                if (target.Type is null) continue;
                // Count public method names, not overloads or callable IL2CPP entrypoints.
                var publicNames = type.GetMethods().Select(reader.GetMethodDefinition)
                    .Where(m => (m.Attributes & MethodAttributes.MemberAccessMask) == MethodAttributes.Public)
                    .Select(m => reader.GetString(m.Name)).ToHashSet(StringComparer.Ordinal);
                if (!results.TryAdd(name, new(name, true, target.Methods.Where(publicNames.Contains).ToArray(),
                    target.Methods.Where(m => !publicNames.Contains(m)).ToArray())))
                    throw new InvalidDataException("Duplicate selected interop type.");
            }
            return new UiModuleObservation(module, true, targets.Select(t => results.GetValueOrDefault(t.Type) ??
                new UiTypeObservation(t.Type, false, Array.Empty<string>(), t.Methods)).ToArray());
        });
    }

    // Names and signatures only; never reads method bodies or resolves assemblies.
    private static string ReferenceName(MetadataReader reader, TypeReference type)
    {
        var ns = reader.GetString(type.Namespace);
        var name = reader.GetString(type.Name);
        return ns.Length == 0 ? name : ns + "." + name;
    }

    private sealed class NameProvider : ISignatureTypeProvider<string, int>
    {
        public string GetArrayType(string elementType, ArrayShape shape) => elementType + "[" + new string(',', Math.Clamp(shape.Rank - 1, 0, 32)) + "]";
        public string GetByReferenceType(string elementType) => elementType + "&";
        public string GetFunctionPointerType(MethodSignature<string> signature) => "method-pointer";
        public string GetGenericInstantiation(string genericType, System.Collections.Immutable.ImmutableArray<string> typeArguments) =>
            genericType + "<" + string.Join(", ", typeArguments) + ">";
        public string GetGenericMethodParameter(int genericContext, int index) => "!!" + index;
        public string GetGenericTypeParameter(int genericContext, int index) => "!" + index;
        public string GetModifiedType(string modifier, string unmodifiedType, bool isRequired) => unmodifiedType;
        public string GetPinnedType(string elementType) => elementType;
        public string GetPointerType(string elementType) => elementType + "*";
        public string GetPrimitiveType(PrimitiveTypeCode typeCode) => typeCode.ToString();
        public string GetSZArrayType(string elementType) => elementType + "[]";
        public string GetTypeFromDefinition(MetadataReader reader, TypeDefinitionHandle handle, byte rawTypeKind) =>
            TypeName(reader, reader.GetTypeDefinition(handle));
        public string GetTypeFromReference(MetadataReader reader, TypeReferenceHandle handle, byte rawTypeKind) =>
            ReferenceName(reader, reader.GetTypeReference(handle));
        public string GetTypeFromSpecification(MetadataReader reader, int genericContext, TypeSpecificationHandle handle, byte rawTypeKind) =>
            genericContext < 16 ? reader.GetTypeSpecification(handle).DecodeSignature(this, genericContext + 1) : "(nested signature)";
    }

    private static string Safe(string value) => value.Length <= 320 && !value.Any(char.IsControl)
        ? value : "(long or non-printable metadata omitted)";

    internal static MenuTypeObservation[] InspectMenuTypes(string root, string module, string[] targets)
    {
        var path = Path.Combine(root, module + ".dll");
        if (!DiagnosticStage.Exists(path))
            return targets.Select(n => new MenuTypeObservation(n, false, Array.Empty<string>(), Array.Empty<string>(),
                0, Array.Empty<string>(), 0)).ToArray();
        return ReadMetadata(path, module, reader =>
        {
            var provider = new NameProvider();
            bool Relevant(string name) => new[] { "Awake", "Start", "OnEnable", "OnDisable", "OnDestroy", "Initialize", "Init", "Show", "Hide", "Open", "Close",
                "Menu", "Layout", "Button", "Panel", "Visual", "Root", "Activate", "Deactivate", "Enable", "Disable", "Display", "Bind", "Refresh", "Create", "Attach", "Detach" }
                .Any(term => name.Contains(term, StringComparison.OrdinalIgnoreCase));
            return targets.Select(target =>
            {
                var matches = reader.TypeDefinitions.Where(h => TypeName(reader, reader.GetTypeDefinition(h)) == target).ToArray();
                if (matches.Length == 0)
                    return new MenuTypeObservation(target, false, Array.Empty<string>(), Array.Empty<string>(), 0, Array.Empty<string>(), 0);
                if (matches.Length != 1) throw new InvalidDataException("Ambiguous menu type.");
                var chain = new List<string>();
                var methods = new List<string>();
                var fields = new List<string>();
                int methodCount = 0, fieldCount = 0;
                var seen = new HashSet<TypeDefinitionHandle>();
                var current = matches[0];
                // Include local base-class lifecycle methods, but stop at an external reference.
                while (seen.Count < 8 && seen.Add(current))
                {
                    var def = reader.GetTypeDefinition(current);
                    var owner = TypeName(reader, def);
                    foreach (var mh in def.GetMethods())
                    {
                        var m = reader.GetMethodDefinition(mh);
                        var name = reader.GetString(m.Name);
                        if (!Relevant(name) && name != ".ctor") continue;
                        methodCount++;
                        if (methods.Count >= 64) continue;
                        var sig = m.DecodeSignature(provider, 0);
                        string access = (m.Attributes & MethodAttributes.MemberAccessMask).ToString();
                        string kind = (m.Attributes & MethodAttributes.Static) != 0 ? "static" : "instance";
                        methods.Add(Safe($"{access} {kind} {sig.ReturnType} {owner}.{name}({string.Join(", ", sig.ParameterTypes)})"));
                    }
                    foreach (var fh in def.GetFields())
                    {
                        var f = reader.GetFieldDefinition(fh);
                        var name = reader.GetString(f.Name);
                        // Ignore generated native pointer and internal bookkeeping fields.
                        if (name.StartsWith("Native", StringComparison.Ordinal) || !Relevant(name)) continue;
                        fieldCount++;
                        if (fields.Count >= 40) continue;
                        fields.Add(Safe($"{(f.Attributes & FieldAttributes.FieldAccessMask)} {f.DecodeSignature(provider, 0)} {owner}.{name}"));
                    }
                    var b = def.BaseType;
                    if (b.IsNil) break;
                    if (b.Kind == HandleKind.TypeDefinition)
                    {
                        current = (TypeDefinitionHandle)b;
                        chain.Add(Safe(TypeName(reader, reader.GetTypeDefinition(current))));
                    }
                    else
                    {
                        chain.Add(Safe(b.Kind == HandleKind.TypeReference
                            ? ReferenceName(reader, reader.GetTypeReference((TypeReferenceHandle)b))
                            : b.Kind == HandleKind.TypeSpecification
                                ? reader.GetTypeSpecification((TypeSpecificationHandle)b).DecodeSignature(provider, 0)
                                : "(unsupported base metadata)"));
                        break;
                    }
                }
                return new MenuTypeObservation(target, true, chain.ToArray(), methods.ToArray(), methodCount, fields.ToArray(), fieldCount);
            }).ToArray();
        });
    }

    public static object InspectMenuOwners(string interopDirectory)
    {
        var root = DiagnosticStage.LocalRoot(interopDirectory);
        DiagnosticStage.CheckAncestors(root);
        var path = Path.Combine(root, "Assembly-CSharp.dll");
        if (!DiagnosticStage.Exists(path)) throw new InvalidDataException("Generated game metadata is unavailable.");
        return ReadMetadata(path, "Assembly-CSharp", reader =>
        {
            var names = new List<string>();
            int count = 0;
            var provider = new NameProvider();
            foreach (var th in reader.TypeDefinitions)
            {
                var t = reader.GetTypeDefinition(th);
                var owner = TypeName(reader, t);
                foreach (var mh in t.GetMethods())
                {
                    var m = reader.GetMethodDefinition(mh);
                    var name = reader.GetString(m.Name);
                    if (!name.Contains("MainMenu", StringComparison.OrdinalIgnoreCase) &&
                        !name.Contains("TitleScreen", StringComparison.OrdinalIgnoreCase)) continue;
                    count++;
                    if (names.Count >= 80) continue;
                    var sig = m.DecodeSignature(provider, 0);
                    var access = (m.Attributes & MethodAttributes.MemberAccessMask).ToString();
                    string kind = (m.Attributes & MethodAttributes.Static) != 0 ? "static" : "instance";
                    names.Add(Safe($"{access} {kind} {sig.ReturnType} {owner}.{name}({string.Join(", ", sig.ParameterTypes)})"));
                }
            }
            return new { Status = "metadata-only-unverified", MethodCount = count, Methods = names.ToArray(), RuntimeEnabled = false, InstallAuthorized = false };
        });
    }

    public static MenuInteropReport InspectMenu(string interopDirectory)
    {
        var root = DiagnosticStage.LocalRoot(interopDirectory);
        DiagnosticStage.CheckAncestors(root);
        return new("metadata-only-unverified", InspectMenuTypes(root, "Assembly-CSharp", MenuTargets),
            VisualTargets.Select(t => InspectModule(root, t.Module, t.Types)).ToArray());
    }

    public static UiInteropReport Inspect(string interopDirectory)
    {
        var root = DiagnosticStage.LocalRoot(interopDirectory);
        DiagnosticStage.CheckAncestors(root);
        var modules = Targets.Select(t => InspectModule(root, t.Module, t.Types)).ToArray();
        var gameAssembly = Path.Combine(root, "Assembly-CSharp.dll");
        bool gamePresent = DiagnosticStage.Exists(gameAssembly);
        var names = gamePresent ? ReadMetadata(gameAssembly, "Assembly-CSharp", reader =>
        {
            var terms = new[] {"MainMenu", "TitleScreen", "PauseMenu", "SettingsMenu", "MenuManager", "MenuController", "MenuScreen", "MenuPanel", "MainScreen"};
            return reader.TypeDefinitions.Select(h => TypeName(reader, reader.GetTypeDefinition(h)))
                .Where(n => n.Length <= 200 && !n.Any(char.IsControl) &&
                    terms.Any(term => n.Contains(term, StringComparison.OrdinalIgnoreCase)))
                .Distinct(StringComparer.Ordinal).OrderBy(n => n, StringComparer.Ordinal).ToArray();
        }) : Array.Empty<string>();
        return new("metadata-only-unverified", modules, names.Take(MaxCandidates).ToArray(), names.Length, gamePresent);
    }
}
