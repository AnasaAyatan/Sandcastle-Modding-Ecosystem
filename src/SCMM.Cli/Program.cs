using System.Text.Json;
using Sandcastle.Mods.Cli;
using Sandcastle.Mods.Core;
using Sandcastle.Mods.Infrastructure;
using Sandcastle.Mods.Sdk;

static ModManifest[] ReadInventory(string directory)
{
    var files = Directory.GetFiles(directory, "*.json", SearchOption.TopDirectoryOnly)
        .OrderBy(x => x, StringComparer.Ordinal).ToArray();
    if (files.Length > 1000) throw new InvalidDataException("Too many manifests.");
    return files.Select(ManifestReader.Read).ToArray();
}

static int PrintPlan(LoadPlan plan)
{
    Console.WriteLine(JsonSerializer.Serialize(new
    {
        valid = plan.IsValid, mode = "offline-planning-only", runtimeEnabled = false,
        loadOrder = plan.Order, errors = plan.Errors
    }, new JsonSerializerOptions { WriteIndented = true }));
    return plan.IsValid ? 0 : 2;
}

try
{
    switch (args)
    {
        case ["plan", var build, var directory]:
        {
            var inventory = ReadInventory(directory);
            if (inventory.Length == 0) throw new InvalidDataException("No manifests found.");
            return PrintPlan(DependencyPlanner.Plan(inventory, build, SdkInfo.ApiVersion));
        }
        case ["plan-profile", var build, var directory, var profile]:
            return PrintPlan(ProfilePlanner.Plan(ProfileReader.Read(profile), ReadInventory(directory),
                build, SdkInfo.ApiVersion));
        case ["simulate-example", var build, var directory]:
        {
            var plan = DependencyPlanner.Plan(ReadInventory(directory), build, SdkInfo.ApiVersion);
            var demonstration = new Dictionary<string, IModPlugin>(StringComparer.Ordinal)
            {
                ["example.core"] = new ExamplePlugin(),
                ["example.decorations"] = new ExamplePlugin()
            };
            var report = LifecycleSimulator.Run(plan, demonstration);
            Console.WriteLine(JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
            return report.Succeeded ? 0 : 2;
        }
        case ["inspect-package", var zip, var hash]:
        {
            Console.WriteLine(JsonSerializer.Serialize(PackageInspector.Inspect(zip, hash), new JsonSerializerOptions { WriteIndented = true }));
            return 0;
        }
        case ["vault-init", var root]:
        {
            PackageVault.Initialize(root);
            Console.WriteLine("Offline vault initialized; no game files touched.");
            return 0;
        }
        case ["vault-install", var root, var zip, var hash]:
        {
            Console.WriteLine(JsonSerializer.Serialize(PackageVault.Open(root).Install(zip, hash), new JsonSerializerOptions { WriteIndented = true }));
            return 0;
        }
        case ["vault-list", var root]:
        {
            Console.WriteLine(JsonSerializer.Serialize(PackageVault.Open(root).Inventory(), new JsonSerializerOptions { WriteIndented = true }));
            return 0;
        }
        case ["vault-enable", var root, var hash, var build]:
        {
            return PrintPlan(PackageVault.Open(root).SetEnabled(hash, true, build));
        }
        case ["vault-disable", var root, var hash, var build]:
        {
            return PrintPlan(PackageVault.Open(root).SetEnabled(hash, false, build));
        }
        case ["vault-disable-all", var root]:
        {
            PackageVault.Open(root).DisableAll();
            Console.WriteLine("All packages disabled in offline vault.");
            return 0;
        }
        case ["vault-uninstall", var root, var hash]:
        {
            PackageVault.Open(root).Uninstall(hash);
            Console.WriteLine("Package removed from inventory; archive retained for rollback.");
            return 0;
        }
        case ["vault-plan", var root, var build]:
        {
            return PrintPlan(PackageVault.Open(root).Plan(build));
        }
        case ["vault-rollback", var root, var build]:
        {
            return PrintPlan(PackageVault.Open(root).Rollback(build));
        }
        case ["verify-audit", var audit, var catalog]:
        {
            var result = AuditVerifier.Verify(audit, catalog);
            Console.WriteLine(JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true }));
            return result.BaselineMatches ? 0 : 2;
        }
        default:
            Console.WriteLine($"SCSE/SCMM {SdkInfo.ProductVersion} - offline prototype; API {SdkInfo.ApiVersion}");
            Console.WriteLine("plan <steam-build-id> <manifest-directory>");
            Console.WriteLine("plan-profile <steam-build-id> <manifest-directory> <profile-json>");
            Console.WriteLine("simulate-example <steam-build-id> <manifest-directory>");
            Console.WriteLine("verify-audit <audit-json> <compatibility-catalog-json>");
            Console.WriteLine("inspect-package <zip> <sha256>");
            Console.WriteLine("vault-init <vault-directory>");
            Console.WriteLine("vault-install <vault-directory> <zip> <sha256>");
            Console.WriteLine("vault-list <vault-directory>");
            Console.WriteLine("vault-enable|vault-disable <vault-directory> <sha256> <steam-build-id>");
            Console.WriteLine("vault-disable-all <vault-directory>");
            Console.WriteLine("vault-uninstall <vault-directory> <sha256>");
            Console.WriteLine("vault-plan|vault-rollback <vault-directory> <steam-build-id>");
            return args.Length == 0 ? 0 : 1;
    }
}
catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException ||
    ex is JsonException || ex is InvalidOperationException || ex is KeyNotFoundException ||
    ex is FormatException || ex is ArgumentException)
{
    Console.Error.WriteLine($"ERROR: {ex.Message}");
    return 2;
}
