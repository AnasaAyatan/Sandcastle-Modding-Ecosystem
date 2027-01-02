using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using Sandcastle.Mods.Infrastructure;
using Sandcastle.Mods.Runtime;
using Sandcastle.Mods.Sdk;

namespace Sandcastle.Mods.Desktop;

internal sealed class ScriptedDialogs : IManagerDialogs
{
    internal readonly Queue<string?> Folders = new();
    internal readonly Queue<string?> Files = new();
    internal readonly Queue<bool> Answers = new();
    internal readonly List<string> Errors = new();
    public string? PickFolder(IWin32Window owner, string description, string? initial) => Folders.Dequeue();
    public string? PickFile(IWin32Window owner, string filter) => Files.Dequeue();
    public bool Confirm(IWin32Window owner, string message) => Answers.Dequeue();
    public void Error(IWin32Window owner, string message) => Errors.Add(message);
    internal bool Consumed => Folders.Count == 0 && Files.Count == 0 && Answers.Count == 0;
}

internal sealed record UiCheck(string Name, bool Passed, string? Detail = null);
internal sealed record UiReport(string ProductVersion, string Mode, IReadOnlyList<UiCheck> Checks, bool Passed)
{
    public bool RuntimeEnabled => false;
    public bool InstallAuthorized => false;
}

internal static class DesktopUiHarness
{
    internal static int Run(Guid id)
    {
        // Only a GUID is accepted: no caller-supplied game, vault or arbitrary target paths.
        var temp = new DirectoryInfo(Path.GetTempPath());
        for (DirectoryInfo? d = temp; d is not null; d = d.Parent)
        {
            string directory = d.FullName;
            if (!d.Exists || (d.Attributes & FileAttributes.ReparsePoint) != 0 ||
                string.Equals(d.Name, "steamapps", StringComparison.OrdinalIgnoreCase) ||
                (string.Equals(d.Name, "Sandcastle", StringComparison.OrdinalIgnoreCase) &&
                 string.Equals(d.Parent?.Name, "BubblebirdStudio", StringComparison.OrdinalIgnoreCase)) ||
                new[] { "Sandcastle.exe", "UnityPlayer.dll", ".scmm-vault", ".scmm-catalog", ".scmm-lab", "deployment.json" }
                    .Any(name => File.Exists(Path.Combine(directory, name)))) return 2;
        }
        var root = Path.Combine(temp.FullName, "scmm-ui-test-" + id.ToString("N"));
        if (File.Exists(root) || Directory.Exists(root)) return 2;
        Directory.CreateDirectory(root);
        var checks = new List<UiCheck>();
        var dialogs = new ScriptedDialogs();
        bool finished = false;
        try
        {
            using var window = new ManagerWindow(dialogs, new UiDraftInbox(Path.Combine(root, "draft-inbox")));
            window.Shown += async (_, _) =>
            {
                try
                {
                    await window.RunSyntheticUiChecks(root, dialogs, checks);
                    finished = true;
                }
                catch (Exception ex)
                {
                    checks.Add(new UiCheck("UI workflow stopped", false, ex.ToString()));
                }
                finally
                {
                    // The isolated test process owns this message loop.
                    Application.ExitThread();
                }
            };
            Application.Run(window);
        }
        catch (Exception ex) { checks.Add(new UiCheck("UI harness setup", false, ex.ToString())); }
        bool passed = finished && checks.Count == ManagerWindow.ExpectedUiChecks && checks.All(c => c.Passed);
        var report = new UiReport(SdkInfo.ProductVersion, "synthetic-ui-events", checks, passed);
        using var stream = new FileStream(Path.Combine(root, "report.json"), FileMode.CreateNew, FileAccess.Write, FileShare.None);
        JsonSerializer.Serialize(stream, report, new JsonSerializerOptions { WriteIndented = true });
        stream.Flush(true);
        return passed ? 0 : 2;
    }
}

// This test surface exercises the actual WinForms controls and their registered handlers while a
// Windows message loop is running. Only dialogs are scripted; no backend service is mocked.
internal sealed partial class ManagerWindow
{
#if SCMM_NEXUS
    internal const int ExpectedUiChecks = 66;
#else
    internal const int ExpectedUiChecks = 69;
#endif
    private const string TestSettings = """
        {"schemaVersion":1,"settings":[
        {"key":"enabled","label":"Enabled","kind":"boolean","default":"true"},
        {"key":"limit","label":"Limit","kind":"integer","default":"10","min":1,"max":100},
        {"key":"mode","label":"Mode","kind":"choice","default":"normal","choices":["normal","fast"]},
        {"key":"label","label":"Label","kind":"text","default":"castle","maxLength":16}
        ]}
        """;
    private const string TestBuild = "27471280";
    private const string FixtureManifest = """
        "AppState"
        {
          "appid" "3216520"
          "installdir" "Sandcastle"
          "StateFlags" "4"
          "buildid" "27471280"
          "TargetBuildID" "0"
          "BytesToDownload" "0"
          "BytesDownloaded" "0"
          "InstalledDepots" { "123" { "manifest" "456" } }
        }
        """;

    private static IEnumerable<Control> Descendants(Control parent)
    {
        foreach (Control child in parent.Controls)
        {
            yield return child;
            foreach (var descendant in Descendants(child)) yield return descendant;
        }
    }

    private async Task ClickButton(int tab, string caption, int occurrence = 0)
    {
        if (busy) throw new InvalidOperationException("Unexpected busy state.");
        tabs.SelectedIndex = tab;
        await Task.Yield();
        var b = Descendants(tabs.TabPages[tab]).OfType<Button>().Where(c => c.Text == caption).ElementAt(occurrence);
        if (!b.CanSelect) throw new InvalidOperationException("Button not selectable: " + caption);
        b.PerformClick();
        var deadline = DateTime.UtcNow.AddSeconds(30);
        while (busy)
        {
            if (DateTime.UtcNow >= deadline) throw new TimeoutException("UI operation timed out: " + caption);
            await Task.Delay(25);
        }
        await Task.Yield();
    }

    internal async Task RunSyntheticUiChecks(string root, ScriptedDialogs script, List<UiCheck> results)
    {
        void Check(string name, bool ok)
        {
            results.Add(new UiCheck(name, ok));
            if (!ok) throw new InvalidOperationException("Assertion failed: " + name);
        }
        void SelectOnly() { grid.ClearSelection(); grid.Rows[0].Selected = true; }
        bool OneMod(bool enabled) => grid.Rows.Count == 1 && grid.Rows[0].Tag is VaultPackage p &&
            p.Id == "example.ui" && p.Enabled == enabled;
        bool Completed() => status.Text.EndsWith("completed (offline).", StringComparison.Ordinal);
        Check("initial window state", VerifyInitialState());
#if !SCMM_NEXUS
        Check("no startup request or release link", latestRelease is null && !openRelease.Enabled);
        var liveCheck = getReleases;
        getReleases = () => new ReleaseCheck(ReleaseUpdates.InstalledTag, "v99.0.0", true,
            "https://github.com/AnasaAyatan/Sandcastle-Modding-Ecosystem/releases/tag/v99.0.0",
            "example.zip", new string('A', 64));
        await ClickButton(0, "Check for updates");
        Check("explicit update check leaves local state alone", updateSummary.Text.Contains("v99.0.0") &&
            openRelease.Enabled && releaseDigest.Text.EndsWith(new string('A', 64), StringComparison.Ordinal) &&
            VerifyInitialState() && status.Text.Contains("GitHub"));
        getReleases = () => throw new System.Net.Http.HttpRequestException("Synthetic outage");
        await ClickButton(0, "Check for updates");
        Check("failed check clears old link and preserves offline operation", latestRelease is null &&
            !openRelease.Enabled && releaseDigest.Text.Length == 0 && script.Errors.SequenceEqual(new[] { "Synthetic outage" }) && VerifyInitialState());
        script.Errors.Clear();
        getReleases = liveCheck;
#endif

        var steam = Path.Combine(root, "steamapps");
        var game = Path.Combine(steam, "common", "Sandcastle");
        Directory.CreateDirectory(game);
        string acf = Path.Combine(steam, "appmanifest_3216520.acf");
        File.WriteAllText(acf, FixtureManifest);
        var hashes = new Dictionary<string, string>();
        foreach (var name in InstallationProbe.RequiredFiles)
        {
            var path = Path.Combine(game, name.Replace('\\', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            // Minimal synthetic header used only for the read-only fingerprint fixture.
            byte[] data = new byte[128];
            if (name.EndsWith(".exe", StringComparison.Ordinal) || name.EndsWith(".dll", StringComparison.Ordinal))
            {
                data[0] = 0x4D; data[1] = 0x5A; data[0x3C] = 64; data[64] = 0x50; data[65] = 0x45;
                data[68] = 0x64; data[69] = 0x86; data[84] = 2; data[88] = 0x0B; data[89] = 0x02;
            }
            File.WriteAllBytes(path, data);
            hashes.Add(name, Convert.ToHexString(SHA256.HashData(data)));
        }
        var observation = new { buildId = TestBuild, platform = "win-x64", unityVersion = "6000.4.10f1",
            status = "observed-unverified", fingerprints = hashes };
        string catalog = Path.Combine(root, "synthetic-observation.json");
        File.WriteAllText(catalog, JsonSerializer.Serialize(new { schemaVersion = 1, steamAppId = "3216520", builds = new[] { observation } }));
        var before = Directory.GetFiles(steam, "*", SearchOption.AllDirectories)
            .ToDictionary(p => p, p => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(p))));
        script.Folders.Enqueue(game);
        await ClickButton(0, "Browse…");
        script.Files.Enqueue(catalog);
        await ClickButton(0, "Browse…", 1);
        Check("browse buttons populate chosen synthetic paths", gamePath.Text == game && catalogPath.Text == catalog);
        await ClickButton(0, "Probe installation");
        Check("probe button reports observed match without enabling runtime",
            Completed() && build.Text == TestBuild && probeResult.Text.Contains("Baseline matches: True", StringComparison.Ordinal) &&
            probeResult.Text.Contains("Runtime enabled: False", StringComparison.Ordinal));
        Check("probe leaves synthetic installation unchanged",
            Directory.GetFiles(steam, "*", SearchOption.AllDirectories).Length == before.Count &&
            before.All(x => File.Exists(x.Key) && Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(x.Key))) == x.Value));

        File.WriteAllText(acf, FixtureManifest.Replace(TestBuild, "99999999", StringComparison.Ordinal));
        await ClickButton(0, "Probe installation");
        Check("unknown build clears planning target", build.Text == "" && probeResult.Text.Contains("Baseline matches: False", StringComparison.Ordinal));
        File.WriteAllText(acf, FixtureManifest);

        using (var signer = ECDsa.Create(ECCurve.NamedCurves.nistP256))
        {
            var now = DateTimeOffset.UtcNow;
            string Stamp(DateTimeOffset time) => time.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", System.Globalization.CultureInfo.InvariantCulture);
            string payload = JsonSerializer.Serialize(new { schemaVersion = 1, steamAppId = "3216520",
                feedId = "sandcastle.compatibility", sequence = 1, issuedAtUtc = Stamp(now),
                expiresAtUtc = Stamp(now.AddDays(1)), builds = new[] { observation } });
            var cachePath = Path.Combine(root, "signed-cache");
            var keyPath = Path.Combine(root, "ephemeral-public.pem");
            File.WriteAllText(keyPath, signer.ExportSubjectPublicKeyInfoPem());
            using var pub = SignedCatalog.ReadPublicKey(File.ReadAllText(keyPath));
            CatalogCache.Initialize(cachePath, pub).Import(SignedCatalog.Seal(payload, signer, now), pub, now);
            script.Folders.Enqueue(cachePath); script.Files.Enqueue(keyPath);
            await ClickButton(0, "Probe with signed cache…");
            Check("signed cache probe button authenticates and fills target",
                Completed() && build.Text == TestBuild && probeResult.Text.Contains("Authenticated local cache", StringComparison.Ordinal));
        }

        script.Folders.Enqueue(root); script.Answers.Enqueue(false);
        await ClickButton(1, "New vault…");
        Check("cancel new vault leaves workspace unchanged", openedVault is null && Directory.GetDirectories(root, "scmm-vault-*").Length == 0);
        script.Folders.Enqueue(root); script.Answers.Enqueue(true);
        await ClickButton(1, "New vault…");
        var vault = openedVault ?? throw new InvalidOperationException("Vault not created.");
        Check("create vault button displays fresh inventory", Completed() && grid.Rows.Count == 0 &&
            PackageVault.Open(vault).Inventory().Revision == 0 && vaultPath.Text == vault);

        var zip = Path.Combine(root, "ui-example.zip");
        using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
        {
            WriteEntry(archive, "manifest.json", JsonSerializer.Serialize(new { schemaVersion = 1,
                id = "example.ui", name = "Synthetic UI fixture", version = "1.0.0", apiVersion = "*",
                gameBuilds = new[] { TestBuild }, dependencies = Array.Empty<object>(), conflicts = Array.Empty<string>() }));
            WriteEntry(archive, ModSettings.ArchivePath, TestSettings);
            WriteEntry(archive, "payload/README.txt", "Original non-executable fixture.");
        }
        string hash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(zip)));
        digest.Text = new string('0', 64);
        script.Files.Enqueue(zip); script.Answers.Enqueue(true);
        await ClickButton(1, "Import ZIP…");
        Check("incorrect ZIP hash rejected through import button", script.Errors.Count == 1 &&
            PackageVault.Open(vault).Inventory().Packages.Count == 0);
        script.Errors.Clear();
        // The revision-aware UI invalidates its snapshot after failed writes.
        await ClickButton(1, "Refresh");
        digest.Text = hash;
        script.Files.Enqueue(zip); script.Answers.Enqueue(true);
        await ClickButton(1, "Import ZIP…");
        Check("import button stores disabled package and displays it", Completed() && OneMod(false));
        SelectOnly(); await ClickButton(1, "Enable");
        Check("enable button commits selection and displays load order", Completed() && OneMod(true) &&
            planResult.Text.Contains("example.ui", StringComparison.Ordinal) && PackageVault.Open(vault).Inventory().Packages.Single().Enabled);

        build.Text = "99999999";
        await ClickButton(1, "Check load plan");
        Check("load plan button shows incompatible build rejection", Completed() && planResult.Text.StartsWith("Rejected plan:", StringComparison.Ordinal));
        build.Text = TestBuild;
        SelectOnly(); await ClickButton(1, "Disable");
        Check("disable button clears selected load plan", Completed() && OneMod(false) && planResult.Text.Contains("(No selected mods)", StringComparison.Ordinal));
        SelectOnly(); script.Answers.Enqueue(true); await ClickButton(1, "Remove");
        Check("remove button retains archive for offline rollback", Completed() && grid.Rows.Count == 0 &&
            File.Exists(Path.Combine(vault, "archives", hash + ".zip")));
        script.Answers.Enqueue(true); await ClickButton(1, "Rollback vault");
        Check("rollback button restores removed package", Completed() && OneMod(false));
        script.Folders.Enqueue(vault); await ClickButton(1, "Open vault…");
        Check("open vault button refreshes same persisted inventory", Completed() && OneMod(false) && vaultPath.Text == vault);
        vaultInput.Text = "relative-vault";
        await ClickButton(1, "Open typed path");
        Check("relative vault path rejected without changing active vault",
            vaultPath.Text == vault && status.Text.Contains("full path", StringComparison.Ordinal));
        vaultInput.Text = "\"" + vault + "\"";
        await ClickButton(1, "Open typed path");
        Check("typed quoted vault path opens verified existing inventory", Completed() && OneMod(false) && vaultPath.Text == vault);
        SelectOnly();
        await ClickButton(1, "Refresh");
        Check("refresh preserves the selected package by digest", Completed() &&
            grid.SelectedRows.Count == 1 && grid.SelectedRows[0].Tag is VaultPackage retained && retained.Hash == hash);
        PackageVault.Open(vault).SetEnabled(hash, true, TestBuild);
        await ClickButton(1, "Refresh");
        Check("refresh button observes external offline revision", Completed() && OneMod(true));
        script.Answers.Enqueue(true); await ClickButton(1, "Disable all");
        Check("disable all button clears offline selection", Completed() && OneMod(false) &&
            PackageVault.Open(vault).Inventory().Packages.All(p => !p.Enabled));

        var loader = Path.Combine(root, "fake-loader.zip");
        using (var archive = ZipFile.Open(loader, ZipArchiveMode.Create))
            foreach (var name in new[] { "winhttp.dll", "doorstop_config.ini", "BepInEx/core/BepInEx.Core.dll", "BepInEx/core/BepInEx.Unity.IL2CPP.dll" })
                WriteEntry(archive, name, "non-executable staged fixture");
        var plugins = Path.Combine(root, "fake-output");
        Directory.CreateDirectory(plugins);
        foreach (var name in new[] { "SCSE.BepInEx.dll", "SCSE.Runtime.dll", "SCSE.Sdk.dll" })
            File.WriteAllText(Path.Combine(plugins, name), "non-executable diagnostics fixture");
        var stage = Path.Combine(root, "stage");
        DiagnosticStage.Create(loader, Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(loader))), plugins, stage);
        var lab = Path.Combine(root, "lab");
        DeploymentLab.Create(stage, lab);
        DeploymentLab.Open(lab).Install(stage, "loader");
        DeploymentLab.Open(lab).Install(stage, "diagnostic");
        script.Folders.Enqueue(lab); await ClickButton(2, "Browse…");
        await ClickButton(2, "Inspect journal");
        Check("inspect journal button displays installed synthetic payload",
            Completed() && labResult.Text.Contains("State: diagnostic-installed", StringComparison.Ordinal));
        script.Answers.Enqueue(false);
        await ClickButton(2, "Recover lab…");
        Check("cancel recovery leaves installed lab intact", DeploymentLab.Open(lab).Status().State == "diagnostic-installed");
        script.Answers.Enqueue(true);
        await ClickButton(2, "Recover lab…");
        var end = DeploymentLab.Open(lab).Status();
        Check("recover button removes synthetic payload and preserves original", Completed() &&
            end.State == "rolled-back" && end.LoaderFiles + end.DiagnosticFiles == 0 && end.OriginalPreserved &&
            labResult.Text.Contains("Runtime enabled: False", StringComparison.Ordinal) && script.Consumed && script.Errors.Count == 0);

        // Named profiles and explicit installed-version replacement.
        SelectOnly(); await ClickButton(1, "Enable");
        profileName.Text = "builder";
        await ClickButton(3, "Clone active");
        Check("clone profile button preserves active selection", Completed() &&
            PackageVault.Open(vault).Inventory().Profiles.Single(p => p.Name == "builder").EnabledCount == 1 &&
            PackageVault.Open(vault).Inventory().ActiveProfile == "default");
        profileName.Text = "vanilla";
        await ClickButton(3, "Create empty");
        Check("create empty profile button keeps original active", Completed() &&
            PackageVault.Open(vault).Inventory().Profiles.Single(p => p.Name == "vanilla").EnabledCount == 0);
        profilePicker.SelectedItem = "vanilla";
        await ClickButton(3, "Switch profile");
        Check("switch profile displays independent empty selection", Completed() && OneMod(false) &&
            PackageVault.Open(vault).Inventory().ActiveProfile == "vanilla");
        SelectOnly(); script.Answers.Enqueue(true); await ClickButton(1, "Remove");
        Check("remove button refuses package pinned by another profile", script.Errors.Count == 1 &&
            PackageVault.Open(vault).Inventory().Packages.Count == 1);
        script.Errors.Clear();
        await ClickButton(1, "Refresh");
        profilePicker.SelectedItem = "builder";
        await ClickButton(3, "Switch profile");
        Check("switch to cloned profile restores pinned selection", Completed() && OneMod(true));

        var newerZip = Path.Combine(root, "ui-example-v2.zip");
        using (var archive = ZipFile.Open(newerZip, ZipArchiveMode.Create))
        {
            WriteEntry(archive, "manifest.json", JsonSerializer.Serialize(new { schemaVersion = 1,
                id = "example.ui", name = "Synthetic UI fixture", version = "2.0.0", apiVersion = "*",
                gameBuilds = new[] { TestBuild }, dependencies = Array.Empty<object>(), conflicts = Array.Empty<string>() }));
            WriteEntry(archive, ModSettings.ArchivePath, TestSettings);
            WriteEntry(archive, "payload/README.txt", "Original non-executable version two fixture.");
        }
        string newerHash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(newerZip)));
        digest.Text = newerHash; script.Files.Enqueue(newerZip); script.Answers.Enqueue(true);
        await ClickButton(1, "Import ZIP…");
        Check("second version import keeps installed versions side by side", Completed() && grid.Rows.Count == 2 &&
            PackageVault.Open(vault).Inventory().Packages.Single(p => p.Enabled).Hash == hash);
        tabs.SelectedIndex = 3; versionFrom.SelectedIndex = 0; versionTo.SelectedIndex = 0;
        script.Answers.Enqueue(true);
        await ClickButton(3, "Switch version");
        Check("switch version button atomically replaces active digest", Completed() &&
            PackageVault.Open(vault).Inventory().Packages.Single(p => p.Enabled).Hash == newerHash);
        profilePicker.SelectedItem = "default";
        await ClickButton(3, "Switch profile");
        Check("other profiles retain original package version", Completed() &&
            PackageVault.Open(vault).Inventory().Packages.Single(p => p.Enabled).Hash == hash);

        // Simulate another cooperating process changing the active selection after the UI snapshot.
        PackageVault.Open(vault).SwitchProfile("vanilla", TestBuild);
        grid.ClearSelection();
        grid.Rows.Cast<DataGridViewRow>().Single(row => row.Tag is VaultPackage p && p.Hash == hash).Selected = true;
        await ClickButton(1, "Disable");
        Check("stale desktop selection cannot modify newly active profile", script.Errors.Count == 1 &&
            PackageVault.Open(vault).Inventory().ActiveProfile == "vanilla" &&
            PackageVault.Open(vault).Inventory().Packages.All(p => !p.Enabled));
        script.Errors.Clear();
        await ClickButton(1, "Refresh");
        profilePicker.SelectedItem = "builder"; script.Answers.Enqueue(true);
        await ClickButton(3, "Delete inactive");
        Check("delete inactive profile button preserves other selections", Completed() &&
            PackageVault.Open(vault).Inventory().Profiles.All(p => p.Name != "builder"));
        script.Answers.Enqueue(true); await ClickButton(1, "Rollback vault");
        Check("vault rollback restores deleted profile and version pin", Completed() &&
            PackageVault.Open(vault).Inventory().Profiles.Any(p => p.Name == "builder" && p.EnabledCount == 1) &&
            script.Consumed && script.Errors.Count == 0);
        async Task Inspect(string digest, string key)
        {
            settingsPackage.SelectedItem = settingsPackage.Items.Cast<VersionChoice>().Single(x => x.Package.Hash == digest);
            await ClickButton(4, "Inspect settings");
            settingPicker.SelectedItem = settingPicker.Items.Cast<SettingChoice>().Single(x => x.Setting.Definition.Key == key);
        }
        string Value(string key, string digest) => PackageVault.Open(vault).ReadSettings(digest).Settings.Single(x => x.Definition.Key == key).Value;
        await Inspect(hash, "enabled");
        Check("settings inspection renders declared defaults and boolean editor", Completed() && loadedSettings?.Settings.Count == 4 &&
            settingChoice.Visible && (string?)settingChoice.SelectedItem == "true");
        settingChoice.SelectedItem = "false"; await ClickButton(4, "Save override");
        Check("boolean override saved by WinForms button", Completed() && Value("enabled", hash) == "false");
        await Inspect(hash, "limit");
        Check("integer editor enforces declared bounds", settingNumber.Visible && settingNumber.Minimum == 1 && settingNumber.Maximum == 100);
        settingNumber.Value = 25; await ClickButton(4, "Save override");
        Check("integer override saved by WinForms button", Completed() && Value("limit", hash) == "25");
        await Inspect(hash, "mode");
        settingChoice.SelectedItem = "fast"; await ClickButton(4, "Save override");
        Check("choice override saved by WinForms button", Completed() && Value("mode", hash) == "fast");
        await Inspect(hash, "label");
        settingText.Text = "custom"; await ClickButton(4, "Save override");
        Check("text override saved by WinForms button", Completed() && Value("label", hash) == "custom");
        await Inspect(newerHash, "limit");
        Check("settings display isolated installed version", settingNumber.Value == 10 && loadedSettings?.Hash == newerHash);
        profilePicker.SelectedItem = "default"; await ClickButton(3, "Switch profile");
        await Inspect(hash, "limit");
        Check("settings display isolated active profile", settingNumber.Value == 10 && loadedSettings?.Profile == "default");
        profilePicker.SelectedItem = "vanilla"; await ClickButton(3, "Switch profile");
        await Inspect(hash, "limit");
        script.Answers.Enqueue(true); await ClickButton(4, "Reset package settings…");
        Check("reset button clears only active package overrides", Completed() && Value("limit", hash) == "10");
        script.Answers.Enqueue(true); await ClickButton(1, "Rollback vault");
        Check("rollback restores settings from previous vault revision", Completed() && Value("limit", hash) == "25" &&
            Value("mode", hash) == "fast" && script.Consumed && script.Errors.Count == 0);
        var saveFixture = Path.Combine(root, "BubblebirdStudio", "Sandcastle");
        Directory.CreateDirectory(Path.Combine(saveFixture, "worlds"));
        File.WriteAllText(Path.Combine(saveFixture, "worlds", "castle.sav"), "synthetic world");
        script.Folders.Enqueue(saveFixture); await ClickButton(5, "Browse source…");
        Check("save source browse selects synthetic save directory", saveSource.Text == saveFixture);
        includeSavePlan.Checked = true;
        includeLaunch.Checked = true;
        Check("next launch excludes the ordinary vault plan", !includeSavePlan.Checked && !includeSavePlan.Enabled);
        includeLaunch.Checked = false;
        includeSavePlan.Checked = true;
        script.Folders.Enqueue(root); script.Answers.Enqueue(false);
        await ClickButton(5, "Create snapshot…");
        Check("cancel snapshot leaves source untouched", snapshotPath.Text == "" && Directory.GetDirectories(root, "scmm-save-*").Length == 0);
        script.Folders.Enqueue(root); script.Answers.Enqueue(true);
        await ClickButton(5, "Create snapshot…");
        string snapshot = snapshotPath.Text;
        Check("create snapshot button records verified bytes and offline context", Completed() &&
            SaveProtection.Verify(snapshot).Plan?.Profile == "vanilla" && saveResult.Text.Contains("verified-byte-copy"));
        await ClickButton(5, "Verify snapshot");
        Check("verify snapshot button reports byte copy and unknown actual compatibility", Completed() &&
            saveResult.Text.Contains("Actual save compatibility: unknown"));
        await ClickButton(5, "Compare offline plan");
        Check("compare snapshot button reports matching offline plan only", Completed() && saveResult.Text.StartsWith("same-offline-plan"));
        profilePicker.SelectedItem = "default"; await ClickButton(3, "Switch profile");
        await ClickButton(5, "Compare offline plan");
        Check("compare snapshot button warns when selected mod plan changes", Completed() && saveResult.Text.StartsWith("different-offline-plan"));
        script.Folders.Enqueue(root); script.Answers.Enqueue(false);
        await ClickButton(5, "Recover to new folder…");
        Check("cancel save recovery creates no destination", Directory.GetDirectories(root, "scmm-recovered-*").Length == 0);
        script.Folders.Enqueue(root); script.Answers.Enqueue(true);
        await ClickButton(5, "Recover to new folder…");
        var recovered = Directory.GetDirectories(root, "scmm-recovered-*").Single();
        Check("recover save button creates independent verified offline copy", Completed() &&
            File.ReadAllText(Path.Combine(recovered, "worlds", "castle.sav")) == "synthetic world" &&
            File.ReadAllText(Path.Combine(saveFixture, "worlds", "castle.sav")) == "synthetic world");
        File.AppendAllText(Path.Combine(snapshot, "files", "worlds", "castle.sav"), "tamper");
        await ClickButton(5, "Verify snapshot");
        Check("verify button rejects corrupted save snapshot", script.Errors.Count == 1 && script.Consumed);
        script.Errors.Clear();
        string log = Path.Combine(root, "synthetic-diagnostic.log");
        var candidate = DiagnosticStage.Inspect(stage);
        var hashesForLog = DiagnosticContract.AssemblyNames.ToDictionary(name => name, name =>
            candidate.Files.Single(f => f.Path.EndsWith("/" + name, StringComparison.Ordinal)).Sha256);
        string record = JsonSerializer.Serialize(new
        {
            schemaVersion = DiagnosticContract.SchemaVersion, eventName = DiagnosticContract.EventName,
            runId = Guid.NewGuid().ToString("N"), observedUtc = DateTimeOffset.UtcNow.ToString("O", System.Globalization.CultureInfo.InvariantCulture),
            productVersion = SdkInfo.ProductVersion, apiVersion = SdkInfo.ApiVersion,
            buildId = TestBuild, baselineMatches = true, status = "disabled-unverified", runtimeEnabled = false,
            reason = "Synthetic GUI test.", processArchitecture = "X64", operatingSystem = "windows", processId = 123,
            assemblyHashes = hashesForLog
        });
        File.WriteAllText(log, "[Info   :SCSE] " + record);
        script.Folders.Enqueue(stage); await ClickButton(6, "Browse stage…");
        script.Files.Enqueue(log); await ClickButton(6, "Browse log…");
        Check("diagnostic evidence browse buttons select stage and log", diagnosticStagePath.Text == stage && diagnosticLogPath.Text == log);
        await ClickButton(6, "Verify diagnostic evidence");
        Check("diagnostic UI rejects synthetic loader as observed candidate", Completed() &&
            diagnosticResult.Text.Contains("diagnostic-evidence-rejected") && diagnosticResult.Text.Contains("Loader archive"));
        File.WriteAllText(log, record + Environment.NewLine + record);
        await ClickButton(6, "Verify diagnostic evidence");
        Check("diagnostic UI refuses repeated records", script.Errors.Count == 1 &&
            diagnosticResult.Text.Contains("invalid") && script.Consumed);
        script.Errors.Clear();

        // Real draft handlers against a synthetic inbox; never touches user AppData.
        await ClickButton(7, "Publish game view");
        string inboxPath = Path.Combine(root, "draft-inbox");
        Check("publish button writes schema 2 view only to isolated inbox", Completed() &&
            UiLibraryViewReader.Read(inboxPath, TestBuild).SchemaVersion == 2);
        var sourceView = UiLibraryViewReader.Read(inboxPath, TestBuild);
        var editor = new UiLibraryEditor(sourceView);
        editor.ChooseProfile(Array.FindIndex(sourceView.Profiles, p => p.Name == "vanilla"));
        var draft = UiLibraryDraftStore.Publish(inboxPath, editor.Draft(), TestBuild);
        var second = UiLibraryDraftStore.Publish(inboxPath, editor.Draft(), TestBuild);
        await ClickButton(7, "Refresh inbox");
        Check("refresh inbox lists both immutable proposals", Completed() && draftPicker.Items.Count == 2);
        draftPicker.SelectedItem = draft.Id;
        await ClickButton(7, "Review draft");
        Check("review button displays exact digest and enables explicit apply", Completed() &&
            draftResult.Text.Contains(draft.Sha256) && applyDraftButton?.Enabled == true);
        long sourceRevision = PackageVault.Open(vault).Inventory().Revision;
        script.Answers.Enqueue(false); await ClickButton(7, "Apply reviewed draft…");
        Check("cancel proposal application preserves revision", PackageVault.Open(vault).Inventory().Revision == sourceRevision);
        script.Answers.Enqueue(true); await ClickButton(7, "Apply reviewed draft…");
        Check("apply proposal switches profile atomically", Completed() &&
            PackageVault.Open(vault).Inventory().ActiveProfile == "vanilla" &&
            PackageVault.Open(vault).Inventory().Revision == sourceRevision + 1);
        draftPicker.SelectedItem = second.Id; await ClickButton(7, "Review draft");
        Check("stale sibling proposal cannot be reviewed or applied", script.Errors.Count == 1 && applyDraftButton?.Enabled == false);
        script.Errors.Clear();
        await ClickButton(7, "Publish game view");
        Check("republish exposes new revision and active profile", Completed() &&
            UiLibraryViewReader.Read(inboxPath, TestBuild).ActiveProfile == "vanilla");
        script.Answers.Enqueue(true); await ClickButton(1, "Rollback vault");
        Check("offline rollback restores previous profile and leaves draft files", Completed() &&
            PackageVault.Open(vault).Inventory().ActiveProfile == "default" &&
            inbox.List().Length == 2 && script.Consumed && script.Errors.Count == 0);
    }

    private static void WriteEntry(ZipArchive archive, string name, string text)
    {
        using var writer = new StreamWriter(archive.CreateEntry(name).Open());
        writer.Write(text);
    }
}
