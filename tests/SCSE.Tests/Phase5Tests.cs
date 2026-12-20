using System.Security.Cryptography;
using System.Text.Json;
using Sandcastle.Mods.Infrastructure;
using Sandcastle.Mods.Runtime;

internal static class Phase5Tests
{
    public static void Run(Action<string, Action> test)
    {
        const string build = "27471280";
        const string manifest = """
            "AppState"
            {
              "appid" "3216520"
              "installdir" "Sandcastle"
              "StateFlags" "4"
              "buildid" "27471280"
              "TargetBuildID" "0"
              "BytesToDownload" "0"
              "BytesDownloaded" "0"
              "InstalledDepots" { "123" { "manifest" "456" } }
            }
            """;
        void Check(bool condition)
        {
            if (!condition) throw new Exception("assertion failed");
        }
        void InFixture(Action<string, string, IReadOnlyList<ObservedBuild>> action)
        {
            var root = Path.Combine(Path.GetTempPath(), "scse-probe-" + Guid.NewGuid().ToString("N"));
            try
            {
                var steam = Path.Combine(root, "steamapps");
                var game = Path.Combine(steam, "common", "Sandcastle");
                Directory.CreateDirectory(game);
                var acf = Path.Combine(steam, "appmanifest_3216520.acf");
                File.WriteAllText(acf, manifest);
                var hashes = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (var file in InstallationProbe.RequiredFiles)
                {
                    var path = Path.Combine(game, file.Replace('\\', Path.DirectorySeparatorChar));
                    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                    byte[] data;
                    if (file.EndsWith(".exe", StringComparison.Ordinal) || file.EndsWith(".dll", StringComparison.Ordinal))
                    {
                        // Minimal synthetic PE header, never executable or copied from a game.
                        data = new byte[128];
                        data[0] = 0x4D; data[1] = 0x5A; data[0x3C] = 64;
                        data[64] = 0x50; data[65] = 0x45;
                        data[68] = 0x64; data[69] = 0x86;
                        data[84] = 2; data[88] = 0x0B; data[89] = 0x02;
                    }
                    else data = new byte[] { 1, 2, 3, 4 };
                    File.WriteAllBytes(path, data);
                    hashes.Add(file, Convert.ToHexString(SHA256.HashData(data)));
                }
                action(game, acf, new[] { new ObservedBuild(build, "6000.4.10f1", hashes) });
            }
            finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
        }
        void BadManifest(string updated) => InFixture((game, acf, catalog) =>
        {
            File.WriteAllText(acf, updated);
            var result = InstallationProbe.Inspect(game, catalog);
            Check(!result.BaselineMatches && !result.RuntimeEnabled);
        });
        void RejectCatalog(string json)
        {
            try { RuntimeCatalogReader.Read(json); }
            catch (Exception e) when (e is InvalidDataException || e is JsonException || e is InvalidOperationException) { return; }
            throw new Exception("Invalid catalog accepted.");
        }
        string CatalogJson(IReadOnlyList<ObservedBuild> catalog) => JsonSerializer.Serialize(new
        {
            schemaVersion = 1, steamAppId = "3216520", builds = catalog.Select(x => new
            {
                buildId = x.BuildId, platform = "win-x64", unityVersion = x.UnityVersion,
                status = "observed-unverified", fingerprints = x.Fingerprints
            })
        });

        test("live probe matches only observed synthetic installation, never enables runtime", () => InFixture((game, _, catalog) =>
        {
            var result = InstallationProbe.Inspect(game, catalog);
            Check(result.BuildId == build && result.BaselineMatches && result.Status == "disabled-unverified" && !result.RuntimeEnabled);
        }));
        test("probe does not create or modify installation files", () => InFixture((game, acf, catalog) =>
        {
            var steam = Path.GetDirectoryName(acf)!;
            Dictionary<string, string> Snapshot() => Directory.EnumerateFiles(steam, "*", SearchOption.AllDirectories)
                .ToDictionary(x => x, x => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(x))));
            var old = Snapshot();
            Check(InstallationProbe.Inspect(game, catalog).BaselineMatches);
            var current = Snapshot();
            Check(old.Count == current.Count && old.All(x => current.TryGetValue(x.Key, out var h) && h == x.Value));
        }));
        test("probe rejects changed Steam build", () => BadManifest(manifest.Replace(build, "99999999", StringComparison.Ordinal)));
        test("probe rejects wrong Steam app ID", () => BadManifest(manifest.Replace("3216520", "123", StringComparison.Ordinal)));
        test("probe rejects wrong Steam install folder", () => BadManifest(manifest.Replace("\"Sandcastle\"", "\"Other\"", StringComparison.Ordinal)));
        test("probe rejects Steam state indicating update", () => BadManifest(manifest.Replace("\"StateFlags\" \"4\"", "\"StateFlags\" \"6\"", StringComparison.Ordinal)));
        test("probe rejects mismatching target build", () => BadManifest(manifest.Replace("\"TargetBuildID\" \"0\"", "\"TargetBuildID\" \"99999999\"", StringComparison.Ordinal)));
        test("probe rejects incomplete download", () => BadManifest(manifest.Replace("\"BytesToDownload\" \"0\"", "\"BytesToDownload\" \"100\"", StringComparison.Ordinal)));
        test("probe rejects duplicate manifest key regardless of case", () => BadManifest(manifest.Replace("\"buildid\"", "\"BUILDID\" \"27471280\" \"buildid\"", StringComparison.Ordinal)));
        test("probe rejects trailing manifest data", () => BadManifest(manifest + " \"extra\" \"value\""));
        test("probe rejects missing required binary", () => InFixture((game, _, catalog) =>
        {
            File.Delete(Path.Combine(game, "GameAssembly.dll"));
            Check(!InstallationProbe.Inspect(game, catalog).BaselineMatches);
        }));
        test("probe rejects changed non-PE file", () => InFixture((game, _, catalog) =>
        {
            File.AppendAllText(Path.Combine(game, "Sandcastle_Data", "globalgamemanagers"), "changed");
            Check(!InstallationProbe.Inspect(game, catalog).BaselineMatches);
        }));
        test("probe rejects wrong architecture even if digest matches", () => InFixture((game, _, catalog) =>
        {
            var path = Path.Combine(game, "GameAssembly.dll");
            var data = File.ReadAllBytes(path); data[68] = 0x4C; data[69] = 0x01; File.WriteAllBytes(path, data);
            var hashes = catalog[0].Fingerprints.ToDictionary(x => x.Key, x => x.Value);
            hashes["GameAssembly.dll"] = Convert.ToHexString(SHA256.HashData(data));
            Check(!InstallationProbe.Inspect(game, new[] { new ObservedBuild(build, "6000.4.10f1", hashes) }).BaselineMatches);
        }));
        test("probe rejects non-Steam directory", () => InFixture((game, _, catalog) =>
            Check(!InstallationProbe.Inspect(Path.GetDirectoryName(game)!, catalog).BaselineMatches)));
        test("probe rejects ambiguous observations", () => InFixture((game, _, catalog) =>
            Check(!InstallationProbe.Inspect(game, new[] { catalog[0], catalog[0] }).BaselineMatches)));
        test("catalog reader produces usable strict observation", () => InFixture((game, _, catalog) =>
            Check(InstallationProbe.Inspect(game, RuntimeCatalogReader.Read(CatalogJson(catalog))).BaselineMatches)));
        test("catalog reader rejects duplicate field", () => InFixture((_, _, catalog) =>
            RejectCatalog(CatalogJson(catalog).Insert(1, "\"schemaVersion\":1,"))));
        test("catalog reader rejects runtime support promotion", () => InFixture((_, _, catalog) =>
            RejectCatalog(CatalogJson(catalog).Replace("observed-unverified", "supported", StringComparison.Ordinal))));
        test("catalog reader rejects added fingerprint", () => InFixture((_, _, catalog) =>
            RejectCatalog(CatalogJson(catalog).Replace("\"fingerprints\":{", "\"fingerprints\":{\"extra\":\"fake\",", StringComparison.Ordinal))));
    }
}
