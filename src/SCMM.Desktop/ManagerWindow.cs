using Sandcastle.Mods.Infrastructure;
using Sandcastle.Mods.Runtime;
using Sandcastle.Mods.Sdk;

namespace Sandcastle.Mods.Desktop;

/// <summary>Local manager with an on-demand GitHub release check. The same validated services drive the terminal and desktop manager.
/// No game launch, in-process hooks, extraction, or game installation is exposed here.</summary>
internal sealed partial class ManagerWindow : Form
{
    private static readonly Color Ink = Color.FromArgb(23, 35, 45);
    private static readonly Color Slate = Color.FromArgb(48, 63, 73);
    private static readonly Color Sand = Color.FromArgb(249, 246, 239);
    private readonly TabControl tabs = new() { Dock = DockStyle.Fill, Padding = new Point(17, 8) };
    private readonly Label status = new() { AutoSize = false, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(12, 0, 12, 0), Text = "Ready • No game files will be written." };
    private readonly TextBox gamePath = Field();
    private readonly TextBox catalogPath = Field();
    private readonly TextBox build = Field();
    private readonly TextBox probeResult = Output();
    private readonly TextBox vaultPath = Field(readOnly: true);
    private readonly TextBox vaultInput = Field();
    private readonly TextBox digest = Field();
    private readonly TextBox planResult = Output();
    private readonly Label inventoryLabel = Caption("No vault open.");
    private readonly DataGridView grid = new() { Dock = DockStyle.Fill, AllowUserToAddRows = false, AllowUserToDeleteRows = false, ReadOnly = true, MultiSelect = false, SelectionMode = DataGridViewSelectionMode.FullRowSelect, RowHeadersVisible = false, AutoGenerateColumns = false, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill, BackgroundColor = Color.White, BorderStyle = BorderStyle.None };
    private readonly TextBox labPath = Field();
    private readonly TextBox labResult = Output();
    private readonly IManagerDialogs dialogs;
    private readonly Label profilesStatus = Caption("No vault open.");
    private readonly TextBox profileName = Field();
    private readonly ComboBox profilePicker = Choices();
    private readonly ComboBox versionFrom = Choices();
    private readonly ComboBox versionTo = Choices();
    private readonly ComboBox settingsPackage = Choices();
    private readonly ComboBox settingPicker = Choices();
    private readonly TextBox settingText = Field();
    private readonly ComboBox settingChoice = Choices();
    private readonly NumericUpDown settingNumber = new() { Dock = DockStyle.Fill, DecimalPlaces = 0 };
    private readonly Label settingsStatus = Caption("Open a vault and choose a package.");
    private readonly Label settingInfo = Caption("");
    private readonly TextBox saveSource = Field();
    private readonly TextBox snapshotPath = Field();
    private readonly TextBox saveResult = Output();
    private readonly CheckBox includeLaunch = new() { Text = "Use approved next launch including F1 changes for backup and comparison", AutoSize = true };
    private readonly CheckBox includeSavePlan = new() { Text = "Record current offline profile and planning build", AutoSize = true };
    private readonly TextBox diagnosticStagePath = Field();
    private readonly TextBox diagnosticLogPath = Field();
    private readonly TextBox diagnosticResult = Output();
    private ModSettingsView? loadedSettings;
    private long? displayedRevision;
    private string? openedVault;
    private bool busy;

    internal ManagerWindow(IManagerDialogs? dialogs = null, UiDraftInbox? inbox = null)
    {
        this.dialogs = dialogs ?? new NativeManagerDialogs();
        this.inbox = inbox ?? UiDraftInbox.ForCurrentUser();
        Text = $"Sandcastle Modding Ecosystem — SCMM {ReleaseUpdates.InstalledTag} · SCSE {SdkInfo.ProductVersion}";
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = new Font("Segoe UI", 10F);
        ClientSize = new Size(1100, 750);
        MinimumSize = new Size(870, 650);
        BackColor = Sand;

        var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, Margin = Padding.Empty };
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 86));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 36));
        var banner = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, BackColor = Ink, Padding = new Padding(20, 10, 20, 8), Margin = Padding.Empty };
        banner.RowStyles.Add(new RowStyle(SizeType.Percent, 55));
        banner.RowStyles.Add(new RowStyle(SizeType.Percent, 45));
        banner.Controls.Add(new Label { Text = "Sandcastle  /  Mod Manager", Dock = DockStyle.Fill, ForeColor = Color.White, Font = new Font("Segoe UI Semibold", 19F), TextAlign = ContentAlignment.MiddleLeft }, 0, 0);
        banner.Controls.Add(new Label { Text = "Standalone manager  ·  Review and approve trusted mods for next launch", Dock = DockStyle.Fill, ForeColor = Color.FromArgb(224, 211, 182), TextAlign = ContentAlignment.MiddleLeft }, 0, 1);
        root.Controls.Add(banner, 0, 0);
        root.Controls.Add(tabs, 0, 1);
        root.Controls.Add(status, 0, 2);
        Controls.Add(root);

        catalogPath.Text = Path.Combine(AppContext.BaseDirectory, "compatibility", "builds.json");
#if !SCMM_NEXUS
        openRelease = ButtonFor("View release on GitHub", OpenRelease);
#endif
        grid.EnableHeadersVisualStyles = false;
        grid.ColumnHeadersDefaultCellStyle.BackColor = Slate;
        grid.ColumnHeadersDefaultCellStyle.ForeColor = Color.White;
        grid.ColumnHeadersDefaultCellStyle.SelectionBackColor = Slate;
        grid.DefaultCellStyle.SelectionBackColor = Color.FromArgb(26, 102, 103);
        grid.DefaultCellStyle.SelectionForeColor = Color.White;
        grid.AlternatingRowsDefaultCellStyle.BackColor = Color.FromArgb(244, 247, 246);
        grid.RowTemplate.Height = 28;
        grid.AccessibleName = "Installed mod packages";
        status.AccessibleName = "Operation status";
        status.AutoEllipsis = true;

        BuildCompatibilityPage();
        BuildPackagesPage();
        BuildRecoveryPage();
        BuildProfilesPage();
        BuildSettingsPage();
        BuildSaveProtectionPage();
        BuildRuntimeDiagnosticsPage();
        BuildDraftInboxPage();
        build.TextChanged += (_, _) => { planResult.Text = "Target build changed. Check the load plan again."; ClearDraftReview(); };
        gamePath.TextChanged += (_, _) => { probeResult.Clear(); build.Clear(); };
        catalogPath.TextChanged += (_, _) => { probeResult.Clear(); build.Clear(); };
        labPath.TextChanged += (_, _) => labResult.Clear();
        FormClosing += (_, e) => { if (busy) { e.Cancel = true; status.Text = "Wait for the current operation to finish."; } };
    }

    internal bool VerifyInitialState() =>
        tabs.TabPages.Count == 8 && openedVault is null && grid.Rows.Count == 0 &&
        build.Text.Length == 0 && labPath.Text.Length == 0 && File.Exists(catalogPath.Text);

    private static TextBox Field(bool readOnly = false) =>
        new() { Dock = DockStyle.Fill, ReadOnly = readOnly, Margin = new Padding(3, 5, 3, 5) };
    private static ComboBox Choices() => new() { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDownList };
    private static TextBox Output() =>
        new() { Dock = DockStyle.Fill, ReadOnly = true, Multiline = true, ScrollBars = ScrollBars.Both, WordWrap = true, BackColor = Color.White, Margin = new Padding(3, 5, 3, 5) };
    private static Label Caption(string text) =>
        new() { Text = text, AutoSize = true, MaximumSize = new Size(720, 0), ForeColor = Slate, Margin = new Padding(3, 6, 3, 6) };
    private static Button ButtonFor(string text, Action click)
    {
        var b = new Button { Text = text, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(10, 5, 10, 5), Margin = new Padding(3, 3, 6, 3), BackColor = Color.White, ForeColor = Ink, UseVisualStyleBackColor = false };
        b.Click += (_, _) => click();
        return b;
    }
    private static FlowLayoutPanel Actions(params Button[] buttons)
    {
        var row = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = true, Margin = Padding.Empty };
        row.Controls.AddRange(buttons);
        return row;
    }

    private TableLayoutPanel Page(string title)
    {
        var page = new TabPage(title) { BackColor = Sand, Padding = new Padding(16) };
        var table = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 0, AutoScroll = true, GrowStyle = TableLayoutPanelGrowStyle.AddRows };
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        page.Controls.Add(table);
        tabs.TabPages.Add(page);
        return table;
    }
    private static void AddRow(TableLayoutPanel table, Control control, bool fill = false, float height = 0)
    {
        int r = table.RowCount++;
        table.RowStyles.Add(fill ? new RowStyle(SizeType.Percent, 100) : height > 0 ? new RowStyle(SizeType.Absolute, height) : new RowStyle(SizeType.AutoSize));
        table.Controls.Add(control, 0, r);
    }
    private static void PathRow(TableLayoutPanel table, string label, TextBox field, Button? browse = null)
    {
        field.AccessibleName = label;
        AddRow(table, Caption(label));
        var row = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = browse is null ? 1 : 2, RowCount = 1, AutoSize = true };
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        if (browse is not null) row.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        row.Controls.Add(field, 0, 0);
        if (browse is not null) row.Controls.Add(browse, 1, 0);
        AddRow(table, row);
    }

#if !SCMM_NEXUS
    private Func<ReleaseCheck> getReleases = () => ReleaseUpdates.CheckAsync().GetAwaiter().GetResult();
    private readonly Label updateSummary = Caption("Check GitHub for SCSE + SCMM releases. No automatic installation.");
    private readonly Button openRelease;
    private readonly TextBox releaseDigest = Field(readOnly: true);
    private ReleaseCheck? latestRelease;

    private void CheckForUpdates()
    {
        if (busy) return;
        latestRelease = null;
        openRelease.Enabled = false;
        releaseDigest.Clear();
        releaseDigest.Visible = false;
        updateSummary.Text = "Checking public releases on GitHub…";
        Run("Checking for updates", getReleases, result =>
        {
            latestRelease = result;
            openRelease.Enabled = true;
            releaseDigest.Text = $"GitHub ZIP SHA-256: {result.Sha256}";
            releaseDigest.Visible = true;
            updateSummary.Text = result.UpdateAvailable
                ? $"Update available: {result.LatestTag}   ·   Installed: {result.InstalledTag}"
                : $"No newer release found. Installed: {result.InstalledTag}   ·   GitHub: {result.LatestTag}";
        }, () => updateSummary.Text = "Update check unavailable. Local tools are still available.", online: true);
    }

    private void OpenRelease()
    {
        if (latestRelease is null) return;
        try
        {
            using var browser = System.Diagnostics.Process.Start(
                new System.Diagnostics.ProcessStartInfo(latestRelease.ReleaseUrl) { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            dialogs.Error(this, $"Could not open your browser. Visit {latestRelease.ReleaseUrl}");
        }
    }

#endif
    private void BuildCompatibilityPage()
    {
        var t = Page("Compatibility");
#if !SCMM_NEXUS
        openRelease.Enabled = false;
        AddRow(t, Actions(ButtonFor("Check for updates", CheckForUpdates), openRelease));
        AddRow(t, updateSummary);
        releaseDigest.AccessibleName = "SHA-256 for the displayed GitHub release";
        releaseDigest.Visible = false;
        AddRow(t, releaseDigest);
#endif
        AddRow(t, Caption("Compare your installed Steam build and five game-file fingerprints with an observation catalog. This never loads game code."));
        PathRow(t, "Sandcastle Steam installation folder", gamePath, ButtonFor("Browse…", () => BrowseFolder(gamePath)));
        PathRow(t, "Observation catalog (bundled baseline or local JSON)", catalogPath, ButtonFor("Browse…", () => BrowseFile(catalogPath, "JSON catalog (*.json)|*.json")));
        AddRow(t, Actions(ButtonFor("Probe installation", ProbeUnsigned), ButtonFor("Probe with signed cache…", ProbeSigned)));
        AddRow(t, Caption("Read-only compatibility report"));
        AddRow(t, probeResult, fill: true);
        probeResult.Text = "Select an installation folder. Even a matching fingerprint is not runtime verification.";
    }

    private void BuildPackagesPage()
    {
        var t = Page("Mod library");
        PathRow(t, "Active offline vault (read-only)", vaultPath);
        PathRow(t, "Existing vault folder — paste its full path or browse", vaultInput,
            ButtonFor("Open vault…", OpenVault));
        AddRow(t, Actions(ButtonFor("Open typed path", OpenTypedVault), ButtonFor("New vault…", NewVault),
            ButtonFor("Refresh", () => UpdateVault(null))));
        PathRow(t, "Target Steam build ID (planning only; set automatically by a matching probe)", build);
        PathRow(t, "Expected SHA-256 for the ZIP you intend to import", digest);
        AddRow(t, Actions(ButtonFor("Import ZIP…", Import), ButtonFor("Enable", () => ChangeSelected(true)), ButtonFor("Disable", () => ChangeSelected(false)), ButtonFor("Remove", RemoveSelected)));
        AddRow(t, inventoryLabel);
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Mod ID", FillWeight = 32, SortMode = DataGridViewColumnSortMode.NotSortable });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Version", FillWeight = 14, SortMode = DataGridViewColumnSortMode.NotSortable });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Selection", FillWeight = 17, SortMode = DataGridViewColumnSortMode.NotSortable });
        grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "SHA-256", FillWeight = 37, SortMode = DataGridViewColumnSortMode.NotSortable });
        AddRow(t, grid, fill: true);
        AddRow(t, Actions(ButtonFor("Check load plan", () => UpdateVault(null)), ButtonFor("Disable all", DisableAll), ButtonFor("Rollback vault", Rollback)));
        AddRow(t, Caption("Dependency and compatibility planning"));
        AddRow(t, planResult, height: 108);
        planResult.Text = "Open or create an offline vault. No package will be loaded into the game.";
    }

    private void BuildRecoveryPage()
    {
        var t = Page("Recovery lab");
        AddRow(t, Caption("Synthetic deployment journal only. This is not a real-game uninstall or save recovery tool."));
        PathRow(t, "Existing synthetic deployment lab folder", labPath, ButtonFor("Browse…", () => BrowseFolder(labPath)));
        AddRow(t, Actions(ButtonFor("Inspect journal", () => LabAction(false)), ButtonFor("Recover lab…", () => LabAction(true))));
        AddRow(t, Caption("Verified journal state"));
        AddRow(t, labResult, fill: true);
        labResult.Text = "Choose an existing Phase 5.2 lab. Recovery removes only verified staged payloads in that lab.";
    }

    private void BuildProfilesPage()
    {
        var t = Page("Profiles & versions");
        AddRow(t, profilesStatus);
        AddRow(t, Caption("Profile selections are stored separately in the same offline vault. A switch validates the target build and dependencies."));
        AddRow(t, Caption("Profile name (lowercase letters, numbers, dots, hyphens or underscores)"));
        AddRow(t, profileName);
        AddRow(t, Actions(ButtonFor("Create empty", () => CreateProfile(false)), ButtonFor("Clone active", () => CreateProfile(true))));
        AddRow(t, Caption("Select existing profile"));
        AddRow(t, profilePicker);
        AddRow(t, Actions(ButtonFor("Switch profile", SwitchProfile), ButtonFor("Delete inactive", DeleteProfile)));
        AddRow(t, Caption("Replace an enabled package with a different installed version of the same mod (active profile only)."));
        AddRow(t, Caption("Enabled source version"));
        AddRow(t, versionFrom);
        AddRow(t, Caption("Installed replacement version"));
        AddRow(t, versionTo);
        versionFrom.SelectedIndexChanged += (_, _) => FilterReplacementVersions();
        AddRow(t, Actions(ButtonFor("Switch version", SwitchVersion)));
        AddRow(t, Caption("Switching a version never downloads or executes files. Other profiles keep their pinned package versions."));
    }

    private sealed record VersionChoice(VaultPackage Package)
    {
        public override string ToString() => $"{Package.Id} {Package.Version} — {Package.Hash[..12]}";
    }

    private VaultPackage[] replacementCandidates = Array.Empty<VaultPackage>();

    private void FilterReplacementVersions()
    {
        versionTo.Items.Clear();
        if (versionFrom.SelectedItem is not VersionChoice source) return;
        foreach (var package in replacementCandidates.Where(p => p.Id == source.Package.Id))
            versionTo.Items.Add(new VersionChoice(package));
    }

    private void DisplayProfiles(VaultInventory inventory)
    {
        profilesStatus.Text = $"Active profile: {inventory.ActiveProfile}   |   Revision {inventory.Revision}   |   {inventory.Profiles.Count} profiles";
        profilePicker.Items.Clear();
        foreach (var profile in inventory.Profiles) profilePicker.Items.Add(profile.Name);
        profilePicker.SelectedItem = inventory.ActiveProfile;
        versionFrom.Items.Clear();
        replacementCandidates = inventory.Packages.Where(p => !p.Enabled).ToArray();
        versionTo.Items.Clear();
        foreach (var package in inventory.Packages.Where(p => p.Enabled))
            versionFrom.Items.Add(new VersionChoice(package));
    }

    private void CreateProfile(bool clone)
    {
        var name = profileName.Text.Trim();
        if (openedVault is null || name.Length == 0) { Problem("Open a vault and enter a profile name."); return; }
        UpdateVault((v, r) => v.CreateProfile(name, clone, r));
    }

    private void SwitchProfile()
    {
        if (profilePicker.SelectedItem is not string name) { Problem("Choose a profile."); return; }
        var target = build.Text.Trim();
        if (target.Length == 0) { Problem("Enter a target Steam build ID on Mod library."); return; }
        UpdateVault((v, r) => v.SwitchProfile(name, target, r));
    }

    private void DeleteProfile()
    {
        if (profilePicker.SelectedItem is not string name) { Problem("Choose a profile."); return; }
        if (Confirm($"Delete inactive profile {name}? Archives are retained."))
            UpdateVault((v, r) => v.DeleteProfile(name, r));
    }

    private void SwitchVersion()
    {
        if (versionFrom.SelectedItem is not VersionChoice from || versionTo.SelectedItem is not VersionChoice to)
        { Problem("Choose source and replacement versions."); return; }
        var target = build.Text.Trim();
        if (target.Length == 0) { Problem("Enter a target Steam build ID on Mod library."); return; }
        if (Confirm($"Replace {from} with {to} in the active offline profile?"))
            UpdateVault((v, r) => v.ReplaceVersion(from.Package.Hash, to.Package.Hash, target, r));
    }

    private sealed record SettingChoice(EffectiveSetting Setting)
    {
        public override string ToString() => $"{Setting.Definition.Label} ({Setting.Definition.Key})";
    }

    private void BuildSettingsPage()
    {
        var t = Page("Mod settings");
        AddRow(t, settingsStatus);
        AddRow(t, Caption("Settings are stored by exact package version in the active offline profile. Only declared, validated fields are shown."));
        AddRow(t, Caption("Installed package"));
        AddRow(t, settingsPackage);
        AddRow(t, Actions(ButtonFor("Inspect settings", InspectSettings), ButtonFor("Reset package settings…", ResetPackageSettings)));
        AddRow(t, Caption("Declared setting"));
        AddRow(t, settingPicker);
        AddRow(t, settingInfo);
        AddRow(t, settingText);
        AddRow(t, settingChoice);
        AddRow(t, settingNumber);
        AddRow(t, Actions(ButtonFor("Save override", SaveSetting)));
        settingsPackage.SelectedIndexChanged += (_, _) => ClearLoadedSettings();
        settingPicker.SelectedIndexChanged += (_, _) => ShowSettingEditor();
        ShowSettingEditor();
    }

    private void ClearLoadedSettings()
    {
        loadedSettings = null;
        settingPicker.Items.Clear();
        settingsStatus.Text = openedVault is null ? "Open a vault and choose a package." : "Choose a package and inspect its declaration.";
        ShowSettingEditor();
    }

    private void DisplaySettingsPackages(VaultInventory inventory)
    {
        string? previousHash = (settingsPackage.SelectedItem as VersionChoice)?.Package.Hash;
        settingsPackage.Items.Clear();
        foreach (var package in inventory.Packages)
        {
            var choice = new VersionChoice(package);
            settingsPackage.Items.Add(choice);
            if (package.Hash == previousHash) settingsPackage.SelectedItem = choice;
        }
        ClearLoadedSettings();
    }

    private void ShowSettingEditor()
    {
        settingText.Visible = settingChoice.Visible = settingNumber.Visible = false;
        settingInfo.Text = "";
        if (settingPicker.SelectedItem is not SettingChoice item) return;
        var s = item.Setting;
        var d = s.Definition;
        settingInfo.Text = $"{d.Description}  |  Default: {d.Default}  |  {(s.IsOverride ? "Override" : "Default")}";
        switch (d.Kind)
        {
            case "boolean":
            case "choice":
                settingChoice.Items.Clear();
                foreach (var value in d.Kind == "boolean" ? new[] { "true", "false" } : d.Choices ?? Array.Empty<string>())
                    settingChoice.Items.Add(value);
                settingChoice.SelectedItem = s.Value;
                settingChoice.Visible = true;
                break;
            case "integer":
                settingNumber.Minimum = -1000000; settingNumber.Maximum = 1000000;
                settingNumber.Minimum = d.Min!.Value; settingNumber.Maximum = d.Max!.Value;
                settingNumber.Value = int.Parse(s.Value, System.Globalization.CultureInfo.InvariantCulture);
                settingNumber.Visible = true;
                break;
            case "text":
                settingText.MaxLength = d.MaxLength!.Value;
                settingText.Text = s.Value;
                settingText.Visible = true;
                break;
        }
    }

    private void InspectSettings()
    {
        if (openedVault is not string path || displayedRevision is not long revision ||
            settingsPackage.SelectedItem is not VersionChoice item)
        { Problem("Open or refresh a vault and select a package."); return; }
        ClearLoadedSettings();
        Run("Reading declared configuration", () => PackageVault.Open(path).ReadSettings(item.Package.Hash, revision), view =>
        {
            loadedSettings = view;
            settingsStatus.Text = $"{view.Profile} / {view.ModId} {view.Version} — {view.Settings.Count} declared settings, offline only";
            foreach (var s in view.Settings) settingPicker.Items.Add(new SettingChoice(s));
            if (settingPicker.Items.Count > 0) settingPicker.SelectedIndex = 0;
        }, ClearLoadedSettings);
    }

    private void SaveSetting()
    {
        if (loadedSettings is not ModSettingsView view || view.Revision != displayedRevision ||
            settingPicker.SelectedItem is not SettingChoice item)
        { Problem("Inspect package settings first."); return; }
        var kind = item.Setting.Definition.Kind;
        var value = kind switch
        {
            "boolean" or "choice" => settingChoice.SelectedItem as string ?? "",
            "integer" => ((int)settingNumber.Value).ToString(System.Globalization.CultureInfo.InvariantCulture),
            "text" => settingText.Text,
            _ => ""
        };
        UpdateVault((v, r) => v.SetSetting(view.Hash, item.Setting.Definition.Key, value, r));
    }

    private void ResetPackageSettings()
    {
        if (settingsPackage.SelectedItem is not VersionChoice item) { Problem("Select a package."); return; }
        if (Confirm($"Reset {item} settings in the active offline profile?"))
            UpdateVault((v, r) => v.ResetSettings(item.Package.Hash, r));
    }

    private void BuildSaveProtectionPage()
    {
        var t = Page("Save protection");
        AddRow(t, Caption("Close Sandcastle and wait for Steam Cloud to finish. Backups copy the whole observed save folder without interpreting worlds."));
        PathRow(t, "BubblebirdStudio / Sandcastle save folder", saveSource, ButtonFor("Browse source…", () => BrowseFolder(saveSource)));
        AddRow(t, includeSavePlan);
        AddRow(t, includeLaunch);
        includeLaunch.CheckedChanged += (_, _) =>
        {
            if (includeLaunch.Checked) includeSavePlan.Checked = false;
            includeSavePlan.Enabled = !includeLaunch.Checked;
            saveResult.Clear();
        };
        AddRow(t, Actions(ButtonFor("Create snapshot…", CreateSaveSnapshot)));
        PathRow(t, "Verified snapshot folder", snapshotPath, ButtonFor("Browse snapshot…", () => BrowseFolder(snapshotPath)));
        AddRow(t, Actions(ButtonFor("Verify snapshot", VerifySaveSnapshot), ButtonFor("Compare offline plan", CompareSaveSnapshot),
            ButtonFor("Recover to new folder…", RecoverSaveSnapshot)));
        AddRow(t, saveResult, height: 200);
        snapshotPath.TextChanged += (_, _) => saveResult.Clear();
    }

    private void ShowSaveReport(SaveSnapshotReport report)
    {
        saveResult.Text = $"{report.Status}{Environment.NewLine}{report.FileCount} files, {report.Bytes} bytes{Environment.NewLine}" +
            $"Path: {report.Directory}{Environment.NewLine}Recorded plan: " +
            (report.Plan is null ? "Unknown" : $"{report.Plan.Profile} / build {report.Plan.BuildId}, {report.Plan.Mods.Length} selected mods") +
            $"{Environment.NewLine}Actual save compatibility: unknown. Runtime enabled: False";
    }

    private void CreateSaveSnapshot()
    {
        string source = saveSource.Text.Trim();
        if (source.Length == 0) { Problem("Choose the save source folder."); return; }
        bool nextLaunch = includeLaunch.Checked;
        string? vault = includeSavePlan.Checked || nextLaunch ? openedVault : null;
        var revision = displayedRevision;
        string target = build.Text.Trim();
        if ((includeSavePlan.Checked || nextLaunch) && (vault is null || revision is null || target.Length == 0))
        { Problem("Open and refresh a vault with a planning build, or uncheck record plan."); return; }
        string? parent = PickFolder("Choose a parent outside Steam and saves for a new verified snapshot");
        if (parent is null) return;
        string destination = Path.Combine(parent, "scmm-save-" + Guid.NewGuid().ToString("N"));
        if (!Confirm($"Copy the entire selected save folder to a new snapshot? No source files will be changed.{Environment.NewLine}{destination}")) return;
        Run("Creating save snapshot", () => SaveProtection.Create(source, destination,
            vault is null ? null : nextLaunch ? SaveProtection.NextLaunch(vault,target,revision)
                : PackageVault.Open(vault).CaptureSavePlan(target, revision)), report =>
        {
            snapshotPath.Text = report.Directory;
            ShowSaveReport(report);
        }, () => saveResult.Text = "Snapshot failed; no new verified destination was published.");
    }

    private void VerifySaveSnapshot()
    {
        var path = snapshotPath.Text.Trim();
        if (path.Length == 0) { Problem("Choose a snapshot folder."); return; }
        Run("Verifying save snapshot", () => SaveProtection.Verify(path), ShowSaveReport, () => saveResult.Clear());
    }

    private void CompareSaveSnapshot()
    {
        var path = snapshotPath.Text.Trim();
        var vault = openedVault;
        var revision = displayedRevision;
        string target = build.Text.Trim();
        if (path.Length == 0 || vault is null || revision is null || target.Length == 0)
        { Problem("Choose a snapshot and open or refresh a vault with a planning build."); return; }
        bool nextLaunch = includeLaunch.Checked;
        Run("Comparing offline save plans", () => SaveProtection.Compare(SaveProtection.Verify(path).Plan,
            nextLaunch ? SaveProtection.NextLaunch(vault,target,revision) :
            PackageVault.Open(vault).CaptureSavePlan(target, revision)), result =>
            saveResult.Text = result.Status + Environment.NewLine +
                (nextLaunch ? "Approved next launch" : "Vault selection") + Environment.NewLine + string.Join(Environment.NewLine, result.Warnings) +
                Environment.NewLine + "Runtime enabled: False", () => saveResult.Clear());
    }

    private void RecoverSaveSnapshot()
    {
        var path = snapshotPath.Text.Trim();
        if (path.Length == 0) { Problem("Choose a snapshot folder."); return; }
        string? parent = PickFolder("Choose a parent outside Steam and saves for an offline recovery copy");
        if (parent is null) return;
        string destination = Path.Combine(parent, "scmm-recovered-" + Guid.NewGuid().ToString("N"));
        if (!Confirm($"Recover verified bytes to a new offline folder? Live saves will not be overwritten.{Environment.NewLine}{destination}")) return;
        Run("Recovering verified save copy", () => SaveProtection.Recover(path, destination), ShowSaveReport,
            () => saveResult.Text = "Recovery failed; no new verified destination was published.");
    }

    private void BuildRuntimeDiagnosticsPage()
    {
        var t = Page("Runtime diagnostics");
        AddRow(t, Caption("Check a single-launch diagnostic log against the reviewed stage and current observed installation. No launch or installation is performed."));
        PathRow(t, "Reviewed diagnostic stage", diagnosticStagePath, ButtonFor("Browse stage…", () => BrowseFolder(diagnosticStagePath)));
        PathRow(t, "Single-launch BepInEx log", diagnosticLogPath, ButtonFor("Browse log…", () => BrowseFile(diagnosticLogPath, "Log files (*.log)|*.log|All files (*.*)|*.*")));
        AddRow(t, Actions(ButtonFor("Verify diagnostic evidence", VerifyDiagnosticEvidence)));
        AddRow(t, diagnosticResult, fill: true);
        diagnosticStagePath.TextChanged += (_, _) => diagnosticResult.Clear();
        diagnosticLogPath.TextChanged += (_, _) => diagnosticResult.Clear();
        gamePath.TextChanged += (_, _) => diagnosticResult.Clear();
        catalogPath.TextChanged += (_, _) => diagnosticResult.Clear();
    }

    private void VerifyDiagnosticEvidence()
    {
        string stage = diagnosticStagePath.Text.Trim(), log = diagnosticLogPath.Text.Trim(),
            game = gamePath.Text.Trim(), catalog = catalogPath.Text.Trim();
        if (new[] { stage, log, game, catalog }.Any(string.IsNullOrWhiteSpace))
        { Problem("Choose a stage, log, game folder and observation catalog."); return; }
        Run("Checking diagnostic evidence", () => RuntimeEvidence.Verify(stage, game, catalog, log), report =>
        {
            diagnosticResult.Text = $"{report.Status}{Environment.NewLine}Run: {report.RunId}{Environment.NewLine}" +
                $"Reported build: {report.BuildId ?? "unknown"}{Environment.NewLine}Recorded UTC: {report.ObservedUtc}{Environment.NewLine}" +
                string.Join(Environment.NewLine, report.Issues) + Environment.NewLine +
                "Self-reported evidence only. No runtime or installation approval; save compatibility unknown.";
        }, () => diagnosticResult.Text = "Diagnostic evidence invalid or unavailable.");
    }

    private void BrowseFolder(TextBox destination)
    {
        var folder = dialogs.PickFolder(this, "Choose a folder", destination.Text);
        if (folder is not null) destination.Text = folder;
    }
    private void BrowseFile(TextBox destination, string filter)
    {
        var file = PickFile(filter);
        if (file is not null) destination.Text = file;
    }
    private string? PickFile(string filter) => dialogs.PickFile(this, filter);
    private string? PickFolder(string description) => dialogs.PickFolder(this, description, null);
    private bool Confirm(string message) => dialogs.Confirm(this, message);
    private void Problem(string message) => status.Text = message;

    // No UI access on worker threads. Keep paths and selected IDs immutable during work.
    private async void Run<T>(string description, Func<T> operation, Action<T> display, Action? onError = null, bool online = false)
    {
        if (busy) return;
        busy = true;
        tabs.Enabled = false;
        UseWaitCursor = true;
        status.Text = description + "…";
        try
        {
            T result = await Task.Run(operation);
            display(result);
            status.Text = online ? "GitHub release check complete. No files changed." : description + " — completed (offline).";
        }
        catch (Exception ex)
        {
            onError?.Invoke();
            status.Text = description + " — failed; inspect the error.";
            dialogs.Error(this, ex.Message);
        }
        finally
        {
            busy = false;
            tabs.Enabled = true;
            UseWaitCursor = false;
        }
    }

    private void DisplayProbe(ProbeResult p, bool signed)
    {
        probeResult.Text = $"Catalog: {(signed ? "Authenticated local cache" : "Observation only")}{Environment.NewLine}Build: {p.BuildId ?? "Unknown"}{Environment.NewLine}Baseline matches: {p.BaselineMatches}{Environment.NewLine}Status: {p.Status}{Environment.NewLine}Runtime enabled: False{Environment.NewLine}{Environment.NewLine}{p.Reason}";
        build.Text = p.BaselineMatches ? p.BuildId ?? "" : "";
    }
    private void ProbeUnsigned()
    {
        var path = gamePath.Text.Trim();
        var catalog = catalogPath.Text.Trim();
        if (path.Length == 0 || catalog.Length == 0) { Problem("Choose the game folder and observation catalog first."); return; }
        build.Clear();
        probeResult.Clear();
        Run("Read-only installation probe", () => InstallationProbe.Inspect(path,
            RuntimeCatalogReader.Read(CatalogCache.ReadBounded(catalog, SignedCatalog.MaxPayloadBytes))), p => DisplayProbe(p, false));
    }
    private void ProbeSigned()
    {
        var path = gamePath.Text.Trim();
        if (path.Length == 0) { Problem("Choose the Steam installation folder first."); return; }
        var cache = PickFolder("Choose an existing signed catalog cache");
        if (cache is null) return;
        var keyPath = PickFile("Trusted public key (*.pem)|*.pem|All files (*.*)|*.*");
        if (keyPath is null) return;
        build.Clear();
        probeResult.Clear();
        Run("Authenticated catalog probe", () =>
        {
            using var key = SignedCatalog.ReadPublicKey(CatalogCache.ReadBounded(keyPath, 4096));
            var catalog = CatalogCache.Open(cache).Read(key, DateTimeOffset.UtcNow);
            return InstallationProbe.Inspect(path, RuntimeCatalogReader.Read(catalog.PayloadJson));
        }, p => DisplayProbe(p, true));
    }

    private void NewVault()
    {
        var parent = PickFolder("Choose a parent folder outside Steam; SCMM creates a new vault inside");
        if (parent is null) return;
        var path = Path.Combine(parent, "scmm-vault-" + Guid.NewGuid().ToString("N"));
        if (!Confirm($"Create a new dedicated offline vault?{Environment.NewLine}{path}")) return;
        OpenVaultAt(path, true);
    }
    private void OpenVault()
    {
        var path = dialogs.PickFolder(this, "Choose an existing SCMM offline vault", vaultInput.Text);
        if (path is not null)
        {
            vaultInput.Text = path;
            OpenTypedVault();
        }
    }
    private void OpenTypedVault()
    {
        string path = vaultInput.Text.Trim().Trim('"');
        if (path.Length == 0 || !Path.IsPathFullyQualified(path))
        {
            Problem("Paste the full path of an existing vault outside Steam, then choose Open typed path.");
            return;
        }
        OpenVaultAt(path, false);
    }
    private void OpenVaultAt(string path, bool create)
    {
        var target = build.Text.Trim();
        Run(create ? "Creating vault" : "Opening vault", () =>
        {
            string fullPath = Path.GetFullPath(path);
            var vault = create ? PackageVault.Initialize(fullPath) : PackageVault.Open(fullPath);
            return (Path: fullPath, Snapshot: vault.Snapshot(target));
        }, outcome =>
        {
            if (!string.Equals(openedVault, outcome.Path, StringComparison.OrdinalIgnoreCase))
            {
                grid.ClearSelection();
                settingsPackage.SelectedIndex = -1;
            }
            openedVault = outcome.Path;
            vaultPath.Text = vaultInput.Text = outcome.Path;
            DisplayVault(outcome.Snapshot);
        });
    }

    private void DisplayVault(VaultSnapshot view)
    {
        ClearDraftReview();
        displayedRevision = view.Inventory.Revision;
        DisplayProfiles(view.Inventory);
        DisplaySettingsPackages(view.Inventory);
        string? selectedHash = grid.SelectedRows.Count == 1 &&
            grid.SelectedRows[0].Tag is VaultPackage selected ? selected.Hash : null;
        grid.Rows.Clear();
        foreach (var package in view.Inventory.Packages)
        {
            var index = grid.Rows.Add(package.Id, package.Version, package.Enabled ? "Enabled" : "Disabled", package.Hash);
            grid.Rows[index].Tag = package;
        }
        grid.ClearSelection();
        if (selectedHash is not null)
        {
            var match = grid.Rows.Cast<DataGridViewRow>().FirstOrDefault(r =>
                r.Tag is VaultPackage p && p.Hash == selectedHash);
            if (match is not null) match.Selected = true;
        }
        inventoryLabel.Text = $"Profile {view.Inventory.ActiveProfile}  |  Revision {view.Inventory.Revision}  |  {view.Inventory.Packages.Count} packages  |  {view.Inventory.Packages.Count(p => p.Enabled)} selected offline";
        var p = view.Plan;
        planResult.Text = p is null ? "Enter a target build ID to check the offline selection." :
            p.IsValid ? "Valid offline plan — runtime remains disabled." + Environment.NewLine +
                (p.Order.Count == 0 ? "(No selected mods)" : string.Join(Environment.NewLine, p.Order)) :
            "Rejected plan:" + Environment.NewLine + string.Join(Environment.NewLine, p.Errors);
    }

    private void UpdateVault(Action<PackageVault, long>? mutation)
    {
        var path = openedVault;
        if (path is null) { Problem("Open or create an offline vault first."); return; }
        var target = build.Text.Trim();
        var revision = displayedRevision;
        if (mutation is not null && revision is null) { Problem("Refresh the vault before making a change."); return; }
        // Mutations are handled by the vault's own validation and transactional locking.
        Run(mutation is null ? "Reading vault" : "Updating offline vault", () =>
        {
            var vault = PackageVault.Open(path);
            if (mutation is not null) mutation(vault, revision!.Value);
            return vault.Snapshot(target);
        }, DisplayVault, () =>
        {
            displayedRevision = null;
            ClearDraftReview();
            grid.Rows.Clear();
            profilePicker.Items.Clear(); versionFrom.Items.Clear(); versionTo.Items.Clear();
            settingsPackage.Items.Clear(); ClearLoadedSettings();
            profilesStatus.Text = "Vault state not refreshed.";
            inventoryLabel.Text = "Vault state not refreshed.";
            planResult.Text = "The operation or refresh failed. Reopen or refresh this vault before using the displayed state.";
        });
    }
    private VaultPackage? Selected()
    {
        if (grid.SelectedRows.Count == 1 && grid.SelectedRows[0].Tag is VaultPackage package) return package;
        Problem("Select a package row first.");
        return null;
    }
    private void Import()
    {
        if (openedVault is null) { Problem("Open or create an offline vault first."); return; }
        if (displayedRevision is null) { Problem("Refresh the vault before importing."); return; }
        var hash = digest.Text.Trim();
        if (hash.Length != 64 || !hash.All(Uri.IsHexDigit)) { Problem("Enter the expected 64-character SHA-256 first."); return; }
        var archive = PickFile("Mod ZIP archive (*.zip)|*.zip");
        if (archive is null) return;
        if (!Confirm($"Import this archive into the offline vault? It will remain disabled.{Environment.NewLine}{archive}")) return;
        UpdateVault((v, r) => v.Install(archive, hash, r));
    }
    private void ChangeSelected(bool enabled)
    {
        var selected = Selected();
        var target = build.Text.Trim();
        if (selected is null) return;
        if (target.Length == 0) { Problem("Enter a target Steam build ID before changing selection."); return; }
        UpdateVault((v, r) => v.SetEnabled(selected.Hash, enabled, target, r));
    }
    private void RemoveSelected()
    {
        var package = Selected();
        if (package is null) return;
        if (package.Enabled) { Problem("Disable the package before removing it."); return; }
        if (Confirm($"Remove {package.Id} from the offline inventory? Its archive is retained for rollback."))
            UpdateVault((v, r) => v.Uninstall(package.Hash, r));
    }
    private void DisableAll()
    {
        if (openedVault is null) { Problem("Open a vault first."); return; }
        if (Confirm("Disable every package in the offline selection?")) UpdateVault((v, r) => v.DisableAll(r));
    }
    private void Rollback()
    {
        if (openedVault is null) { Problem("Open a vault first."); return; }
        var target = build.Text.Trim();
        if (target.Length == 0) { Problem("Enter the target Steam build ID before rollback."); return; }
        if (Confirm("Restore the preceding vault state? This does not change game files or saves."))
            UpdateVault((v, r) => v.Rollback(target, r));
    }
    private void LabAction(bool recover)
    {
        var path = labPath.Text.Trim();
        if (path.Length == 0) { Problem("Choose an existing synthetic lab folder."); return; }
        if (recover && !Confirm($"Recover ONLY this synthetic lab?{Environment.NewLine}{path}{Environment.NewLine}No game installation recovery is supported.")) return;
        labResult.Clear();
        Run(recover ? "Recovering lab" : "Reading lab journal", () =>
        {
            var lab = DeploymentLab.Open(path);
            return recover ? lab.Recover() : lab.Status();
        }, r => labResult.Text =
            $"State: {r.State}{Environment.NewLine}Candidate: {r.CandidateVersion}{Environment.NewLine}Loader files: {r.LoaderFiles}{Environment.NewLine}Diagnostic files: {r.DiagnosticFiles}{Environment.NewLine}Original preserved: {r.OriginalPreserved}{Environment.NewLine}Runtime enabled: False{Environment.NewLine}Install authorized: False");
    }
}
