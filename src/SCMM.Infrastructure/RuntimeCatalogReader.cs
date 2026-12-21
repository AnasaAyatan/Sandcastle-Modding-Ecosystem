using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Sandcastle.Mods.Runtime;

namespace Sandcastle.Mods.Infrastructure;

// Linked into the .NET 6 diagnostic adapter; only observation metadata is read here.
// Signed envelopes must be authenticated by the standalone manager before this parser is called.
public static class RuntimeCatalogReader
{
    public static IReadOnlyList<ObservedBuild> Read(string json)
    {
        if (Encoding.UTF8.GetByteCount(json) > 1024 * 1024)
            throw new InvalidDataException("Observation catalog too large.");
        using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 12 });
        var root = doc.RootElement;
        Fields(root, root.TryGetProperty("feedId", out _) ?
            new[] { "schemaVersion", "steamAppId", "feedId", "sequence", "issuedAtUtc", "expiresAtUtc", "builds" } :
            new[] { "schemaVersion", "steamAppId", "builds" });
        if (root.GetProperty("schemaVersion").GetInt32() != 1 ||
            root.GetProperty("steamAppId").GetString() != "3216520")
            throw new InvalidDataException("Unexpected observation catalog identity.");
        var builds = root.GetProperty("builds");
        if (builds.ValueKind != JsonValueKind.Array || builds.GetArrayLength() > 1000)
            throw new InvalidDataException("Invalid observation build list.");
        var result = new List<ObservedBuild>();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var build in builds.EnumerateArray())
        {
            Fields(build, "buildId", "platform", "unityVersion", "status", "fingerprints");
            var id = build.GetProperty("buildId").GetString();
            var version = build.GetProperty("unityVersion").GetString();
            if (id is null || !Regex.IsMatch(id, @"\A[1-9][0-9]{0,19}\z") || !ids.Add(id) ||
                version is null || !Regex.IsMatch(version, @"\A[0-9]{1,5}\.[0-9]{1,5}\.[0-9]{1,5}[abfp][0-9]{1,5}\z") ||
                build.GetProperty("platform").GetString() != "win-x64" ||
                build.GetProperty("status").GetString() != "observed-unverified")
                throw new InvalidDataException("Invalid observation build entry.");
            var f = build.GetProperty("fingerprints");
            Fields(f, InstallationProbe.RequiredFiles.ToArray());
            var hashes = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var name in InstallationProbe.RequiredFiles)
            {
                var hash = f.GetProperty(name).GetString();
                if (hash is null || !Regex.IsMatch(hash, @"\A[0-9a-fA-F]{64}\z"))
                    throw new InvalidDataException("Invalid observation fingerprint.");
                hashes.Add(name, hash);
            }
            result.Add(new ObservedBuild(id, version, hashes));
        }
        return result.AsReadOnly();
    }

    private static void Fields(JsonElement value, params string[] fields)
    {
        if (value.ValueKind != JsonValueKind.Object) throw new InvalidDataException("Expected catalog object.");
        var remaining = new HashSet<string>(fields, StringComparer.Ordinal);
        foreach (var field in value.EnumerateObject())
            if (!remaining.Remove(field.Name)) throw new InvalidDataException("Unexpected or duplicate catalog field.");
        if (remaining.Count != 0) throw new InvalidDataException("Missing required catalog field.");
    }
}
