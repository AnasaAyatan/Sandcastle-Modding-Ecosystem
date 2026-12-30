using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using Sandcastle.Mods.Core;
using Sandcastle.Mods.ManagedHost;
using Sandcastle.Mods.Sdk;

namespace Sandcastle.Mods.Infrastructure;

public sealed record ManagedRunItem(string Id, string Version, string ArchiveSha256,
    ManagedAssemblyInfo Assembly, string SettingsSha256);
public sealed record ManagedRunPlan(string BuildId, string ApiVersion, string ProductVersion, string VaultKey,
    string Profile, long Revision, string HostVersion, IReadOnlyDictionary<string, string> HostAssemblyHashes, ManagedRunItem[] Plugins)
{
    public string Mode => "offline-managed-exercise";
    public bool RuntimeEnabled => false;
}
public sealed record ManagedRunReview(string ReviewSha256, ManagedRunPlan Plan);
public sealed record ManagedRunResult(ManagedRunReview Review, SimulationReport Lifecycle)
{
    public bool RuntimeEnabled => false;
}
internal sealed record PreparedManagedExercise(ManagedRunReview Review, LoadPlan Plan, ManagedCode[] Code, ModManifest[] Manifests, Dictionary<string,string?> Declarations);
internal sealed record ManagedPackage(PackageInfo Package, ManagedAssemblyInfo Assembly, byte[] Bytes);

internal static class ManagedPackageReader
{
    private const int MaxArchiveBytes = 16 * 1024 * 1024;
    private const string DescriptorPath = "payload/scse-plugin.json";
    private const string AssemblyPath = "payload/plugin.dll";
    private static readonly Regex TypeName = new(@"\A[A-Za-z_][A-Za-z0-9_]*(\.[A-Za-z_][A-Za-z0-9_]*)+\z",
        RegexOptions.CultureInvariant);

    public static ManagedPackage Read(string path, string hash)
    {
        // Hold the archive only long enough to capture one bounded byte snapshot.
        // The exact copied bytes, not a subsequent path lookup, are inspected.
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (file.Length is <= 0 or > MaxArchiveBytes) throw new InvalidDataException("Managed exercise archive exceeds 16 MiB.");
        byte[] archive = new byte[(int)file.Length];
        file.ReadExactly(archive);
        if (file.ReadByte() != -1) throw new InvalidDataException("Archive changed while reading.");
        using var memory = new MemoryStream(archive, writable: false);
        var info = PackageInspector.Inspect(memory, hash);
        memory.Position = 0;
        using var zip = new ZipArchive(memory, ZipArchiveMode.Read);
        var descriptor = zip.GetEntry(DescriptorPath) ?? throw new InvalidDataException("Selected package lacks a managed descriptor: " + info.Manifest.Id);
        if (descriptor.Length is <= 0 or > 4096) throw new InvalidDataException("Invalid managed descriptor size.");
        byte[] descriptorBytes;
        using (var entry = descriptor.Open())
        {
            descriptorBytes = new byte[(int)descriptor.Length];
            entry.ReadExactly(descriptorBytes);
            if (entry.ReadByte() != -1) throw new InvalidDataException("Managed descriptor length mismatch.");
        }
        using var doc = JsonDocument.Parse(descriptorBytes, new JsonDocumentOptions { MaxDepth = 3 });
        var root = doc.RootElement;
        UiLibraryViewReader.Fields(root, "schemaVersion", "entryType");
        if (root.GetProperty("schemaVersion").GetInt32() != 1) throw new InvalidDataException("Invalid managed descriptor schema.");
        string type = UiLibraryViewReader.Text(root.GetProperty("entryType"), 180);
        if (!TypeName.IsMatch(type)) throw new InvalidDataException("Invalid managed entry type.");

        // Initial format supports precisely one DLL per package. Auxiliary
        // documents/assets may be present but are never extracted or opened by the host.
        if (zip.Entries.Any(e => e.FullName.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) && e.FullName != AssemblyPath))
            throw new InvalidDataException("Additional or aliased DLLs are unsupported.");
        var dll = zip.GetEntry(AssemblyPath) ?? throw new InvalidDataException("Managed package assembly missing.");
        if (dll.Length is <= 0 or > ManagedPlugins.MaxAssemblyBytes) throw new InvalidDataException("Managed assembly exceeds size limit.");
        byte[] bytes = new byte[(int)dll.Length];
        using (var entry = dll.Open())
        {
            entry.ReadExactly(bytes);
            if (entry.ReadByte() != -1) throw new InvalidDataException("Managed assembly length mismatch.");
        }
        return new(info, ManagedPlugins.Inspect(bytes, type), bytes);
    }
}

/// <summary>Review and execute trusted samples in the explicitly invoked CLI.
/// Never writes an activation plan or loads anything into Sandcastle.</summary>
public static class ManagedExercise
{
    public static ManagedRunReview Review(string vault, string build) =>
        PackageVault.Open(vault).CaptureManagedExercise(build).Review;

    public static ManagedRunResult Run(string vault, string build, string reviewedSha256)
    {
        UiDraftInbox.RequireGameClosed();
        var prepared = PackageVault.Open(vault).CaptureManagedExercise(build);
        if (prepared.Review.ReviewSha256 != PackageInspector.NormalizeHash(reviewedSha256))
            throw new InvalidDataException("Managed exercise plan changed or was not reviewed. Review again.");
        UiDraftInbox.RequireGameClosed();
        return new(prepared.Review, ManagedPlugins.Exercise(prepared.Plan, prepared.Code));
    }

    internal static string Digest<T>(T value) =>
        Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(value)));
}
