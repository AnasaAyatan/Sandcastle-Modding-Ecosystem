using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using Sandcastle.Mods.Infrastructure;

internal static class Phase3Tests
{
    private const string Build = "27471280";

    private const string SettingsFixture = """
        {"schemaVersion":1,"settings":[
        {"key":"enabled","label":"Enabled","kind":"boolean","default":"true"},
        {"key":"limit","label":"Limit","kind":"integer","default":"10","min":1,"max":100},
        {"key":"mode","label":"Mode","kind":"choice","default":"normal","choices":["normal","fast"]},
        {"key":"label","label":"Label","kind":"text","default":"castle","maxLength":16}
        ]}
        """;

    public static void Run(Action<string, Action> test)
    {
        test("package verifies digest and regular payload", () => Fixture(dir =>
        {
            var p = Zip(dir, "example.a");
            var result = PackageInspector.Inspect(p.Path, p.Hash);
            Check(result.Manifest.Id == "example.a" && result.FileCount == 2 && result.ArchiveSha256 == p.Hash);
        }));
        test("incorrect archive digest blocked", () => Fixture(dir =>
        {
            var p = Zip(dir, "example.a");
            Reject(() => PackageInspector.Inspect(p.Path, new string('0', 64)));
        }));
        test("zip traversal, absolute, backslash and reserved device paths rejected", () => Fixture(dir =>
        {
            foreach (var name in new[] { "payload/../escape.txt", "/payload/absolute.txt",
                @"payload\escape.txt", "payload/COM1.txt", "payload/trailing." })
            {
                var p = Zip(dir, "example.a", extra: new[] { name });
                Reject(() => PackageInspector.Inspect(p.Path, p.Hash));
            }
        }));
        test("zip case collisions and file-directory collisions rejected", () => Fixture(dir =>
        {
            foreach (var paths in new[] { new[] { "payload/A.txt", "payload/a.txt" },
                new[] { "payload/dir", "payload/dir/item.txt" },
                new[] { "payload/Sub/a.txt", "payload/sub/b.txt" } })
            {
                var p = Zip(dir, "example.a", extra: paths);
                Reject(() => PackageInspector.Inspect(p.Path, p.Hash));
            }
        }));
        test("archive symbolic link rejected", () => Fixture(dir =>
        {
            var p = Zip(dir, "example.a", link: true);
            Reject(() => PackageInspector.Inspect(p.Path, p.Hash));
        }));
        test("archive unexpected root entries rejected", () => Fixture(dir =>
        {
            var p = Zip(dir, "example.a", extra: new[] { "other.txt" });
            Reject(() => PackageInspector.Inspect(p.Path, p.Hash));
        }));
        test("package missing payload is rejected", () => Fixture(dir =>
        {
            var p = Zip(dir, "example.a", payload: false);
            Reject(() => PackageInspector.Inspect(p.Path, p.Hash));
        }));
        test("invalid manifest ID rejected before install", () => Fixture(dir =>
        {
            var p = Zip(dir, "bad id");
            Reject(() => PackageInspector.Inspect(p.Path, p.Hash));
        }));
        test("vault initialization protects nonempty directories", () => Fixture(dir =>
        {
            var path = Path.Combine(dir, "existing"); Directory.CreateDirectory(path);
            File.WriteAllText(Path.Combine(path, "keep.txt"), "keep");
            Reject(() => PackageVault.Initialize(path));
            Check(File.ReadAllText(Path.Combine(path, "keep.txt")) == "keep");
        }));
        test("vault refuses recognized game directories", () => Fixture(dir =>
        {
            var game = Path.Combine(dir, "game"); Directory.CreateDirectory(game);
            File.WriteAllText(Path.Combine(game, "Sandcastle.exe"), "synthetic test marker");
            Reject(() => PackageVault.Initialize(Path.Combine(game, "vault")));
            Check(!Directory.Exists(Path.Combine(game, "vault")));
        }));
        test("install stages archive disabled and idempotent", () => Fixture(dir =>
        {
            var v = NewVault(dir); var p = Zip(dir, "example.a");
            v.Install(p.Path, p.Hash); var before = v.Inventory();
            v.Install(p.Path, p.Hash); var after = v.Inventory();
            Check(before.Revision == 1 && after.Revision == 1 && after.Packages.Count == 1 &&
                !after.Packages[0].Enabled && !after.RuntimeEnabled);
            Check(File.Exists(Path.Combine(dir, "vault", "archives", p.Hash + ".zip")));
            Check(!Directory.EnumerateDirectories(Path.Combine(dir, "vault", "archives")).Any(), "payload extracted");
        }));
        test("invalid package leaves inventory unchanged", () => Fixture(dir =>
        {
            var v = NewVault(dir); var p = Zip(dir, "example.a", extra: new[] { "payload/../escape.txt" });
            Reject(() => v.Install(p.Path, p.Hash));
            Check(v.Inventory().Revision == 0 && v.Inventory().Packages.Count == 0);
            Check(!Directory.EnumerateFiles(Path.Combine(dir, "vault", "archives")).Any());
        }));
        test("enabled dependency required and sorted first", () => Fixture(dir =>
        {
            var v = NewVault(dir); var a = Zip(dir, "example.a"); var b = Zip(dir, "example.b", dependency: "example.a");
            v.Install(a.Path, a.Hash); v.Install(b.Path, b.Hash);
            Reject(() => v.SetEnabled(b.Hash, true, Build));
            Check(v.Inventory().Revision == 2);
            v.SetEnabled(a.Hash, true, Build);
            var plan = v.SetEnabled(b.Hash, true, Build);
            Check(plan.IsValid && plan.Order.SequenceEqual(new[] { "example.a", "example.b" }));
            Reject(() => v.SetEnabled(a.Hash, false, Build));
            Check(v.Inventory().Packages.All(p => p.Enabled));
        }));
        test("UI draft dependency review blocks broken selection without mutation", () => Fixture(dir =>
        {
            var v = NewVault(dir); var a = Zip(dir, "example.a"); var b = Zip(dir, "example.b", dependency: "example.a");
            v.Install(a.Path,a.Hash); v.Install(b.Path,b.Hash);
            v.SetEnabled(a.Hash,true,Build); v.SetEnabled(b.Hash,true,Build);
            var view = v.UiView(Build);
            var draft = new UiLibraryDraft(1,UiLibraryViewReader.Digest(view),"selection",view.ActiveProfile,new[] { b.Hash });
            var review = v.ReviewUiDraft(draft,Build);
            Check(!review.PlanValid && !review.Applied && v.Inventory().Revision == view.Revision);
            Reject(() => v.ReviewUiDraft(draft,Build,apply:true));
            Check(v.Inventory().Packages.All(p => p.Enabled));
            var valid = draft with { SelectedHashes = System.Array.Empty<string>() };
            Check(v.ReviewUiDraft(valid,Build).PlanValid);
            Check(v.ReviewUiDraft(valid,Build,apply:true).Applied);
            Check(v.Inventory().Revision == view.Revision+1 && v.Inventory().Packages.All(p => !p.Enabled));
            Reject(() => v.ReviewUiDraft(valid,Build,apply:true));
            v.Rollback(Build);
            Check(v.Inventory().Packages.All(p => p.Enabled));
        }));
        test("UI profile draft rejects wrong vault and stale revision and commits atomically", () => Fixture(dir =>
        {
            var v = NewVault(dir);
            var other = PackageVault.Initialize(Path.Combine(dir,"other"));
            v.CreateProfile("vanilla",false);
            other.CreateProfile("vanilla",false);
            var view = v.UiView(Build);
            var draft = new UiLibraryDraft(1,UiLibraryViewReader.Digest(view),"switch-profile","vanilla",System.Array.Empty<string>());
            Reject(() => other.ReviewUiDraft(draft,Build,apply:true));
            Check(v.ReviewUiDraft(draft,Build).TargetProfile == "vanilla");
            Check(v.Inventory().ActiveProfile == "default");
            Check(v.ReviewUiDraft(draft,Build,apply:true).Applied);
            Check(v.Inventory().ActiveProfile == "vanilla" && v.Inventory().Revision == view.Revision + 1);
            Reject(() => v.ReviewUiDraft(draft,Build,apply:true));
        }));
        test("ambiguous enabled versions rejected but both may be stored", () => Fixture(dir =>
        {
            var v = NewVault(dir); var a = Zip(dir, "example.a"); var b = Zip(dir, "example.a", version: "1.1.0");
            v.Install(a.Path, a.Hash); v.Install(b.Path, b.Hash); v.SetEnabled(a.Hash, true, Build);
            Reject(() => v.SetEnabled(b.Hash, true, Build));
            Check(v.Inventory().Packages.Count == 2 && v.Inventory().Packages.Count(p => p.Enabled) == 1);
        }));
        test("incompatible build blocks enabling without changing revision", () => Fixture(dir =>
        {
            var v = NewVault(dir); var p = Zip(dir, "example.a");
            v.Install(p.Path, p.Hash);
            Reject(() => v.SetEnabled(p.Hash, true, "99999999"));
            Check(v.Inventory().Revision == 1 && !v.Inventory().Packages[0].Enabled);
        }));
        test("uninstall retains archive and rollback restores package", () => Fixture(dir =>
        {
            var v = NewVault(dir); var p = Zip(dir, "example.a"); v.Install(p.Path, p.Hash);
            v.Uninstall(p.Hash);
            Check(v.Inventory().Packages.Count == 0 && File.Exists(Path.Combine(dir, "vault", "archives", p.Hash + ".zip")));
            Check(v.Rollback(Build).IsValid && v.Inventory().Packages.Count == 1 && v.Inventory().Revision == 3);
        }));
        test("enabled package cannot be uninstalled; disable all is safe", () => Fixture(dir =>
        {
            var v = NewVault(dir); var p = Zip(dir, "example.a"); v.Install(p.Path, p.Hash); v.SetEnabled(p.Hash, true, Build);
            Reject(() => v.Uninstall(p.Hash));
            v.DisableAll(); Check(v.Plan(Build).Order.Count == 0);
            Check(v.Rollback(Build).Order.SequenceEqual(new[] { "example.a" }));
        }));
        test("tampered retained archive blocks rollback", () => Fixture(dir =>
        {
            var v = NewVault(dir); var p = Zip(dir, "example.a"); v.Install(p.Path, p.Hash); v.Uninstall(p.Hash);
            File.AppendAllText(Path.Combine(dir, "vault", "archives", p.Hash + ".zip"), "tampered");
            Reject(() => v.Rollback(Build));
            Check(v.Inventory().Revision == 2 && v.Inventory().Packages.Count == 0);
        }));
        test("tampered installed archive blocks activation and listing", () => Fixture(dir =>
        {
            var v = NewVault(dir); var p = Zip(dir, "example.a"); v.Install(p.Path, p.Hash);
            File.AppendAllText(Path.Combine(dir, "vault", "archives", p.Hash + ".zip"), "tampered");
            Reject(() => v.SetEnabled(p.Hash, true, Build));
            Reject(() => v.Inventory());
            v.DisableAll();
            Check(v.Plan(Build).Order.Count == 0);
        }));
        test("desktop vault rejects known save and nested workspace locations", () => Fixture(dir =>
        {
            var saves = Path.Combine(dir, "BubblebirdStudio", "Sandcastle");
            Directory.CreateDirectory(saves);
            Reject(() => PackageVault.Initialize(Path.Combine(saves, "vault")));
            Check(!Directory.EnumerateFileSystemEntries(saves).Any());
            var vault = NewVault(dir);
            Reject(() => PackageVault.Initialize(Path.Combine(dir, "vault", "nested")));
            Check(vault.Inventory().Revision == 0);
            foreach (var marker in new[] { ".scmm-lab", ".scmm-catalog", "deployment.json" })
            {
                var workspace = Path.Combine(dir, Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(workspace);
                File.WriteAllText(Path.Combine(workspace, marker), "fixture");
                Reject(() => PackageVault.Initialize(Path.Combine(workspace, "vault")));
                Check(Directory.GetFileSystemEntries(workspace).Length == 1);
            }
        }));
        test("desktop snapshot returns a coherent inventory and load plan", () => Fixture(dir =>
        {
            var v = NewVault(dir); var a = Zip(dir, "example.a"); var b = Zip(dir, "example.b", dependency: "example.a");
            v.Install(a.Path, a.Hash); v.Install(b.Path, b.Hash);
            v.SetEnabled(a.Hash, true, Build); v.SetEnabled(b.Hash, true, Build);
            var snapshot = v.Snapshot(Build);
            Check(snapshot.Inventory.Revision == 4 && snapshot.Inventory.Packages.Count(p => p.Enabled) == 2);
            Check(snapshot.Plan is { IsValid: true } && snapshot.Plan.Order.SequenceEqual(new[] { "example.a", "example.b" }));
            Check(!snapshot.RuntimeEnabled);
        }));
        test("desktop snapshot supports missing and incompatible target builds without mutating state", () => Fixture(dir =>
        {
            var v = NewVault(dir); var a = Zip(dir, "example.a"); v.Install(a.Path, a.Hash);
            v.SetEnabled(a.Hash, true, Build);
            Check(v.Snapshot(null).Plan is null);
            var bad = v.Snapshot("99999999");
            Check(bad.Plan is { IsValid: false } && bad.Inventory.Packages.Single().Enabled && bad.Inventory.Revision == 2);
            Check(v.Inventory().Revision == 2);
        }));
        test("desktop snapshot refuses a changed archive even when not enabled", () => Fixture(dir =>
        {
            var v = NewVault(dir); var a = Zip(dir, "example.a"); v.Install(a.Path, a.Hash);
            File.AppendAllText(Path.Combine(dir, "vault", "archives", a.Hash + ".zip"), "changed");
            Reject(() => v.Snapshot(Build));
        }));
        test("legacy v1 vault reads unchanged, migrates only on a mutation and rolls back", () => Fixture(dir =>
        {
            var v = NewVault(dir); var a = Zip(dir, "example.a"); v.Install(a.Path, a.Hash);
            var path = Path.Combine(dir, "vault", "state.json");
            var legacy = JsonSerializer.Serialize(new { schemaVersion = 1, revision = 1, installed = new[] { a.Hash }, enabled = new[] { a.Hash } });
            File.WriteAllText(path, legacy);
            var view = v.Inventory();
            Check(view.ActiveProfile == "default" && view.Profiles.Single().EnabledCount == 1 && view.Packages.Single().Enabled);
            Check(File.ReadAllText(path) == legacy);
            v.CreateProfile("builder", true);
            using var migrated = JsonDocument.Parse(File.ReadAllText(path));
            Check(migrated.RootElement.GetProperty("schemaVersion").GetInt32() == 3);
            Check(v.Inventory().Profiles.Count == 2);
            Check(v.Rollback(Build).IsValid && v.Inventory().Profiles.Count == 1 && v.Inventory().Packages.Single().Enabled);
        }));
        test("empty and cloned profiles are independent", () => Fixture(dir =>
        {
            var v = NewVault(dir); var a = Zip(dir, "example.a"); v.Install(a.Path, a.Hash); v.SetEnabled(a.Hash, true, Build);
            v.CreateProfile("builder", true); v.CreateProfile("vanilla", false);
            Check(v.Inventory().ActiveProfile == "default" && v.Inventory().Profiles.Count == 3);
            v.SwitchProfile("builder", Build); v.SetEnabled(a.Hash, false, Build);
            v.SwitchProfile("vanilla", Build); Check(v.Plan(Build).Order.Count == 0);
            v.SwitchProfile("default", Build); Check(v.Inventory().Packages.Single().Enabled);
            Check(v.Inventory().Profiles.Single(x => x.Name == "builder").EnabledCount == 0);
        }));
        test("switch rejects incompatible stored selections without changing active revision", () => Fixture(dir =>
        {
            var v = NewVault(dir); var a = Zip(dir, "example.a"); v.Install(a.Path, a.Hash); v.SetEnabled(a.Hash, true, Build);
            v.CreateProfile("builder", true); v.CreateProfile("vanilla", false); v.SwitchProfile("vanilla", Build);
            var before = v.Inventory();
            Reject(() => v.SwitchProfile("builder", "99999999"));
            Check(v.Inventory().Revision == before.Revision && v.Inventory().ActiveProfile == "vanilla");
        }));
        test("profile names duplicates and protected deletion rejected", () => Fixture(dir =>
        {
            var v = NewVault(dir); v.CreateProfile("builder", false);
            foreach (var bad in new[] { "", "Bad", "../escape", "white space", new string('a', 49) })
                Reject(() => v.CreateProfile(bad, false));
            Reject(() => v.CreateProfile("builder", false));
            Reject(() => v.DeleteProfile("default"));
            v.SwitchProfile("builder", Build);
            Reject(() => v.DeleteProfile("builder")); Reject(() => v.SwitchProfile("missing", Build));
            Check(v.Inventory().Profiles.Count == 2);
        }));
        test("remove refuses packages pinned in inactive profiles", () => Fixture(dir =>
        {
            var v = NewVault(dir); var a = Zip(dir, "example.a"); v.Install(a.Path, a.Hash); v.SetEnabled(a.Hash, true, Build);
            v.CreateProfile("builder", true); v.SetEnabled(a.Hash, false, Build);
            Reject(() => v.Uninstall(a.Hash));
            v.DeleteProfile("builder"); v.Uninstall(a.Hash);
            Check(v.Inventory().Packages.Count == 0);
        }));
        test("atomic version change affects only active profile and supports rollback", () => Fixture(dir =>
        {
            var v = NewVault(dir); var old = Zip(dir, "example.a"); var newer = Zip(dir, "example.a", version: "2.0.0");
            v.Install(old.Path, old.Hash); v.Install(newer.Path, newer.Hash); v.SetEnabled(old.Hash, true, Build);
            v.CreateProfile("builder", true); v.SwitchProfile("builder", Build);
            var before = v.Inventory().Revision;
            var plan = v.ReplaceVersion(old.Hash, newer.Hash, Build);
            Check(plan.IsValid && v.Inventory().Revision == before + 1 && v.Inventory().Packages.Single(p => p.Enabled).Hash == newer.Hash);
            v.Rollback(Build); Check(v.Inventory().Packages.Single(p => p.Enabled).Hash == old.Hash);
            v.ReplaceVersion(old.Hash, newer.Hash, Build); v.SwitchProfile("default", Build);
            Check(v.Inventory().Packages.Single(p => p.Enabled).Hash == old.Hash);
            v.SwitchProfile("builder", Build); Check(v.Inventory().Packages.Single(p => p.Enabled).Hash == newer.Hash);
        }));
        test("version switch refuses a different mod or same version", () => Fixture(dir =>
        {
            var v = NewVault(dir); var a = Zip(dir, "example.a"); var b = Zip(dir, "example.b");
            var altered = Zip(dir, "example.a", extra: new[] { "payload/extra.txt" });
            v.Install(a.Path, a.Hash); v.Install(b.Path, b.Hash); v.Install(altered.Path, altered.Hash); v.SetEnabled(a.Hash, true, Build);
            var before = v.Inventory().Revision;
            Reject(() => v.ReplaceVersion(a.Hash, b.Hash, Build));
            Reject(() => v.ReplaceVersion(a.Hash, altered.Hash, Build));
            Reject(() => v.ReplaceVersion(a.Hash, a.Hash, Build));
            Check(v.Inventory().Revision == before);
        }));
        test("version switch rejects a replacement that breaks the load plan", () => Fixture(dir =>
        {
            var v = NewVault(dir); var a = Zip(dir, "example.a"); var newer = Zip(dir, "example.a", version: "2.0.0", dependency: "example.missing");
            v.Install(a.Path, a.Hash); v.Install(newer.Path, newer.Hash); v.SetEnabled(a.Hash, true, Build);
            var before = v.Inventory().Revision;
            Reject(() => v.ReplaceVersion(a.Hash, newer.Hash, Build));
            Check(v.Inventory().Revision == before && v.Inventory().Packages.Single(p => p.Enabled).Hash == a.Hash);
        }));
        test("stale desktop revisions cannot mutate a different active profile", () => Fixture(dir =>
        {
            var v = NewVault(dir); var a = Zip(dir, "example.a"); v.Install(a.Path, a.Hash);
            var rev = v.Inventory().Revision; v.CreateProfile("builder", false); v.SwitchProfile("builder", Build);
            Reject(() => v.SetEnabled(a.Hash, true, Build, rev)); Reject(() => v.Uninstall(a.Hash, rev));
            Reject(() => v.CreateProfile("stale", false, rev));
            Check(v.Inventory().ActiveProfile == "builder" && !v.Inventory().Packages.Single().Enabled);
        }));
        test("profile state rejects duplicate names and uninstalled references", () => Fixture(dir =>
        {
            var v = NewVault(dir); var path = Path.Combine(dir, "vault", "state.json");
            void Write(object profiles) => File.WriteAllText(path, JsonSerializer.Serialize(new
            { schemaVersion = 2, revision = 0, installed = Array.Empty<string>(), activeProfile = "default", profiles }));
            Write(new[] { new { name = "default", enabled = Array.Empty<string>() }, new { name = "default", enabled = Array.Empty<string>() } });
            Reject(() => v.Inventory());
            Write(new[] { new { name = "default", enabled = new[] { new string('A', 64) } } });
            Reject(() => v.Inventory());
            Write(new[] { new { name = "other", enabled = Array.Empty<string>() } });
            Reject(() => v.Inventory());
        }));
        test("profile count bounded and rollback restores deleted profile", () => Fixture(dir =>
        {
            var v = NewVault(dir);
            for (int i = 1; i < 32; i++) v.CreateProfile("p" + i, false);
            Reject(() => v.CreateProfile("overflow", false));
            v.DeleteProfile("p1"); Check(v.Inventory().Profiles.Count == 31);
            v.Rollback(Build); Check(v.Inventory().Profiles.Count == 32 && v.Inventory().Profiles.Any(p => p.Name == "p1"));
        }));
        test("settings declaration reads four data-only kinds", () => Fixture(dir =>
        {
            var p = Zip(dir, "example.settings", settings: SettingsFixture);
            var declarations = PackageInspector.Inspect(p.Path, p.Hash).Settings;
            Check(declarations.Count == 4 && declarations[1].IsValidValue("100") &&
                !declarations[1].IsValidValue("101") && declarations[3].Default == "castle");
            var empty = Zip(dir, "example.empty");
            Check(PackageInspector.Inspect(empty.Path, empty.Hash).Settings.Count == 0);
        }));
        test("settings declaration rejects invalid schema, defaults, bounds and duplicate keys", () =>
        {
            foreach (var bad in new[] { SettingsFixture.Replace(@"""schemaVersion"":1", @"""schemaVersion"":2"),
                SettingsFixture.Replace(@"""default"":""true""", @"""default"":""True"""),
                SettingsFixture.Replace(@"""max"":100", @"""max"":0"),
                SettingsFixture.Replace(@"""key"":""limit""", @"""key"":""enabled"""),
                SettingsFixture.Replace(@"""normal"",""fast""", @"""normal"",""normal"""),
                SettingsFixture.Replace(@"""maxLength"":16", @"""maxLength"":2"),
                SettingsFixture.Replace(@"""label"":""Enabled""", @"""label"":""Enabled"",""execute"":""yes"""),
                SettingsFixture.Replace(@"""label"":""Enabled""", @"""label"":""Enabled"",""label"":""Duplicate""") })
                Reject(() => ModSettings.Read(bad));
        });
        test("settings reserved path cannot be aliased or used as directory", () => Fixture(dir =>
        {
            foreach (string path in new[] { "payload/SCMM.settings.json", "payload/scmm.settings.json/child.txt" })
            {
                var p = Zip(dir, "example.settings", extra: new[] { path });
                Reject(() => PackageInspector.Inspect(p.Path, p.Hash));
            }
        }));
        test("settings defaults are read-only and overrides persist atomically", () => Fixture(dir =>
        {
            var v = NewVault(dir); var p = Zip(dir, "example.settings", settings: SettingsFixture);
            v.Install(p.Path, p.Hash); var original = v.ReadSettings(p.Hash);
            Check(original.Revision == 1 && original.Settings.All(x => !x.IsOverride) && !original.RuntimeEnabled);
            v.SetSetting(p.Hash, "enabled", "false"); v.SetSetting(p.Hash, "limit", "35");
            v.SetSetting(p.Hash, "mode", "fast"); v.SetSetting(p.Hash, "label", "test");
            var view = PackageVault.Open(Path.Combine(dir, "vault")).ReadSettings(p.Hash);
            Check(view.Revision == 5 && view.Settings.All(x => x.IsOverride) &&
                view.Settings.Select(x => x.Value).SequenceEqual(new[] { "false", "35", "fast", "test" }));
            v.SetSetting(p.Hash, "limit", "35"); Check(v.Inventory().Revision == 5);
            v.SetSetting(p.Hash, "limit", "10");
            Check(!v.ReadSettings(p.Hash).Settings.Single(x => x.Definition.Key == "limit").IsOverride);
        }));
        test("settings invalid values and stale revision leave state unchanged", () => Fixture(dir =>
        {
            var v = NewVault(dir); var p = Zip(dir, "example.settings", settings: SettingsFixture); v.Install(p.Path, p.Hash);
            foreach (var (key, value) in new[] { ("enabled", "True"), ("limit", "01"), ("limit", "101"),
                ("mode", "unknown"), ("label", new string('a', 17)), ("unknown", "value") })
                Reject(() => v.SetSetting(p.Hash, key, value));
            Reject(() => v.SetSetting(p.Hash, "limit", "25", 0));
            Reject(() => v.ResetSettings(p.Hash, 0)); Reject(() => v.ReadSettings(p.Hash, 0));
            Check(v.Inventory().Revision == 1);
        }));
        test("settings cloned profiles and installed versions are isolated", () => Fixture(dir =>
        {
            var v = NewVault(dir); var p = Zip(dir, "example.settings", settings: SettingsFixture);
            var q = Zip(dir, "example.settings", version: "2.0.0", settings: SettingsFixture);
            v.Install(p.Path, p.Hash); v.Install(q.Path, q.Hash); v.SetEnabled(p.Hash, true, Build);
            v.SetSetting(p.Hash, "limit", "35"); v.CreateProfile("clone", true); v.CreateProfile("empty", false);
            v.SwitchProfile("clone", Build); Check(v.ReadSettings(p.Hash).Settings[1].Value == "35");
            v.ReplaceVersion(p.Hash, q.Hash, Build); Check(v.ReadSettings(q.Hash).Settings[1].Value == "10");
            v.SetSetting(q.Hash, "limit", "70"); v.ReplaceVersion(q.Hash, p.Hash, Build);
            Check(v.ReadSettings(p.Hash).Settings[1].Value == "35");
            v.SetSetting(p.Hash, "limit", "40");
            v.SwitchProfile("empty", Build); Check(v.ReadSettings(p.Hash).Settings[1].Value == "10");
            v.SwitchProfile("default", Build); Check(v.ReadSettings(p.Hash).Settings[1].Value == "35" &&
                v.ReadSettings(q.Hash).Settings[1].Value == "10");
        }));
        test("settings reset and whole vault rollback restore overrides", () => Fixture(dir =>
        {
            var v = NewVault(dir); var p = Zip(dir, "example.settings", settings: SettingsFixture); v.Install(p.Path, p.Hash);
            v.SetSetting(p.Hash, "limit", "35"); v.ResetSettings(p.Hash);
            Check(v.ReadSettings(p.Hash).Settings.All(x => !x.IsOverride));
            v.Rollback(Build); Check(v.ReadSettings(p.Hash).Settings[1].Value == "35");
        }));
        test("uninstall removes settings across profiles and rollback restores them", () => Fixture(dir =>
        {
            var v = NewVault(dir); var p = Zip(dir, "example.settings", settings: SettingsFixture); v.Install(p.Path, p.Hash);
            v.SetSetting(p.Hash, "limit", "35"); v.CreateProfile("clone", true);
            v.Uninstall(p.Hash); Check(v.Inventory().Packages.Count == 0);
            v.Rollback(Build); v.SwitchProfile("clone", Build); Check(v.ReadSettings(p.Hash).Settings[1].Value == "35");
            v.Uninstall(p.Hash); v.Install(p.Path, p.Hash); Check(v.ReadSettings(p.Hash).Settings[1].Value == "10");
        }));
        test("legacy schema two vault migrates only on settings mutation", () => Fixture(dir =>
        {
            var v = NewVault(dir); var p = Zip(dir, "example.settings", settings: SettingsFixture); v.Install(p.Path, p.Hash);
            var path = Path.Combine(dir, "vault", "state.json");
            var legacy = JsonSerializer.Serialize(new { schemaVersion = 2, revision = 1, installed = new[] { p.Hash },
                activeProfile = "default", profiles = new[] { new { name = "default", enabled = Array.Empty<string>() } } });
            File.WriteAllText(path, legacy);
            Check(v.ReadSettings(p.Hash).Settings[1].Value == "10" && File.ReadAllText(path) == legacy);
            v.SetSetting(p.Hash, "limit", "35");
            using var now = JsonDocument.Parse(File.ReadAllText(path));
            Check(now.RootElement.GetProperty("schemaVersion").GetInt32() == 3);
            v.Rollback(Build); Check(v.ReadSettings(p.Hash).Settings[1].Value == "10");
        }));
        test("invalid stored setting blocks plan and can be reset", () => Fixture(dir =>
        {
            var v = NewVault(dir); var p = Zip(dir, "example.settings", settings: SettingsFixture); v.Install(p.Path, p.Hash);
            var path = Path.Combine(dir, "vault", "state.json");
            File.WriteAllText(path, JsonSerializer.Serialize(new { schemaVersion = 3, revision = 1, installed = new[] { p.Hash },
                activeProfile = "default", profiles = new[] { new { name = "default", enabled = new[] { p.Hash },
                    settings = new[] { new { hash = p.Hash, key = "limit", value = "500" } } } } }));
            Reject(() => v.ReadSettings(p.Hash)); Reject(() => v.Plan(Build));
            v.ResetSettings(p.Hash); Check(v.Plan(Build).IsValid && v.ReadSettings(p.Hash).Settings[1].Value == "10");
        }));
        test("undeclared settings cannot be added to a package", () => Fixture(dir =>
        {
            var v = NewVault(dir); var p = Zip(dir, "example.empty"); v.Install(p.Path, p.Hash);
            Reject(() => v.SetSetting(p.Hash, "label", "test")); Check(v.Inventory().Revision == 1);
        }));
        test("save planning fingerprint captures selected order and effective settings under a single revision", () => Fixture(dir =>
        {
            var v = NewVault(dir); var p = Zip(dir, "example.settings", settings: SettingsFixture);
            var q = Zip(dir, "example.dependent", dependency: "example.settings");
            v.Install(p.Path, p.Hash); v.Install(q.Path, q.Hash);
            v.SetEnabled(p.Hash, true, Build); v.SetEnabled(q.Hash, true, Build);
            var plan = v.CaptureSavePlan(Build);
            Check(plan.Mods.Select(x => x.Id).SequenceEqual(new[] { "example.settings", "example.dependent" }) &&
                plan.Revision == v.Inventory().Revision && plan.Mods[0].ArchiveSha256 == p.Hash);
            v.SetSetting(p.Hash, "limit", "35");
            Check(SaveProtection.Compare(plan, v.CaptureSavePlan(Build)).Warnings.Single().Contains("settings", StringComparison.Ordinal));
            Reject(() => v.CaptureSavePlan(Build, plan.Revision));
            v.SetSetting(p.Hash, "limit", "10");
            Check(SaveProtection.Compare(plan, v.CaptureSavePlan(Build)).Status == "same-offline-plan");
        }));
        test("save planning fingerprint refuses invalid selections and unknown build syntax", () => Fixture(dir =>
        {
            var v = NewVault(dir); var p = Zip(dir, "example.settings"); v.Install(p.Path, p.Hash); v.SetEnabled(p.Hash, true, Build);
            Reject(() => v.CaptureSavePlan("99999999")); Reject(() => v.CaptureSavePlan("invalid"));
            v.DisableAll(); Reject(() => v.CaptureSavePlan("invalid"));
        }));
        test("draft inbox is empty without creating a folder and rejects unknown markers", () => Fixture(dir =>
        {
            var path = Path.Combine(dir, "inbox");
            var inbox = new UiDraftInbox(path);
            Check(inbox.List().Length == 0 && !Directory.Exists(path));
            Directory.CreateDirectory(path);
            File.WriteAllText(Path.Combine(path, UiLibraryViewReader.MarkerName), "unrecognized");
            Reject(() => inbox.List());
        }));
        test("draft inbox lists only canonical IDs without parsing malformed proposals", () => Fixture(dir =>
        {
            var v = NewVault(dir);
            var path = Path.Combine(dir, "inbox");
            UiLibraryExporter.Publish(path, v.UiView(Build));
            string id = new string('a', 32);
            File.WriteAllText(Path.Combine(path, "ui-draft-" + id + ".json"), "{}");
            File.WriteAllText(Path.Combine(path, "ui-draft-invalid.json"), "{}");
            File.WriteAllText(Path.Combine(path, ".ui-draft-" + new string('b', 32) + ".tmp"), "{}");
            Check(new UiDraftInbox(path).List().SequenceEqual(new[] { id }));
            Reject(() => new UiDraftInbox(path).Review(Path.Combine(dir, "vault"), Build, id));
        }));
        test("draft inbox review binds digest and apply rejects altered bytes or stale siblings", () => Fixture(dir =>
        {
            var v = NewVault(dir);
            v.CreateProfile("vanilla", false);
            string vault = Path.Combine(dir, "vault");
            string path = Path.Combine(dir, "inbox");
            var inbox = new UiDraftInbox(path);
            var view = v.UiView(Build);
            UiLibraryExporter.Publish(path, view);
            var editor = new UiLibraryEditor(view);
            editor.ChooseProfile(Array.FindIndex(view.Profiles, p => p.Name == "vanilla"));
            var first = UiLibraryDraftStore.Publish(path, editor.Draft(), Build);
            var sibling = UiLibraryDraftStore.Publish(path, editor.Draft(), Build);
            var review = inbox.Review(vault, Build, first.Id);
            long revision = v.Inventory().Revision;
            Check(review.Sha256 == first.Sha256 && review.Review.PlanValid && !review.Review.Applied);
            Reject(() => inbox.Apply(vault, Build, first.Id, new string('0', 64)));
            File.AppendAllText(Path.Combine(path, "ui-draft-" + first.Id + ".json"), " ");
            Reject(() => inbox.Apply(vault, Build, first.Id, review.Sha256));
            Check(v.Inventory().Revision == revision);
            var second = inbox.Review(vault, Build, sibling.Id);
            Check(inbox.Apply(vault, Build, sibling.Id, second.Sha256).Review.Applied);
            Check(v.Inventory().Revision == revision + 1 && v.Inventory().ActiveProfile == "vanilla");
            Reject(() => inbox.Review(vault, Build, first.Id));
            Check(inbox.List().Length == 2);
        }));
        test("rollback without previous state rejected", () => Fixture(dir =>
        {
            var v = NewVault(dir); Reject(() => v.Rollback(Build)); Check(v.Inventory().Revision == 0);
        }));
    }

    private static PackageVault NewVault(string dir) => PackageVault.Initialize(Path.Combine(dir, "vault"));
    private static void Check(bool condition, string message = "assertion failed")
    {
        if (!condition) throw new InvalidOperationException(message);
    }
    private static void Reject(Action action)
    {
        try { action(); }
        catch (InvalidDataException) { return; }
        throw new InvalidOperationException("Invalid operation unexpectedly succeeded.");
    }
    private static void Fixture(Action<string> test)
    {
        var dir = Path.Combine(Path.GetTempPath(), "scmm-vault-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try { test(dir); }
        finally { Directory.Delete(dir, recursive: true); }
    }

    private static (string Path, string Hash) Zip(string dir, string id, string version = "1.0.0",
        string? dependency = null, string[]? extra = null, bool link = false, bool payload = true, string? settings = null)
    {
        var path = Path.Combine(dir, Guid.NewGuid().ToString("N") + ".zip");
        using (var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write))
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create))
        {
            var manifest = JsonSerializer.Serialize(new
            {
                schemaVersion = 1, id, name = id, version, apiVersion = "*", gameBuilds = new[] { Build },
                dependencies = dependency is null ? Array.Empty<object>() : new object[] { new { id = dependency, version = "*" } },
                conflicts = Array.Empty<string>()
            });
            Add(zip, "manifest.json", manifest);
            if (payload) Add(zip, "payload/README.txt", "Offline fixture; never executable.");
            if (settings is not null) Add(zip, ModSettings.ArchivePath, settings);
            foreach (var name in extra ?? Array.Empty<string>()) Add(zip, name, "test");
            if (link)
            {
                var entry = zip.CreateEntry("payload/link.txt");
                entry.ExternalAttributes = unchecked((int)0xA1FF0000);
                using var writer = new StreamWriter(entry.Open()); writer.Write("target");
            }
        }
        using var data = File.OpenRead(path);
        return (path, Convert.ToHexString(SHA256.HashData(data)));
    }
    private static void Add(ZipArchive zip, string name, string content)
    {
        using var writer = new StreamWriter(zip.CreateEntry(name).Open());
        writer.Write(content);
    }
}
