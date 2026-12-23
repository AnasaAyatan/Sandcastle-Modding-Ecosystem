using System.Text;
using System.Text.Json;
using Sandcastle.Mods.Sdk;

namespace Sandcastle.Mods.Infrastructure;

public static class UiLibraryExporter
{
    public static string Export(string vault, string build)
    {
        var source = PackageVault.Open(vault);
        return Publish(UiLibraryViewReader.UserRoot(), source.UiView(build));
    }

    internal static UiLibraryView CreateView(VaultSnapshot snapshot, string build, string vaultKey)
    {
        var plan = snapshot.Plan ?? throw new InvalidDataException("Build required for UI view.");
        var v = snapshot.Inventory;
        return new UiLibraryView(2,build,SdkInfo.ApiVersion,v.Revision,v.ActiveProfile,
            v.Packages.Select(p=>new UiLibraryPackage(p.Hash,p.Id,p.Version,p.Enabled)).ToArray(),
            v.Profiles.Select(p=>new UiLibraryProfile(p.Name,p.EnabledCount,p.Active)).ToArray(),
            plan.IsValid, plan.Order.ToArray(), plan.Errors.ToArray(), false, vaultKey);
    }

    internal static string Publish(string root, UiLibraryView view)
    {
        byte[] bytes=JsonSerializer.SerializeToUtf8Bytes(view);
        _=UiLibraryViewReader.Parse(bytes,view.BuildId);
        UiLibraryViewReader.CheckParents(Path.GetDirectoryName(root)!);
        var marker=Path.Combine(root,UiLibraryViewReader.MarkerName);
        var path=Path.Combine(root,UiLibraryViewReader.FileName);
        if (!Directory.Exists(root))
        {
            Directory.CreateDirectory(root);
            using var m=new FileStream(marker,FileMode.CreateNew,FileAccess.Write,FileShare.None);
            m.Write(Encoding.UTF8.GetBytes(UiLibraryViewReader.MarkerText));
            m.Flush(true);
        }
        UiLibraryViewReader.CheckParents(root);
        if (Encoding.UTF8.GetString(UiLibraryViewReader.ReadRegular(marker,128))!=UiLibraryViewReader.MarkerText)
            throw new InvalidDataException("Refusing to modify unrecognized UI view folder.");
        // Never overwrite a file that has not been recognized as our bounded display contract.
        if (DiagnosticStage.Exists(path))
            _=UiLibraryViewReader.Parse(UiLibraryViewReader.ReadRegular(path,UiLibraryViewReader.MaxBytes),"");
        var temp=Path.Combine(root,".ui-view-"+Guid.NewGuid().ToString("N")+".tmp");
        try
        {
            using(var f=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            {
                f.Write(bytes);
                f.Flush(true);
            }
            File.Move(temp,path,overwrite:true);
            return path;
        }
        finally { if(File.Exists(temp)) File.Delete(temp); }
    }
}
