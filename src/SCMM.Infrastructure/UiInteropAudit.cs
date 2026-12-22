using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;

namespace Sandcastle.Mods.Infrastructure;

public sealed record UiTypeObservation(string Type, bool Present, string[] PublicMethods, string[] MissingMethods);
public sealed record UiModuleObservation(string Module, bool Present, UiTypeObservation[] Types);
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
            ("UnityEngine.Event", new[] {"get_current","Use"})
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
