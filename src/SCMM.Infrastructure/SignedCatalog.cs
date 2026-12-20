using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Sandcastle.Mods.Infrastructure;

public sealed record CatalogDocument(long Sequence, DateTimeOffset IssuedAtUtc,
    DateTimeOffset ExpiresAtUtc, string PayloadSha256, int BuildCount, string PayloadJson)
{
    public string RuntimeStatus => "disabled-unverified";
}

public static class SignedCatalog
{
    public const int MaxEnvelopeBytes = 2 * 1024 * 1024;
    public const int MaxPayloadBytes = 1024 * 1024;
    public const string Algorithm = "ECDSA-P256-SHA256-P1363";
    private static readonly UTF8Encoding Utf8 = new(false, true);
    private static readonly byte[] Domain = Utf8.GetBytes("SCMM-CATALOG-V1\0");
    private static readonly string[] Fingerprints =
    {
        "Sandcastle.exe", "UnityPlayer.dll", "GameAssembly.dll",
        @"Sandcastle_Data\il2cpp_data\Metadata\global-metadata.dat",
        @"Sandcastle_Data\globalgamemanagers"
    };

    public static ECDsa ReadPublicKey(string pem)
    {
        if (pem.Length > 4096 || !pem.TrimStart().StartsWith("-----BEGIN PUBLIC KEY-----", StringComparison.Ordinal) ||
            !pem.TrimEnd().EndsWith("-----END PUBLIC KEY-----", StringComparison.Ordinal) ||
            pem.Split("-----BEGIN ", StringSplitOptions.None).Length != 2 ||
            pem.Split("-----END ", StringSplitOptions.None).Length != 2)
            throw new InvalidDataException("Expected exactly one public SubjectPublicKeyInfo PEM.");
        var key = ECDsa.Create();
        try { key.ImportFromPem(pem); ValidateKey(key); return key; }
        catch { key.Dispose(); throw; }
    }

    public static string KeyId(ECDsa key)
    {
        ValidateKey(key);
        return Convert.ToHexString(SHA256.HashData(key.ExportSubjectPublicKeyInfo()));
    }

    private static void ValidateKey(ECDsa key)
    {
        if (key.KeySize != 256 || key.ExportParameters(false).Curve.Oid.Value != "1.2.840.10045.3.1.7")
            throw new InvalidDataException("Only named NIST P-256 keys are accepted.");
    }

    private static byte[] SignedBytes(byte[] payload) => Domain.Concat(payload).ToArray();

    // Intended for trusted offline publisher tooling and tests. Never stores a key.
    public static string Seal(string payloadJson, ECDsa signer, DateTimeOffset now)
    {
        var payload = Utf8.GetBytes(payloadJson);
        _ = ParsePayload(payload, now, true);
        var keyId = KeyId(signer);
        var signature = signer.SignData(SignedBytes(payload), HashAlgorithmName.SHA256,
            DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        return JsonSerializer.Serialize(new { schemaVersion = 1, keyId, algorithm = Algorithm,
            payload = Convert.ToBase64String(payload), signature = Convert.ToBase64String(signature) });
    }

    public static CatalogDocument Verify(string envelope, ECDsa publicKey, DateTimeOffset now) =>
        VerifyInternal(envelope, publicKey, now, true);

    internal static CatalogDocument VerifyInternal(string envelope, ECDsa publicKey, DateTimeOffset now, bool fresh)
    {
        if (Utf8.GetByteCount(envelope) > MaxEnvelopeBytes)
            throw new InvalidDataException("Catalog envelope too large.");
        using var doc = JsonDocument.Parse(envelope, new JsonDocumentOptions { MaxDepth = 12 });
        var e = doc.RootElement;
        ManifestReader.RejectDuplicateProperties(e);
        Fields(e, "schemaVersion", "keyId", "algorithm", "payload", "signature");
        if (e.GetProperty("schemaVersion").GetInt32() != 1 ||
            e.GetProperty("algorithm").GetString() != Algorithm ||
            e.GetProperty("keyId").GetString() != KeyId(publicKey))
            throw new InvalidDataException("Unrecognized envelope version, algorithm or pinned key.");
        var payload = Base64(e.GetProperty("payload"), MaxPayloadBytes);
        var signature = Base64(e.GetProperty("signature"), 64);
        if (signature.Length != 64 || !publicKey.VerifyData(SignedBytes(payload), signature,
                HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation))
            throw new InvalidDataException("Catalog signature verification failed.");
        return ParsePayload(payload, now, fresh);
    }

    private static byte[] Base64(JsonElement value, int max)
    {
        var encoded = value.GetString() ?? throw new InvalidDataException("Missing base64.");
        if (encoded.Length > ((max + 2) / 3) * 4)
            throw new InvalidDataException("Encoded value too large.");
        var bytes = Convert.FromBase64String(encoded);
        if (bytes.Length > max || Convert.ToBase64String(bytes) != encoded)
            throw new InvalidDataException("Noncanonical or oversized base64.");
        return bytes;
    }

    private static CatalogDocument ParsePayload(byte[] bytes, DateTimeOffset now, bool fresh)
    {
        if (bytes.Length > MaxPayloadBytes) throw new InvalidDataException("Catalog payload too large.");
        var json = Utf8.GetString(bytes);
        using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 12 });
        var p = doc.RootElement;
        ManifestReader.RejectDuplicateProperties(p);
        Fields(p, "schemaVersion", "feedId", "steamAppId", "sequence", "issuedAtUtc", "expiresAtUtc", "builds");
        if (p.GetProperty("schemaVersion").GetInt32() != 1 ||
            p.GetProperty("feedId").GetString() != "sandcastle.compatibility" ||
            p.GetProperty("steamAppId").GetString() != "3216520")
            throw new InvalidDataException("Unexpected catalog identity.");
        var sequence = p.GetProperty("sequence").GetInt64();
        var issued = ParseTime(p.GetProperty("issuedAtUtc"));
        var expires = ParseTime(p.GetProperty("expiresAtUtc"));
        if (sequence <= 0 || expires <= issued || expires - issued > TimeSpan.FromDays(30))
            throw new InvalidDataException("Invalid sequence or validity period.");
        if (fresh && (issued - now > TimeSpan.FromMinutes(5) || expires <= now))
            throw new InvalidDataException("Catalog expired or not yet valid.");
        var builds = p.GetProperty("builds");
        if (builds.ValueKind != JsonValueKind.Array || builds.GetArrayLength() > 1000)
            throw new InvalidDataException("Invalid build list.");
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var b in builds.EnumerateArray())
        {
            Fields(b, "buildId", "platform", "unityVersion", "status", "fingerprints");
            var id = b.GetProperty("buildId").GetString();
            if (id is null || !Regex.IsMatch(id, @"\A[1-9][0-9]{0,19}\z") || !ids.Add(id) ||
                b.GetProperty("platform").GetString() != "win-x64" ||
                b.GetProperty("status").GetString() != "observed-unverified")
                throw new InvalidDataException("Invalid, duplicate, or unsupported build entry.");
            var unity = b.GetProperty("unityVersion").GetString();
            if (unity is null || !Regex.IsMatch(unity, @"\A[0-9]{1,5}\.[0-9]{1,5}\.[0-9]{1,5}[abfp][0-9]{1,5}\z"))
                throw new InvalidDataException("Invalid Unity version.");
            var fingerprints = b.GetProperty("fingerprints");
            Fields(fingerprints, Fingerprints);
            foreach (var file in Fingerprints)
            {
                var hash = fingerprints.GetProperty(file).GetString();
                if (hash is null || !Regex.IsMatch(hash, @"\A[0-9a-fA-F]{64}\z"))
                    throw new InvalidDataException("Invalid build fingerprint.");
            }
        }
        return new CatalogDocument(sequence, issued, expires, Convert.ToHexString(SHA256.HashData(bytes)),
            builds.GetArrayLength(), json);
    }

    private static DateTimeOffset ParseTime(JsonElement value)
    {
        if (!DateTimeOffset.TryParseExact(value.GetString(), "yyyy-MM-dd'T'HH:mm:ss'Z'",
                CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var result))
            throw new InvalidDataException("Use exact UTC timestamps (yyyy-MM-ddTHH:mm:ssZ).");
        return result;
    }

    private static void Fields(JsonElement value, params string[] names)
    {
        if (value.ValueKind != JsonValueKind.Object) throw new InvalidDataException("Expected JSON object.");
        var expected = new HashSet<string>(names, StringComparer.Ordinal);
        foreach (var property in value.EnumerateObject())
            if (!expected.Remove(property.Name)) throw new InvalidDataException($"Unexpected field: {property.Name}");
        if (expected.Count != 0) throw new InvalidDataException($"Missing fields: {string.Join(", ", expected)}");
    }
}
