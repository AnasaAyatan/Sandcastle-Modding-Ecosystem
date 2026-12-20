using System.Net;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Sandcastle.Mods.Infrastructure;

internal static class Phase4Tests
{
    public static void Run(Action<string, Action> test)
    {
        var now = new DateTimeOffset(2026, 12, 20, 12, 0, 0, TimeSpan.Zero);
        string[] files = { "Sandcastle.exe", "UnityPlayer.dll", "GameAssembly.dll",
            @"Sandcastle_Data\il2cpp_data\Metadata\global-metadata.dat", @"Sandcastle_Data\globalgamemanagers" };
        string hash = new('A', 64);
        using var signer = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var key = SignedCatalog.ReadPublicKey(signer.ExportSubjectPublicKeyInfoPem());
        string Timestamp(DateTimeOffset value) => value.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
        string Payload(long seq = 1, DateTimeOffset? issued = null, DateTimeOffset? expires = null, string buildId = "27471280") =>
            JsonSerializer.Serialize(new
            {
                schemaVersion = 1, feedId = "sandcastle.compatibility", steamAppId = "3216520", sequence = seq,
                issuedAtUtc = Timestamp(issued ?? now), expiresAtUtc = Timestamp(expires ?? now.AddDays(1)),
                builds = new[] { new { buildId, platform = "win-x64", unityVersion = "6000.4.10f1",
                    status = "observed-unverified", fingerprints = files.ToDictionary(x => x, _ => hash) } }
            });
        string Envelope(long seq = 1) => SignedCatalog.Seal(Payload(seq), signer, now);
        // Deliberately sign invalid content without using the validating publisher helper.
        string RawSeal(string payload)
        {
            var bytes = Encoding.UTF8.GetBytes(payload);
            var signature = signer.SignData(Encoding.UTF8.GetBytes("SCMM-CATALOG-V1\0").Concat(bytes).ToArray(),
                HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
            return JsonSerializer.Serialize(new { schemaVersion = 1, keyId = SignedCatalog.KeyId(signer),
                algorithm = SignedCatalog.Algorithm, payload = Convert.ToBase64String(bytes), signature = Convert.ToBase64String(signature) });
        }
        void Check(bool condition)
        {
            if (!condition) throw new Exception("assertion failed");
        }
        void Reject(Action action)
        {
            try { action(); }
            catch (Exception e) when (e is InvalidDataException || e is JsonException || e is CryptographicException ||
                e is ArgumentException || e is FormatException || e is IOException) { return; }
            throw new Exception("invalid catalog operation accepted");
        }
        void InCache(Action<CatalogCache, string> action)
        {
            var root = Path.Combine(Path.GetTempPath(), "scmm-catalog-" + Guid.NewGuid().ToString("N"));
            try { action(CatalogCache.Initialize(root, key), root); }
            finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
        }
        string Change(string envelope, string name, string value)
        {
            var obj = JsonNode.Parse(envelope)!.AsObject();
            obj[name] = value;
            return obj.ToJsonString();
        }

        test("signed catalog verifies but never enables runtime", () =>
        {
            var result = SignedCatalog.Verify(Envelope(), key, now);
            Check(result.Sequence == 1 && result.BuildCount == 1 && result.RuntimeStatus == "disabled-unverified");
        });
        test("signed catalog rejects modified payload", () => Reject(() =>
            SignedCatalog.Verify(Change(Envelope(), "payload", Convert.ToBase64String(Encoding.UTF8.GetBytes(Payload(2)))), key, now)));
        test("signed catalog rejects modified signature", () => Reject(() =>
            SignedCatalog.Verify(Change(Envelope(), "signature", Convert.ToBase64String(new byte[64])), key, now)));
        test("signed catalog rejects different pinned key", () =>
        {
            using var other = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            Reject(() => SignedCatalog.Verify(Envelope(), other, now));
        });
        test("pinned key parser rejects private keys and wrong curves", () =>
        {
            Reject(() => { using var ignored = SignedCatalog.ReadPublicKey(signer.ExportPkcs8PrivateKeyPem()); });
            using var other = ECDsa.Create(ECCurve.NamedCurves.nistP384);
            Reject(() => { using var ignored = SignedCatalog.ReadPublicKey(other.ExportSubjectPublicKeyInfoPem()); });
        });
        test("signed catalog rejects algorithm substitution", () => Reject(() =>
            SignedCatalog.Verify(Change(Envelope(), "algorithm", "none"), key, now)));
        test("signed catalog rejects duplicate envelope fields", () => Reject(() =>
            SignedCatalog.Verify(Envelope().Insert(1, "\"schemaVersion\":1,"), key, now)));
        test("signed catalog rejects duplicate signed payload fields", () => Reject(() =>
            SignedCatalog.Verify(RawSeal(Payload().Insert(1, "\"sequence\":1,")), key, now)));
        test("signed catalog rejects unknown signed payload fields", () => Reject(() =>
            SignedCatalog.Verify(RawSeal(Payload().Insert(1, "\"execute\":true,")), key, now)));
        test("signed catalog rejects expiry", () => Reject(() =>
            SignedCatalog.Verify(Envelope(), key, now.AddDays(1))));
        test("signed catalog rejects future issue time", () => Reject(() =>
            SignedCatalog.Verify(RawSeal(Payload(issued: now.AddMinutes(6))), key, now)));
        test("signed catalog rejects excessive validity period", () => Reject(() =>
            SignedCatalog.Verify(RawSeal(Payload(expires: now.AddDays(31))), key, now)));
        test("signed catalog rejects duplicate builds", () =>
        {
            var p = JsonNode.Parse(Payload())!.AsObject();
            var builds = p["builds"]!.AsArray();
            builds.Add(builds[0]!.DeepClone());
            Reject(() => SignedCatalog.Verify(RawSeal(p.ToJsonString()), key, now));
        });
        test("signed catalog rejects invalid fingerprints", () => Reject(() =>
            SignedCatalog.Verify(RawSeal(Payload().Replace(hash, "bad", StringComparison.Ordinal)), key, now)));
        test("signed catalog cannot promote runtime support", () => Reject(() =>
            SignedCatalog.Verify(RawSeal(Payload().Replace("observed-unverified", "supported", StringComparison.Ordinal)), key, now)));
        test("catalog accepts newer sequence and rejects rollback", () => InCache((cache, _) =>
        {
            cache.Import(Envelope(), key, now);
            cache.Import(Envelope(2), key, now);
            Reject(() => cache.Import(Envelope(), key, now));
            Check(cache.Read(key, now).Sequence == 2);
        }));
        test("catalog accepts identical payload but rejects same-sequence equivocation", () => InCache((cache, _) =>
        {
            var first = cache.Import(Envelope(), key, now);
            Check(cache.Import(Envelope(), key, now).PayloadSha256 == first.PayloadSha256);
            Reject(() => cache.Import(SignedCatalog.Seal(Payload(buildId: "99999999"), signer, now), key, now));
            Check(cache.Read(key, now).PayloadSha256 == first.PayloadSha256);
        }));
        test("expired cache blocks reads but retains rollback barrier", () => InCache((cache, _) =>
        {
            cache.Import(Envelope(2), key, now);
            var later = now.AddDays(2);
            Reject(() => cache.Read(key, later));
            string Later(long seq) => SignedCatalog.Seal(Payload(seq, later, later.AddDays(1)), signer, later);
            Reject(() => cache.Import(Later(1), key, later));
            Check(cache.Import(Later(3), key, later).Sequence == 3);
        }));
        test("corrupted cache cannot be silently overwritten", () => InCache((cache, root) =>
        {
            cache.Import(Envelope(), key, now);
            File.WriteAllText(Path.Combine(root, "verified-envelope.json"), "{}");
            Reject(() => cache.Read(key, now));
            Reject(() => cache.Import(Envelope(2), key, now));
        }));
        test("missing cache state fails closed", () => InCache((cache, root) =>
        {
            cache.Import(Envelope(), key, now);
            File.Delete(Path.Combine(root, "verified-envelope.json"));
            Reject(() => cache.Import(Envelope(2), key, now));
        }));
        test("cache pin cannot be changed by supplying another key", () => InCache((cache, _) =>
        {
            using var other = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            Reject(() => cache.Import(SignedCatalog.Seal(Payload(), other, now), other, now));
        }));
        test("cache refuses nonempty or recognized game folders", () => InCache((_, root) =>
        {
            Reject(() => CatalogCache.Initialize(root, key));
            File.WriteAllText(Path.Combine(root, "Sandcastle.exe"), "test fixture only");
            Reject(() => CatalogCache.Initialize(Path.Combine(root, "nested"), key));
        }));
        test("signed audit match remains disabled and unknown build fails", () => InCache((cache, root) =>
        {
            cache.Import(Envelope(), key, now);
            var auditPath = Path.Combine(root, "audit.json");
            void Write(string build) => File.WriteAllText(auditPath, JsonSerializer.Serialize(new
            {
                SteamAppId = "3216520", GameFound = true, GameRunning = false, Issues = Array.Empty<string>(),
                Game = new { SteamManifestMatched = true, Engine = "Unity", Backend = "IL2CPP", SteamBuildId = build,
                    Fingerprints = files.Select(x => new { File = x, SHA256 = hash, Machine = "x64 (AMD64)", ProductVersion = "6000.4.10f1" }) }
            }));
            Write("27471280");
            var result = AuditVerifier.VerifySigned(auditPath, cache, key, now);
            Check(result.BaselineMatches && result.RuntimeStatus == "disabled-unverified");
            Write("99999999");
            Check(!AuditVerifier.VerifySigned(auditPath, cache, key, now).BaselineMatches);
        }));
        const string url = "https://example.invalid/catalog.json";
        string Download(HttpResponseMessage response, string address = url)
        {
            using var client = new HttpClient(new StubHandler(response));
            return CatalogDownloader.DownloadAsync(client, address).GetAwaiter().GetResult();
        }
        test("catalog downloader reads bounded explicit HTTPS response", () =>
            Check(Download(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(Envelope()) }).Length > 0));
        test("catalog downloader refuses redirects", () => Reject(() => Download(new HttpResponseMessage(HttpStatusCode.Redirect))));
        test("catalog downloader rejects unsafe URL forms", () =>
        {
            foreach (var address in new[] { "http://example.invalid", "https://user:pass@example.invalid", "https://example.invalid:444", "https://example.invalid/#fragment", "https://example.invalid/?key=x" })
                Reject(() => Download(new HttpResponseMessage(HttpStatusCode.OK), address));
        });
        test("catalog downloader rejects oversized content", () => Reject(() => Download(new HttpResponseMessage(HttpStatusCode.OK)
            { Content = new ByteArrayContent(new byte[SignedCatalog.MaxEnvelopeBytes + 1]) })));
    }

    private sealed class StubHandler(HttpResponseMessage response) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(response);
    }
}
