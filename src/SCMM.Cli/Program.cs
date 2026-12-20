using System.Text.Json;
using Sandcastle.Mods.Core;
using Sandcastle.Mods.Infrastructure;

try
{
    switch (args)
    {
        case ["plan", var build, var directory]:
        {
            var files = Directory.GetFiles(directory, "*.json", SearchOption.TopDirectoryOnly)
                .OrderBy(x => x, StringComparer.Ordinal).ToArray();
            if (files.Length == 0) throw new InvalidDataException("No manifests found.");
            if (files.Length > 1000) throw new InvalidDataException("Too many manifests.");
            var plan = DependencyPlanner.Plan(files.Select(ManifestReader.Read), build, "0.1.0");
            Console.WriteLine(JsonSerializer.Serialize(new
            {
                valid = plan.IsValid,
                mode = "offline-planning-only",
                runtimeEnabled = false,
                loadOrder = plan.Order,
                errors = plan.Errors
            }, new JsonSerializerOptions { WriteIndented = true }));
            return plan.IsValid ? 0 : 2;
        }
        case ["verify-audit", var audit, var catalog]:
        {
            var result = AuditVerifier.Verify(audit, catalog);
            Console.WriteLine(JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true }));
            return result.BaselineMatches ? 0 : 2;
        }
        default:
            Console.WriteLine("SCSE/SCMM 0.1.0 - offline prototype");
            Console.WriteLine("plan <steam-build-id> <manifest-directory>");
            Console.WriteLine("verify-audit <audit-json> <compatibility-catalog-json>");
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
