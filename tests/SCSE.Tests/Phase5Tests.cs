using System.Security.Cryptography;
using System.Text.Json;
using Sandcastle.Mods.Infrastructure;
using Sandcastle.Mods.Runtime;
using Sandcastle.Mods.Sdk;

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

        DeploymentStage Candidate() => new(1, SdkInfo.ProductVersion, DiagnosticContract.ObservedLoaderSha256,
            DiagnosticContract.AssemblyNames.Select(name => new DeploymentFile(
                name.StartsWith("BepInEx.", StringComparison.Ordinal) ? "loader" : "diagnostic",
                (name.StartsWith("BepInEx.", StringComparison.Ordinal) ? "BepInEx/core/" : "BepInEx/plugins/SCSE/") + name,
                10, new string('A', 64))).ToArray());
        string Evidence(bool enabled = false, string architecture = "X64", string selectedBuild = build, string? changedHash = null) =>
            "[Info   :SCSE & SCMM Diagnostics] " + JsonSerializer.Serialize(new
            {
                schemaVersion = DiagnosticContract.SchemaVersion, eventName = DiagnosticContract.EventName,
                runId = Guid.NewGuid().ToString("N"), observedUtc = DateTimeOffset.UtcNow.ToString("O", System.Globalization.CultureInfo.InvariantCulture),
                productVersion = SdkInfo.ProductVersion, apiVersion = SdkInfo.ApiVersion, buildId = selectedBuild,
                baselineMatches = true, status = "disabled-unverified", runtimeEnabled = enabled,
                reason = "Synthetic test only.", processArchitecture = architecture, operatingSystem = "windows", processId = 123,
                assemblyHashes = DiagnosticContract.AssemblyNames.ToDictionary(x => x, x => x == "SCSE.BepInEx.dll" && changedHash is not null ? changedHash : new string('A', 64))
            });
        void RejectEvidence(Action run)
        {
            try { run(); }
            catch (Exception e) when (e is InvalidDataException || e is JsonException || e is InvalidOperationException) { return; }
            throw new Exception("Invalid evidence accepted.");
        }
        // CI supplies the genuine observed loader stage; only synthetic Steam metadata and inert PE fixtures are used.
        var realStage = Environment.GetEnvironmentVariable("SCMM_TEST_OBSERVED_STAGE");
        if (!string.IsNullOrWhiteSpace(realStage))
            test("genuine loader trial journal installs and recovers synthetic Steam target", () => InFixture((game, acf, observed) =>
            {
                var root = Path.GetDirectoryName(Path.GetDirectoryName(acf)!)!;
                var catalog = Path.Combine(root, "catalog.json");
                File.WriteAllText(catalog, CatalogJson(observed));
                var inventory = Path.Combine(root, "inventory.json");
                RuntimeInventory.Capture(game, catalog, realStage, inventory);
                var source = Directory.CreateDirectory(Path.Combine(root, "BubblebirdStudio", "Sandcastle")).FullName;
                File.WriteAllText(Path.Combine(source, "world.sav"), "inert synthetic save");
                var snapshot = Path.Combine(root, "snapshot");
                SaveProtection.Create(source, snapshot);
                var session = Path.Combine(root, "trial");
                RuntimeLoaderTrial.Install(game, catalog, realStage, inventory, source, snapshot, session);
                Check(File.Exists(Path.Combine(game, "winhttp.dll")));
                Check(!Directory.Exists(Path.Combine(game, "BepInEx", "plugins", "SCSE")));
                Check(File.Exists(Path.Combine(session, "trial.json")));
                File.WriteAllText(Path.Combine(game, "BepInEx", "generated.log"), "generated fixture");
                File.WriteAllText(Path.Combine(game, "unknown.txt"), "unowned fixture");
                var diff = RuntimeLoaderTrial.Recover(session);
                Check(!diff.Unchanged && diff.AddedFiles.SequenceEqual(new[] { "unknown.txt" }));
                Check(File.ReadAllText(Path.Combine(session, "quarantine", "BepInEx", "generated.log")) == "generated fixture");
                Check(File.ReadAllText(Path.Combine(source, "world.sav")) == "inert synthetic save");
                File.Delete(Path.Combine(game, "unknown.txt")); // synthetic fixture only
                Check(RuntimeLoaderTrial.Recover(session).Unchanged);
                // Genuine normal diagnostic adapter must not be accepted by preview-only mode.
                RuntimeLoaderTrial.CheckAdapterMode(realStage, includeDiagnostic: true, uiPreview: false);
                bool wrongModeRejected = false;
                try { RuntimeLoaderTrial.CheckAdapterMode(realStage, includeDiagnostic: true, uiPreview: true); }
                catch (InvalidDataException) { wrongModeRejected = true; }
                Check(wrongModeRejected);
                var diagnosticSession = Path.Combine(root, "diagnostic-trial");
                RuntimeLoaderTrial.Install(game, catalog, realStage, inventory, source, snapshot, diagnosticSession, includeDiagnostic: true);
                var pluginDir = Path.Combine(game, "BepInEx", "plugins", "SCSE");
                Check(Directory.GetFiles(pluginDir).Length == 3);
                Check(File.Exists(Path.Combine(pluginDir, "SCSE.BepInEx.dll")));
                Check(JsonDocument.Parse(File.ReadAllText(Path.Combine(diagnosticSession, "trial.json"))).RootElement.GetProperty("SchemaVersion").GetInt32() == 2);
                Check(RuntimeLoaderTrial.Recover(diagnosticSession).Unchanged);
                Check(File.Exists(Path.Combine(diagnosticSession, "quarantine", "BepInEx", "plugins", "SCSE", "SCSE.BepInEx.dll")));
                Check(RuntimeLoaderTrial.Recover(diagnosticSession).Unchanged);
            }));
        test("reviewed loader descriptor selects 794 and retires 793 for new trials", () =>
        {
            Check(DiagnosticContract.ObservedLoaderBuild == 794);
            Check(DiagnosticContract.ObservedLoaderArchive.Contains("be.794+54792c7"));
            Check(DiagnosticContract.ObservedLoaderBytes == 40460870);
            Check(DiagnosticContract.IsTrialLoader(DiagnosticContract.ObservedLoaderSha256));
            Check(!DiagnosticContract.IsTrialLoader(DiagnosticContract.RetiredLoader793Sha256));
            Check(DiagnosticContract.IsTrialLoader(DiagnosticContract.RetiredLoader793Sha256, recoveryOnly: true));
            Check(!DiagnosticContract.IsTrialLoader(new string('A', 64), recoveryOnly: true));
        });
        test("runtime assembly fingerprint uses compatible streaming SHA256 and preserves file", () => InFixture((game, _, _) =>
        {
            string path = Path.Combine(game, "test-assembly.dll");
            File.WriteAllBytes(path, new byte[] { 97, 98, 99 });
            Check(DiagnosticContract.FingerprintAssemblyFile(path) == "BA7816BF8F01CFEA414140DE5DAE2223B00361A396177A9CB410FF61F20015AD");
            Check(File.ReadAllBytes(path).SequenceEqual(new byte[] { 97, 98, 99 }));
        }));
        test("runtime assembly fingerprint refuses empty files and missing location", () => InFixture((game, _, _) =>
        {
            string path = Path.Combine(game, "empty.dll");
            File.WriteAllBytes(path, Array.Empty<byte>());
            RejectEvidence(() => DiagnosticContract.FingerprintAssemblyFile(path));
            RejectEvidence(() => DiagnosticContract.FingerprintAssemblyFile(""));
            RejectEvidence(() => DiagnosticContract.FingerprintAssemblyFile(game));
        }));
        test("matching synthetic diagnostic record never authorizes runtime", () => InFixture((game, _, catalog) =>
        {
            var result = RuntimeEvidence.Evaluate(Candidate(), InstallationProbe.Inspect(game, catalog), Evidence());
            Check(result.EvidenceMatched && result.Status == "matching-diagnostic-record-unverified" && !result.RuntimeEnabled && !result.InstallAuthorized);
        }));
        test("runtime evidence rejects different loader archive and product", () => InFixture((game, _, catalog) =>
        {
            var expected = InstallationProbe.Inspect(game, catalog);
            var bad = Candidate() with { LoaderSha256 = new string('B',64), ProductVersion = "0.1.0" };
            Check(RuntimeEvidence.Evaluate(bad, expected, Evidence()).Issues.Length == 2);
        }));
        test("runtime evidence rejects changed assemblies, wrong architecture, active runtime and wrong build", () => InFixture((game, _, catalog) =>
        {
            var result = RuntimeEvidence.Evaluate(Candidate(), InstallationProbe.Inspect(game, catalog),
                Evidence(true, "Arm64", "99999999", new string('B', 64)));
            Check(!result.EvidenceMatched && result.Issues.Length == 4);
        }));
        test("runtime evidence refuses a currently changed game even with matching log", () => InFixture((game, _, catalog) =>
        {
            File.AppendAllText(Path.Combine(game, "GameAssembly.dll"), "tampered");
            Check(!RuntimeEvidence.Evaluate(Candidate(), InstallationProbe.Inspect(game, catalog), Evidence()).EvidenceMatched);
        }));
        test("runtime evidence rejects missing, repeated and duplicate-field records", () => InFixture((game, _, catalog) =>
        {
            var probe = InstallationProbe.Inspect(game, catalog);
            RejectEvidence(() => RuntimeEvidence.Evaluate(Candidate(), probe, "old log"));
            RejectEvidence(() => RuntimeEvidence.Evaluate(Candidate(), probe, Evidence() + "\n" + Evidence()));
            RejectEvidence(() => RuntimeEvidence.Evaluate(Candidate(), probe, Evidence().Replace(@"""schemaVersion"":2", @"""schemaVersion"":2,""schemaVersion"":2")));
        }));
        test("runtime evidence rejects oversized and malformed records", () => InFixture((game, _, catalog) =>
        {
            var probe = InstallationProbe.Inspect(game, catalog);
            RejectEvidence(() => RuntimeEvidence.Evaluate(Candidate(), probe, DiagnosticContract.EventName));
            RejectEvidence(() => RuntimeEvidence.Evaluate(Candidate(), probe, Evidence() + new string('x', 17000)));
            RejectEvidence(() => RuntimeEvidence.Evaluate(Candidate(), probe, Evidence(changedHash: "invalid")));
        }));
        test("whole installation diff reports additions removals modifications and directory changes", () =>
        {
            var h = new string('A', 64);
            var original = new RuntimeInventoryManifest(1, build, DateTimeOffset.UtcNow, new[] { "old" },
                new[] { new RuntimeInventoryFile("old/game.dat", 10, h), new RuntimeInventoryFile("keep.dat", 2, h) });
            var now = new RuntimeInventoryManifest(1, build, DateTimeOffset.UtcNow, new[] { "new" },
                new[] { new RuntimeInventoryFile("new/log.txt", 3, h), new RuntimeInventoryFile("keep.dat", 4, h) });
            var diff = RuntimeInventory.Difference(original, now, true);
            Check(!diff.Unchanged && diff.AddedFiles.Single() == "new/log.txt" && diff.RemovedFiles.Single() == "old/game.dat" &&
                diff.ChangedFiles.Single() == "keep.dat" && diff.AddedDirectories.Single() == "new" && diff.RemovedDirectories.Single() == "old");
        });
        test("whole installation diff fails closed on changed build or malformed paths", () =>
        {
            var m = new RuntimeInventoryManifest(1, build, DateTimeOffset.UtcNow, Array.Empty<string>(),
                new[] { new RuntimeInventoryFile("keep.dat", 2, new string('A', 64)) });
            Check(RuntimeInventory.Difference(m, m, true).Unchanged);
            Check(!RuntimeInventory.Difference(m, m with { BuildId = "999" }, true).Unchanged);
            Check(!RuntimeInventory.Difference(m, m, false).Unchanged);
            RejectEvidence(() => RuntimeInventory.Difference(m, m with { Files = new[] { new RuntimeInventoryFile("../outside", 2, new string('A', 64)) } }, true));
        });
        test("whole inventory compare scans actual synthetic tree without writing to it", () => InFixture((game, acf, catalog) =>
        {
            string Relative(string path) => Path.GetRelativePath(game, path).Replace(Path.DirectorySeparatorChar, '/');
            var root = Path.GetDirectoryName(acf)!;
            var observationPath = Path.Combine(root, "test-observation.json");
            File.WriteAllText(observationPath, CatalogJson(catalog));
            var baselinePath = Path.Combine(root, "inventory.json");
            var m = new RuntimeInventoryManifest(1, build, DateTimeOffset.UtcNow,
                Directory.GetDirectories(game, "*", SearchOption.AllDirectories).Select(Relative).ToArray(),
                Directory.GetFiles(game, "*", SearchOption.AllDirectories).Select(x => new RuntimeInventoryFile(Relative(x),
                    new FileInfo(x).Length, Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(x))))).ToArray());
            File.WriteAllText(baselinePath, JsonSerializer.Serialize(m, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase }));
            Check(RuntimeInventory.Compare(game, observationPath, baselinePath).Unchanged);
            Directory.CreateDirectory(Path.Combine(game, "BepInEx"));
            File.WriteAllText(Path.Combine(game, "BepInEx", "LogOutput.log"), "synthetic loader output");
            var diff = RuntimeInventory.Compare(game, observationPath, baselinePath);
            Check(!diff.Unchanged && diff.ObservationMatches && diff.AddedFiles.Single() == "BepInEx/LogOutput.log" &&
                diff.AddedDirectories.Single() == "BepInEx" && File.ReadAllText(Path.Combine(game, "BepInEx", "LogOutput.log")) == "synthetic loader output");
        }));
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
