using System.Security.Cryptography;
using System.Text.Json;
using Sandcastle.Mods.Core;
using Sandcastle.Mods.ManagedHost;
using Sandcastle.Mods.Sdk;

namespace Sandcastle.Mods.Infrastructure;

// Portable, local approval snapshot. No paths supplied by packages are opened.
// Same-user approval is not a cryptographic signature/sandbox.
public sealed record RuntimeActivationItem(ModManifest Manifest, string ArchiveSha256, string EntryType,
    string AssemblySha256, byte[] Assembly, Dictionary<string,string> Settings, string? Declaration = null);
public sealed record RuntimeActivationDocument(int SchemaVersion, string BuildId, string ApiVersion,
    string ProductVersion, string VaultKey, string Profile, long Revision, string ViewSha256,
    string ReviewSha256, RuntimeActivationItem[] Plugins)
{
    public Guid ApprovalId { get; init; } = Guid.NewGuid();
}
public sealed record ActivatedManagedPlan(LoadPlan Plan, ManagedCode[] Code, RuntimeActivationDocument Document);

public static class RuntimeActivation
{
    public const string FileName = "runtime-activation.json";
    public const string ApprovalName = "runtime-activation.sha256";
    public const int MaxBytes = 48 * 1024 * 1024;
    public const string BridgeType = "Sandcastle.Mods.BepInExAdapter.RuntimeBridge";

    public static ActivatedManagedPlan ReadUser(string build)
    {
        string root=UiLibraryViewReader.UserRoot();
        var view=UiLibraryViewReader.Read(root,build);
        var bytes=UiLibraryViewReader.ReadRegular(Path.Combine(root,FileName),MaxBytes);
        var approved=System.Text.Encoding.ASCII.GetString(UiLibraryViewReader.ReadRegular(Path.Combine(root,ApprovalName),64));
        if(!IsHash(approved) || approved!=Convert.ToHexString(SHA256.HashData(bytes)))
            throw new InvalidDataException("Activation snapshot no longer matches its local approval digest.");
        return Parse(bytes,view);
    }

    public static ActivatedManagedPlan Parse(byte[] bytes, UiLibraryView view)
    {
        if(bytes.Length is <=0 or >MaxBytes) throw new InvalidDataException("Activation snapshot exceeds limit.");
        using var json=JsonDocument.Parse(bytes,new JsonDocumentOptions { MaxDepth=12 });
        var root=json.RootElement;
        UiLibraryViewReader.Fields(root,"SchemaVersion","BuildId","ApiVersion","ProductVersion","VaultKey","Profile","Revision","ViewSha256","ReviewSha256","Plugins","ApprovalId");
        foreach(var item in UiLibraryViewReader.Array(root.GetProperty("Plugins"),ManagedPlugins.MaxPlugins))
        {
            UiLibraryViewReader.Fields(item,"Manifest","ArchiveSha256","EntryType","AssemblySha256","Assembly","Settings","Declaration");
            var manifest=item.GetProperty("Manifest");
            UiLibraryViewReader.Fields(manifest,"SchemaVersion","Id","Name","Version","ApiVersion","GameBuilds","Dependencies","Conflicts");
            foreach(var dependency in UiLibraryViewReader.Array(manifest.GetProperty("Dependencies"),128))
                UiLibraryViewReader.Fields(dependency,"Id","Version");
            var settings=item.GetProperty("Settings");
            if(settings.ValueKind!=JsonValueKind.Object) throw new InvalidDataException("Invalid settings.");
            var keys=new HashSet<string>(StringComparer.Ordinal);
            foreach(var property in settings.EnumerateObject())
                if(!keys.Add(property.Name) || keys.Count>128 || property.Name.Length>80 ||
                    property.Value.ValueKind!=JsonValueKind.String || property.Value.GetString()!.Length>4096)
                    throw new InvalidDataException("Invalid activation settings.");
        }
        var doc=root.Deserialize<RuntimeActivationDocument>() ?? throw new InvalidDataException("Missing activation.");
        if(doc.ApprovalId==Guid.Empty || doc.SchemaVersion!=1 || doc.BuildId!=view.BuildId || doc.ApiVersion!=SdkInfo.ApiVersion ||
            doc.ProductVersion!=SdkInfo.ProductVersion || doc.VaultKey!=view.VaultKey || doc.Profile!=view.ActiveProfile ||
            doc.Revision!=view.Revision || doc.ViewSha256!=UiLibraryViewReader.Digest(view) ||
            !IsHash(doc.ReviewSha256) || !view.PlanValid || doc.Plugins is null ||
            doc.Plugins.Length is <1 or >ManagedPlugins.MaxPlugins)
            throw new InvalidDataException("Activation is missing, stale, or incompatible. Review the current profile.");
        var code=new List<ManagedCode>();
        var selected=view.Packages.Where(p=>p.Selected).ToArray();
        if(selected.Length!=doc.Plugins.Length || doc.Plugins.Any(p=>p is null || p.Manifest is null || p.Assembly is null || p.Settings is null))
            throw new InvalidDataException("Activation selection differs from the reviewed view.");
        long totalBytes=0;
        foreach(var item in doc.Plugins)
        {
            totalBytes+=item.Assembly.Length;
            if(totalBytes>32*1024*1024 || !IsHash(item.AssemblySha256) || !IsHash(item.ArchiveSha256) ||
                !selected.Any(p=>p.Id==item.Manifest.Id && p.Version==item.Manifest.Version && p.Hash==item.ArchiveSha256))
                throw new InvalidDataException("Activation package differs from selected inventory.");
            var declarations = LaunchOptions.Definitions(item);
            if (declarations.Count != item.Settings.Count ||
                declarations.Any(d => !item.Settings.TryGetValue(d.Key, out var value) || !d.IsValidValue(value)))
                throw new InvalidDataException("Approved settings differ from the package schema.");
            var info=ManagedPlugins.Inspect(item.Assembly,item.EntryType);
            if(info.Sha256!=item.AssemblySha256) throw new InvalidDataException("Activation assembly changed.");
            code.Add(new(item.Manifest.Id,item.EntryType,item.Assembly,item.Settings));
        }
        var plan=DependencyPlanner.Plan(doc.Plugins.Select(p=>p.Manifest),doc.BuildId,doc.ApiVersion);
        if(!plan.IsValid || !plan.Order.SequenceEqual(code.Select(c=>c.Id),StringComparer.Ordinal) ||
            !plan.Order.SequenceEqual(view.LoadOrder,StringComparer.Ordinal))
            throw new InvalidDataException("Activation load order differs from the validated dependency plan.");
        return new(plan,code.ToArray(),doc);
    }
    internal static bool IsHash(string? value) => value is { Length:64 } && value.All(c=>c is >= '0' and <= '9' or >= 'A' and <= 'F');
}
