using System.Security.Cryptography;
using System.Text;

namespace Sandcastle.Mods.Infrastructure;

/// <summary>Dedicated offline cache; serializes cooperating processes, not hostile local writers.</summary>
public sealed class CatalogCache
{
    private const string Empty = "SCMM_CATALOG_EMPTY_V1";
    private static readonly UTF8Encoding Utf8 = new(false, true);
    private readonly string _root;
    private string Marker => Path.Combine(_root, ".scmm-catalog");
    private string State => Path.Combine(_root, "verified-envelope.json");
    private string LockPath => Path.Combine(_root, ".lock");

    private CatalogCache(string root) => _root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));

    public static CatalogCache Initialize(string root, ECDsa key)
    {
        var cache = new CatalogCache(root);
        var keyId = SignedCatalog.KeyId(key);
        cache.CheckLocation();
        if (Directory.Exists(cache._root) && Directory.EnumerateFileSystemEntries(cache._root).Any())
            throw new InvalidDataException("Catalog initialization requires an empty dedicated folder.");
        Directory.CreateDirectory(cache._root);
        cache.CheckLocation();
        WriteNew(cache.Marker, keyId);
        WriteNew(cache.State, Empty);
        WriteNew(cache.LockPath, "");
        return cache;
    }

    public static CatalogCache Open(string root)
    {
        var cache = new CatalogCache(root);
        cache.CheckLocation();
        return cache;
    }

    public static string ReadBounded(string path, int maxBytes)
    {
        RequireRegular(path);
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (stream.Length > maxBytes) throw new InvalidDataException("File exceeds size limit.");
        using var output = new MemoryStream();
        var buffer = new byte[8192];
        int read;
        while ((read = stream.Read(buffer)) > 0)
        {
            if (output.Length + read > maxBytes) throw new InvalidDataException("File exceeds size limit.");
            output.Write(buffer, 0, read);
        }
        return Utf8.GetString(output.ToArray());
    }

    public CatalogDocument Read(ECDsa key, DateTimeOffset now)
    {
        using var held = Acquire(key);
        var envelope = ReadBounded(State, SignedCatalog.MaxEnvelopeBytes);
        if (envelope == Empty) throw new InvalidDataException("No signed catalog imported.");
        return SignedCatalog.Verify(envelope, key, now);
    }

    public CatalogDocument Import(string envelope, ECDsa key, DateTimeOffset now)
    {
        var candidate = SignedCatalog.Verify(envelope, key, now);
        using var held = Acquire(key);
        var old = ReadBounded(State, SignedCatalog.MaxEnvelopeBytes);
        if (old != Empty)
        {
            var current = SignedCatalog.VerifyInternal(old, key, now, false);
            if (candidate.Sequence < current.Sequence)
                throw new InvalidDataException("Catalog rollback rejected.");
            if (candidate.Sequence == current.Sequence)
            {
                if (candidate.PayloadSha256 != current.PayloadSha256)
                    throw new InvalidDataException("Different payload for the same sequence.");
                return candidate;
            }
        }
        var temp = Path.Combine(_root, ".catalog-" + Guid.NewGuid().ToString("N") + ".tmp");
        bool created = false;
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                created = true;
                stream.Write(Utf8.GetBytes(envelope));
                stream.Flush(flushToDisk: true);
            }
            RequireRegular(State);
            File.Replace(temp, State, null);
            created = false;
            return candidate;
        }
        finally { if (created) File.Delete(temp); }
    }

    private FileStream Acquire(ECDsa key)
    {
        CheckLocation();
        RequireRegular(LockPath);
        var held = new FileStream(LockPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        try
        {
            if (ReadBounded(Marker, 64) != SignedCatalog.KeyId(key))
                throw new InvalidDataException("Cache pinned key mismatch.");
            RequireRegular(State);
            return held;
        }
        catch { held.Dispose(); throw; }
    }

    private void CheckLocation()
    {
        var dir = new DirectoryInfo(_root);
        if (dir.Parent is null) throw new InvalidDataException("Choose a dedicated cache folder.");
        for (DirectoryInfo? current = dir; current is not null; current = current.Parent)
        {
            if (current.Exists && (current.Attributes & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException("Cache path traverses a reparse point.");
            if (WorkspaceSafety.IsKnownSaveDirectory(current) ||
                File.Exists(Path.Combine(current.FullName, SaveProtection.ManifestName)) ||
                string.Equals(current.Name, "steamapps", StringComparison.OrdinalIgnoreCase) ||
                File.Exists(Path.Combine(current.FullName, "Sandcastle.exe")) ||
                File.Exists(Path.Combine(current.FullName, "UnityPlayer.dll")) ||
                File.Exists(Path.Combine(current.FullName, ".scmm-vault")) ||
                File.Exists(Path.Combine(current.FullName, ".scmm-lab")) ||
                File.Exists(Path.Combine(current.FullName, "deployment.json")) ||
                (!string.Equals(current.FullName, _root, StringComparison.OrdinalIgnoreCase) && File.Exists(Path.Combine(current.FullName, ".scmm-catalog"))))
                throw new InvalidDataException("Cache must be outside game, Steam, known saves and other SCMM workspace directories.");
        }
    }

    private static void RequireRegular(string path)
    {
        if ((File.GetAttributes(path) & (FileAttributes.ReparsePoint | FileAttributes.Directory)) != 0)
            throw new InvalidDataException("Expected regular file.");
    }

    private static void WriteNew(string path, string text)
    {
        using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        file.Write(Utf8.GetBytes(text));
        file.Flush(flushToDisk: true);
    }
}
