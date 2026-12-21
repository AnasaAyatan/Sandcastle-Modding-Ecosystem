using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using Sandcastle.Mods.Infrastructure;

internal static class Phase3Tests
{
    private const string Build = "27471280";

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
        string? dependency = null, string[]? extra = null, bool link = false, bool payload = true)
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
