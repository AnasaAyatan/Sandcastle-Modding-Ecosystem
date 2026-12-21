using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Sandcastle.Mods.Infrastructure;

internal static class DeploymentTests
{
    public static void Run(Action<string, Action> test)
    {
        string[] loaderNames = { "winhttp.dll", "doorstop_config.ini", "BepInEx/core/BepInEx.Core.dll",
            "BepInEx/core/BepInEx.Unity.IL2CPP.dll", "dotnet/runtime.dll", ".doorstop_version" };
        string[] pluginNames = { "SCSE.BepInEx.dll", "SCSE.Runtime.dll", "SCSE.Sdk.dll" };
        void Check(bool ok)
        {
            if (!ok) throw new Exception("Assertion failed.");
        }
        void Reject(Action work)
        {
            try { work(); }
            catch (Exception e) when (e is InvalidDataException || e is IOException || e is System.Text.Json.JsonException) { return; }
            throw new Exception("Invalid staging operation accepted.");
        }
        void Fixture(Action<string, string, string, string, string> work,
            string? extra = null, bool link = false, string? omit = null)
        {
            var root = Path.Combine(Path.GetTempPath(), "scmm-stage-test-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            try
            {
                var zip = Path.Combine(root, "fixture.zip");
                var plugins = Path.Combine(root, "plugin-output");
                var stage = Path.Combine(root, "staged");
                var target = Path.Combine(root, "target");
                Directory.CreateDirectory(plugins);
                Directory.CreateDirectory(target);
                foreach (var name in pluginNames) File.WriteAllText(Path.Combine(plugins, name), "fake diagnostic " + name);
                using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
                {
                    foreach (var name in loaderNames.Where(x => x != omit).Concat(extra is null ? Array.Empty<string>() : new[] { extra }))
                    {
                        var entry = archive.CreateEntry(name);
                        if (link && name == extra) entry.ExternalAttributes = (0xA000 << 16);
                        using var writer = new StreamWriter(entry.Open());
                        writer.Write("synthetic fixture only " + name);
                    }
                }
                var hash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(zip)));
                work(zip, plugins, stage, target, hash);
            }
            finally { Directory.Delete(root, true); }
        }
        test("diagnostic stage copies only loader and three explicit plugin files", () =>
            Fixture((zip, plugins, stage, _, hash) =>
            {
                File.WriteAllText(Path.Combine(plugins, "unrelated.dll"), "not staged");
                var result = DiagnosticStage.Create(zip, hash, plugins, stage);
                Check(result.Files.Length == loaderNames.Length + pluginNames.Length);
                Check(DiagnosticStage.Inspect(stage).Files.Length == result.Files.Length);
                Check(!result.Files.Any(f => f.Path.Contains("unrelated", StringComparison.Ordinal)));
            }));
        test("stage rejects wrong SHA256 before creating staging directory", () =>
            Fixture((zip, plugins, stage, _, _) =>
            {
                Reject(() => DiagnosticStage.Create(zip, new string('A', 64), plugins, stage));
                Check(!Directory.Exists(stage));
            }));
        test("stage rejects path traversal before writing", () =>
            Fixture((zip, plugins, stage, _, hash) =>
            {
                Reject(() => DiagnosticStage.Create(zip, hash, plugins, stage));
                Check(!Directory.Exists(stage));
            }, extra: "../escape.dll"));
        test("stage rejects unreviewed game root content", () =>
            Fixture((zip, plugins, stage, _, hash) => Reject(() => DiagnosticStage.Create(zip, hash, plugins, stage)),
                extra: "Sandcastle.exe"));
        test("stage rejects loader-supplied plugins", () =>
            Fixture((zip, plugins, stage, _, hash) => Reject(() => DiagnosticStage.Create(zip, hash, plugins, stage)),
                extra: "BepInEx/plugins/evil.dll"));
        test("stage rejects symbolic link entries", () =>
            Fixture((zip, plugins, stage, _, hash) => Reject(() => DiagnosticStage.Create(zip, hash, plugins, stage)),
                extra: "dotnet/link.dll", link: true));
        test("stage rejects case collisions", () =>
            Fixture((zip, plugins, stage, _, hash) => Reject(() => DiagnosticStage.Create(zip, hash, plugins, stage)),
                extra: "BepInEx/core/bepinex.core.dll"));
        test("stage rejects missing IL2CPP loader binary", () =>
            Fixture((zip, plugins, stage, _, hash) => Reject(() => DiagnosticStage.Create(zip, hash, plugins, stage)),
                omit: "BepInEx/core/BepInEx.Unity.IL2CPP.dll"));
        test("stage rejects missing diagnostic DLL", () =>
            Fixture((zip, plugins, stage, _, hash) =>
            {
                File.Delete(Path.Combine(plugins, "SCSE.Runtime.dll"));
                Reject(() => DiagnosticStage.Create(zip, hash, plugins, stage));
            }));
        test("stage refuses existing directory even when empty", () =>
            Fixture((zip, plugins, stage, _, hash) =>
            {
                Directory.CreateDirectory(stage);
                Reject(() => DiagnosticStage.Create(zip, hash, plugins, stage));
            }));
        test("stage refuses recognized game nesting", () =>
            Fixture((zip, plugins, _, target, hash) =>
            {
                File.WriteAllText(Path.Combine(target, "Sandcastle.exe"), "fixture");
                Reject(() => DiagnosticStage.Create(zip, hash, plugins, Path.Combine(target, "stage")));
            }));
        test("stage inspection rejects changed loader bytes", () =>
            Fixture((zip, plugins, stage, _, hash) =>
            {
                DiagnosticStage.Create(zip, hash, plugins, stage);
                File.AppendAllText(Path.Combine(stage, "loader", "winhttp.dll"), "tampered");
                Reject(() => DiagnosticStage.Inspect(stage));
            }));
        test("stage inspector rejects unlisted payload", () =>
            Fixture((zip, plugins, stage, _, hash) =>
            {
                DiagnosticStage.Create(zip, hash, plugins, stage);
                File.WriteAllText(Path.Combine(stage, "surprise.dll"), "extra");
                Reject(() => DiagnosticStage.Inspect(stage));
            }));
        test("stage inspector rejects missing or unsafe manifest path", () =>
            Fixture((zip, plugins, stage, _, hash) =>
            {
                DiagnosticStage.Create(zip, hash, plugins, stage);
                var manifest = Path.Combine(stage, "deployment.json");
                var obj = JsonNode.Parse(File.ReadAllText(manifest))!.AsObject();
                obj["files"]![0]!["path"] = "../escape";
                File.WriteAllText(manifest, obj.ToJsonString());
                Reject(() => DiagnosticStage.Inspect(stage));
                File.Delete(manifest);
                Reject(() => DiagnosticStage.Inspect(stage));
            }));
        test("deployment plan never modifies target and never authorizes install", () =>
            Fixture((zip, plugins, stage, target, hash) =>
            {
                DiagnosticStage.Create(zip, hash, plugins, stage);
                string sentinel = Path.Combine(target, "original.txt");
                File.WriteAllText(sentinel, "preserve");
                var result = DiagnosticStage.Plan(stage, target);
                Check(result.NoCollisions && !result.RuntimeEnabled && !result.InstallAuthorized);
                Check(Directory.GetFiles(target).SequenceEqual(new[] { sentinel }) && File.ReadAllText(sentinel) == "preserve");
            }));
        test("plan fails closed on loader-owned directory and root collisions", () =>
            Fixture((zip, plugins, stage, target, hash) =>
            {
                DiagnosticStage.Create(zip, hash, plugins, stage);
                Directory.CreateDirectory(Path.Combine(target, "BepInEx"));
                File.WriteAllText(Path.Combine(target, "winhttp.dll"), "already present");
                var result = DiagnosticStage.Plan(stage, target);
                Check(!result.NoCollisions && result.Collisions.SequenceEqual(new[] { "BepInEx", "winhttp.dll" }));
                Check(File.ReadAllText(Path.Combine(target, "winhttp.dll")) == "already present");
            }));
        test("plan rejects overlap with stage", () =>
            Fixture((zip, plugins, stage, _, hash) =>
            {
                DiagnosticStage.Create(zip, hash, plugins, stage);
                Reject(() => DiagnosticStage.Plan(stage, stage));
            }));
        test("synthetic rollback rehearsal preserves original file and removes exact added files", () =>
            Fixture((zip, plugins, stage, _, hash) =>
            {
                var candidate = DiagnosticStage.Create(zip, hash, plugins, stage);
                var report = DiagnosticStage.Rehearse(stage);
                Check(report.InstalledFiles == candidate.Files.Length &&
                    report.RemovedFiles == candidate.Files.Length && report.OriginalPreserved && !report.RuntimeEnabled);
                Check(DiagnosticStage.Inspect(stage).Files.Length == candidate.Files.Length);
            }));
    }
}
