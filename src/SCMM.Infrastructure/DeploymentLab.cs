using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Sandcastle.Mods.Sdk;

namespace Sandcastle.Mods.Infrastructure;

public sealed record LabReport(string State, string CandidateVersion, int LoaderFiles, int DiagnosticFiles, bool OriginalPreserved)
{
    public bool RuntimeEnabled => false;
    public bool InstallAuthorized => false;
}

internal sealed record LabJournal(int SchemaVersion, string State, DeploymentStage Candidate);

/// <summary>A persistent transaction exercise on an exclusively created synthetic target.
/// No call accepts an actual game target, launches code, or writes to Steam.</summary>
public sealed class DeploymentLab
{
    private const string MarkerText = "SCMM_DEPLOYMENT_LAB_V1";
    private const string Original = "Synthetic original file (not a game file).";
    private const string Sentinel = "original-game-fixture.txt";
    private const long MaxFile = 128L * 1024 * 1024;
    private const int MaxJournal = 2 * 1024 * 1024;
    private readonly string root;
    private string Target => Path.Combine(root, "target");
    private string Marker => Path.Combine(root, ".scmm-lab");
    private string Journal => Path.Combine(root, "journal.json");
    private string LockPath => Path.Combine(root, ".lock");
    private string Pending => Path.Combine(root, ".pending");
    private static readonly string OriginalHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Original)));
    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, WriteIndented = true };

    private DeploymentLab(string path) => root = DiagnosticStage.LocalRoot(path);

    public static LabReport Create(string stageDirectory, string labDirectory)
    {
        var stage = DiagnosticStage.Inspect(stageDirectory);
        var lab = new DeploymentLab(labDirectory);
        var stagePath = Path.GetFullPath(stageDirectory);
        if (DiagnosticStage.IsWithin(lab.root, stagePath) || DiagnosticStage.IsWithin(stagePath, lab.root))
            throw new InvalidDataException("Lab and stage must be separate.");
        if (DiagnosticStage.Exists(lab.root)) throw new InvalidDataException("Lab requires a new directory.");
        DiagnosticStage.CheckAncestors(Path.GetDirectoryName(lab.root)!);
        Directory.CreateDirectory(lab.root);
        Directory.CreateDirectory(lab.Target);
        WriteNew(Path.Combine(lab.Target, Sentinel), Encoding.UTF8.GetBytes(Original));
        WriteNew(lab.LockPath, Array.Empty<byte>());
        WriteNew(lab.Journal, JsonSerializer.SerializeToUtf8Bytes(new LabJournal(1, "empty", stage), Json));
        // Absent marker means a half-created lab cannot be used.
        WriteNew(lab.Marker, Encoding.UTF8.GetBytes(MarkerText));
        return lab.Status();
    }

    public static DeploymentLab Open(string root) => new(root);

    public LabReport Status()
    {
        using var held = Acquire();
        var journal = ReadJournal();
        return InspectTarget(journal, completeState: true);
    }

    public LabReport Install(string stageDirectory, string phase) => InstallInternal(stageDirectory, phase, null);
    // Failure injection is internal/test-only and is explicitly a simulated interruption.
    internal LabReport InstallInternal(string stageDirectory, string phase, int? interruptAfter)
    {
        using var held = Acquire();
        var j = ReadJournal();
        var candidate = DiagnosticStage.Inspect(stageDirectory);
        if (DiagnosticStage.IsWithin(Path.GetFullPath(stageDirectory), root) ||
            DiagnosticStage.IsWithin(root, Path.GetFullPath(stageDirectory)))
            throw new InvalidDataException("Lab and stage must be separate.");
        if (candidate.ProductVersion != j.Candidate.ProductVersion || candidate.LoaderSha256 != j.Candidate.LoaderSha256 ||
            !candidate.Files.SequenceEqual(j.Candidate.Files))
            throw new InvalidDataException("Stage does not match the recorded journal.");
        if ((phase == "loader" && j.State != "empty" && j.State != "rolled-back") ||
            (phase == "diagnostic" && j.State != "loader-installed") ||
            (phase != "loader" && phase != "diagnostic"))
            throw new InvalidDataException("Invalid phase or state; inspect and recover first.");
        _ = InspectTarget(j, completeState: true);
        if (DiagnosticStage.Exists(Pending)) throw new InvalidDataException("Unexpected pending file.");
        j = j with { State = "installing-" + phase };
        Commit(j); // Persist intent before making any target changes.
        int copied = 0;
        foreach (var file in candidate.Files.Where(f => f.Phase == phase))
        {
            var dest = DiagnosticStage.Combine(Target, file.Path);
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            DiagnosticStage.CheckAncestors(Path.GetDirectoryName(dest)!);
            if (DiagnosticStage.Exists(dest)) throw new InvalidDataException("Target path collision.");
            using (var input = DiagnosticStage.OpenRead(DiagnosticStage.Combine(stageDirectory, file.Phase + "/" + file.Path), MaxFile, true))
            {
                if (input.Length != file.Bytes || DiagnosticStage.Digest(input) != file.Sha256)
                    throw new InvalidDataException("Stage bytes changed.");
                input.Position = 0;
                using var pending = new FileStream(Pending, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                input.CopyTo(pending);
                pending.Flush(true);
            }
            // Exclusive no-overwrite rename, with the durable journal already recording this exact file.
            File.Move(Pending, dest, overwrite: false);
            if (++copied == interruptAfter) throw new IOException("Simulated interrupted installation.");
        }
        j = j with { State = phase == "loader" ? "loader-installed" : "diagnostic-installed" };
        var result = InspectTarget(j, completeState: true);
        Commit(j);
        return result;
    }

    public LabReport Recover() => RecoverInternal(null);
    internal LabReport RecoverInternal(int? interruptAfter)
    {
        using var held = Acquire();
        var j = ReadJournal();
        // For an interrupted transaction allow missing planned files, not mismatched or unlisted files.
        _ = InspectTarget(j, completeState: true);
        if (DiagnosticStage.Exists(Pending) && j.State is not ("installing-loader" or "installing-diagnostic" or "rolling-back"))
            throw new InvalidDataException("Unexpected pending file.");
        if (DiagnosticStage.Exists(Pending))
        {
            // Only the reserved incomplete-copy temporary file can be discarded.
            using var input = DiagnosticStage.OpenRead(Pending, MaxFile, true);
        }
        j = j with { State = "rolling-back" };
        Commit(j);
        if (DiagnosticStage.Exists(Pending)) File.Delete(Pending);
        int removed = 0;
        foreach (var f in j.Candidate.Files.Reverse())
        {
            var path = DiagnosticStage.Combine(Target, f.Path);
            if (!DiagnosticStage.Exists(path)) continue;
            using (var input = DiagnosticStage.OpenRead(path, MaxFile, true))
                if (input.Length != f.Bytes || DiagnosticStage.Digest(input) != f.Sha256)
                    throw new InvalidDataException("Refusing to remove modified staged file.");
            File.Delete(path);
            if (++removed == interruptAfter) throw new IOException("Simulated interrupted rollback.");
        }
        // Remove only empty directories induced by the manifest, deepest first.
        var dirs = new HashSet<string>(StringComparer.Ordinal);
        foreach (var f in j.Candidate.Files)
        {
            for (var dir = Path.GetDirectoryName(DiagnosticStage.Combine(Target, f.Path)); dir is not null && dir != Target; dir = Path.GetDirectoryName(dir))
                dirs.Add(dir);
        }
        foreach (var dir in dirs.OrderByDescending(d => d.Length))
            if (Directory.Exists(dir) && !Directory.EnumerateFileSystemEntries(dir).Any())
                Directory.Delete(dir, recursive: false);
        j = j with { State = "rolled-back" };
        var report = InspectTarget(j, completeState: true);
        Commit(j);
        return report;
    }

    private LabReport InspectTarget(LabJournal j, bool completeState)
    {
        DiagnosticStage.CheckAncestors(Target);
        using var sentinel = DiagnosticStage.OpenRead(Path.Combine(Target, Sentinel), 4096);
        if (DiagnosticStage.Digest(sentinel) != OriginalHash)
            throw new InvalidDataException("Synthetic original file has changed; no recovery performed.");
        var known = j.Candidate.Files.ToDictionary(f => f.Path, StringComparer.Ordinal);
        foreach (var f in j.Candidate.Files)
        {
            var path = DiagnosticStage.Combine(Target, f.Path);
            if (DiagnosticStage.Exists(path) && (File.GetAttributes(path) & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0)
                throw new InvalidDataException("Non-file at expected target path; no recovery performed.");
        }
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var path in DiagnosticStage.WalkRegular(Target))
        {
            var rel = Path.GetRelativePath(Target, path).Replace(Path.DirectorySeparatorChar, '/');
            if (rel == Sentinel) continue;
            if (!known.TryGetValue(rel, out var f))
                throw new InvalidDataException("Unlisted target file; no recovery performed.");
            using var input = DiagnosticStage.OpenRead(path, MaxFile, true);
            if (input.Length != f.Bytes || DiagnosticStage.Digest(input) != f.Sha256)
                throw new InvalidDataException("Modified target file; no recovery performed.");
            seen.Add(rel);
        }
        if (completeState)
        {
            bool Has(string phase) => j.Candidate.Files.Where(x => x.Phase == phase).All(x => seen.Contains(x.Path));
            bool Any(string phase) => j.Candidate.Files.Where(x => x.Phase == phase).Any(x => seen.Contains(x.Path));
            var valid = j.State switch
            {
                "empty" or "rolled-back" => seen.Count == 0,
                "installing-loader" => !Any("diagnostic"),
                "loader-installed" => Has("loader") && !Any("diagnostic"),
                "installing-diagnostic" => Has("loader"),
                "diagnostic-installed" => seen.Count == known.Count,
                "rolling-back" => true,
                _ => false
            };
            if (!valid) throw new InvalidDataException("Target contents do not match journal state.");
        }
        return new LabReport(j.State, j.Candidate.ProductVersion,
            seen.Count(p => known[p].Phase == "loader"), seen.Count(p => known[p].Phase == "diagnostic"), true);
    }

    private FileStream Acquire()
    {
        _ = DiagnosticStage.LocalRoot(root);
        DiagnosticStage.CheckAncestors(root);
        if (CatalogCache.ReadBounded(Marker, 128) != MarkerText)
            throw new InvalidDataException("Invalid lab marker; refusing operation.");
        if ((File.GetAttributes(LockPath) & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0)
            throw new InvalidDataException("Invalid lab lock.");
        return new FileStream(LockPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
    }

    private LabJournal ReadJournal()
    {
        using var doc = JsonDocument.Parse(CatalogCache.ReadBounded(Journal, MaxJournal), new JsonDocumentOptions { MaxDepth = 16 });
        var element = doc.RootElement;
        ManifestReader.RejectDuplicateProperties(element);
        DiagnosticStage.RequireFields(element, "schemaVersion", "state", "candidate");
        var state = element.GetProperty("state").GetString();
        if (element.GetProperty("schemaVersion").GetInt32() != 1 || state is not
            ("empty" or "installing-loader" or "loader-installed" or "installing-diagnostic" or "diagnostic-installed" or "rolling-back" or "rolled-back"))
            throw new InvalidDataException("Invalid lab journal.");
        return new LabJournal(1, state, DiagnosticStage.ParseManifest(element.GetProperty("candidate")));
    }

    private void Commit(LabJournal journal)
    {
        var temp = Path.Combine(root, ".journal-" + Guid.NewGuid().ToString("N") + ".tmp");
        WriteNew(temp, JsonSerializer.SerializeToUtf8Bytes(journal, Json));
        try { File.Replace(temp, Journal, null); }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    private static void WriteNew(string path, byte[] bytes)
    {
        using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        file.Write(bytes);
        file.Flush(true);
    }
}
