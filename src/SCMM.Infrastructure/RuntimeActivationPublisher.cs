using System.Text.Json;
using Sandcastle.Mods.Sdk;

namespace Sandcastle.Mods.Infrastructure;

public static class RuntimeActivationPublisher
{
    public static string Publish(string vault,string build,string reviewedSha256)
    {
        UiDraftInbox.RequireGameClosed();
        var source=PackageVault.Open(vault);
        var prepared=source.CaptureManagedExercise(build);
        if(prepared.Review.ReviewSha256!=PackageInspector.NormalizeHash(reviewedSha256))
            throw new InvalidDataException("Profile or reviewed package changed. Review again.");
        var review=prepared.Review.Plan;
        var view=source.UiView(build);
        if(view.VaultKey!=review.VaultKey || view.ActiveProfile!=review.Profile || view.Revision!=review.Revision)
            throw new InvalidDataException("Profile changed during review.");
        var plugins=prepared.Code.Select(code=>
        {
            var item=review.Plugins.Single(p=>p.Id==code.Id);
            return new RuntimeActivationItem(prepared.Manifests.Single(m=>m.Id==code.Id),item.ArchiveSha256,
                code.EntryType,item.Assembly.Sha256,code.Bytes,code.Settings.ToDictionary(k=>k.Key,v=>v.Value,StringComparer.Ordinal), prepared.Declarations[code.Id]);
        }).ToArray();
        var doc=new RuntimeActivationDocument(1,build,SdkInfo.ApiVersion,SdkInfo.ProductVersion,
            review.VaultKey,review.Profile,review.Revision,UiLibraryViewReader.Digest(view),prepared.Review.ReviewSha256,plugins);
        byte[] bytes=JsonSerializer.SerializeToUtf8Bytes(doc);
        var approved=RuntimeActivation.Parse(bytes,view);
        string root=UiLibraryViewReader.UserRoot();
        UiDraftInbox.RequireGameClosed();
        _=UiLibraryExporter.Publish(root,view);
        string path=Path.Combine(root,RuntimeActivation.FileName);
        if(DiagnosticStage.Exists(path)) CheckExisting(path);
        string approval=Path.Combine(root,RuntimeActivation.ApprovalName);
        if(DiagnosticStage.Exists(approval) && !RuntimeActivation.IsHash(System.Text.Encoding.ASCII.GetString(UiLibraryViewReader.ReadRegular(approval,64))))
            throw new InvalidDataException("Unrecognized activation approval digest.");
        string temp=Path.Combine(root,".activation-"+Guid.NewGuid().ToString("N")+".tmp");
        string digestTemp=Path.Combine(root,".approval-"+Guid.NewGuid().ToString("N")+".tmp");
        try
        {
            using(var file=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            { file.Write(bytes); file.Flush(true); }
            using(var file=new FileStream(digestTemp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            {
                file.Write(System.Text.Encoding.ASCII.GetBytes(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes))));
                file.Flush(true);
            }
            UiDraftInbox.RequireGameClosed();
            LaunchOptions.Create(root,approved);
            File.Move(temp,path,true);
            File.Move(digestTemp,approval,true);
            return path;
        }
        finally { if(File.Exists(temp)) File.Delete(temp); if(File.Exists(digestTemp)) File.Delete(digestTemp); }
    }

    public static ActivatedManagedPlan Verify(string vault,string build)
    {
        var prepared=PackageVault.Open(vault).CaptureManagedExercise(build);
        var active=RuntimeActivation.ReadUser(build);
        if(active.Document.ReviewSha256!=prepared.Review.ReviewSha256 ||
            active.Code.Length!=prepared.Code.Length || active.Code.Where((code,index)=>
                code.Id!=prepared.Code[index].Id || code.EntryType!=prepared.Code[index].EntryType ||
                !code.Bytes.SequenceEqual(prepared.Code[index].Bytes) ||
                !code.Settings.OrderBy(p=>p.Key,StringComparer.Ordinal).SequenceEqual(prepared.Code[index].Settings.OrderBy(p=>p.Key,StringComparer.Ordinal))).Any())
            throw new InvalidDataException("Approved profile is stale; review and activate the current vault.");
        return LaunchOptions.Load(UiLibraryViewReader.UserRoot(),active).Effective();
    }

    // Preserve old approved bytes for recovery instead of removing arbitrary files.
    public static string Disable()
    {
        UiDraftInbox.RequireGameClosed();
        string root=UiLibraryViewReader.UserRoot();
        string path=Path.Combine(root,RuntimeActivation.FileName);
        if(!DiagnosticStage.Exists(path)) return "No activation snapshot.";
        _=UiLibraryViewReader.Read(root,"");
        CheckExisting(path);
        string destination=Path.Combine(root,"disabled-activation-"+Guid.NewGuid().ToString("N")+".json");
        File.Move(path,destination,false);
        return destination;
    }

    private static void CheckExisting(string path)
    {
        using var doc=JsonDocument.Parse(UiLibraryViewReader.ReadRegular(path,RuntimeActivation.MaxBytes));
        if(doc.RootElement.ValueKind!=JsonValueKind.Object || !doc.RootElement.TryGetProperty("SchemaVersion",out var schema) ||
            schema.GetInt32()!=1 || !doc.RootElement.TryGetProperty("ReviewSha256",out var hash) || !RuntimeActivation.IsHash(hash.GetString()) ||
            !doc.RootElement.TryGetProperty("Plugins",out _))
            throw new InvalidDataException("Refusing to replace unrecognized activation file.");
    }
}
