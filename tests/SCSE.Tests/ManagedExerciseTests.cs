using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using Sandcastle.Mods.Infrastructure;
using Sandcastle.Mods.ManagedHost;

internal static class ManagedExerciseTests
{
    private const string Build = "27471280";
    private const string Prefix = "Sandcastle.Mods.Example.Managed.";
    private static byte[] Example() => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "SCSE.Example.Managed.dll"));

    public static void Run(Action<string, Action> test)
    {
        test("managed review reads exact PE metadata without loading sample assembly", () => Fixture((dir, path, v) =>
        {
            Install(dir, v, "example.core", "CorePlugin");
            var review = ManagedExercise.Review(path, Build);
            Check(review.Plan.Plugins.Single().Assembly.EntryType == Prefix + "CorePlugin" &&
                review.Plan.Plugins[0].Assembly.Sha256 == Convert.ToHexString(SHA256.HashData(Example())) &&
                review.ReviewSha256.Length == 64 && !review.Plan.RuntimeEnabled &&
                !AppDomain.CurrentDomain.GetAssemblies().Any(a => a.GetName().Name == "SCSE.Example.Managed"));
        }));
        test("real managed exercise runs dependencies first, reverse cleanup and validated settings", () => Fixture((dir, path, v) =>
        {
            string core = Install(dir, v, "example.core", "CorePlugin", settings: true);
            Install(dir, v, "example.extension", "ExtensionPlugin", dependency: "example.core");
            v.SetSetting(core, "greeting", "from test");
            var review = ManagedExercise.Review(path, Build);
            long revision = v.Inventory().Revision;
            var run = ManagedExercise.Run(path, Build, review.ReviewSha256);
            Check(run.Lifecycle.Succeeded && !run.RuntimeEnabled && !run.Lifecycle.RuntimeEnabled &&
                run.Lifecycle.Events.Where(e => e.Phase == "start" && e.Message == "begin").Select(e => e.ModId)
                    .SequenceEqual(new[] { "example.core", "example.extension" }) &&
                run.Lifecycle.Events.Where(e => e.Phase == "stop" && e.Message == "begin").Select(e => e.ModId)
                    .SequenceEqual(new[] { "example.extension", "example.core" }) &&
                run.Lifecycle.Events.Any(e => e.ModId == "example.core" && e.Message == "Configured greeting: from test") &&
                v.Inventory().Revision == revision);
        }));
        test("managed lifecycle failure rolls back failed plugin and earlier dependency", () => Fixture((dir, path, v) =>
        {
            Install(dir, v, "example.core", "CorePlugin");
            Install(dir, v, "example.extension", "FailingPlugin", dependency: "example.core");
            var run = ManagedExercise.Run(path, Build, ManagedExercise.Review(path, Build).ReviewSha256);
            Check(!run.Lifecycle.Succeeded && run.Lifecycle.Errors.Count == 1 &&
                run.Lifecycle.Events.Any(e => e.Message == "Failed extension cleaned up.") &&
                run.Lifecycle.Events.Any(e => e.Message == "Managed core stopped."));
        }));
        test("managed constructor failure reports rejection without changing vault", () => Fixture((dir, path, v) =>
        {
            Install(dir, v, "example.core", "ThrowingConstructor");
            var review = ManagedExercise.Review(path, Build);
            long revision = v.Inventory().Revision;
            Reject(() => ManagedExercise.Run(path, Build, review.ReviewSha256));
            Check(v.Inventory().Revision == revision);
        }));
        test("managed exercise rejects wrong or stale review digest", () => Fixture((dir, path, v) =>
        {
            string hash = Install(dir, v, "example.core", "CorePlugin", settings: true);
            string digest = ManagedExercise.Review(path, Build).ReviewSha256;
            Reject(() => ManagedExercise.Run(path, Build, new string('0', 64)));
            v.SetSetting(hash, "greeting", "changed");
            Reject(() => ManagedExercise.Run(path, Build, digest));
            Check(ManagedExercise.Review(path, Build).ReviewSha256 != digest);
        }));
        test("managed exercise rejects same profile contents in a different vault", () => Fixture((dir, path, v) =>
        {
            string hash = Install(dir, v, "example.core", "CorePlugin");
            var otherPath = Path.Combine(dir, "other");
            var other = PackageVault.Initialize(otherPath);
            other.Install(Path.Combine(path, "archives", hash + ".zip"), hash);
            other.SetEnabled(hash, true, Build);
            Reject(() => ManagedExercise.Run(otherPath, Build, ManagedExercise.Review(path, Build).ReviewSha256));
        }));
        test("managed review rejects data-only packages and empty profiles", () => Fixture((dir, path, v) =>
        {
            Reject(() => ManagedExercise.Review(path, Build));
            Install(dir, v, "example.core", null);
            Reject(() => ManagedExercise.Review(path, Build));
        }));
        test("managed review rejects non-plugin or missing entry types", () => Fixture((dir, path, v) =>
        {
            Reject(() => ManagedPlugins.Inspect(Example(), Prefix + "NotAPlugin"));
            Reject(() => ManagedPlugins.Inspect(Example(), Prefix + "Missing"));
            Install(dir, v, "example.core", "NotAPlugin");
            Reject(() => ManagedExercise.Review(path, Build));
        }));
        test("managed review rejects aliased or additional plugin DLLs", () => Fixture((dir, path, v) =>
        {
            Install(dir, v, "example.core", "CorePlugin", extraDll: true);
            Reject(() => ManagedExercise.Review(path, Build));
        }));
        test("managed review rejects malformed descriptor or unmanaged bytes", () => Fixture((dir, path, v) =>
        {
            Install(dir, v, "example.core", "CorePlugin", descriptor: "{\"schemaVersion\":1,\"entryType\":\"x.y\",\"entryType\":\"z.w\"}");
            Reject(() => ManagedExercise.Review(path, Build));
            Reject(() => ManagedPlugins.Inspect(new byte[128], Prefix + "CorePlugin"));
        }));
        test("managed review rejects unknown game build and changed package bytes", () => Fixture((dir, path, v) =>
        {
            string hash = Install(dir, v, "example.core", "CorePlugin");
            Reject(() => ManagedExercise.Review(path, "99999999"));
            File.AppendAllText(Path.Combine(path, "archives", hash + ".zip"), "changed");
            Reject(() => ManagedExercise.Review(path, Build));
        }));
    }

    private static void Check(bool ok)
    {
        if (!ok) throw new InvalidOperationException("Managed exercise assertion failed.");
    }

    private static void Reject(Action action)
    {
        try { action(); }
        catch (Exception ex) when (ex is InvalidDataException or BadImageFormatException or JsonException) { return; }
        throw new InvalidOperationException("Invalid managed exercise unexpectedly succeeded.");
    }

    private static void Fixture(Action<string, string, PackageVault> run)
    {
        string root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "scmm-managed-" + Guid.NewGuid().ToString("N"))).FullName;
        try
        {
            string path = Path.Combine(root, "vault");
            run(root, path, PackageVault.Initialize(path));
        }
        finally { Directory.Delete(root, true); }
    }

    private static string Install(string root, PackageVault vault, string id, string? entryType,
        string? dependency = null, bool settings = false, bool extraDll = false, string? descriptor = null)
    {
        string path = Path.Combine(root, id + ".zip");
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Create))
        {
            void Text(string name, string value)
            {
                using var writer = new StreamWriter(zip.CreateEntry(name).Open());
                writer.Write(value);
            }
            void Bytes(string name)
            {
                using var file = zip.CreateEntry(name).Open();
                file.Write(Example());
            }
            Text("manifest.json", JsonSerializer.Serialize(new
            {
                schemaVersion = 1, id, name = id, version = "1.0.0", apiVersion = "=0.1.0",
                gameBuilds = new[] { Build }, dependencies = dependency is null ? Array.Empty<object>() : new object[] { new { id = dependency, version = "*" } },
                conflicts = Array.Empty<string>()
            }));
            Text("payload/README.txt", "Original developer fixture.");
            if (entryType is not null)
            {
                Text("payload/scse-plugin.json", descriptor ?? JsonSerializer.Serialize(new { schemaVersion = 1, entryType = Prefix + entryType }));
                Bytes("payload/plugin.dll");
            }
            if (extraDll) Bytes("payload/another.dll");
            if (settings) Text("payload/scmm.settings.json",
                "{\"schemaVersion\":1,\"settings\":[{\"key\":\"greeting\",\"label\":\"Greeting\",\"kind\":\"text\",\"default\":\"Hello\",\"maxLength\":64}]}");
        }
        string hash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));
        vault.Install(path, hash);
        vault.SetEnabled(hash, true, Build);
        return hash;
    }
}
