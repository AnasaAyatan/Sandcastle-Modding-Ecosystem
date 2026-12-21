using System.Text.Json;
using Sandcastle.Mods.Infrastructure;

internal static class SaveProtectionTests
{
    private const string Build = "27471280";
    private static readonly string Hash = new('A', 64);
    private static SavePlanContext Context(params PlannedMod[] mods) => new(Build, "0.1.0", "default", 1, mods);
    private static PlannedMod Mod(string id = "example.mod") => new(id, "1.0.0", Hash, Hash);
    private static void Check(bool condition)
    {
        if (!condition) throw new InvalidOperationException("Assertion failed.");
    }
    private static void Reject(Action action)
    {
        try { action(); }
        catch (InvalidDataException) { return; }
        throw new InvalidOperationException("Invalid save operation unexpectedly succeeded.");
    }
    private static void Fixture(Action<string, string> test)
    {
        string root = Path.Combine(Path.GetTempPath(), "scmm-save-tests-" + Guid.NewGuid().ToString("N"));
        string source = Path.Combine(root, "BubblebirdStudio", "Sandcastle");
        Directory.CreateDirectory(Path.Combine(source, "worlds", "empty"));
        File.WriteAllBytes(Path.Combine(source, "worlds", "world.sav"), new byte[] { 0, 1, 2, 255 });
        File.WriteAllText(Path.Combine(source, "Game.profile"), "synthetic test only");
        try { test(root, source); }
        finally { Directory.Delete(root, true); }
    }

    public static void Run(Action<string, Action> test)
    {
        test("save snapshot verifies nested files, empty directories and source unchanged", () => Fixture((root, source) =>
        {
            var dest = Path.Combine(root, "snapshot");
            var report = SaveProtection.Create(source, dest, Context(Mod()));
            Check(report.FileCount == 2 && report.Bytes > 4 && report.Plan?.Mods.Length == 1 && !report.RuntimeEnabled);
            Check(SaveProtection.Verify(dest).SnapshotId == report.SnapshotId);
            Check(File.ReadAllBytes(Path.Combine(source, "worlds", "world.sav")).SequenceEqual(new byte[] { 0, 1, 2, 255 }));
            Check(Directory.Exists(Path.Combine(dest, "files", "worlds", "empty")));
            Check(Directory.GetFiles(source, "*", SearchOption.AllDirectories).Length == 2);
        }));
        test("trial save gate requires verified snapshot to match current source", () => Fixture((root, source) =>
        {
            var snapshot = Path.Combine(root, "snapshot");
            SaveProtection.Create(source, snapshot);
            SaveProtection.VerifyCurrent(source, snapshot);
            File.WriteAllText(Path.Combine(source, "Game.profile"), "changed since backup");
            Reject(() => SaveProtection.VerifyCurrent(source, snapshot));
            Check(SaveProtection.Verify(snapshot).FileCount == 2);
        }));
        test("save recovery writes exact bytes to a fresh offline destination", () => Fixture((root, source) =>
        {
            string snap = Path.Combine(root, "snapshot"), recovered = Path.Combine(root, "recovered");
            SaveProtection.Create(source, snap);
            File.WriteAllText(Path.Combine(source, "Game.profile"), "changed source");
            var report = SaveProtection.Recover(snap, recovered);
            Check(report.Status == "verified-offline-recovery-copy" && report.FileCount == 2 &&
                File.ReadAllText(Path.Combine(recovered, "Game.profile")) == "synthetic test only" &&
                File.ReadAllText(Path.Combine(source, "Game.profile")) == "changed source" &&
                Directory.Exists(Path.Combine(recovered, "worlds", "empty")));
        }));
        test("save protection refuses existing destinations without overwriting", () => Fixture((root, source) =>
        {
            string existing = Path.Combine(root, "existing"), snapshot = Path.Combine(root, "snapshot");
            Directory.CreateDirectory(existing);
            string sentinel = Path.Combine(existing, "keep.txt"); File.WriteAllText(sentinel, "keep");
            Reject(() => SaveProtection.Create(source, existing));
            SaveProtection.Create(source, snapshot);
            Reject(() => SaveProtection.Recover(snapshot, existing));
            Check(File.ReadAllText(sentinel) == "keep" && Directory.GetFileSystemEntries(existing).Length == 1);
        }));
        test("save protection rejects wrong source, Steam, live saves and nested snapshot targets", () => Fixture((root, source) =>
        {
            var snapshot = Path.Combine(root, "snapshot");
            var steam = Path.Combine(root, "steamapps"); Directory.CreateDirectory(steam);
            Reject(() => SaveProtection.Create(root, snapshot));
            Reject(() => SaveProtection.Create(source, Path.Combine(source, "inside")));
            Reject(() => SaveProtection.Create(source, Path.Combine(steam, "inside")));
            SaveProtection.Create(source, snapshot);
            Reject(() => SaveProtection.Recover(snapshot, Path.Combine(source, "inside")));
            Reject(() => SaveProtection.Recover(snapshot, Path.Combine(snapshot, "inside")));
            Reject(() => PackageVault.Initialize(Path.Combine(snapshot, "vault")));
            Check(!Directory.Exists(Path.Combine(source, "inside")));
        }));
        test("save protection refuses changed bytes before publishing recovery", () => Fixture((root, source) =>
        {
            var snapshot = Path.Combine(root, "snapshot"); SaveProtection.Create(source, snapshot);
            File.WriteAllBytes(Path.Combine(snapshot, "files", "worlds", "world.sav"), new byte[] { 9, 9, 9, 9 });
            Reject(() => SaveProtection.Verify(snapshot));
            var target = Path.Combine(root, "recovered"); Reject(() => SaveProtection.Recover(snapshot, target));
            Check(!Directory.Exists(target) && File.ReadAllBytes(Path.Combine(source, "worlds", "world.sav"))[0] == 0);
        }));
        test("save verification rejects extra files, removed files and missing empty directories", () => Fixture((root, source) =>
        {
            var snapshot = Path.Combine(root, "snapshot"); SaveProtection.Create(source, snapshot);
            var extra = Path.Combine(snapshot, "files", "extra.txt"); File.WriteAllText(extra, "unlisted");
            Reject(() => SaveProtection.Verify(snapshot)); File.Delete(extra);
            Directory.Delete(Path.Combine(snapshot, "files", "worlds", "empty"));
            Reject(() => SaveProtection.Verify(snapshot)); Directory.CreateDirectory(Path.Combine(snapshot, "files", "worlds", "empty"));
            File.Delete(Path.Combine(snapshot, "files", "Game.profile"));
            Reject(() => SaveProtection.Verify(snapshot));
        }));
        test("save manifest path tampering cannot open external files", () => Fixture((root, source) =>
        {
            var snapshot = Path.Combine(root, "snapshot"); SaveProtection.Create(source, snapshot);
            var path = Path.Combine(snapshot, SaveProtection.ManifestName);
            File.WriteAllText(path, File.ReadAllText(path).Replace("worlds/world.sav", "../external.sav", StringComparison.Ordinal));
            Reject(() => SaveProtection.Verify(snapshot));
            Check(!File.Exists(Path.Combine(root, "external.sav")));
        }));
        test("save plan matching ignores unrelated revision and profile name", () =>
        {
            var plan = Context(Mod());
            var same = SaveProtection.Compare(plan, plan with { Profile = "builder", Revision = 8 });
            Check(same.Status == "same-offline-plan" && same.Warnings.Length == 1 && !same.RuntimeEnabled);
        });
        test("save plan warns about build, API, version, settings and added or removed mods", () =>
        {
            var p = Context(Mod("example.a"), Mod("example.b"), Mod("example.c"));
            var q = Context(Mod("example.a") with { Version = "2.0.0" },
                Mod("example.b") with { SettingsSha256 = new string('B', 64) }, Mod("example.d")) with { BuildId = "12345", ApiVersion = "0.2.0" };
            var result = SaveProtection.Compare(p, q);
            Check(result.Status == "different-offline-plan" && result.Warnings.Length == 7);
        });
        test("save plan unknown never reports verified compatibility", () =>
        {
            Check(SaveProtection.Compare(null, Context()).Status == "unknown" &&
                SaveProtection.Compare(null, null).Status == "unknown");
        });
        test("save plan rejects duplicate mod IDs and invalid digests", () =>
        {
            Reject(() => SaveProtection.Compare(Context(Mod(), Mod()), Context()));
            Reject(() => SaveProtection.Compare(Context(Mod() with { ArchiveSha256 = "invalid" }), Context()));
        });
    }
}
