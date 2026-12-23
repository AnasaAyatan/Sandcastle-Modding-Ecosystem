using System.Text.Json;
using System.Text.Json.Serialization;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Sandcastle.Mods.Sdk;

namespace Sandcastle.Mods.Infrastructure;

// Shared CLR-only display contract, linked into the .NET 6 adapter. A view
// is not an execution plan, authorization, or a source of executable paths.
public sealed record UiLibraryPackage(string Hash, string Id, string Version, bool Selected);
public sealed record UiLibraryProfile(string Name, int SelectedCount, bool Active);
public sealed record UiLibraryView(int SchemaVersion, string BuildId, string ApiVersion, long Revision,
    string ActiveProfile, UiLibraryPackage[] Packages, UiLibraryProfile[] Profiles,
    bool PlanValid, string[] LoadOrder, string[] Errors, bool RuntimeEnabled,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? VaultKey = null);

public static class UiLibraryViewReader
{
    public const int MaxBytes = 1024 * 1024;
    public const string FolderName = "SandcastleModdingEcosystem";
    public const string MarkerName = ".scmm-ui-view";
    public const string MarkerText = "SCMM_READ_ONLY_UI_VIEW_V1";
    public const string FileName = "ui-view.json";
    private static readonly Regex Id = new(@"\A[a-z0-9][a-z0-9._-]{0,79}\z", RegexOptions.CultureInvariant);
    private static readonly Regex Profile = new(@"\A[a-z0-9][a-z0-9._-]{0,47}\z", RegexOptions.CultureInvariant);
    private static readonly Regex Version = new(@"\A[0-9]+\.[0-9]+\.[0-9]+\z", RegexOptions.CultureInvariant);
    private static readonly Regex Build = new(@"\A[1-9][0-9]{0,19}\z", RegexOptions.CultureInvariant);
    private static readonly Regex Hash = new(@"\A[A-F0-9]{64}\z", RegexOptions.CultureInvariant);

    public static string UserRoot()
    {
        string parent = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrWhiteSpace(parent) || !Path.IsPathFullyQualified(parent))
            throw new InvalidDataException("Local application data is unavailable.");
        return Path.Combine(parent, FolderName);
    }

    internal static void CheckParents(string path)
    {
        for (DirectoryInfo? d = new DirectoryInfo(path); d is not null; d = d.Parent)
            if (!d.Exists || (d.Attributes & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException("UI view directory missing or redirected.");
    }

    internal static byte[] ReadRegular(string path, int max)
    {
        CheckParents(Path.GetDirectoryName(path)!);
        if ((File.GetAttributes(path) & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0)
            throw new InvalidDataException("Expected regular UI view file.");
        using var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        if (f.Length <= 0 || f.Length > max) throw new InvalidDataException("UI view file exceeds limits.");
        byte[] bytes = new byte[(int)f.Length];
        int offset = 0;
        while (offset < bytes.Length)
        {
            int n = f.Read(bytes, offset, bytes.Length - offset);
            if (n == 0) throw new InvalidDataException("UI view changed while reading.");
            offset += n;
        }
        if (f.ReadByte() != -1) throw new InvalidDataException("UI view changed while reading.");
        return bytes;
    }

    public static UiLibraryView ReadUserView(string expectedBuild) => Read(UserRoot(), expectedBuild);

    internal static UiLibraryView Read(string root, string expectedBuild)
    {
        if (System.Text.Encoding.UTF8.GetString(ReadRegular(Path.Combine(root, MarkerName), 128)) != MarkerText)
            throw new InvalidDataException("UI view folder marker mismatch.");
        return Parse(ReadRegular(Path.Combine(root, FileName), MaxBytes), expectedBuild);
    }

    internal static void Fields(JsonElement obj, params string[] names)
    {
        if (obj.ValueKind != JsonValueKind.Object) throw new InvalidDataException("Expected UI view object.");
        var required = new HashSet<string>(names, StringComparer.Ordinal);
        foreach (var p in obj.EnumerateObject())
            if (!required.Remove(p.Name)) throw new InvalidDataException("Unknown or duplicate UI view field.");
        if (required.Count != 0) throw new InvalidDataException("Missing UI view field.");
    }

    internal static string Text(JsonElement value, int max)
    {
        if (value.ValueKind != JsonValueKind.String) throw new InvalidDataException("Expected UI view text.");
        var text = value.GetString()!;
        if (text.Length == 0 || text.Length > max || text.Any(char.IsControl))
            throw new InvalidDataException("Invalid UI view text.");
        return text;
    }

    internal static JsonElement.ArrayEnumerator Array(JsonElement root, int max)
    {
        if (root.ValueKind != JsonValueKind.Array || root.GetArrayLength() > max)
            throw new InvalidDataException("Invalid UI view list.");
        return root.EnumerateArray();
    }

    public static string Digest(UiLibraryView view) =>
        Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(view)));

    public static UiLibraryView Parse(byte[] bytes, string expectedBuild)
    {
        if (bytes.Length == 0 || bytes.Length > MaxBytes) throw new InvalidDataException("UI view size invalid.");
        using var doc = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 8 });
        var r = doc.RootElement;
        int schema = r.GetProperty("SchemaVersion").GetInt32();
        var fields = new[] {"SchemaVersion","BuildId","ApiVersion","Revision","ActiveProfile","Packages","Profiles","PlanValid","LoadOrder","Errors","RuntimeEnabled"};
        Fields(r, schema == 2 ? fields.Append("VaultKey").ToArray() : fields);
        string? vaultKey = schema == 2 ? Text(r.GetProperty("VaultKey"),64) : null;
        if (schema != 1 && schema != 2 || vaultKey is not null && !Hash.IsMatch(vaultKey))
            throw new InvalidDataException("Invalid UI view schema or vault key.");
        var build = Text(r.GetProperty("BuildId"),20);
        var api = Text(r.GetProperty("ApiVersion"),32);
        var active = Text(r.GetProperty("ActiveProfile"),48);
        long revision = r.GetProperty("Revision").GetInt64();
        if (!Build.IsMatch(build) ||
            (expectedBuild.Length > 0 && build != expectedBuild) || api != SdkInfo.ApiVersion ||
            !Profile.IsMatch(active) || revision < 0 || r.GetProperty("RuntimeEnabled").GetBoolean())
            throw new InvalidDataException("UI view version, build, or safety metadata invalid.");
        var packages = new List<UiLibraryPackage>();
        foreach (var p in Array(r.GetProperty("Packages"),1000))
        {
            Fields(p,"Hash","Id","Version","Selected");
            var hash=Text(p.GetProperty("Hash"),64); var id=Text(p.GetProperty("Id"),80);
            var version=Text(p.GetProperty("Version"),32);
            if (!Hash.IsMatch(hash) || !Id.IsMatch(id) || !Version.IsMatch(version))
                throw new InvalidDataException("Invalid UI view package identity.");
            packages.Add(new(hash,id,version,p.GetProperty("Selected").GetBoolean()));
        }
        if (packages.Select(p=>p.Hash).Distinct(StringComparer.Ordinal).Count()!=packages.Count)
            throw new InvalidDataException("Duplicate UI view archive.");
        var profiles=new List<UiLibraryProfile>();
        foreach (var p in Array(r.GetProperty("Profiles"),32))
        {
            Fields(p,"Name","SelectedCount","Active");
            var name=Text(p.GetProperty("Name"),48);
            int count=p.GetProperty("SelectedCount").GetInt32();
            if (!Profile.IsMatch(name) || count<0 || count>packages.Count)
                throw new InvalidDataException("Invalid UI view profile.");
            profiles.Add(new(name,count,p.GetProperty("Active").GetBoolean()));
        }
        if (profiles.Select(p=>p.Name).Distinct(StringComparer.Ordinal).Count()!=profiles.Count ||
            profiles.Count(p=>p.Active)!=1 || !profiles.Any(p=>p.Active && p.Name==active && p.SelectedCount==packages.Count(x=>x.Selected)))
            throw new InvalidDataException("Inconsistent UI view profile.");
        var order=Array(r.GetProperty("LoadOrder"),1000).Select(x=>Text(x,80)).ToArray();
        var errors=Array(r.GetProperty("Errors"),1000).Select(x=>Text(x,2048)).ToArray();
        bool valid=r.GetProperty("PlanValid").GetBoolean();
        var selected=packages.Where(p=>p.Selected).Select(p=>p.Id).ToArray();
        if (valid && (errors.Length!=0 || order.Length!=selected.Length ||
            order.Distinct(StringComparer.Ordinal).Count()!=order.Length ||
            !order.ToHashSet(StringComparer.Ordinal).SetEquals(selected)) ||
            !valid && (order.Length!=0 || errors.Length==0))
            throw new InvalidDataException("Inconsistent UI view plan.");
        return new(schema,build,api,revision,active,packages.ToArray(),profiles.ToArray(),valid,order,errors,false,vaultKey);
    }
}
