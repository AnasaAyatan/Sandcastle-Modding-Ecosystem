using System.Text.Json;
using Sandcastle.Mods.Core;
using Sandcastle.Mods.Infrastructure;

const string Build = "27471280";
const string Api = "0.1.0";
var passed = 0;
var failed = 0;

ModManifest Mod(string id, params Dependency[] dependencies) => new()
{
    SchemaVersion = 1, Id = id, Name = id, Version = "1.0.0",
    ApiVersion = ">=0.1.0 <0.2.0", GameBuilds = new[] { Build },
    Dependencies = dependencies
};
Dependency Dep(string id, string version = ">=1.0.0 <2.0.0") => new() { Id = id, Version = version };
LoadPlan Plan(params ModManifest[] mods) => DependencyPlanner.Plan(mods, Build, Api);
void Check(bool condition, string detail = "assertion failed")
{
    if (!condition) throw new InvalidOperationException(detail);
}
void Test(string name, Action action)
{
    try { action(); Console.WriteLine($"[PASS] {name}"); passed++; }
    catch (Exception e) { Console.Error.WriteLine($"[FAIL] {name}: {e.Message}"); failed++; }
}
void Reject(LoadPlan plan, string reason)
{
    Check(!plan.IsValid, "invalid plan accepted");
    Check(plan.Order.Count == 0, "rejected plan exposed a load order");
    Check(plan.Errors.Any(x => x.Contains(reason, StringComparison.OrdinalIgnoreCase)), "expected diagnostic absent");
}

Test("dependencies before dependents", () =>
{
    var result = Plan(Mod("example.c", Dep("example.b")), Mod("example.b", Dep("example.a")), Mod("example.a"));
    Check(result.IsValid);
    Check(result.Order.SequenceEqual(new[] { "example.a", "example.b", "example.c" }));
});
Test("deterministic order for independent mods", () =>
{
    Check(Plan(Mod("example.z"), Mod("example.a")).Order.SequenceEqual(new[] { "example.a", "example.z" }));
});
Test("missing dependency blocks whole plan", () => Reject(Plan(Mod("example.a", Dep("example.b"))), "missing dependency"));
Test("incompatible dependency", () => Reject(Plan(Mod("example.a", Dep("example.b", ">=2.0.0")), Mod("example.b")), "incompatible dependency"));
Test("cycles are rejected", () => Reject(Plan(Mod("example.a", Dep("example.b")), Mod("example.b", Dep("example.a"))), "cycle"));
Test("duplicate mod ID rejected", () => Reject(Plan(Mod("example.a"), Mod("example.a")), "duplicate"));
Test("self dependency rejected", () => Reject(Plan(Mod("example.a", Dep("example.a"))), "self"));
Test("conflict declared on either side blocks", () =>
{
    var first = Mod("example.a"); first.Conflicts = new[] { "example.b" };
    Reject(Plan(Mod("example.b"), first), "conflicts");
});
Test("unknown game build blocks", () => Reject(DependencyPlanner.Plan(new[] { Mod("example.a") }, "99999999", Api), "build"));
Test("incompatible API blocks", () => Reject(DependencyPlanner.Plan(new[] { Mod("example.a") }, Build, "0.2.0"), "API"));
Test("invalid schema version blocks", () =>
{
    var mod = Mod("example.a"); mod.SchemaVersion = 2; Reject(Plan(mod), "schema");
});
Test("malformed range blocks", () =>
{
    var mod = Mod("example.a"); mod.ApiVersion = "^0.1.0"; Reject(Plan(mod), "range");
});
Test("strict stable versions and comparisons", () =>
{
    Check(StableVersions.TryVersion("1.2.3", out var v));
    Check(!StableVersions.TryVersion("01.2.3", out _));
    Check(!StableVersions.TryVersion("1.2.3-beta", out _));
    Check(StableVersions.TrySatisfies(">=1.2.3 <2.0.0", v, out var sat) && sat);
    Check(StableVersions.TrySatisfies(">1.2.3", v, out sat) && !sat);
    Check(!StableVersions.TrySatisfies("garbage", v, out _));
});
Test("null dependency list blocks", () =>
{
    var mod = Mod("example.a"); mod.Dependencies = null!; Reject(Plan(mod), "arrays");
});

var fixture = Path.Combine(Path.GetTempPath(), "scse-tests-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(fixture);
try
{
    var manifest = Path.Combine(fixture, "mod.json");
    Test("JSON reader rejects duplicate properties", () =>
    {
        File.WriteAllText(manifest, """{"id":"example.a","id":"example.b"}""");
        try { ManifestReader.Read(manifest); throw new Exception("duplicate accepted"); }
        catch (InvalidDataException) { }
    });
    Test("JSON reader rejects unknown field", () =>
    {
        File.WriteAllText(manifest, """{"schemaVersion":1,"id":"example.a","name":"Example","version":"1.0.0","apiVersion":"*","gameBuilds":["27471280"],"dependencies":[],"conflicts":[],"unexpected":true}""");
        try { ManifestReader.Read(manifest); throw new Exception("unknown field accepted"); }
        catch (JsonException) { }
    });
    Test("JSON reader requires mandatory fields", () =>
    {
        File.WriteAllText(manifest, """{"schemaVersion":1,"id":"example.a","name":"Example","version":"1.0.0","apiVersion":"*","gameBuilds":["27471280"],"dependencies":[]}""");
        try { ManifestReader.Read(manifest); throw new Exception("missing field accepted"); }
        catch (InvalidDataException) { }
    });
    Test("valid manifest round trip", () =>
    {
        File.WriteAllText(manifest, """{"schemaVersion":1,"id":"example.a","name":"Example","version":"1.0.0","apiVersion":"*","gameBuilds":["27471280"],"dependencies":[],"conflicts":[]}""");
        Check(Plan(ManifestReader.Read(manifest)).IsValid);
    });

    string[] files = { "Sandcastle.exe", "UnityPlayer.dll", "GameAssembly.dll",
        @"Sandcastle_Data\il2cpp_data\Metadata\global-metadata.dat", @"Sandcastle_Data\globalgamemanagers" };
    var hash = new string('A', 64);
    var catalog = Path.Combine(fixture, "catalog.json");
    var audit = Path.Combine(fixture, "audit.json");
    File.WriteAllText(catalog, JsonSerializer.Serialize(new
    {
        schemaVersion = 1, steamAppId = "3216520",
        builds = new[] { new { buildId = Build, platform = "win-x64", unityVersion = "6000.4.10f1",
            status = "observed-unverified", fingerprints = files.ToDictionary(x => x, _ => hash) } }
    }));
    void WriteAudit(string build, bool tamper = false)
    {
        File.WriteAllText(audit, JsonSerializer.Serialize(new
        {
            SteamAppId = "3216520", GameFound = true, GameRunning = false, Issues = Array.Empty<string>(),
            Game = new
            {
                SteamManifestMatched = true, Engine = "Unity", Backend = "IL2CPP", SteamBuildId = build,
                Fingerprints = files.Select(x => new { File = x,
                    SHA256 = tamper && x == "GameAssembly.dll" ? new string('B', 64) : hash,
                    Machine = "x64 (AMD64)", ProductVersion = "6000.4.10f1 (test)" })
            }
        }));
    }
    Test("matching baseline never enables runtime", () =>
    {
        WriteAudit(Build);
        var result = AuditVerifier.Verify(audit, catalog);
        Check(result.BaselineMatches && result.RuntimeStatus == "disabled-unverified");
    });
    Test("unrecognized build fails closed", () =>
    {
        WriteAudit("99999999");
        var result = AuditVerifier.Verify(audit, catalog);
        Check(!result.BaselineMatches && result.RuntimeStatus == "disabled");
    });
    Test("changed binary fails closed", () =>
    {
        WriteAudit(Build, true);
        Check(!AuditVerifier.Verify(audit, catalog).BaselineMatches);
    });
}
finally
{
    Directory.Delete(fixture, recursive: true);
}
Phase2Tests.Run(Test);
Phase3Tests.Run(Test);
Phase4Tests.Run(Test);
ReleaseUpdateTests.Run(Test);
Phase5Tests.Run(Test);
DeploymentTests.Run(Test);
SaveProtectionTests.Run(Test);
UiInteropTests.Run(Test);
ManagedExerciseTests.Run(Test);
ManagedPreviewTests.Run(Test);
SceneObservationTests.Run(Test);
RuntimeActivationTests.Run(Test);
FrameTests.Run(Test);
GameplayTests.Run(Test);
Console.WriteLine($"RESULT: {passed} passed, {failed} failed");
return failed == 0 ? 0 : 1;
