using Sandcastle.Mods.Runtime;
using System.Security.Cryptography;
using System.Globalization;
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

static ECDsa ReadKey(string path) => SignedCatalog.ReadPublicKey(CatalogCache.ReadBounded(path, 4096));

static void PrintCatalog(CatalogDocument catalog) => Console.WriteLine(JsonSerializer.Serialize(new
{
    catalog.Sequence, catalog.IssuedAtUtc, catalog.ExpiresAtUtc, catalog.PayloadSha256,
    catalog.BuildCount, catalog.RuntimeStatus, runtimeEnabled = false
}, new JsonSerializerOptions { WriteIndented = true }));

static int PrintProbe(string path, string catalogJson)
{
    var result = InstallationProbe.Inspect(path, RuntimeCatalogReader.Read(catalogJson));
    Console.WriteLine(JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true }));
    return result.BaselineMatches ? 0 : 2;
}

static int PrintLab(LabReport report)
{
    Console.WriteLine(JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
    return 0;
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
#if !SCMM_NEXUS
        case ["check-updates"]:
            Console.WriteLine(JsonSerializer.Serialize(await ReleaseUpdates.CheckAsync(),
                new JsonSerializerOptions { WriteIndented = true }));
            return 0;
#endif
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
        case ["vault-export-ui-view", var root, var build]:
        {
            Console.WriteLine(JsonSerializer.Serialize(new { Path = UiDraftInbox.ForCurrentUser().Publish(root, build),
                RuntimeEnabled = false, Mode = "read-only-view" }, new JsonSerializerOptions { WriteIndented = true }));
            return 0;
        }
        case ["managed-review", var root, var build]:
        {
            Console.WriteLine(JsonSerializer.Serialize(ManagedExercise.Review(root, build),
                new JsonSerializerOptions { WriteIndented = true }));
            return 0;
        }
        case ["managed-activate", var root, var build, var digest, "--confirm-trusted-code"]:
        {
            Console.WriteLine(RuntimeActivationPublisher.Publish(root, build, digest));
            Console.WriteLine("Approved profile staged for the next compatible runtime launch.");
            return 0;
        }
        case ["managed-inspect-activation", var root, var build]:
        {
            var activation=RuntimeActivationPublisher.Verify(root,build);
            Console.WriteLine(JsonSerializer.Serialize(new { activation.Document.Profile, activation.Document.Revision,
                activation.Document.ReviewSha256, LoadOrder=activation.Plan.Order },new JsonSerializerOptions { WriteIndented=true }));
            return 0;
        }
        case ["managed-deactivate"]:
        {
            Console.WriteLine(RuntimeActivationPublisher.Disable());
            return 0;
        }
        case ["managed-exercise", var root, var build, var digest, "--confirm-trusted-code"]:
        {
            var result = ManagedExercise.Run(root, build, digest);
            Console.WriteLine(JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true }));
            return result.Lifecycle.Succeeded ? 0 : 2;
        }
        case ["vault-list-ui-drafts"]:
        {
            Console.WriteLine(JsonSerializer.Serialize(new { Ids = UiDraftInbox.ForCurrentUser().List(), RuntimeEnabled = false },
                new JsonSerializerOptions { WriteIndented = true }));
            return 0;
        }
        case ["vault-review-ui-draft", var root, var build, var id]:
        {
            var review = UiDraftInbox.ForCurrentUser().Review(root, build, id);
            Console.WriteLine(JsonSerializer.Serialize(review, new JsonSerializerOptions { WriteIndented = true }));
            return review.Review.PlanValid ? 0 : 2;
        }
        case ["vault-apply-ui-draft", var root, var build, var id, var digest, "--confirm-offline"]:
        {
            var review = UiDraftInbox.ForCurrentUser().Apply(root, build, id, digest);
            Console.WriteLine(JsonSerializer.Serialize(review, new JsonSerializerOptions { WriteIndented = true }));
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
        case ["vault-create-profile", var root, var name, var mode]:
        {
            if (mode is not ("empty" or "clone")) throw new ArgumentException("Profile mode must be empty or clone.");
            PackageVault.Open(root).CreateProfile(name, mode == "clone");
            Console.WriteLine(JsonSerializer.Serialize(PackageVault.Open(root).Inventory(), new JsonSerializerOptions { WriteIndented = true }));
            return 0;
        }
        case ["vault-switch-profile", var root, var name, var build]:
            return PrintPlan(PackageVault.Open(root).SwitchProfile(name, build));
        case ["vault-delete-profile", var root, var name]:
        {
            PackageVault.Open(root).DeleteProfile(name);
            Console.WriteLine("Inactive profile removed from offline vault.");
            return 0;
        }
        case ["vault-replace-version", var root, var oldHash, var newHash, var build]:
            return PrintPlan(PackageVault.Open(root).ReplaceVersion(oldHash, newHash, build));
        case ["vault-settings", var root, var hash]:
            Console.WriteLine(JsonSerializer.Serialize(PackageVault.Open(root).ReadSettings(hash), new JsonSerializerOptions { WriteIndented = true }));
            return 0;
        case ["vault-set-setting", var root, var hash, var key, var value]:
        {
            var vault = PackageVault.Open(root);
            vault.SetSetting(hash, key, value);
            Console.WriteLine(JsonSerializer.Serialize(vault.ReadSettings(hash), new JsonSerializerOptions { WriteIndented = true }));
            return 0;
        }
        case ["vault-reset-settings", var root, var hash]:
        {
            var vault = PackageVault.Open(root);
            vault.ResetSettings(hash);
            Console.WriteLine(JsonSerializer.Serialize(vault.ReadSettings(hash), new JsonSerializerOptions { WriteIndented = true }));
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
        case ["save-backup-launch", var source, var destination, var vault, var build]:
        {
            var plan = SaveProtection.NextLaunch(vault,build);
            Console.WriteLine(JsonSerializer.Serialize(SaveProtection.Create(source,destination,plan),
                new JsonSerializerOptions { WriteIndented = true }));
            return 0;
        }
        case ["save-compare-launch", var snapshot, var vault, var build]:
        {
            var comparison = SaveProtection.Compare(SaveProtection.Verify(snapshot).Plan,
                SaveProtection.NextLaunch(vault,build));
            Console.WriteLine(JsonSerializer.Serialize(comparison, new JsonSerializerOptions { WriteIndented = true }));
            return comparison.Status == "same-offline-plan" ? 0 : 2;
        }
        case ["save-backup", var source, var destination]:
        {
            Console.WriteLine(JsonSerializer.Serialize(SaveProtection.Create(source, destination), new JsonSerializerOptions { WriteIndented = true }));
            return 0;
        }
        case ["save-backup", var source, var destination, var vault, var build]:
        {
            var context = PackageVault.Open(vault).CaptureSavePlan(build);
            Console.WriteLine(JsonSerializer.Serialize(SaveProtection.Create(source, destination, context), new JsonSerializerOptions { WriteIndented = true }));
            return 0;
        }
        case ["save-verify", var snapshot]:
        {
            Console.WriteLine(JsonSerializer.Serialize(SaveProtection.Verify(snapshot), new JsonSerializerOptions { WriteIndented = true }));
            return 0;
        }
        case ["save-compare", var snapshot, var vault, var build]:
        {
            var report = SaveProtection.Verify(snapshot);
            var comparison = SaveProtection.Compare(report.Plan, PackageVault.Open(vault).CaptureSavePlan(build));
            Console.WriteLine(JsonSerializer.Serialize(comparison, new JsonSerializerOptions { WriteIndented = true }));
            return comparison.Status == "same-offline-plan" ? 0 : 2;
        }
        case ["save-recover", var snapshot, var destination]:
        {
            Console.WriteLine(JsonSerializer.Serialize(SaveProtection.Recover(snapshot, destination), new JsonSerializerOptions { WriteIndented = true }));
            return 0;
        }
        case ["trial-install-loader", var game, var catalog, var stage, var inventory, var save, var snapshot, var session, "--confirm-loader-only"]:
        {
            var directory = RuntimeLoaderTrial.Install(game, catalog, stage, inventory, save, snapshot, session);
            Console.WriteLine(JsonSerializer.Serialize(new { State = "loader-files-installed-no-launch", Session = directory,
                ScseInstalled = false, RuntimeEnabled = false }, new JsonSerializerOptions { WriteIndented = true }));
            return 0;
        }
        case ["trial-install-runtime", var game, var catalog, var stage, var inventory, var save, var snapshot, var session, "--confirm-reviewed-runtime"]:
        {
            var directory=RuntimeLoaderTrial.Install(game,catalog,stage,inventory,save,snapshot,session,
                includeDiagnostic:true,uiPreview:true,releaseRuntime:true);
            Console.WriteLine(JsonSerializer.Serialize(new { State="runtime-candidate-installed-no-launch", Session=directory }));
            return 0;
        }
        case ["trial-rehearse-runtime", var stage]:
        {
            Console.WriteLine(JsonSerializer.Serialize(new { PayloadFiles=RuntimeLoaderTrial.Rehearse(stage,includeDiagnostic:true,uiPreview:true,releaseRuntime:true),
                State="synthetic-runtime-rehearsal-recovered" }));
            return 0;
        }
        case ["inspect-managed-preview", var stage]:
        {
            Console.WriteLine(JsonSerializer.Serialize(ManagedPreviewEvidence.InspectStage(stage), new JsonSerializerOptions { WriteIndented = true }));
            return 0;
        }
        case ["trial-install-managed-preview", var game, var catalog, var stage, var inventory, var save, var snapshot, var session, "--confirm-embedded-samples-only"]:
        {
            var directory = RuntimeLoaderTrial.Install(game, catalog, stage, inventory, save, snapshot, session,
                includeDiagnostic: true, uiPreview: true, managedPreview: true);
            Console.WriteLine(JsonSerializer.Serialize(new { State = "embedded-sample-preview-installed-no-launch", Session = directory,
                EmbeddedSamplePreview = true, GameplayModsEnabled = false, RuntimeEnabled = false }, new JsonSerializerOptions { WriteIndented = true }));
            return 0;
        }
        case ["trial-rehearse-managed-preview", var stage]:
        {
            Console.WriteLine(JsonSerializer.Serialize(new { PayloadFiles = RuntimeLoaderTrial.Rehearse(stage, includeDiagnostic: true, uiPreview: true, managedPreview: true),
                State = "synthetic-embedded-preview-rehearsal-recovered", RuntimeEnabled = false }));
            return 0;
        }
        case ["verify-scene-preview-evidence", var stage, var game, var catalog, var log]:
        {
            var report = ScenePreviewEvidence.Verify(stage, game, catalog, log);
            Console.WriteLine(JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
            return report.EvidenceMatched ? 0 : 2;
        }
        case ["verify-managed-preview-evidence", var stage, var game, var catalog, var log]:
        {
            var report = ManagedPreviewEvidence.Verify(stage, game, catalog, log);
            Console.WriteLine(JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
            return report.EvidenceMatched ? 0 : 2;
        }
        case ["trial-install-ui-preview", var game, var catalog, var stage, var inventory, var save, var snapshot, var session, "--confirm-ui-preview-only"]:
        {
            var directory = RuntimeLoaderTrial.Install(game, catalog, stage, inventory, save, snapshot, session,
                includeDiagnostic: true, uiPreview: true);
            Console.WriteLine(JsonSerializer.Serialize(new { State = "ui-preview-installed-no-launch", Session = directory,
                UiPreview = true, GameplayModsEnabled = false, RuntimeEnabled = false }, new JsonSerializerOptions { WriteIndented = true }));
            return 0;
        }
        case ["trial-rehearse-ui-preview", var stage]:
        {
            Console.WriteLine(JsonSerializer.Serialize(new { PayloadFiles = RuntimeLoaderTrial.Rehearse(stage, includeDiagnostic: true, uiPreview: true),
                State = "synthetic-ui-preview-rehearsal-recovered", RuntimeEnabled = false }));
            return 0;
        }
        case ["trial-install-diagnostic", var game, var catalog, var stage, var inventory, var save, var snapshot, var session, "--confirm-diagnostic-only"]:
        {
            var directory = RuntimeLoaderTrial.Install(game, catalog, stage, inventory, save, snapshot, session, includeDiagnostic: true);
            Console.WriteLine(JsonSerializer.Serialize(new { State = "loader-and-diagnostic-installed-no-launch", Session = directory,
                ScseInstalled = true, GameplayModsEnabled = false, RuntimeEnabled = false }, new JsonSerializerOptions { WriteIndented = true }));
            return 0;
        }
        case ["trial-rehearse-diagnostic", var stage]:
        {
            Console.WriteLine(JsonSerializer.Serialize(new { PayloadFiles = RuntimeLoaderTrial.Rehearse(stage, includeDiagnostic: true),
                State = "synthetic-diagnostic-rehearsal-recovered", RuntimeEnabled = false }));
            return 0;
        }
        case ["trial-rehearse-loader", var stage]:
        {
            Console.WriteLine(JsonSerializer.Serialize(new { LoaderFiles = RuntimeLoaderTrial.Rehearse(stage),
                State = "synthetic-rehearsal-recovered", RuntimeEnabled = false }));
            return 0;
        }
        case ["trial-recover", var session]:
        {
            var diff = RuntimeLoaderTrial.Recover(session);
            Console.WriteLine(JsonSerializer.Serialize(diff, new JsonSerializerOptions { WriteIndented = true }));
            return diff.Unchanged ? 0 : 2;
        }
        case ["inspect-menu-owners", var menuOwners]:
        {
            Console.WriteLine(JsonSerializer.Serialize(UiInteropAudit.InspectMenuOwners(menuOwners), new JsonSerializerOptions { WriteIndented = true }));
            return 0;
        }
        case ["inspect-menu-interop", var menuInterop]:
        {
            Console.WriteLine(JsonSerializer.Serialize(UiInteropAudit.InspectMenu(menuInterop), new JsonSerializerOptions { WriteIndented = true }));
            return 0;
        }
        case ["inspect-ui-interop", var interop]:
        {
            Console.WriteLine(JsonSerializer.Serialize(UiInteropAudit.Inspect(interop), new JsonSerializerOptions { WriteIndented = true }));
            return 0;
        }
        case ["loader-candidate"]:
        {
            Console.WriteLine(JsonSerializer.Serialize(new { Build = DiagnosticContract.ObservedLoaderBuild,
                Archive = DiagnosticContract.ObservedLoaderArchive, Url = DiagnosticContract.ObservedLoaderUrl,
                Bytes = DiagnosticContract.ObservedLoaderBytes, Sha256 = DiagnosticContract.ObservedLoaderSha256,
                RuntimeEnabled = false, InstallAuthorized = false },
                new JsonSerializerOptions { WriteIndented = true }));
            return 0;
        }
        case ["runtime-inventory-capture", var game, var catalog, var stage, var destination]:
        {
            var m = RuntimeInventory.Capture(game, catalog, stage, destination);
            Console.WriteLine(JsonSerializer.Serialize(new { m.BuildId, files = m.Files.Length, directories = m.Directories.Length,
                destination, runtimeEnabled = false, installAuthorized = false }, new JsonSerializerOptions { WriteIndented = true }));
            return 0;
        }
        case ["runtime-inventory-compare", var game, var catalog, var baseline]:
        {
            var diff = RuntimeInventory.Compare(game, catalog, baseline);
            Console.WriteLine(JsonSerializer.Serialize(diff, new JsonSerializerOptions { WriteIndented = true }));
            return diff.Unchanged ? 0 : 2;
        }
        case ["verify-runtime-evidence", var stage, var game, var catalog, var log]:
        {
            var result = RuntimeEvidence.Verify(stage, game, catalog, log);
            Console.WriteLine(JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true }));
            return result.EvidenceMatched ? 0 : 2;
        }
        case ["stage-diagnostics", var archive, var hash, var pluginDirectory, var stageDirectory]:
        {
            var stage = DiagnosticStage.Create(archive, hash, pluginDirectory, stageDirectory);
            Console.WriteLine(JsonSerializer.Serialize(new { stage.ProductVersion, stage.LoaderSha256, fileCount = stage.Files.Length,
                installAuthorized = false, runtimeEnabled = false }, new JsonSerializerOptions { WriteIndented = true }));
            return 0;
        }
        case ["inspect-stage", var stageDirectory]:
        {
            var stage = DiagnosticStage.Inspect(stageDirectory);
            Console.WriteLine(JsonSerializer.Serialize(new { stage.ProductVersion, stage.LoaderSha256, fileCount = stage.Files.Length,
                verified = true, installAuthorized = false, runtimeEnabled = false }, new JsonSerializerOptions { WriteIndented = true }));
            return 0;
        }
        case ["plan-deployment", var stageDirectory, var targetDirectory]:
        {
            var plan = DiagnosticStage.Plan(stageDirectory, targetDirectory);
            Console.WriteLine(JsonSerializer.Serialize(plan, new JsonSerializerOptions { WriteIndented = true }));
            return plan.NoCollisions ? 0 : 2;
        }
        case ["rehearse-stage", var stageDirectory]:
        {
            Console.WriteLine(JsonSerializer.Serialize(DiagnosticStage.Rehearse(stageDirectory), new JsonSerializerOptions { WriteIndented = true }));
            return 0;
        }
        case ["lab-init", var stageDirectory, var labDirectory]:
            return PrintLab(DeploymentLab.Create(stageDirectory, labDirectory));
        case ["lab-status", var labDirectory]:
            return PrintLab(DeploymentLab.Open(labDirectory).Status());
        case ["lab-install", var labDirectory, var stageDirectory, var phase]:
            return PrintLab(DeploymentLab.Open(labDirectory).Install(stageDirectory, phase));
        case ["lab-recover", var labDirectory]:
            return PrintLab(DeploymentLab.Open(labDirectory).Recover());
        case ["probe-installation", var gameDirectory, var baselinePath]:
            return PrintProbe(gameDirectory, CatalogCache.ReadBounded(baselinePath, SignedCatalog.MaxPayloadBytes));
        case ["probe-installation-signed", var gameDirectory, var root, var keyPath]:
        {
            using var key = ReadKey(keyPath);
            var catalog = CatalogCache.Open(root).Read(key, DateTimeOffset.UtcNow);
            return PrintProbe(gameDirectory, catalog.PayloadJson);
        }
        case ["catalog-init", var root, var keyPath]:
        {
            using var key = ReadKey(keyPath);
            CatalogCache.Initialize(root, key);
            Console.WriteLine("Dedicated catalog cache initialized with explicitly supplied public key.");
            return 0;
        }
        case ["catalog-import", var root, var keyPath, var envelopePath]:
        {
            using var key = ReadKey(keyPath);
            PrintCatalog(CatalogCache.Open(root).Import(CatalogCache.ReadBounded(envelopePath, SignedCatalog.MaxEnvelopeBytes), key, DateTimeOffset.UtcNow));
            return 0;
        }
#if !SCMM_NEXUS
        case ["catalog-fetch", var root, var keyPath, var url]:
        {
            using var key = ReadKey(keyPath);
            var envelope = await CatalogDownloader.DownloadAsync(url);
            PrintCatalog(CatalogCache.Open(root).Import(envelope, key, DateTimeOffset.UtcNow));
            return 0;
        }
#endif
        case ["catalog-status", var root, var keyPath]:
        {
            using var key = ReadKey(keyPath);
            PrintCatalog(CatalogCache.Open(root).Read(key, DateTimeOffset.UtcNow));
            return 0;
        }
        case ["catalog-check-audit", var root, var keyPath, var auditPath]:
        {
            using var key = ReadKey(keyPath);
            var result = AuditVerifier.VerifySigned(auditPath, CatalogCache.Open(root), key, DateTimeOffset.UtcNow);
            Console.WriteLine(JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true }));
            return result.BaselineMatches ? 0 : 2;
        }
        case ["catalog-demo", var root, var baselinePath]:
        {
            // Demo key exists only in memory and cannot establish production trust.
            using var signer = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            using var key = SignedCatalog.ReadPublicKey(signer.ExportSubjectPublicKeyInfoPem());
            using var baseline = JsonDocument.Parse(CatalogCache.ReadBounded(baselinePath, SignedCatalog.MaxPayloadBytes));
            var now = DateTimeOffset.UtcNow;
            string Timestamp(DateTimeOffset value) => value.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
            string Payload(long sequence) => JsonSerializer.Serialize(new
            {
                schemaVersion = 1, feedId = "sandcastle.compatibility", steamAppId = "3216520",
                sequence, issuedAtUtc = Timestamp(now), expiresAtUtc = Timestamp(now.AddDays(1)),
                builds = baseline.RootElement.GetProperty("builds")
            });
            var cache = CatalogCache.Initialize(root, key);
            cache.Import(SignedCatalog.Seal(Payload(1), signer, now), key, now);
            cache.Import(SignedCatalog.Seal(Payload(2), signer, now), key, now);
            bool rejected = false;
            try { cache.Import(SignedCatalog.Seal(Payload(1), signer, now), key, now); }
            catch (InvalidDataException) { rejected = true; }
            if (!rejected) throw new InvalidDataException("Demo rollback unexpectedly accepted.");
            Console.WriteLine("DEMO: ephemeral key; signed sequence 1 and 2 accepted; rollback rejected. No live feed or game access.");
            PrintCatalog(cache.Read(key, now));
            return 0;
        }
        case ["verify-audit", var audit, var catalog]:
        {
            var result = AuditVerifier.Verify(audit, catalog);
            Console.WriteLine(JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true }));
            return result.BaselineMatches ? 0 : 2;
        }
        default:
            Console.WriteLine($"SCSE/SCMM {SdkInfo.ProductVersion} preview, API {SdkInfo.ApiVersion}");
            Console.WriteLine("plan <steam-build-id> <manifest-directory>");
            Console.WriteLine("plan-profile <steam-build-id> <manifest-directory> <profile-json>");
            Console.WriteLine("simulate-example <steam-build-id> <manifest-directory>");
            Console.WriteLine("verify-audit <audit-json> <compatibility-catalog-json>");
            Console.WriteLine("inspect-package <zip> <sha256>");
            Console.WriteLine("vault-init <vault-directory>");
            Console.WriteLine("vault-install <vault-directory> <zip> <sha256>");
            Console.WriteLine("vault-list <vault-directory>");
            Console.WriteLine("vault-export-ui-view <vault-directory> <steam-build-id>");
            Console.WriteLine("managed-review <vault-directory> <steam-build-id>");
            Console.WriteLine("managed-activate <vault-directory> <steam-build-id> <reviewed-sha256> --confirm-trusted-code");
            Console.WriteLine("managed-deactivate");
            Console.WriteLine("managed-inspect-activation <vault-directory> <steam-build-id>");
            Console.WriteLine("managed-exercise <vault-directory> <steam-build-id> <reviewed-sha256> --confirm-trusted-code");
            Console.WriteLine("vault-list-ui-drafts");
            Console.WriteLine("vault-review-ui-draft <vault-directory> <steam-build-id> <draft-id>");
            Console.WriteLine("vault-apply-ui-draft <vault-directory> <steam-build-id> <draft-id> <reviewed-sha256> --confirm-offline");
            Console.WriteLine("vault-enable|vault-disable <vault-directory> <sha256> <steam-build-id>");
            Console.WriteLine("vault-disable-all <vault-directory>");
            Console.WriteLine("vault-uninstall <vault-directory> <sha256>");
            Console.WriteLine("vault-create-profile <vault-directory> <name> <empty|clone>");
            Console.WriteLine("vault-switch-profile <vault-directory> <name> <steam-build-id>");
            Console.WriteLine("vault-delete-profile <vault-directory> <name>");
            Console.WriteLine("vault-replace-version <vault-directory> <enabled-sha256> <replacement-sha256> <steam-build-id>");
            Console.WriteLine("vault-settings <vault-directory> <sha256>");
            Console.WriteLine("vault-set-setting <vault-directory> <sha256> <key> <value>");
            Console.WriteLine("vault-reset-settings <vault-directory> <sha256>");
            Console.WriteLine("vault-plan|vault-rollback <vault-directory> <steam-build-id>");
            Console.WriteLine("save-backup-launch <save-directory> <new-snapshot-directory> <vault-directory> <steam-build-id>");
            Console.WriteLine("save-compare-launch <snapshot-directory> <vault-directory> <steam-build-id>");
            Console.WriteLine("save-backup <save-directory> <new-snapshot-directory> [vault-directory steam-build-id]");
            Console.WriteLine("save-verify <snapshot-directory>");
            Console.WriteLine("save-compare <snapshot-directory> <vault-directory> <steam-build-id>");
            Console.WriteLine("save-recover <snapshot-directory> <new-offline-recovery-directory>");
            Console.WriteLine("trial-install-loader <game> <catalog> <stage> <inventory> <save-source> <snapshot> <new-session> --confirm-loader-only");
            Console.WriteLine("trial-rehearse-loader <stage>");
            Console.WriteLine("trial-install-diagnostic <game> <catalog> <stage> <inventory> <save-source> <snapshot> <new-session> --confirm-diagnostic-only");
            Console.WriteLine("trial-rehearse-diagnostic <stage>");
            Console.WriteLine("trial-install-runtime <game> <catalog> <stage> <inventory> <save-source> <snapshot> <session> --confirm-reviewed-runtime");
            Console.WriteLine("trial-rehearse-runtime <stage>");
            Console.WriteLine("inspect-managed-preview <stage>");
            Console.WriteLine("trial-install-managed-preview <game> <catalog> <stage> <inventory> <save-source> <snapshot> <new-session> --confirm-embedded-samples-only");
            Console.WriteLine("trial-rehearse-managed-preview <stage>");
            Console.WriteLine("verify-scene-preview-evidence <stage> <game> <catalog> <single-launch-log>");
            Console.WriteLine("verify-managed-preview-evidence <stage> <game> <catalog> <single-launch-log>");
            Console.WriteLine("trial-install-ui-preview <game> <catalog> <stage> <inventory> <save-source> <snapshot> <new-session> --confirm-ui-preview-only");
            Console.WriteLine("trial-rehearse-ui-preview <stage>");
            Console.WriteLine("trial-recover <session>");
            Console.WriteLine("loader-candidate");
            Console.WriteLine("inspect-ui-interop <private-generated-interop-directory>");
            Console.WriteLine("inspect-menu-interop <private-generated-interop-directory>");
            Console.WriteLine("inspect-menu-owners <private-generated-interop-directory>");
            Console.WriteLine("runtime-inventory-capture <steam-game-directory> <catalog-json> <stage> <new-inventory-json>");
            Console.WriteLine("runtime-inventory-compare <steam-game-directory> <catalog-json> <inventory-json>");
            Console.WriteLine("verify-runtime-evidence <stage-directory> <steam-game-directory> <observation-catalog-json> <single-launch-log>");
            Console.WriteLine("stage-diagnostics <official-loader-zip> <observed-sha256> <built-plugin-directory> <new-stage-directory>");
            Console.WriteLine("inspect-stage <stage-directory>");
            Console.WriteLine("plan-deployment <stage-directory> <existing-target-directory>");
            Console.WriteLine("rehearse-stage <stage-directory>");
            Console.WriteLine("lab-init <stage-directory> <new-synthetic-lab-directory>");
            Console.WriteLine("lab-status <lab-directory>");
            Console.WriteLine("lab-install <lab-directory> <stage-directory> <loader|diagnostic>");
            Console.WriteLine("lab-recover <lab-directory>");
            Console.WriteLine("probe-installation <steam-game-directory> <observed-catalog-json>");
            Console.WriteLine("probe-installation-signed <steam-game-directory> <cache-directory> <trusted-public-key.pem>");
            Console.WriteLine("catalog-init|catalog-status <cache-directory> <trusted-public-key.pem>");
            Console.WriteLine("catalog-import <cache-directory> <trusted-public-key.pem> <signed-envelope.json>");
#if !SCMM_NEXUS
            Console.WriteLine("check-updates");
            Console.WriteLine("catalog-fetch <cache-directory> <trusted-public-key.pem> <https-url>");
#endif
            Console.WriteLine("catalog-check-audit <cache-directory> <trusted-public-key.pem> <audit-json>");
            Console.WriteLine("catalog-demo <new-cache-directory> <baseline-json>");
            return args.Length == 0 ? 0 : 1;
    }
}
catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException ||
    ex is JsonException || ex is InvalidOperationException || ex is KeyNotFoundException ||
    ex is FormatException || ex is ArgumentException || ex is CryptographicException ||
    ex is OperationCanceledException
#if !SCMM_NEXUS
    || ex is HttpRequestException
#endif
    || ex is BadImageFormatException ||
    ex is TypeLoadException || ex is MissingMethodException || ex is System.Reflection.ReflectionTypeLoadException)
{
    Console.Error.WriteLine($"ERROR: {ex.Message}");
    return 2;
}
