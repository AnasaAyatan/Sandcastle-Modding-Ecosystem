using System.Globalization;
using System.Text.Json;
using Sandcastle.Mods.Runtime;
using Sandcastle.Mods.Sdk;

namespace Sandcastle.Mods.Infrastructure;

public sealed record RuntimeEvidenceReport(string Status, bool EvidenceMatched, string RunId, string? BuildId,
    string ObservedUtc, string[] Issues)
{
    public bool RuntimeEnabled => false;
    public bool InstallAuthorized => false;
}

/// <summary>Correlates one local diagnostic log record with a re-verified stage and current read-only game probe.
/// Evidence is self-reported; a match is not attestation, launch stability, or save compatibility.</summary>
public static class RuntimeEvidence
{
    private const int MaxLogBytes = 8 * 1024 * 1024;
    private const int MaxRecordChars = 16 * 1024;

    public static RuntimeEvidenceReport Verify(string stage, string gameDirectory, string catalogPath, string logPath)
    {
        var candidate = DiagnosticStage.Inspect(stage);
        var catalog = RuntimeCatalogReader.Read(CatalogCache.ReadBounded(catalogPath, 1024 * 1024));
        var probe = InstallationProbe.Inspect(gameDirectory, catalog);
        return Evaluate(candidate, probe, CatalogCache.ReadBounded(logPath, MaxLogBytes));
    }

    internal static RuntimeEvidenceReport Evaluate(DeploymentStage candidate, ProbeResult probe, string log)
    {
        if (log.Length > MaxLogBytes) throw new InvalidDataException("Log exceeds evidence limit.");
        string? record = null;
        using (var lines = new StringReader(log))
        {
            string? line;
            while ((line = lines.ReadLine()) is not null)
            {
                if (!line.Contains(DiagnosticContract.EventName, StringComparison.Ordinal)) continue;
                if (record is not null) throw new InvalidDataException("Multiple diagnostic records; use a fresh single-launch log.");
                int start = line.IndexOf('{');
                if (start < 0 || line.Length - start > MaxRecordChars) throw new InvalidDataException("Invalid diagnostic log record.");
                record = line[start..].TrimEnd();
            }
        }
        if (record is null) throw new InvalidDataException("No v2 SCSE diagnostic record in log.");
        using var doc = JsonDocument.Parse(record, new JsonDocumentOptions { MaxDepth = 6 });
        var root = doc.RootElement;
        ManifestReader.RejectDuplicateProperties(root);
        DiagnosticStage.RequireFields(root, "schemaVersion", "eventName", "runId", "observedUtc", "productVersion", "apiVersion",
            "buildId", "baselineMatches", "status", "runtimeEnabled", "reason", "processArchitecture", "operatingSystem", "processId", "assemblyHashes");
        string Get(string key) => root.GetProperty(key).ValueKind == JsonValueKind.String
            ? root.GetProperty(key).GetString()! : throw new InvalidDataException("Invalid diagnostic string.");
        var build = root.GetProperty("buildId");
        if (build.ValueKind is not (JsonValueKind.String or JsonValueKind.Null)) throw new InvalidDataException("Invalid diagnostic build ID.");
        string? buildId = build.GetString();
        var runId = Get("runId");
        var utc = Get("observedUtc");
        if (root.GetProperty("schemaVersion").GetInt32() != DiagnosticContract.SchemaVersion ||
            Get("eventName") != DiagnosticContract.EventName || !Guid.TryParseExact(runId, "N", out _) ||
            !DateTimeOffset.TryParseExact(utc, "O", CultureInfo.InvariantCulture, DateTimeStyles.None, out var time) ||
            time.Offset != TimeSpan.Zero || root.GetProperty("processId").GetInt32() <= 0 || Get("reason").Length > 512)
            throw new InvalidDataException("Invalid diagnostic evidence metadata.");
        var hashes = root.GetProperty("assemblyHashes");
        DiagnosticStage.RequireFields(hashes, DiagnosticContract.AssemblyNames.ToArray());
        var issues = new List<string>();
        if (candidate.ProductVersion != SdkInfo.ProductVersion || Get("productVersion") != candidate.ProductVersion ||
            Get("apiVersion") != SdkInfo.ApiVersion) issues.Add("Diagnostic product or API version differs.");
        if (candidate.LoaderSha256 != DiagnosticContract.ObservedLoaderSha256) issues.Add("Loader archive is not the previously observed candidate.");
        if (Get("operatingSystem") != "windows" || Get("processArchitecture") != "X64") issues.Add("Not a Windows x64 diagnostic process.");
        if (!root.GetProperty("baselineMatches").GetBoolean() || Get("status") != "disabled-unverified" ||
            !probe.BaselineMatches || buildId is null || buildId != probe.BuildId) issues.Add("Current or reported game build does not match an observed baseline.");
        if (root.GetProperty("runtimeEnabled").GetBoolean()) issues.Add("Diagnostic claims runtime activation; rejected.");
        foreach (var name in DiagnosticContract.AssemblyNames)
        {
            var hash = hashes.GetProperty(name).GetString();
            if (PackageInspector.NormalizeHash(hash) != hash) throw new InvalidDataException("Invalid diagnostic assembly digest.");
            bool loader = name.StartsWith("BepInEx.", StringComparison.Ordinal);
            string path = loader ? "BepInEx/core/" + name : "BepInEx/plugins/SCSE/" + name;
            var file = candidate.Files.SingleOrDefault(f => f.Phase == (loader ? "loader" : "diagnostic") && f.Path == path);
            if (file is null || file.Sha256 != hash) issues.Add("Diagnostic assembly fingerprint differs: " + name);
        }
        bool matched = issues.Count == 0;
        return new RuntimeEvidenceReport(matched ? "matching-diagnostic-record-unverified" : "diagnostic-evidence-rejected",
            matched, runId, buildId, utc, issues.ToArray());
    }
}
