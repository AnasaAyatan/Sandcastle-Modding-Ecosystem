using System.Diagnostics;
using System.Text.Json;
using Sandcastle.Mods.Runtime;
using Sandcastle.Mods.Sdk;

namespace Sandcastle.Mods.Infrastructure;

public sealed record LoaderTrialJournal(int SchemaVersion, string Game, string Stage, string Catalog,
    string Inventory, string StageDigest, string InventoryDigest, string CatalogDigest, string[] Roots);

/// <summary>
/// Developer-only, additive loader or diagnostic trial. Never launches the game, activates gameplay mods,
/// alters saves, deletes files, or replaces an existing root. Recovery quarantines
/// only roots successfully moved out of the private prepared payload.
/// </summary>
public static class RuntimeLoaderTrial
{
    private const string JournalName = "trial.json";
    private const string PayloadName = "payload";
    private const string QuarantineName = "quarantine";
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true,
        UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow,
        RespectRequiredConstructorParameters = true };
    private static readonly string[] AllowedRoots = { "BepInEx", "dotnet", "winhttp.dll", "doorstop_config.ini",
        ".doorstop_version", "changelog.txt", "doorstop_license.txt", "LICENSE", "LICENSE.txt", "README.md" };

    private static string Full(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
    private static string Digest(string path)
    {
        using var input = DiagnosticStage.OpenRead(path, 16 * 1024 * 1024);
        return DiagnosticStage.Digest(input);
    }
    private static void Closed()
    {
        var processes = Process.GetProcessesByName("Sandcastle");
        try { if (processes.Length != 0) throw new InvalidDataException("Close Sandcastle before trial changes."); }
        finally { foreach (var p in processes) p.Dispose(); }
    }

    private static DeploymentStage ObservedStage(string stage, bool recoveryOnly = false)
    {
        var candidate = DiagnosticStage.Inspect(stage);
        if (candidate.ProductVersion != SdkInfo.ProductVersion ||
            !DiagnosticContract.IsTrialLoader(candidate.LoaderSha256, recoveryOnly))
            throw new InvalidDataException("Expected current observed BepInEx candidate.");
        return candidate;
    }

    internal static string[] Roots(DeploymentStage stage) => stage.Files.Where(f => f.Phase == "loader")
        .Select(f => f.Path.Split('/')[0]).Distinct(StringComparer.Ordinal)
        .OrderBy(root => root == "winhttp.dll" ? 1 : 0).ThenBy(root => root, StringComparer.Ordinal).ToArray();

    private static void VerifyRoots(string[] roots)
    {
        if (roots is null || roots.Length == 0 || roots.Distinct(StringComparer.OrdinalIgnoreCase).Count() != roots.Length ||
            roots.Any(r => !AllowedRoots.Contains(r, StringComparer.Ordinal)) ||
            !roots.Contains("BepInEx") || !roots.Contains("winhttp.dll") || !roots.Contains("doorstop_config.ini") ||
            roots[^1] != "winhttp.dll") throw new InvalidDataException("Invalid trial roots.");
    }

    private static void CheckSession(string session, string game)
    {
        if (DiagnosticStage.LocalRoot(session) != session || DiagnosticStage.IsWithin(game, session) ||
            DiagnosticStage.IsWithin(session, game) ||
            !string.Equals(Path.GetPathRoot(game), Path.GetPathRoot(session), StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Use a separate private trial directory on the same volume as the game.");
        DiagnosticStage.CheckAncestors(Path.GetDirectoryName(session)!);
        DiagnosticStage.CheckAncestors(game);
    }

    public static string Install(string game, string catalog, string stage, string inventory,
        string saveSource, string snapshot, string session, bool includeDiagnostic = false, bool uiPreview = false, bool managedPreview = false, bool releaseRuntime = false)
    {
        Closed();
        game = Full(game); stage = Full(stage); catalog = Full(catalog); inventory = Full(inventory); session = Full(session);
        CheckSession(session, game);
        if (DiagnosticStage.Exists(session) || DiagnosticStage.IsWithin(session, stage))
            throw new InvalidDataException("Trial requires a new private session directory outside the stage.");
        var candidate = ObservedStage(stage);
        CheckAdapterMode(stage, includeDiagnostic, uiPreview, managedPreview, releaseRuntime);
        var roots = Roots(candidate);
        VerifyRoots(roots);
        if (!DiagnosticStage.Plan(stage, game).NoCollisions || !RuntimeInventory.Compare(game, catalog, inventory).Unchanged)
            throw new InvalidDataException("Installation differs from prepared baseline or has loader collisions.");
        SaveProtection.VerifyCurrent(saveSource, snapshot);
        var journal = new LoaderTrialJournal(releaseRuntime ? 5 : managedPreview ? 4 : uiPreview ? 3 : includeDiagnostic ? 2 : 1, game, stage, catalog, inventory,
            Digest(Path.Combine(stage, "deployment.json")), Digest(inventory), Digest(catalog), roots);
        Directory.CreateDirectory(session);
        DiagnosticStage.CheckAncestors(session);
        using var guard = new FileStream(Path.Combine(session, "trial.lock"), FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);
        var payload = Path.Combine(session, PayloadName);
        Directory.CreateDirectory(payload);
        Directory.CreateDirectory(Path.Combine(session, QuarantineName));
        PreparePayload(stage, payload, candidate, includeDiagnostic);
        // Journal durable before the first game mutation. A missing journal means no install was started.
        using (var output = new FileStream(Path.Combine(session, JournalName), FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            JsonSerializer.Serialize(output, journal, Json);
            output.Flush(true);
        }
        Closed();
        ValidateJournal(journal, session);
        SaveProtection.VerifyCurrent(saveSource, snapshot);
        if (!DiagnosticStage.Plan(stage, game).NoCollisions || !RuntimeInventory.Compare(game, catalog, inventory).Unchanged)
            throw new InvalidDataException("Game changed after trial preparation.");
        VerifyPayload(payload, candidate, includeDiagnostic);
        InstallRoots(game, payload, roots);
        return session;
    }

    // Genuine-loader integration check in a new synthetic target, never an existing game.
    public static int Rehearse(string stage, bool includeDiagnostic = false, bool uiPreview = false, bool managedPreview = false, bool releaseRuntime = false)
    {
        var candidate = ObservedStage(stage);
        CheckAdapterMode(stage, includeDiagnostic, uiPreview, managedPreview, releaseRuntime);
        var root = Path.Combine(Path.GetTempPath(), "scmm-trial-rehearsal-" + Guid.NewGuid().ToString("N"));
        if (DiagnosticStage.Exists(root)) throw new InvalidDataException("Trial rehearsal collision.");
        Directory.CreateDirectory(root);
        try
        {
            var target = Directory.CreateDirectory(Path.Combine(root, "target")).FullName;
            var payload = Directory.CreateDirectory(Path.Combine(root, PayloadName)).FullName;
            var quarantine = Directory.CreateDirectory(Path.Combine(root, QuarantineName)).FullName;
            var sentinel = Path.Combine(target, "original-fixture.txt");
            File.WriteAllText(sentinel, "original fixture");
            PreparePayload(stage, payload, candidate, includeDiagnostic);
            var roots = Roots(candidate);
            InstallRoots(target, payload, roots);
            var diagnostic = Path.Combine(target, "BepInEx", "plugins", "SCSE");
            if (Directory.Exists(diagnostic) != includeDiagnostic)
                throw new InvalidDataException("Trial diagnostic phase differs from requested payload.");
            var generated = Path.Combine(target, "BepInEx", "trial-generated-fixture.txt");
            using (var output = new FileStream(generated, FileMode.CreateNew, FileAccess.Write))
                output.WriteByte(42);
            RecoverRoots(target, payload, quarantine, roots);
            RecoverRoots(target, payload, quarantine, roots);
            if (!Directory.GetFileSystemEntries(target).SequenceEqual(new[] { sentinel }) ||
                File.ReadAllText(sentinel) != "original fixture" ||
                !File.ReadAllBytes(Path.Combine(quarantine, "BepInEx", "trial-generated-fixture.txt")).SequenceEqual(new byte[] { 42 }))
                throw new InvalidDataException("Trial rehearsal failed to preserve originals or generated data.");
            VerifyPayload(quarantine, candidate, includeDiagnostic, generatedFixture: true);
            return SelectedFiles(candidate, includeDiagnostic).Count();
        }
        finally { Directory.Delete(root, true); }
    }

    internal static void CheckAdapterMode(string stage, bool includeDiagnostic, bool uiPreview, bool managedPreview = false, bool releaseRuntime = false)
    {
        if ((uiPreview && !includeDiagnostic) || (managedPreview && !uiPreview) || (releaseRuntime && (!uiPreview || managedPreview)))
            throw new InvalidDataException("Preview mode requires the matching adapter payload.");
        if (!includeDiagnostic) return;
        var path = DiagnosticStage.Combine(stage, "diagnostic/BepInEx/plugins/SCSE/SCSE.BepInEx.dll");
        if (UiInteropAudit.IsPreviewAdapter(path) != uiPreview ||
            UiInteropAudit.IsManagedPreviewAdapter(path) != managedPreview ||
            UiInteropAudit.IsReleaseRuntimeAdapter(path) != releaseRuntime)
            throw new InvalidDataException("Staged adapter mode does not match the explicitly requested trial.");
        if (managedPreview) _ = ManagedPreviewEvidence.ReadEmbeddedSample(path);
    }

    private static IEnumerable<DeploymentFile> SelectedFiles(DeploymentStage candidate, bool includeDiagnostic) =>
        candidate.Files.Where(f => f.Phase == "loader" || (includeDiagnostic && f.Phase == "diagnostic"));

    internal static void PreparePayload(string stage, string payload, DeploymentStage candidate, bool includeDiagnostic = false)
    {
        foreach (var f in SelectedFiles(candidate, includeDiagnostic))
        {
            var destination = DiagnosticStage.Combine(payload, f.Path);
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            using var input = DiagnosticStage.OpenRead(DiagnosticStage.Combine(stage, f.Phase + "/" + f.Path), f.Bytes, true);
            using var output = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            input.CopyTo(output);
            output.Flush(true);
        }
        VerifyPayload(payload, candidate, includeDiagnostic);
    }

    private static void VerifyPayload(string payload, DeploymentStage candidate, bool includeDiagnostic, bool generatedFixture = false)
    {
        var expected = SelectedFiles(candidate, includeDiagnostic).ToArray();
        if (!DiagnosticStage.WalkRegular(payload).Select(p => Path.GetRelativePath(payload, p).Replace(Path.DirectorySeparatorChar, '/'))
            .Where(p => !generatedFixture || p != "BepInEx/trial-generated-fixture.txt")
            .ToHashSet(StringComparer.Ordinal).SetEquals(expected.Select(f => f.Path)))
            throw new InvalidDataException("Private loader payload differs from stage.");
        foreach (var f in expected)
        {
            using var input = DiagnosticStage.OpenRead(DiagnosticStage.Combine(payload, f.Path), f.Bytes, true);
            if (input.Length != f.Bytes || DiagnosticStage.Digest(input) != f.Sha256)
                throw new InvalidDataException("Private loader payload bytes differ from stage.");
        }
    }

    internal static void InstallRoots(string game, string payload, string[] roots)
    {
        VerifyRoots(roots);
        DiagnosticStage.CheckAncestors(game); DiagnosticStage.CheckAncestors(payload);
        if (roots.Any(root => DiagnosticStage.Exists(Path.Combine(game, root)) ||
                              !DiagnosticStage.Exists(Path.Combine(payload, root))))
            throw new InvalidDataException("Trial root collision or missing payload.");
        foreach (var root in roots)
        {
            Closed();
            MoveNew(Path.Combine(payload, root), Path.Combine(game, root));
        }
    }

    private static void MoveNew(string from, string to)
    {
        DiagnosticStage.CheckAncestors(Path.GetDirectoryName(from)!);
        DiagnosticStage.CheckAncestors(Path.GetDirectoryName(to)!);
        if (DiagnosticStage.Exists(to)) throw new InvalidDataException("Trial will not overwrite an existing path.");
        var attributes = File.GetAttributes(from);
        if ((attributes & FileAttributes.ReparsePoint) != 0) throw new InvalidDataException("Trial root is a reparse point.");
        if ((attributes & FileAttributes.Directory) != 0)
        {
            // Refuse redirected children. Move the whole tree, including generated files, without deleting data.
            foreach (var _ in DiagnosticStage.WalkRegular(from)) { }
            Directory.Move(from, to);
        }
        else File.Move(from, to, overwrite: false);
    }

    private static void ValidateJournal(LoaderTrialJournal journal, string session)
    {
        if (journal.SchemaVersion is not (1 or 2 or 3 or 4 or 5) || journal.Game != Full(journal.Game) || journal.Stage != Full(journal.Stage) ||
            journal.Catalog != Full(journal.Catalog) || journal.Inventory != Full(journal.Inventory))
            throw new InvalidDataException("Invalid trial journal.");
        CheckSession(session, journal.Game);
        if (Digest(Path.Combine(journal.Stage, "deployment.json")) != journal.StageDigest ||
            Digest(journal.Inventory) != journal.InventoryDigest || Digest(journal.Catalog) != journal.CatalogDigest)
            throw new InvalidDataException("Trial baseline or stage manifest changed.");
        VerifyRoots(journal.Roots);
        if (!Roots(ObservedStage(journal.Stage, recoveryOnly: true)).SequenceEqual(journal.Roots))
            throw new InvalidDataException("Trial roots differ from original stage.");
    }

    public static RuntimeInventoryDiff Recover(string session)
    {
        Closed();
        session = DiagnosticStage.LocalRoot(session);
        DiagnosticStage.CheckAncestors(session);
        var lockPath = Path.Combine(session, "trial.lock");
        if ((File.GetAttributes(lockPath) & (FileAttributes.ReparsePoint | FileAttributes.Directory)) != 0)
            throw new InvalidDataException("Invalid trial lock.");
        using var guard = new FileStream(lockPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        using var input = DiagnosticStage.OpenRead(Path.Combine(session, JournalName), 64 * 1024);
        using var doc = JsonDocument.Parse(input);
        ManifestReader.RejectDuplicateProperties(doc.RootElement);
        var journal = doc.RootElement.Deserialize<LoaderTrialJournal>(Json) ?? throw new InvalidDataException("Trial journal missing.");
        ValidateJournal(journal, session);
        RecoverRoots(journal.Game, Path.Combine(session, PayloadName), Path.Combine(session, QuarantineName), journal.Roots);
        return RuntimeInventory.Compare(journal.Game, journal.Catalog, journal.Inventory);
    }

    internal static void RecoverRoots(string game, string payload, string quarantine, string[] roots)
    {
        VerifyRoots(roots);
        DiagnosticStage.CheckAncestors(game); DiagnosticStage.CheckAncestors(payload); DiagnosticStage.CheckAncestors(quarantine);
        // No payload root means the non-overwriting rename completed. Retained payload means
        // no ownership of any matching game entry. Already quarantined roots stay untouched.
        foreach (var root in roots.Reverse())
        {
            Closed();
            string pending = Path.Combine(payload, root), target = Path.Combine(game, root), saved = Path.Combine(quarantine, root);
            if (DiagnosticStage.Exists(pending) || DiagnosticStage.Exists(saved)) continue;
            if (!DiagnosticStage.Exists(target)) continue; // Final inventory comparison reveals remaining deviations.
            MoveNew(target, saved);
        }
    }
}
