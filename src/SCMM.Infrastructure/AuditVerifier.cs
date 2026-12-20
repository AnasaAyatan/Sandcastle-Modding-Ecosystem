using System.Text.Json;
using System.Text.RegularExpressions;

namespace Sandcastle.Mods.Infrastructure;

public sealed record AuditResult(bool BaselineMatches, string RuntimeStatus, string Message);

// Compares a previously captured report, not the live game. Even an exact match
// is not proof that BepInEx or any game adapter works.
public static class AuditVerifier
{
    private static readonly string[] RequiredFingerprints =
    {
        "Sandcastle.exe", "UnityPlayer.dll", "GameAssembly.dll",
        @"Sandcastle_Data\il2cpp_data\Metadata\global-metadata.dat",
        @"Sandcastle_Data\globalgamemanagers"
    };
    private static readonly Regex Sha256 = new(@"\A[0-9A-Fa-f]{64}\z", RegexOptions.CultureInvariant);

    public static AuditResult Verify(string auditPath, string catalogPath)
    {
        if (new FileInfo(auditPath).Length > 8 * 1024 * 1024 ||
            new FileInfo(catalogPath).Length > 1024 * 1024)
            throw new InvalidDataException("Audit or compatibility catalog too large.");
        return VerifyJson(File.ReadAllText(auditPath), File.ReadAllText(catalogPath));
    }

    public static AuditResult VerifySigned(string auditPath, CatalogCache cache, System.Security.Cryptography.ECDsa key, DateTimeOffset now)
    {
        var catalog = cache.Read(key, now);
        if (new FileInfo(auditPath).Length > 8 * 1024 * 1024)
            throw new InvalidDataException("Audit too large.");
        return VerifyJson(File.ReadAllText(auditPath), catalog.PayloadJson);
    }

    private static AuditResult VerifyJson(string auditJson, string catalogJson)
    {
        using var auditDoc = JsonDocument.Parse(auditJson);
        using var catalogDoc = JsonDocument.Parse(catalogJson);
        ManifestReader.RejectDuplicateProperties(auditDoc.RootElement);
        ManifestReader.RejectDuplicateProperties(catalogDoc.RootElement);
        var a = auditDoc.RootElement;
        var catalog = catalogDoc.RootElement;
        if (catalog.GetProperty("schemaVersion").GetInt32() != 1 ||
            catalog.GetProperty("steamAppId").GetString() != "3216520")
            return Fail("Unexpected catalog schema or Steam app.");
        if (a.GetProperty("SteamAppId").GetString() != "3216520" ||
            !a.GetProperty("GameFound").GetBoolean() ||
            a.GetProperty("GameRunning").GetBoolean() ||
            a.GetProperty("Issues").GetArrayLength() != 0)
            return Fail("Audit did not report a clean, stopped Sandcastle installation.");

        var game = a.GetProperty("Game");
        if (!game.GetProperty("SteamManifestMatched").GetBoolean() ||
            game.GetProperty("Engine").GetString() != "Unity" ||
            game.GetProperty("Backend").GetString() != "IL2CPP")
            return Fail("Steam manifest or engine/backend mismatch.");

        var build = game.GetProperty("SteamBuildId").GetString();
        var matches = catalog.GetProperty("builds").EnumerateArray()
            .Where(x => x.GetProperty("buildId").GetString() == build).ToArray();
        if (matches.Length != 1) return Fail("Build not uniquely listed; runtime must remain disabled.");
        var entry = matches[0];
        if (entry.GetProperty("platform").GetString() != "win-x64")
            return Fail("Platform mismatch.");
        var actual = new Dictionary<string, JsonElement>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in game.GetProperty("Fingerprints").EnumerateArray())
        {
            var name = item.GetProperty("File").GetString();
            if (name is null || !actual.TryAdd(name, item)) return Fail("Invalid or duplicate audit fingerprint.");
        }
        var expected = entry.GetProperty("fingerprints");
        foreach (var file in RequiredFingerprints)
        {
            if (!expected.TryGetProperty(file, out var wanted) ||
                !actual.TryGetValue(file, out var found))
                return Fail($"Missing required fingerprint: {file}");
            var expectedHash = wanted.GetString();
            var actualHash = found.GetProperty("SHA256").GetString();
            if (expectedHash is null || !Sha256.IsMatch(expectedHash) || actualHash is null ||
                !string.Equals(expectedHash, actualHash, StringComparison.OrdinalIgnoreCase))
                return Fail($"Fingerprint mismatch: {file}");
        }
        foreach (var file in RequiredFingerprints.Take(3))
            if (actual[file].GetProperty("Machine").GetString() != "x64 (AMD64)")
                return Fail($"Architecture mismatch: {file}");
        var unity = actual["UnityPlayer.dll"].GetProperty("ProductVersion").GetString();
        var expectedUnity = entry.GetProperty("unityVersion").GetString();
        if (expectedUnity is null || unity is null ||
            !(unity == expectedUnity || unity.StartsWith(expectedUnity + " (", StringComparison.Ordinal)))
            return Fail("Unity version mismatch.");
        // Deliberately no 'supported' output; this phase cannot authorize runtime loading.
        return new AuditResult(true, "disabled-unverified",
            $"Audit matches observed baseline {build}. Runtime compatibility has not been tested.");
    }

    private static AuditResult Fail(string reason) => new(false, "disabled", reason);
}
