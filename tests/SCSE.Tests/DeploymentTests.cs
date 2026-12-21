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
        test("runtime inventory capture rejects synthetic loader stage before writing", () =>
            Fixture((zip, plugins, stage, target, hash) =>
            {
                DiagnosticStage.Create(zip, hash, plugins, stage);
                var inventory = Path.Combine(target, "inventory.json");
                Reject(() => RuntimeInventory.Capture(target, "unused.json", stage, inventory));
                Check(!File.Exists(inventory));
            }));
        test("real-trial payload includes loader only, excludes diagnostic", () =>
            Fixture((zip, plugins, stage, target, hash) =>
            {
                var candidate = DiagnosticStage.Create(zip, hash, plugins, stage);
                var payload = Path.Combine(Path.GetDirectoryName(target)!, "payload");
                Directory.CreateDirectory(payload);
                RuntimeLoaderTrial.PreparePayload(stage, payload, candidate);
                Check(!Directory.Exists(Path.Combine(payload, "BepInEx", "plugins", "SCSE")));
                Check(Directory.GetFiles(payload, "*", SearchOption.AllDirectories).Length == loaderNames.Length);
            }));
        test("diagnostic trial adds only the three staged diagnostic assemblies and quarantines them", () =>
            Fixture((zip, plugins, stage, target, hash) =>
            {
                var candidate = DiagnosticStage.Create(zip, hash, plugins, stage);
                var parent = Path.GetDirectoryName(target)!;
                var payload = Directory.CreateDirectory(Path.Combine(parent, "payload")).FullName;
                var quarantine = Directory.CreateDirectory(Path.Combine(parent, "quarantine")).FullName;
                var sentinel = Path.Combine(target, "original.txt");
                File.WriteAllText(sentinel, "preserve");
                RuntimeLoaderTrial.PreparePayload(stage, payload, candidate, includeDiagnostic: true);
                var roots = RuntimeLoaderTrial.Roots(candidate);
                Check(Directory.GetFiles(payload, "*", SearchOption.AllDirectories).Length == loaderNames.Length + pluginNames.Length);
                RuntimeLoaderTrial.InstallRoots(target, payload, roots);
                foreach (var name in pluginNames)
                    Check(File.ReadAllText(Path.Combine(target, "BepInEx", "plugins", "SCSE", name)) == "fake diagnostic " + name);
                RuntimeLoaderTrial.RecoverRoots(target, payload, quarantine, roots);
                RuntimeLoaderTrial.RecoverRoots(target, payload, quarantine, roots);
                Check(Directory.GetFileSystemEntries(target).SequenceEqual(new[] { sentinel }));
                foreach (var name in pluginNames)
                    Check(File.ReadAllText(Path.Combine(quarantine, "BepInEx", "plugins", "SCSE", name)) == "fake diagnostic " + name);
            }));
        test("diagnostic trial rejects changed diagnostic bytes before moving any roots", () =>
            Fixture((zip, plugins, stage, target, hash) =>
            {
                var candidate = DiagnosticStage.Create(zip, hash, plugins, stage);
                var payload = Directory.CreateDirectory(Path.Combine(Path.GetDirectoryName(target)!, "payload")).FullName;
                File.AppendAllText(Path.Combine(stage, "diagnostic", "BepInEx", "plugins", "SCSE", pluginNames[0]), "tampered");
                Reject(() => RuntimeLoaderTrial.PreparePayload(stage, payload, candidate, includeDiagnostic: true));
                Check(!Directory.EnumerateFileSystemEntries(target).Any());
            }));
        test("real-trial root move and quarantine preserve original and generated files", () =>
            Fixture((zip, plugins, stage, target, hash) =>
            {
                var candidate = DiagnosticStage.Create(zip, hash, plugins, stage);
                var parent = Path.GetDirectoryName(target)!;
                var payload = Directory.CreateDirectory(Path.Combine(parent, "payload")).FullName;
                var quarantine = Directory.CreateDirectory(Path.Combine(parent, "quarantine")).FullName;
                var sentinel = Path.Combine(target, "original.txt");
                File.WriteAllText(sentinel, "preserve");
                RuntimeLoaderTrial.PreparePayload(stage, payload, candidate);
                var roots = RuntimeLoaderTrial.Roots(candidate);
                Check(roots[^1] == "winhttp.dll");
                RuntimeLoaderTrial.InstallRoots(target, payload, roots);
                File.WriteAllText(Path.Combine(target, "BepInEx", "LogOutput.log"), "generated");
                RuntimeLoaderTrial.RecoverRoots(target, payload, quarantine, roots);
                RuntimeLoaderTrial.RecoverRoots(target, payload, quarantine, roots);
                Check(File.ReadAllText(sentinel) == "preserve");
                Check(Directory.GetFileSystemEntries(target).SequenceEqual(new[] { sentinel }));
                Check(File.ReadAllText(Path.Combine(quarantine, "BepInEx", "LogOutput.log")) == "generated");
                Check(File.Exists(Path.Combine(quarantine, "winhttp.dll")));
            }));
        test("real-trial collision refuses all moves", () =>
            Fixture((zip, plugins, stage, target, hash) =>
            {
                var candidate = DiagnosticStage.Create(zip, hash, plugins, stage);
                var payload = Directory.CreateDirectory(Path.Combine(Path.GetDirectoryName(target)!, "payload")).FullName;
                RuntimeLoaderTrial.PreparePayload(stage, payload, candidate);
                File.WriteAllText(Path.Combine(target, "winhttp.dll"), "existing");
                Reject(() => RuntimeLoaderTrial.InstallRoots(target, payload, RuntimeLoaderTrial.Roots(candidate)));
                Check(File.ReadAllText(Path.Combine(target, "winhttp.dll")) == "existing");
                Check(!Directory.Exists(Path.Combine(target, "BepInEx")));
            }));
        test("real-trial interrupted move recovery cannot take a pending colliding root", () =>
            Fixture((zip, plugins, stage, target, hash) =>
            {
                var candidate = DiagnosticStage.Create(zip, hash, plugins, stage);
                var parent = Path.GetDirectoryName(target)!;
                var payload = Directory.CreateDirectory(Path.Combine(parent, "payload")).FullName;
                var quarantine = Directory.CreateDirectory(Path.Combine(parent, "quarantine")).FullName;
                RuntimeLoaderTrial.PreparePayload(stage, payload, candidate);
                Directory.Move(Path.Combine(payload, "BepInEx"), Path.Combine(target, "BepInEx"));
                File.WriteAllText(Path.Combine(target, "winhttp.dll"), "external");
                RuntimeLoaderTrial.RecoverRoots(target, payload, quarantine, RuntimeLoaderTrial.Roots(candidate));
                Check(File.ReadAllText(Path.Combine(target, "winhttp.dll")) == "external");
                Check(Directory.Exists(Path.Combine(quarantine, "BepInEx")));
                Check(File.Exists(Path.Combine(payload, "winhttp.dll")));
            }));
        test("real-trial recovery preserves root that reappears after quarantine", () =>
            Fixture((zip, plugins, stage, target, hash) =>
            {
                var candidate = DiagnosticStage.Create(zip, hash, plugins, stage);
                var parent = Path.GetDirectoryName(target)!;
                var payload = Directory.CreateDirectory(Path.Combine(parent, "payload")).FullName;
                var quarantine = Directory.CreateDirectory(Path.Combine(parent, "quarantine")).FullName;
                RuntimeLoaderTrial.PreparePayload(stage, payload, candidate);
                var roots = RuntimeLoaderTrial.Roots(candidate);
                RuntimeLoaderTrial.InstallRoots(target, payload, roots);
                RuntimeLoaderTrial.RecoverRoots(target, payload, quarantine, roots);
                File.WriteAllText(Path.Combine(target, "winhttp.dll"), "external");
                RuntimeLoaderTrial.RecoverRoots(target, payload, quarantine, roots);
                Check(File.ReadAllText(Path.Combine(target, "winhttp.dll")) == "external");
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
        void LabFixture(Action<string, string, string, string, string> work) =>
            Fixture((zip, plugins, stage, _, hash) =>
            {
                DiagnosticStage.Create(zip, hash, plugins, stage);
                var lab = Path.Combine(Path.GetDirectoryName(stage)!, "lab");
                DeploymentLab.Create(stage, lab);
                work(zip, plugins, stage, lab, hash);
            });
        test("lab persists loader and diagnostics separately then rolls back", () =>
            LabFixture((_, _, stage, lab, _) =>
            {
                var r = DeploymentLab.Open(lab).Status();
                Check(r.State == "empty" && r.LoaderFiles == 0 && !r.RuntimeEnabled && !r.InstallAuthorized);
                r = DeploymentLab.Open(lab).Install(stage, "loader");
                Check(r.State == "loader-installed" && r.LoaderFiles == loaderNames.Length && r.DiagnosticFiles == 0);
                r = DeploymentLab.Open(lab).Install(stage, "diagnostic");
                Check(r.State == "diagnostic-installed" && r.DiagnosticFiles == pluginNames.Length);
                r = DeploymentLab.Open(lab).Recover();
                Check(r.State == "rolled-back" && r.LoaderFiles + r.DiagnosticFiles == 0 && r.OriginalPreserved);
                Check(DeploymentLab.Open(lab).Recover().State == "rolled-back");
            }));
        test("lab rejects out-of-order and duplicate phases", () =>
            LabFixture((_, _, stage, lab, _) =>
            {
                Reject(() => DeploymentLab.Open(lab).Install(stage, "diagnostic"));
                DeploymentLab.Open(lab).Install(stage, "loader");
                Reject(() => DeploymentLab.Open(lab).Install(stage, "loader"));
                Check(DeploymentLab.Open(lab).Status().State == "loader-installed");
            }));
        test("lab recovers interrupted loader transaction without original stage", () =>
            LabFixture((_, _, stage, lab, _) =>
            {
                Reject(() => DeploymentLab.Open(lab).InstallInternal(stage, "loader", 2));
                var r = DeploymentLab.Open(lab).Status();
                Check(r.State == "installing-loader" && r.LoaderFiles == 2);
                Directory.Delete(stage, true);
                Check(DeploymentLab.Open(lab).Recover().State == "rolled-back");
            }));
        test("lab recovers interrupted diagnostic transaction", () =>
            LabFixture((_, _, stage, lab, _) =>
            {
                DeploymentLab.Open(lab).Install(stage, "loader");
                Reject(() => DeploymentLab.Open(lab).InstallInternal(stage, "diagnostic", 1));
                var r = DeploymentLab.Open(lab).Status();
                Check(r.State == "installing-diagnostic" && r.LoaderFiles == loaderNames.Length && r.DiagnosticFiles == 1);
                r = DeploymentLab.Open(lab).Recover();
                Check(r.LoaderFiles + r.DiagnosticFiles == 0 && r.OriginalPreserved);
            }));
        test("lab resumes interrupted rollback from persisted journal", () =>
            LabFixture((_, _, stage, lab, _) =>
            {
                DeploymentLab.Open(lab).Install(stage, "loader");
                DeploymentLab.Open(lab).Install(stage, "diagnostic");
                Reject(() => DeploymentLab.Open(lab).RecoverInternal(2));
                var r = DeploymentLab.Open(lab).Status();
                Check(r.State == "rolling-back" && r.LoaderFiles + r.DiagnosticFiles == loaderNames.Length + pluginNames.Length - 2);
                Check(DeploymentLab.Open(lab).Recover().State == "rolled-back");
            }));
        test("lab refuses changed payload before deleting other files", () =>
            LabFixture((_, _, stage, lab, _) =>
            {
                DeploymentLab.Open(lab).Install(stage, "loader");
                var changed = Path.Combine(lab, "target", "winhttp.dll");
                File.AppendAllText(changed, "changed");
                Reject(() => DeploymentLab.Open(lab).Recover());
                Check(File.Exists(Path.Combine(lab, "target", "doorstop_config.ini")) && File.ReadAllText(changed).EndsWith("changed"));
            }));
        test("lab refuses unlisted file without removing it", () =>
            LabFixture((_, _, stage, lab, _) =>
            {
                DeploymentLab.Open(lab).Install(stage, "loader");
                var unexpected = Path.Combine(lab, "target", "unexpected.txt");
                File.WriteAllText(unexpected, "preserve");
                Reject(() => DeploymentLab.Open(lab).Recover());
                Check(File.ReadAllText(unexpected) == "preserve" && File.Exists(Path.Combine(lab, "target", "winhttp.dll")));
            }));
        test("lab refuses modified original sentinel", () =>
            LabFixture((_, _, stage, lab, _) =>
            {
                DeploymentLab.Open(lab).Install(stage, "loader");
                File.AppendAllText(Path.Combine(lab, "target", "original-game-fixture.txt"), "changed");
                Reject(() => DeploymentLab.Open(lab).Recover());
                Check(File.Exists(Path.Combine(lab, "target", "winhttp.dll")));
            }));
        test("lab refuses existing or recognized game-adjacent targets", () =>
            LabFixture((_, _, stage, lab, _) =>
            {
                Reject(() => DeploymentLab.Create(stage, lab));
                var parent = Path.Combine(Path.GetDirectoryName(lab)!, "fake-game");
                Directory.CreateDirectory(parent);
                File.WriteAllText(Path.Combine(parent, "Sandcastle.exe"), "fixture");
                Reject(() => DeploymentLab.Create(stage, Path.Combine(parent, "lab")));
                Reject(() => DeploymentLab.Open(Path.Combine(lab, "target")).Recover());
            }));
        test("lab refuses corrupt and missing journal", () =>
            LabFixture((_, _, _, lab, _) =>
            {
                var journal = Path.Combine(lab, "journal.json");
                File.WriteAllText(journal, "{}");
                Reject(() => DeploymentLab.Open(lab).Recover());
                File.Delete(journal);
                Reject(() => DeploymentLab.Open(lab).Recover());
            }));
        test("lab refuses a different validated stage", () =>
            LabFixture((zip, plugins, stage, lab, hash) =>
            {
                File.AppendAllText(Path.Combine(plugins, "SCSE.Runtime.dll"), "different");
                var other = Path.Combine(Path.GetDirectoryName(stage)!, "other-stage");
                DiagnosticStage.Create(zip, hash, plugins, other);
                Reject(() => DeploymentLab.Open(lab).Install(other, "loader"));
                Check(DeploymentLab.Open(lab).Status().State == "empty");
            }));
        test("lab removes reserved incomplete-copy file only during interruption", () =>
            LabFixture((_, _, stage, lab, _) =>
            {
                Reject(() => DeploymentLab.Open(lab).InstallInternal(stage, "loader", 2));
                var pending = Path.Combine(lab, ".pending");
                File.WriteAllText(pending, "incomplete copy");
                Check(DeploymentLab.Open(lab).Recover().State == "rolled-back" && !File.Exists(pending));
            }));
        test("lab can rehearse previous reviewed stage metadata", () =>
            Fixture((zip, plugins, stage, _, hash) =>
            {
                DiagnosticStage.Create(zip, hash, plugins, stage);
                var manifest = Path.Combine(stage, "deployment.json");
                var obj = JsonNode.Parse(File.ReadAllText(manifest))!.AsObject();
                obj["productVersion"] = "0.5.1";
                File.WriteAllText(manifest, obj.ToJsonString());
                var lab = Path.Combine(Path.GetDirectoryName(stage)!, "lab");
                Check(DeploymentLab.Create(stage, lab).CandidateVersion == "0.5.1");
                Check(DeploymentLab.Open(lab).Install(stage, "loader").CandidateVersion == "0.5.1");
                Check(DeploymentLab.Open(lab).Recover().OriginalPreserved);
            }));
        test("lab serializes operations via exclusive lock", () =>
            LabFixture((_, _, _, lab, _) =>
            {
                using var held = new FileStream(Path.Combine(lab, ".lock"), FileMode.Open, FileAccess.ReadWrite, FileShare.None);
                Reject(() => DeploymentLab.Open(lab).Recover());
            }));
        test("lab refuses a directory replacing a recorded file", () =>
            LabFixture((_, _, stage, lab, _) =>
            {
                Reject(() => DeploymentLab.Open(lab).InstallInternal(stage, "loader", 2));
                var r = DiagnosticStage.Inspect(stage);
                var remaining = r.Files.Where(f => f.Phase == "loader").Skip(2).First();
                Directory.CreateDirectory(Path.Combine(lab, "target", remaining.Path.Replace('/', Path.DirectorySeparatorChar)));
                Reject(() => DeploymentLab.Open(lab).Recover());
                Check(Directory.Exists(Path.Combine(lab, "target", remaining.Path.Replace('/', Path.DirectorySeparatorChar))));
            }));
    }
}
