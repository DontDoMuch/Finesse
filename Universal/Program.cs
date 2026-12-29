using System;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

[assembly: AssemblyVersion(ReleaseVersion.File)]
[assembly: AssemblyFileVersion(ReleaseVersion.File)]
[assembly: AssemblyInformationalVersion(ReleaseVersion.Current)]
[assembly: AssemblyTitle("Finesse")]
[assembly: AssemblyProduct("Finesse")]

internal static class Program
{
    internal const string Title = "Finesse — AMD " + ReleaseVersion.Current;
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindow(string className, string title);
    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr window);
    [DllImport("user32.dll")]
    private static extern bool ShowWindowAsync(IntPtr window, int command);
    [DllImport("user32.dll")]
    private static extern bool IsIconic(IntPtr window);

    [STAThread]
    private static int Main(string[] args)
    {
#if FINESSE_LOCAL
        if (!LocalRelease.VerifyPublisher(typeof(Program).Assembly.Location))
        {
            if (args.Length == 0) MessageBox.Show(Strings.Get("signatureRequired"), Title, MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 13;
        }
#elif FINESSE_RELEASE
        if (AmdExtraction.WindowsSignatureStatus(typeof(Program).Assembly.Location) != 0)
        {
            if (args.Length == 0) MessageBox.Show(Strings.Get("signatureRequired"), Title, MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 13;
        }
#endif
        try
        {
            string executable = typeof(Program).Assembly.Location;
            if (args.Length == 0 && FinesseRuntime.LaunchDownload(executable)) return 0;
            FinesseRuntime.Initialize(executable, worker: args.Length != 0);
        }
        catch (Exception ex)
        {
            if (args.Length == 0)
                MessageBox.Show(ex.Message, Title, MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 13;
        }
#if FINESSE_INTERNAL
#if FINESSE_LOCAL
        if (args.Length == 1 && args[0] == "--repair-original-catalog")
        {
            try { return OriginalCatalog.Repair(); }
            catch (Exception ex) { Debug.WriteLine(ex); return 1; }
        }
#endif
        if (args.Length == 3 && args[0] == "--install-session")
            return InstallSession.Serve(args[1], args[2]);
        if (args.Length == 4 && args[0] == "--install-graphics-components")
        {
            try { return DeviceProbe.InstallGraphicsChildren(args[1], args[2], args[3]); }
            catch (Exception ex) { Debug.WriteLine(ex); return 13; }
        }
        if (args.Length == 7 && args[0] == "--restore-staged-backup")
            return DriverRestore.RunWorker(args[1], args[2], args[3], args[4], args[5], args[6]);
        if (args.Length == 5 && args[0] == "--restore-adrenalin-backup")
            return AdrenalinRollback.RunWorker(args[1], args[2], args[3], args[4]);
        if ((args.Length == 3 || args.Length == 4) && args[0] == "--install-adrenalin-preview")
        {
            try { return AdrenalinPreview.Install(args[1], args[2], args.Length == 4 ? args[3] : null); }
            catch (Exception ex) { Debug.WriteLine(ex); return 1; }
        }
        if (args.Length == 7 && args[0] == "--activate-approved-preview")
            return ActivationPreview.RunWorker(args[1], args[2], args[3], args[4], args[5], args[6]);
#if !FINESSE_RELEASE && !FINESSE_LOCAL
        if (args.Length == 5 && args[0] == "--clean-driver-store")
            return DriverStoreCleanup.RunWorker(args[1], args[2], args[3], args[4]);
#endif
#if !FINESSE_LOCAL
        if (args.Length == 5 && args[0] == "--stage-approved-preview")
        {
            try { return StagingPreview.Run(args[1], args[2], args[3], args[4]); }
            catch (Exception ex) { Debug.WriteLine(ex); return 1; }
        }
#endif
#endif
        if (args.Length != 0)
            return args.Length == 3 && args[0] == "--export-backup" ? DriverBackup.RunWorker(args[1], args[2]) : 87;
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        var security = new MutexSecurity();
        var authenticated = new SecurityIdentifier(WellKnownSidType.AuthenticatedUserSid, null);
        security.AddAccessRule(new MutexAccessRule(authenticated, MutexRights.FullControl, AccessControlType.Allow));
        bool first;
        Mutex gate;
        try { gate = new Mutex(true, @"Global\BYOF.Finesse.Session", out first, security); }
        catch (UnauthorizedAccessException) { ShowExisting(); return 0; }
        using (gate)
        {
            if (!first) { ShowExisting(); return 0; }
            try { Application.Run(new PreviewForm()); }
            finally { gate.ReleaseMutex(); }
        }
        return 0;
    }

    private static void ShowExisting()
    {
        IntPtr window = FindWindow(null, Title);
        if (window != IntPtr.Zero)
        {
            if (IsIconic(window)) ShowWindowAsync(window, 9);
            if (SetForegroundWindow(window)) return;
        }
        MessageBox.Show(Strings.Get("running"), Title, MessageBoxButtons.OK, MessageBoxIcon.Information);
    }
}

internal sealed class PreviewForm : Form
{
    private const string DiscordInvite = "https://discord.gg/PVsckVtQRu";
    private static readonly Color Background = Color.FromArgb(20, 17, 31);
    private static readonly Color PanelColor = Color.FromArgb(32, 26, 46);
    private static readonly Color TextColor = Color.FromArgb(246, 239, 255);
    private static readonly Color Accent = Color.FromArgb(195, 168, 248);
    private readonly Label device, support, driver, health, adrenalin, activity;
    private readonly Label choiceHeading, choiceDescription;
    private readonly ProgressBar backupProgress;
    private readonly PackageProgressBar packageProgress;
    private readonly Label packageTransfer;
    private readonly ComboBox backupList;
    private readonly Button install, verify, openDiscord;
#if FINESSE_INTERNAL
    private readonly Button backupCurrent, fixAdrenalin;
    private readonly InstallSession installSession = new InstallSession();
#endif
    private readonly Button withAdrenalin, driverOnly, cancelChoice;
    private readonly Button continueWithoutBackup;
    private readonly Button backToSummary;
    private readonly Button approveBackup, declineBackup, retryBackup;
    private readonly Button preparePackage;
    private readonly Button approveDependencies;
    private readonly Button restore, checkBackup;
    private readonly Button auditInstalledCatalogs, applyPreferences, displayModes, recordingDefaults;
    private readonly FlowLayoutPanel actions;
    private readonly Label checklistHeading;
    private readonly Label[] steps, restoreSteps;
    private readonly string[] restoreLabels;
    private readonly string optionsStep;
    private bool choosing;
    private DeviceSnapshot snapshot;
    private VerifiedAmdPackage acquiredPackage;
    private bool exportingBackup;
    private Func<DeviceSnapshot, Action<bool>, Task<string>> exportBackup =
        (expected, update) => Task.Run(() => DriverBackup.Export(expected, update));
    private Func<Action<AmdTransferPhase, long, long>, Task<VerifiedAmdPackage>> acquirePackage =
        update => Task.Run(() => AmdPackage.Acquire(update));
    private Func<VerifiedAmdPackage, Action<AmdExtractionPhase, int, int>, Task<string>> extractPackage =
        (path, update) => Task.Run(() => AmdExtraction.Extract(path, update));
    private Func<string, string, Action<int, int>, Task<string>> prepareCandidate =
        (path, profile, update) => Task.Run(() => AmdCandidate.Prepare(path, profile, update));
#if FINESSE_LOCAL
    private Func<string, string, Task<string>> extractProductionCatalog =
        (path, profile) => Task.Run(() => LocalRelease.Extract(path, profile));
#elif FINESSE_RELEASE
    private Func<string, string, Task<string>> extractProductionCatalog =
        (path, profile) => Task.Run(() => ProductionCatalog.Extract(path, profile));
#else
    private Func<string, string, Action<CatalogPhase, int, int>, Action<Inf2CatActivity, string>, Task<string>> generateCatalog =
        (path, profile, update, activity) => Task.Run(() => DriverCatalog.Generate(path, profile, update, activity));
    private Func<string, Action, Task<string>> signCatalog =
        (path, verify) => Task.Run(() => CatalogSigning.SignIsolatedCopy(path, verify));
#endif
    private Func<string, string, string, string, Action<int, int>, Task<CatalogPreflight>> checkCatalogs =
        (original, candidate, signed, profile, update) => Task.Run(() => CatalogPreflight.Check(original, candidate, signed, profile, update));
    private Func<DeviceSnapshot, Action<int, int>, Task<InstalledCatalogAudit>> auditCatalogs =
        (device, progress) => Task.Run(() => InstalledCatalogAudit.Check(device, progress));

    internal PreviewForm(bool refreshOnShow = true)
    {
#if FINESSE_INTERNAL
        exportBackup = (expected, update) => Task.Run(() => DriverBackup.Export(expected, update,
            backupOnly ? null : new Func<string, string, int>((inf, folder) =>
                installSession.Run(InstallSession.Step.Backup, inf, folder))));
        FormClosed += (sender, args) => installSession.Dispose();
#endif
        Text = Program.Title;
        AutoScaleMode = AutoScaleMode.Font;
        Font = new Font("Segoe UI", 12);
        BackColor = Background;
        ForeColor = TextColor;
        StartPosition = FormStartPosition.CenterScreen;
        MinimumSize = new Size(690, 480);
        var area = Screen.PrimaryScreen.WorkingArea;
        Size = new Size(Math.Min(1050, area.Width), Math.Min(740, area.Height));

        var root = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(18), ColumnCount = 1, RowCount = 3 };
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        Controls.Add(root);
        var header = Stack();
        header.Controls.Add(Line("Finesse", 25, true));
        header.Controls.Add(Line("AMD Adrenalin " + ReleaseVersion.Current + "  ·  " + Strings.Get("preview"), 12, false));
        root.Controls.Add(header, 0, 0);

        var columns = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1 };
        columns.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 34));
        columns.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 66));
        root.Controls.Add(columns, 0, 1);
        var checklist = Panel();
        var status = Panel();
        columns.Controls.Add(checklist, 0, 0);
        columns.Controls.Add(status, 1, 0);
        checklist.Controls.Add(checklistHeading = Section(Strings.Get("progress")));
        string[] labels = Strings.Get("steps").Split('|');
        labels[4] = Strings.Get("packageAcquire");
        labels = System.Linq.Enumerable.ToArray(System.Linq.Enumerable.Concat(
            System.Linq.Enumerable.Take(labels, 5), System.Linq.Enumerable.Concat(
                new[] { Strings.Get("extractOriginal"), Strings.Get("candidatePrepare"), Strings.Get("catalogGenerate"),
                    Strings.Get("catalogSignPreview"), Strings.Get("catalogPreflight") },
                System.Linq.Enumerable.Skip(labels, 5))));
        optionsStep = labels[2];
        steps = new Label[labels.Length];
        for (int i = 0; i < labels.Length; i++)
        {
            steps[i] = Line("○  " + labels[i], 13, false);
#if FINESSE_INTERNAL
#if FINESSE_RELEASE || FINESSE_LOCAL
            if (i != 7 && i != 8)
#endif
            checklist.Controls.Add(steps[i]);
#else
            if (i <= 6 || i == 9) checklist.Controls.Add(steps[i]);
            if (i == 9) steps[i].Text = "○  " + Strings.Get("verifyDriverPackage");
#endif
        }
        restoreLabels = Strings.Get("restoreSteps").Split('|');
        restoreSteps = new Label[restoreLabels.Length];
        for (int i = 0; i < restoreLabels.Length; i++)
            checklist.Controls.Add(restoreSteps[i] = Line("○  " + restoreLabels[i], 13, false));
        status.Controls.Add(Section(Strings.Get("device")));
        status.Controls.Add(device = Line("…", 17, true));
        status.Controls.Add(support = Line("", 12, false));
        status.Controls.Add(Section(Strings.Get("driver")));
        status.Controls.Add(driver = Line("…", 15, true));
        status.Controls.Add(Section(Strings.Get("health")));
        status.Controls.Add(health = Line("…", 13, false));
        status.Controls.Add(Section("Adrenalin"));
        status.Controls.Add(adrenalin = Line("…", 13, false));
        status.Controls.Add(activity = Line(Strings.Get("read"), 12, false));
        foreach (Control control in status.Controls)
            control.Margin = new Padding(0, 1, 0, 2);
        status.Controls.Add(choiceHeading = Line(Strings.Get("choice"), 20, true));
        status.Controls.Add(choiceDescription = Line(Strings.Get("description"), 13, false));
        status.Controls.Add(backupProgress = new ProgressBar {
            Style = ProgressBarStyle.Marquee, MarqueeAnimationSpeed = 30,
            Size = new Size(300, 14), Margin = new Padding(0, 12, 0, 8)
        });
        status.Controls.Add(packageProgress = new PackageProgressBar {
            Font = Font, Margin = new Padding(0, 12, 0, 8), TabStop = false
        });
        status.Controls.Add(packageTransfer = Line("", 12, false));
        packageTransfer.VisibleChanged += (sender, args) =>
        {
            if (!packageTransfer.Visible) packageTransfer.Text = "";
        };
        status.Controls.Add(backupList = new ComboBox {
            BackColor = PanelColor, ForeColor = TextColor, Font = Font,
            DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.Flat,
            Width = 420, MaxDropDownItems = 10, Margin = new Padding(0, 12, 0, 12)
        });
        status.SizeChanged += (sender, args) => backupList.Width = Math.Max(1, status.ClientSize.Width - 42);
        status.SizeChanged += (sender, args) => FitPackageProgress(status);

        actions = new FlowLayoutPanel {
            Dock = DockStyle.Fill, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Margin = new Padding(3, 8, 3, 0)
        };
        install = ActionButton(Strings.Get("install"), true);
        install.Enabled = false;
        verify = ActionButton(Strings.Get("verify"), false);
        openDiscord = ActionButton(Strings.Get("openDiscord"), false);
        withAdrenalin = ActionButton(Strings.Get("with"), true);
        driverOnly = ActionButton(Strings.Get("only"), false);
        cancelChoice = ActionButton(Strings.Get("cancel"), false);
        continueWithoutBackup = ActionButton(Strings.Get("backupContinue"), true);
        backToSummary = ActionButton(Strings.Get("back"), false);
        approveBackup = ActionButton(Strings.Get("backupApprove"), true);
        declineBackup = ActionButton(Strings.Get("backupDecline"), false);
        retryBackup = ActionButton(Strings.Get("backupRetry"), true);
        preparePackage = ActionButton(Strings.Get("packageAcquire"), true);
        approveDependencies = ActionButton(Strings.Get("dependenciesApprove"), true);
        restore = ActionButton(Strings.Get("restoreDriver"), false);
        checkBackup = ActionButton(Strings.Get("checkBackup"), true);
        auditInstalledCatalogs = ActionButton(Strings.Get("catalogAuditAction"), true);
        displayModes = ActionButton("Display resolutions", false);
        displayModes.Click += async (sender, args) => await DisplayProfileAsync();
        recordingDefaults = ActionButton("Recording defaults", false);
        recordingDefaults.Click += async (sender, args) => await RecordingDefaultsAsync();
        applyPreferences = ActionButton(Strings.Get("applyPreferences"), true);
        applyPreferences.Click += async (sender, args) => await ApplyPreferencesAsync();
        var buttons = new[] { install, verify, openDiscord, withAdrenalin, driverOnly, cancelChoice,
            continueWithoutBackup, backToSummary, approveBackup, declineBackup, retryBackup, preparePackage,
            approveDependencies, restore, checkBackup, auditInstalledCatalogs, applyPreferences, displayModes, recordingDefaults };
#if FINESSE_INTERNAL
        backupCurrent = ActionButton(Strings.Get("backupCurrentSetup"), false);
        backupCurrent.Enabled = false;
        backupCurrent.Click += (sender, args) =>
        {
            SetChoice(true);
            backupOnly = true;
            ShowChecklist("backupCurrentSetup", 2, 3);
            ReviewBackup();
        };
        fixAdrenalin = ActionButton(Strings.Get("fixAdrenalin"), false);
        fixAdrenalin.Click += async (sender, args) => await FixAdrenalinAsync();
        buttons = buttons.Concat(new[] { backupCurrent, fixAdrenalin }).ToArray();
#endif
        root.Controls.Add(actions, 0, 2);
        foreach (Button button in buttons)
            button.FontChanged += (sender, args) => FitActions(actions, buttons);
        FitActions(actions, buttons);

        install.Click += (sender, args) => SetChoice(true);
        withAdrenalin.Click += async (sender, args) =>
        {
#if FINESSE_INTERNAL
            if (snapshot != null)
            {
                await ReviewAdrenalinAsync(snapshot);
                return;
            }
#endif
            ReviewBackup();
#if !FINESSE_INTERNAL
            await Task.FromResult(0);
#endif
        };
        driverOnly.Click += async (sender, args) =>
        {
#if FINESSE_INTERNAL
            if (snapshot != null)
            {
                await ReviewAdrenalinAsync(snapshot, false);
                return;
            }
#endif
            ReviewBackup();
#if !FINESSE_INTERNAL
            await Task.FromResult(0);
#endif
        };
        cancelChoice.Click += (sender, args) => SetChoice(false);
        continueWithoutBackup.Click += (sender, args) => ShowWithoutBackup();
        backToSummary.Click += (sender, args) => SetChoice(false);
        approveBackup.Click += async (sender, args) => await ExportBackupAsync();
        retryBackup.Click += async (sender, args) => await ExportBackupAsync();
        declineBackup.Click += (sender, args) => ShowBackupRisk(Strings.Get("backupDeclined"));
        preparePackage.Click += (sender, args) => ShowDependencyConsent();
        approveDependencies.Click += async (sender, args) => await AcquirePackageAsync();
        restore.Click += async (sender, args) => await ShowBackupListAsync();
        checkBackup.Click += async (sender, args) => await CheckSelectedBackupAsync();
        auditInstalledCatalogs.Click += async (sender, args) => await AuditInstalledCatalogsAsync();
        backupList.SelectedIndexChanged += (sender, args) =>
        {
            var selected = backupList.SelectedItem as BackupReceipt;
            checkBackup.Enabled = selected != null;
            if (selected != null)
                choiceDescription.Text = BackupSelectionText + Environment.NewLine + Environment.NewLine + selected;
        };
        restore.Enabled = false;
        FormClosing += (sender, args) =>
        {
            if (exportingBackup && args.CloseReason == CloseReason.UserClosing) args.Cancel = true;
        };
        FormClosed += (sender, args) => ReleasePackage();
        verify.Click += async (sender, args) =>
        {
            await RefreshAsync();
#if FINESSE_INTERNAL
            if (!IsDisposed && snapshot != null) await ReviewStagedActivationAsync(snapshot);
#endif
        };
        openDiscord.Click += (sender, args) =>
        {
            try
            {
                var browser = Process.Start(new ProcessStartInfo(DiscordInvite) { UseShellExecute = true });
                if (browser != null) browser.Dispose();
            }
            catch (System.ComponentModel.Win32Exception)
            {
                activity.Text = DiscordInvite;
                if (MessageBox.Show(this, String.Format(Strings.Get("discordBrowserFailed"), DiscordInvite),
                    Program.Title, MessageBoxButtons.YesNo, MessageBoxIcon.Information) == DialogResult.Yes)
                {
                    try { Clipboard.SetText(DiscordInvite); }
                    catch (ExternalException) { MessageBox.Show(this, DiscordInvite, Program.Title); }
                }
            }
        };
        SetChoice(false);
        Shown += async (sender, args) =>
        {
            FitActions(actions, buttons);
            if (refreshOnShow) await RefreshAsync();
#if FINESSE_INTERNAL && FINESSE_LOCAL
            if (refreshOnShow && !IsDisposed && snapshot != null && HandheldModes.Pending(snapshot))
                await ResumeDisplayAsync(snapshot);
#endif
        };
    }

#if FINESSE_INTERNAL
    private bool stageDriver, prepareSoftware, backupOnly;
    internal sealed class InstallReview
    {
        internal DeviceSnapshot Device;
        internal bool RestartDriver, RestartSoftware, SuggestRestart;
        internal string ProfileRecovery;
    }

    private Func<bool, Task<InstallReview>> readInstallReview = includeSoftware => Task.Run(() =>
    {
        var current = DeviceProbe.ReadForReview();
        var plan = ActivationPreview.Find(current);
        bool pending = plan != null ? plan.RestartPending() : DeviceProbe.ComponentRestartPending();
        if (!pending && DeviceProfile.IsNative(current.Profile) && DeviceRules.DriverMatches(current.Driver) && plan == null)
            throw new InvalidOperationException(Strings.Get("catalogPreflightFailed") + " (AMD u0206916.inf / u0206916.cat)");
        return new InstallReview {
            Device = current, RestartDriver = pending,
            SuggestRestart = !pending && plan != null && plan.SuggestComponentRestart(current),
            ProfileRecovery = includeSoftware && current.AdrenalinVerified ? AdrenalinRollback.PendingProfiles() : null,
            RestartSoftware = includeSoftware && !pending && AdrenalinPreview.RestartPending()
        };
    });

    private Func<bool> extrasReady=GoMetrics.Current;
    private static bool NeedsSoftwareReview(DeviceSnapshot d)
    {
        return !d.AdrenalinVerified || d.SupportedHandheld;
    }

    private async Task UpdateExistingAsync(DeviceSnapshot device)
    {
        exportingBackup=true;
        SetActions();
        choiceHeading.Text="Checking existing installation";
        choiceDescription.Text="Verifying Ryzen Master SDK and AMD Streaming Audio.";
        try
        {
            int code = await Task.Run(() => {
                using(var session=new InstallSession())
                    return session.Run(InstallSession.Step.UpdateExisting,device.PublishedInf,device.InstanceId);
            });
            if(IsDisposed)return;
            if(code==3010){ ShowSoftwareRestart(); return; }
            if(code==AdrenalinPreview.DriverRestart){ ShowActivationRestart(); return; }
            if(code!=0)throw new InvalidOperationException("Component check or installation failed. Code "+code);
            choiceHeading.Text="Components verified";
            choiceDescription.Text="Ryzen Master SDK and AMD Streaming Audio verified. Restart Windows to refresh CPU metrics. Display and recording preferences were preserved.";
            SetActions(auditInstalledCatalogs,backToSummary);
        }
        catch(Exception ex)
        {
            if(IsDisposed)return;
            choiceHeading.Text="Update stopped";
            choiceDescription.Text=ex.Message+" Check installed AMD components before retrying.";
            SetActions(backToSummary);
        }
        finally { exportingBackup=false; }
    }

    private async Task ReviewAdrenalinAsync(DeviceSnapshot device, bool includeSoftware = true)
    {
        exportingBackup = true;
        choiceHeading.Text = includeSoftware ? Strings.Get("checkMedia") : Strings.Get("checkCurrent");
        choiceDescription.Text = "";
        SetActions();
        try
        {
            var review = await readInstallReview(includeSoftware);
            if (IsDisposed) return;
            var current = review.Device;
            if (!current.WindowsSupported || current.Matches != 1 || current.InstanceId != device.InstanceId)
                throw new InvalidOperationException("The selected device changed. Return to the summary and verify it again.");
            snapshot = device = current;
            InstallNeed need = DeviceRules.Needed(current, includeSoftware);
            stageDriver = need == InstallNeed.Driver || need == InstallNeed.Both;
            prepareSoftware = includeSoftware && (need == InstallNeed.Software || need == InstallNeed.Both);
            if (review.RestartDriver)
            {
                ShowActivationRestart();
                return;
            }
            if (includeSoftware && review.RestartSoftware)
            {
                ShowSoftwareRestart();
                return;
            }
            if (need == InstallNeed.Unverified)
            {
                installSession.Dispose();
                choiceHeading.Text = Strings.Get("msiUnknown");
                choiceDescription.Text = Strings.Get("msiUnreadable") + Environment.NewLine + current.MsiIssue;
                SetActions(backToSummary);
                return;
            }
            if (!stageDriver && current.InvalidComponents.Length > 0)
            {
                ShowInvalidComponents(current, review.SuggestRestart);
                return;
            }
            if (!stageDriver && current.RepairComponents.Length > 0)
            {
                var plan = await Task.Run(() => ActivationPreview.Find(current));
                if (IsDisposed) return;
                if (plan == null || !plan.IsActive(current))
                    throw new InvalidOperationException("The AMD graphics components need matching drivers. The active Finesse package could not be verified.");
                ShowComponents(current, plan, includeSoftware);
                return;
            }
            if (stageDriver) ShowChecklist("progress", prepareSoftware ? steps.Length : 11, 12);
            else if (prepareSoftware) ShowChecklist("softwareProgress", 2, 11);
            else ShowChecklist("deviceChecks", 2);
            if (!includeSoftware)
            {
                if (stageDriver) ReviewBackup();
                else
                {
                    choiceHeading.Text = Strings.Get("driverPresent");
                    choiceDescription.Text = Strings.Get("activeOK") + " " + String.Format(Strings.Get("code"), 0);
                    SetActions(auditInstalledCatalogs, backToSummary);
                }
                return;
            }
            bool replaceSettings = false;
            bool resumeSettings = false;
            if (prepareSoftware)
            {
                var conflict = await Task.Run(() => AdrenalinPreview.FindConflict());
                if (IsDisposed) return;
                if (conflict != null && !conflict.KnownSettings)
                {
                    ShowAdrenalinConflict(conflict);
                    return;
                }
                replaceSettings = conflict != null;
                resumeSettings = !replaceSettings && await Task.Run(() => AdrenalinRollback.UpgradeNeedsResume());
                if (replaceSettings && !await Task.Run(() => AdrenalinRollback.UpgradeMediaAvailable()))
                {
                    if (!IsDisposed) ShowUpgradeMediaConsent(device);
                    return;
                }
                if (IsDisposed) return;
            }
            if (need == InstallNeed.Driver)
            {
                choiceHeading.Text = Strings.Get("softwareAlready");
                choiceDescription.Text = current.NeedsProfileUpdate
                    ? Strings.Get("olderProfile")
                    : String.Format(Strings.Get("driverChange"),
                    device.Driver ?? Strings.Get("unknown"), DeviceRules.Target);
                var continueDriver = ActionButton(Strings.Get("only"), true);
                continueDriver.Click += (sender, args) =>
                {
                    ReviewBackup();
                };
                SetActions(continueDriver, backToSummary);
                FitActions(actions, new[] { continueDriver, backToSummary });
                return;
            }
            if (need == InstallNeed.Both)
            {
                ReviewBackup();
                return;
            }
            if (need == InstallNeed.None)
            {
                installSession.Dispose();
                if (review.ProfileRecovery != null)
                {
                    OfferProfiles(review.ProfileRecovery);
                    return;
                }
                choiceHeading.Text = Strings.Get("softwareAlready");
                choiceDescription.Text = Strings.Get("appsPresent");
                if(device.SupportedHandheld)
                {
                    bool ready=await Task.Run(extrasReady);
                    if(IsDisposed)return;
                    if(!ready)
                    {
                        choiceDescription.Text+=" Close AMD Software and stop noise suppression. Update checks Ryzen Master SDK and AMD Streaming Audio and installs missing or supported older components. Your display driver and preferences stay in place.";
                        var update=ActionButton("Update existing installation",true);
                        update.Click+=async (sender,args)=>await UpdateExistingAsync(device);
                        SetActions(update,auditInstalledCatalogs,backToSummary);
                        FitActions(actions,new[]{update,auditInstalledCatalogs,backToSummary});
                        return;
                    }
                    choiceDescription.Text+=" Ryzen Master SDK and AMD Streaming Audio verified.";
                }
                SetActions(auditInstalledCatalogs, backToSummary);
                return;
            }
            if (DeviceProbe.HasComponent(0) && DeviceProbe.HasComponent(1) && DeviceProbe.HasComponent(InstallManager.Index))
            {
                choiceHeading.Text = Strings.Get("repairNeeded");
                choiceDescription.Text = Strings.Get("repairReason");
                SetActions(backToSummary);
                return;
            }
            if (!await Task.Run(() => AdrenalinPreview.Available()))
            {
                ShowChecklist("softwareProgress", 2, 4, 5, 11);
                ShowDependencyConsent();
                return;
            }
            choiceHeading.Text = replaceSettings ? Strings.Get("replaceAsk") :
                resumeSettings ? Strings.Get("continueUpgrade") : Strings.Get("installAsk");
            choiceDescription.Text = replaceSettings
                ? Strings.Get("replaceDetails")
                : resumeSettings ? Strings.Get("continueDetails")
                : Strings.Get("installDetails");
            if(device.SupportedHandheld) choiceDescription.Text+=" Includes Ryzen Master SDK and AMD Streaming Audio.";
            var confirm = ActionButton(replaceSettings ? Strings.Get("replaceAction") : Strings.Get("installSoftware"), true);
            confirm.Click += async (sender, args) => await InstallAdrenalinAsync(device, replaceSettings || resumeSettings);
            SetActions(confirm, backToSummary);
            FitActions(actions, new[] { confirm, backToSummary });
        }
        catch (Exception ex)
        {
            installSession.Dispose();
            choiceHeading.Text = includeSoftware ? Strings.Get("mediaFailed") : Strings.Get("currentFailed");
            choiceDescription.Text = ex.Message;
            SetActions(backToSummary);
        }
        finally { exportingBackup = false; }
    }

    private void ShowUpgradeMediaConsent(DeviceSnapshot device)
    {
        choiceHeading.Text = Strings.Get("prepareRecovery");
        choiceDescription.Text = Strings.Get("downloadRecovery");
        var prepare = ActionButton(Strings.Get("prepareFiles"), true);
        prepare.Click += async (sender, args) =>
        {
            exportingBackup = true;
            packageProgress.Visible = packageProgress.Indeterminate = true;
            SetActions();
            try
            {
                var progress = new Progress<string>(status =>
                {
                    if (!IsDisposed && exportingBackup) choiceDescription.Text = status;
                });
                await Task.Run(() => AdrenalinRollback.PrepareUpgradeMedia(((IProgress<string>)progress).Report));
            }
            catch (Exception ex)
            {
                if (!IsDisposed)
                {
                    choiceHeading.Text = Strings.Get("recoveryFailed");
                    choiceDescription.Text = ex.Message;
                    SetUpgradeReviewActions(prepare);
                }
                return;
            }
            finally
            {
                exportingBackup = false;
                if (!IsDisposed) packageProgress.Visible = false;
            }
            if (!IsDisposed) await ReviewAdrenalinAsync(device);
        };
        SetUpgradeReviewActions(prepare);
    }

    private void ShowAdrenalinConflict(AdrenalinPreview.Conflict conflict)
    {
        choiceHeading.Text = String.Format(Strings.Get("blockedBy"), conflict.Component);
        choiceDescription.Text = Strings.Get("installedVersion") + " " + (conflict.Version ?? Strings.Get("unknown")) + ". " +
            (conflict.KnownSettings
                ? Strings.Get("reviewReplacement")
                : Strings.Get("conflictHelp"));
        if (!conflict.KnownSettings)
            choiceDescription.Text += Environment.NewLine + "MSI " + conflict.Product;
        SetUpgradeReviewActions();
    }

    private void SetUpgradeReviewActions(params Button[] available)
    {
        if (stageDriver)
        {
            var continueDriver = ActionButton(Strings.Get("only"), true);
            continueDriver.Click += (sender, args) =>
            {
                prepareSoftware = false;
                ReviewBackup();
            };
            available = available.Concat(new[] { continueDriver }).ToArray();
        }
        available = available.Concat(new[] { backToSummary }).ToArray();
        SetActions(available);
        FitActions(actions, available);
    }

    private bool ConfirmProfileRetry()
    {
        return !IsDisposed && (bool)Invoke(new Func<bool>(() => !IsDisposed &&
            MessageBox.Show(this, Strings.Get("retryProfiles"), "Finesse", MessageBoxButtons.RetryCancel,
                MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) == DialogResult.Retry));
    }

    private void ShowDashboardTimeout(bool upgrade)
    {
        // Only entered after successful MSI verification. Do not rerun the installer or clear recovery.
        choiceHeading.Text = Strings.Get("windowFailed");
        choiceDescription.Text = upgrade
            ? String.Format(Strings.Get("dashboardResume"), Strings.Get("verify"), Strings.Get("restoreProfiles"))
            : Strings.Get("dashboardRestored");
        OfferRestart();
    }

    private void OfferProfiles(string recovery)
    {
        choiceHeading.Text = Strings.Get("restoreProfiles");
        choiceDescription.Text = Strings.Get("resumeProfiles");
        var restoreButton = ActionButton(Strings.Get("restoreProfiles"), true);
        restoreButton.Click += async (sender, args) =>
        {
            exportingBackup = true;
            SetActions();
            try
            {
                await FinishProfilesAsync(recovery);
                if (!IsDisposed) {
                    choiceHeading.Text = Strings.Get("softwareDone");
                    choiceDescription.Text = Strings.Get("matchSoftware");
                    await RefreshAsync();
                }
            }
            catch (AdrenalinRollback.DashboardTimeoutException)
            {
                // On a manual retry, avoid sending the user through repeated restarts.
                if (!IsDisposed)
                {
                    choiceHeading.Text = Strings.Get("windowFailed");
                    choiceDescription.Text = Strings.Get("windowCheck") + " " + Strings.Get("recoveryKept");
                }
            }
            catch (Exception ex)
            {
                if (!IsDisposed) choiceDescription.Text = ex.Message;
            }
            finally
            {
                exportingBackup = false;
                if (!IsDisposed) SetActions(backToSummary);
            }
        };
        var review = ActionButton(Strings.Get("reviewMissing"), false);
        review.Click += async (sender, args) =>
        {
            exportingBackup = true;
            SetActions();
            try
            {
                string omitted = await Task.Run(() => AdrenalinRollback.ReviewOmission(recovery));
                if (IsDisposed) return;
                if (String.IsNullOrEmpty(omitted))
                {
                    choiceDescription.Text = Strings.Get("cannotSkip");
                    return;
                }
                if (MessageBox.Show(this, String.Format(Strings.Get("confirmMissing"), omitted), Program.Title,
                    MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
                    return;
                await Task.Run(() => AdrenalinRollback.KeepReviewedProfiles(recovery, omitted));
                if (IsDisposed) return;
                choiceHeading.Text = Strings.Get("keptCurrent");
                choiceDescription.Text = Strings.Get("partialRestore");
            }
            catch (Exception ex)
            {
                Debug.WriteLine(ex);
                if (!IsDisposed) choiceDescription.Text = Strings.Get("cannotSkip");
            }
            finally
            {
                exportingBackup = false;
                if (!IsDisposed) SetActions(backToSummary);
            }
        };
        SetActions(restoreButton, review, backToSummary);
        FitActions(actions, new[] { restoreButton, review, backToSummary });
    }

    private Task FinishProfilesAsync(string recovery)
    {
        choiceDescription.Text = Strings.Get("checkingProfiles");
        return Task.Run(() => AdrenalinRollback.FinishProfiles(recovery, message => Trace.WriteLine(message), ConfirmProfileRetry));
    }

    private async Task InstallAdrenalinAsync(DeviceSnapshot device, bool replaceSettings)
    {
        exportingBackup = true;
        choiceHeading.Text = Strings.Get("installWorking");
        steps[11].Text = "●  " + Strings.Get("steps").Split('|')[6];
        choiceDescription.Text = replaceSettings ? Strings.Get("verifyRecovery") :
            Strings.Get("waitMsi");
        packageProgress.Visible = packageProgress.Indeterminate = true;
        SetActions();
        try
        {
            string recovery = replaceSettings ? await Task.Run(() => AdrenalinRollback.CaptureUpgradeRecovery()) : null;
            if (IsDisposed) return;
            if (replaceSettings) choiceDescription.Text = Strings.Get("waitMsi");
            int code = await Task.Run(() =>
            {
                return installSession.Run(InstallSession.Step.Software, recovery == null
                    ? new[] { device.PublishedInf, device.InstanceId }
                    : new[] { device.PublishedInf, device.InstanceId, recovery });
            });
            if (IsDisposed) return;
            if (code == MsiReadException.ExitCode)
            {
                choiceHeading.Text = Strings.Get("msiUnknown");
                choiceDescription.Text = Strings.Get("msiUnreadable");
                SetActions(backToSummary);
                return;
            }
            if (code == 0)
            {
                string pending = await Task.Run(() => AdrenalinRollback.PendingProfiles());
                if (IsDisposed) return;
                if (pending != null && pending != recovery)
                {
                    await RefreshAsync();
                    if (!IsDisposed) OfferProfiles(pending);
                    return;
                }
                if (recovery != null) await FinishProfilesAsync(recovery);
                if (IsDisposed) return;
            }
            steps[11].Text = (code == 0 ? "✓  " : code == 3010 ? "●  " : "!  ") + Strings.Get("steps").Split('|')[6];
            if (code == AdrenalinPreview.DriverRestart) { ShowActivationRestart(); return; }
            if (code == GoMetrics.Failed)
            {
                choiceHeading.Text="Additional components need attention";
                choiceDescription.Text="Check Ryzen Master SDK and AMD Streaming Audio. Reopen the installation review to retry.";
                SetActions(backToSummary);
                return;
            }
            if (code == AdrenalinPreview.ComponentConflict)
            {
                var conflict = await Task.Run(() => AdrenalinPreview.FindConflict());
                if (IsDisposed) return;
                if (conflict != null)
                {
                    ShowAdrenalinConflict(conflict);
                    return;
                }
                choiceHeading.Text = Strings.Get("registrationChanged");
                choiceDescription.Text = Strings.Get("reviewAgain");
                SetActions(backToSummary);
                return;
            }
            if (code == 3010) { ShowSoftwareRestart(); return; }
            choiceHeading.Text = code == 0 ? Strings.Get("softwareDone") : Strings.Get("softwareFailed");
            choiceDescription.Text = code == 0 ? Strings.Get("matchSoftware") :
                code == 1618 ? Strings.Get("msiBusy") :
                code == 1603 ? Strings.Get("msiFatal") + @" · Downloads\Finesse\Reports" :
                "Windows Installer " + code + @" · Downloads\Finesse\Reports";
            if (code == 0) await RefreshAsync();
        }
        catch (AdrenalinRollback.DashboardTimeoutException)
        {
            if (IsDisposed) return;
            steps[11].Text = "?  " + Strings.Get("steps").Split('|')[6];
            ShowDashboardTimeout(true);
        }
        catch (Exception ex)
        {
            steps[11].Text = "!  " + Strings.Get("steps").Split('|')[6];
            choiceHeading.Text = Strings.Get("softwareStopped");
            choiceDescription.Text = ex.Message;
        }
        finally
        {
            installSession.Dispose();
            exportingBackup = false;
            if (!IsDisposed)
            {
                packageProgress.Visible = false;
                if (actions.Controls.Count == 0) SetActions(backToSummary);
            }
        }
    }

    private void ShowInvalidComponents(DeviceSnapshot device, bool suggestRestart)
    {
        installSession.Dispose();
        if (!choosing) SetChoice(true);
        ShowChecklist("activationProgress", 2, 10);
        steps[10].Text = "!  " + Strings.Get("steps").Split('|')[5];
        choiceHeading.Text = Strings.Get("componentsFailed");
        string details = device.ComponentDetails ?? String.Join(", ", device.InvalidComponents);
        if (suggestRestart)
        {
            choiceDescription.Text = details + Environment.NewLine + Strings.Get("restartDriverHelp");
            OfferRestart();
        }
        else
        {
            choiceDescription.Text = String.Format(Strings.Get("componentsRetry"), details);
            SetActions(backToSummary);
        }
    }

    private void ShowComponents(DeviceSnapshot device, ActivationPreview plan, bool includeSoftware)
    {
        if (!choosing) SetChoice(true);
        ShowChecklist("activationProgress", 2, 10);
        steps[10].Text = "●  " + Strings.Get("steps").Split('|')[5];
        choiceHeading.Text = Strings.Get("componentsFinish");
        choiceDescription.Text = String.Format(Strings.Get("componentsExplain"), String.Join(", ", device.RepairComponents));
        var installComponents = ActionButton(Strings.Get("componentsInstall"), true);
        SetActions(installComponents, backToSummary);
        FitActions(actions, new[] { installComponents, backToSummary });
        installComponents.Click += async (sender, args) =>
        {
            exportingBackup = true;
            SetActions();
            choiceHeading.Text = Strings.Get("componentsWorking");
            choiceDescription.Text = Strings.Get("componentsChecking");
            packageProgress.Visible = packageProgress.Indeterminate = true;
            bool resume = false;
            try
            {
                int code = await Task.Run(() =>
                {
                    return installSession.Run(InstallSession.Step.Components, plan.PublishedInf,
                        plan.CatalogHash, String.Join(",", device.RepairComponents));
                });
                if (IsDisposed) return;
                if (code == 3010) { ShowActivationRestart(); return; }
                await RefreshAsync();
                if (IsDisposed) return;
                if (code != 0 || snapshot == null || !plan.IsActive(snapshot) || !snapshot.ComponentsReady)
                    throw new System.IO.IOException("Choose Verify installation to retry. See Downloads\\Finesse\\Reports for details.");
                steps[10].Text = "✓  " + Strings.Get("steps").Split('|')[5];
                choiceHeading.Text = Strings.Get("componentsVerified");
                choiceDescription.Text = String.Format(Strings.Get("componentsActive"), String.Join(", ", device.RepairComponents));
                resume = includeSoftware && NeedsSoftwareReview(snapshot);
            }
            catch (Exception ex)
            {
                if (IsDisposed) return;
                steps[10].Text = "!  " + Strings.Get("steps").Split('|')[5];
                choiceHeading.Text = Strings.Get("componentsStopped");
                choiceDescription.Text = ex.Message;
            }
            finally
            {
                exportingBackup = false;
                if (!IsDisposed) { packageProgress.Visible = false; if (actions.Controls.Count == 0) SetActions(backToSummary); }
            }
            if (resume && !IsDisposed) await ReviewAdrenalinAsync(snapshot);
            else installSession.Dispose();
        };
    }

    private async Task StageApprovedDriverAsync(string original, string candidate, string signed)
    {
        choiceHeading.Text = Strings.Get("checkStage");
        choiceDescription.Text = Strings.Get("checkCurrent");
        packageProgress.Indeterminate = true;
        var device = await Task.Run(() => DeviceProbe.Read());
        if (device.Backup == BackupStatus.BasicDisplay && !device.CanUseBasicDisplay)
            throw new InvalidOperationException(Strings.Get("oemBaselineRequired"));
        var existing = await Task.Run(() => ActivationPreview.Find(device));
        if (IsDisposed) return;
        if (existing != null)
        {
            choiceHeading.Text = existing.IsActive(device) ? Strings.Get("activeAlready") : Strings.Get("stageDone");
            choiceDescription.Text = Strings.Get("stageHint");
            return;
        }
        if (!device.WindowsSupported || device.Matches != 1 || device.ProblemCode != 0 ||
            snapshot == null || snapshot.InstanceId != device.InstanceId)
            throw new InvalidOperationException("The supported graphics device could not be confirmed.");

        choiceHeading.Text = Strings.Get("stageWork");
        choiceDescription.Text = Strings.Get("stageStore");
        await Task.Run(() =>
        {
            string hash = DriverBackup.Hash(signed);
            int code = installSession.Run(InstallSession.Step.Stage, original, candidate, signed, hash);
            if (code != 0)
                throw new System.IO.IOException("Windows staging did not complete (0x" + code.ToString("X8") + ").");
        });
        var plan = await Task.Run(() => ActivationPreview.Find(DeviceProbe.Read()));
        if (IsDisposed) return;
#if FINESSE_LOCAL
        if (plan == null || !LocalRelease.MatchesStage(plan))
#else
        if (plan == null || plan.CatalogHash != DriverBackup.Hash(signed))
#endif
            throw new System.IO.IOException("Windows did not publish the exact candidate catalog. See the staging receipt.");
        choiceHeading.Text = Strings.Get("stageDone");
        choiceDescription.Text = Strings.Get("stageHint");
    }

    private async Task ReviewStagedActivationAsync(DeviceSnapshot device, bool includeSoftware = false)
    {
        if (device.Backup == BackupStatus.BasicDisplay && !device.CanUseBasicDisplay)
        {
            activity.Text = Strings.Get("oemBaselineRequired");
            return;
        }
        verify.Enabled = false;
        activity.Text = Strings.Get("stageReview");
        try
        {
            var plan = await Task.Run(() => ActivationPreview.Find(device, verifyPrevious: true));
            if (IsDisposed) return;
            bool driverRestart = await Task.Run(() => plan != null ? plan.RestartPending() : DeviceProbe.ComponentRestartPending());
            if (IsDisposed) return;
            if (driverRestart)
            {
                if (!choosing) SetChoice(true);
                ShowActivationRestart();
                return;
            }
            bool softwareRestart = await Task.Run(() => AdrenalinPreview.RestartPending());
            if (IsDisposed) return;
            if (softwareRestart)
            {
                if (!choosing) SetChoice(true);
                ShowSoftwareRestart();
                return;
            }
            if (plan == null)
            {
                installSession.Dispose();
                activity.Text = Strings.Get("noStageRecord");
                return;
            }
            if (plan.IsActive(device))
            {
                bool requestedSoftware = false;
                string verified = await Task.Run(() => plan.VerifyRestart(device, out requestedSoftware));
                if (IsDisposed) return;
                activity.Text = verified == null
                    ? Strings.Get("activeOK") + " " + String.Format(Strings.Get("code"), 0)
                    : Strings.Get("afterBootOK") + " " + String.Format(Strings.Get("code"), 0);
                ShowChecklist("activationProgress", 2, 10, 12);
                steps[10].Text = "✓  " + Strings.Get("steps").Split('|')[5];
                steps[12].Text = (verified == null ? "○  " : "✓  ") + Strings.Get("steps").Split('|')[7];
                if (device.InvalidComponents.Length > 0)
                {
                    bool suggest = await Task.Run(() => plan.SuggestComponentRestart(device));
                    if (!IsDisposed) ShowInvalidComponents(device, suggest);
                }
                else if (device.RepairComponents.Length > 0)
                {
                    ShowComponents(device, plan, includeSoftware || requestedSoftware);
                }
                else if (device.AdrenalinVerified && AdrenalinRollback.PendingProfiles() != null)
                {
                    installSession.Dispose();
                    SetChoice(true);
                    await ReviewAdrenalinAsync(device);
                }
                else if (NeedsSoftwareReview(device) && (includeSoftware || requestedSoftware))
                {
                    SetChoice(true);
                    await ReviewAdrenalinAsync(device);
                }
#if !FINESSE_RELEASE && !FINESSE_LOCAL
                else if (device.AdrenalinVerified)
                {
                    var inactive = await Task.Run(() => DriverStoreCleanup.Inspect(device, plan));
                    if (!IsDisposed && inactive.Length > 0) ShowDriverStoreCleanup(plan, inactive);
                }
#endif
                return;
            }

            if (!choosing) SetChoice(true);
            ShowChecklist("activationProgress", 2, 10, 12);
            choiceHeading.Text = Strings.Get("activateQuestion");
            choiceDescription.Text = String.Format(
                Strings.Get("activateDetails"),
                plan.BeforeVersion, plan.BeforeInf, DeviceRules.Target, plan.PublishedInf);
#if FINESSE_LOCAL
            if (!DeviceProfile.IsNative(plan.Profile)) choiceDescription.Text += "\n" + Strings.Get("registrationNotice");
#endif
            if (device.NeedsProfileUpdate) choiceDescription.Text += "\n\n" + Strings.Get("applyUpdate");
            if (includeSoftware) choiceDescription.Text += "\n\n" + Strings.Get("offerSoftware");
            var activate = ActionButton(Strings.Get("activateButton"), true);
            SetActions(activate, backToSummary);
            FitActions(actions, new[] { activate, backToSummary });
            activate.Click += async (sender, args) =>
            {
                exportingBackup = true;
                choiceHeading.Text = Strings.Get("activateWorking");
                steps[10].Text = "●  " + Strings.Get("steps").Split('|')[5];
                choiceDescription.Text = Strings.Get("activateWaiting");
                SetActions();
                packageProgress.Indeterminate = true;
                packageProgress.Visible = true;
                bool reviewSoftware = false;
                try
                {
                    bool restart = await Task.Run(() => plan.Activate(installSession, includeSoftware));
                    if (IsDisposed) return;
                    if (restart)
                    {
                        ShowActivationRestart();
                        return;
                    }
                    // Decide once from the settled snapshot displayed in the summary.
                    await RefreshAsync();
                    if (IsDisposed) return;
                    var active = snapshot;
                    if (active == null || active.InstanceId != plan.Instance)
                        throw new System.IO.IOException(Strings.Get("receiptError"));
                    bool needsRestart = await Task.Run(() => plan.RestartPending());
                    if (IsDisposed) return;
                    bool bound = plan.IsActive(active);
                    steps[10].Text = (bound && !needsRestart ? "✓  " : "●  ") + Strings.Get("steps").Split('|')[5];
                    reviewSoftware = bound && !needsRestart &&
                        (!active.ComponentsReady || (includeSoftware && NeedsSoftwareReview(active)));
                    if (needsRestart) ShowActivationRestart();
                    else if (!bound) throw new System.IO.IOException(Strings.Get("receiptError"));
                    else if (active.ComponentsReady)
                    {
                        choiceHeading.Text = Strings.Get("activateVerified");
                        choiceDescription.Text = Strings.Get("activeOK") + " " + String.Format(Strings.Get("code"), 0);
                    }
                }
                catch (Exception ex)
                {
                    if (IsDisposed) return;
                    var windowsError = ex as System.ComponentModel.Win32Exception;
                    bool cancelled = windowsError != null && windowsError.NativeErrorCode == 1223;
                    choiceHeading.Text = cancelled ? Strings.Get("activationCancel") : Strings.Get("activationFail");
                    choiceDescription.Text = cancelled ? Strings.Get("stageHint") : ex.Message;
                }
                finally
                {
                    exportingBackup = false;
                    if (!IsDisposed)
                    {
                        packageProgress.Visible = false;
                        if (actions.Controls.Count == 0) SetActions(backToSummary);
                    }
                }
                if (reviewSoftware && !IsDisposed && snapshot != null) await ReviewAdrenalinAsync(snapshot, includeSoftware);
                else installSession.Dispose();
            };
        }
        catch (Exception ex)
        {
            installSession.Dispose();
            if (!IsDisposed) activity.Text = Strings.Get("receiptError") + " " + ex.Message;
        }
        finally
        {
            if (!IsDisposed)
            {
                if (activity.Text == Strings.Get("stageReview")) activity.Text = "";
                verify.Enabled = true;
            }
        }
    }

#if !FINESSE_RELEASE && !FINESSE_LOCAL
    private void ShowDriverStoreCleanup(ActivationPreview plan, DriverStoreCleanup.Candidate[] inactive)
    {
        if (!choosing) SetChoice(true);
        ShowChecklist("activationProgress", 2, 10, 12);
        steps[10].Text = "✓  " + Strings.Get("steps").Split('|')[5];
        choiceHeading.Text = "Remove unused Finesse driver packages?";
        choiceDescription.Text = "Active driver to keep: " + plan.PublishedInf + ".\n\n" +
            "Unused Finesse packages: " + String.Join(", ", inactive.Select(item => item.PublishedInf)) + ".\n" +
            "Windows will remove the listed packages only if they are unused. Your verified backups stay in Downloads\\Finesse.";
        var clean = ActionButton("Remove unused Finesse packages", true);
        clean.Click += async (sender, args) =>
        {
            exportingBackup = true;
            SetActions();
            choiceHeading.Text = "Cleaning the Windows Driver Store";
            choiceDescription.Text = "Waiting for administrator approval and Windows Driver Store verification.";
            packageProgress.Visible = packageProgress.Indeterminate = true;
            string attempt = Guid.NewGuid().ToString("N");
            try
            {
                string approved = String.Join(",", inactive.Select(item => item.Approval));
                int result = await Task.Run(() =>
                {
                    using (var worker = FinesseRuntime.StartElevatedWorker(
                        "--clean-driver-store " + attempt + " " + plan.PublishedInf + " " + plan.CatalogHash + " " + approved))
                    {
                        if (worker == null) throw new InvalidOperationException("The Driver Store worker did not start.");
                        worker.WaitForExit();
                        return worker.ExitCode;
                    }
                });
                if (IsDisposed) return;
                choiceHeading.Text = result == 0 ? "Driver Store cleanup verified" : "Driver Store cleanup did not complete";
                string report = DriverStoreCleanup.Report(attempt);
                choiceDescription.Text = result == 0
                    ? plan.PublishedInf + " is active and healthy. The selected unused Finesse packages were removed.\n\n" + report
                    : System.IO.File.Exists(report) ? "Windows did not remove every selected package.\n\n" + report
                    : "The selected packages could not be reverified. Return to the summary and choose Verify installation again.";
            }
            catch (Exception ex)
            {
                if (IsDisposed) return;
                choiceHeading.Text = "Driver Store cleanup stopped";
                choiceDescription.Text = ex.Message;
            }
            finally
            {
                exportingBackup = false;
                if (!IsDisposed)
                {
                    packageProgress.Visible = false;
                    SetActions(backToSummary);
                }
            }
        };
        SetActions(clean, backToSummary);
        FitActions(actions, new[] { clean, backToSummary });
    }

#endif
    internal static int RestartSeconds(long elapsedMilliseconds)
    {
        return (int)Math.Max(0L, 10L - elapsedMilliseconds / 1000L);
    }

    private Func<Task> requestRestart = async () =>
    {
        // Keep the countdown local so Windows never has a pending forced shutdown.
        using (var process = Process.Start(new ProcessStartInfo(
            System.IO.Path.Combine(Environment.SystemDirectory, "shutdown.exe"), "/r /t 0") {
                UseShellExecute = false, CreateNoWindow = true
            }))
        {
            await Task.Run(() => process.WaitForExit());
            if (process.ExitCode != 0) throw new InvalidOperationException(Strings.Get("restartFailed"));
        }
    };

    private void OfferRestart()
    {
        var restart = ActionButton(Strings.Get("restartTen"), false);
        restart.Click += async (sender, args) =>
        {
            string previous = choiceHeading.Text;
            var cancel = ActionButton(Strings.Get("cancel"), true);
            bool cancelled = false;
            cancel.Click += (s, e) => cancelled = true;
            SetActions(cancel);
            FitActions(actions, new[] { cancel });
            cancel.Focus();
            var clock = Stopwatch.StartNew();
            try
            {
                while (!IsDisposed && cancel.Parent == actions && !cancelled)
                {
                    int seconds = RestartSeconds(clock.ElapsedMilliseconds);
                    if (seconds == 0)
                    {
                        cancel.Enabled = false;
                        await requestRestart();
                        break;
                    }
                    choiceHeading.Text = String.Format(Strings.Get("restartCounting"), seconds);
                    await Task.Delay(100);
                }
            }
            catch (Exception ex)
            {
                if (!IsDisposed) choiceDescription.Text = ex.Message;
            }
            finally
            {
                if (!IsDisposed && cancel.Parent == actions)
                {
                    choiceHeading.Text = previous;
                    SetActions(restart, backToSummary);
                    backToSummary.Focus();
                }
                cancel.Dispose();
            }
        };
        SetActions(restart, backToSummary);
        FitActions(actions, new[] { restart, backToSummary });
        backToSummary.Focus();
    }

    private void ShowSoftwareRestart()
    {
        installSession.Dispose();
        choiceHeading.Text = Strings.Get("restartAppTitle");
        choiceDescription.Text = Strings.Get("restartAppHelp");
        ShowChecklist("softwareProgress", 2, 11);
        steps[11].Text = "●  " + Strings.Get("steps").Split('|')[6];
        OfferRestart();
    }

    private void ShowActivationRestart()
    {
        installSession.Dispose();
        choiceHeading.Text = Strings.Get("restartDriverTitle");
        ShowChecklist("activationProgress", 2, 10, 12);
        choiceDescription.Text = Strings.Get("restartDriverHelp");
        OfferRestart();
    }
#endif

    private async Task RefreshAsync()
    {
        verify.Enabled = install.Enabled = restore.Enabled = false;
#if FINESSE_INTERNAL
        backupCurrent.Enabled = false;
#endif
        activity.Text = Strings.Get("read");
        try
        {
#if FINESSE_INTERNAL
            var result = await Task.Run(new Func<DeviceSnapshot>(DeviceProbe.ReadForReview));
#else
            var result = await Task.Run(new Func<DeviceSnapshot>(DeviceProbe.Read));
#endif
            if (IsDisposed) return;
            snapshot = result;
            device.Text = result.Profile ?? Strings.Get("unknown");
            support.Text = !result.WindowsSupported ? Strings.Get("windows") :
                Strings.Get(result.Matches == 1 ? "supported" : result.Matches == 0 ? "unsupported" : "ambiguous");
            if (result.GraphicsName != null) support.Text = result.GraphicsName + " · " + support.Text;
            driver.Text = result.Driver == null ? Strings.Get("unknown") :
                result.Driver + " · " + Strings.Get(result.NeedsProfileUpdate ? "profileUpdate" :
                    DeviceRules.DriverMatches(result.Driver) ? "match" : "other");
            health.Text = result.ProblemCode.HasValue
                ? String.Format(Strings.Get("code"), result.ProblemCode.Value) : Strings.Get("unknown");
            adrenalin.Text = Strings.Get(result.MsiIssue != null ? "msiUnknown" : result.AdrenalinVerified ? "verified" :
                result.AdrenalinFileVersion != null ? "frontend" : "absent");
#if FINESSE_INTERNAL
            if (result.MsiIssue == null && result.PreviousAdrenalinVerified) adrenalin.Text = Strings.Get("adrenalinMatchesActive");
            if (!result.ComponentsReady)
                health.Text += " · " + Strings.Get("componentsFailed") + " · " + Strings.Get("verify");
#endif
            steps[0].Text = (result.Matches == 1 ? "✓  " : "—  ") + Strings.Get("steps").Split('|')[0];
            steps[1].Text = (result.Driver != null ? "✓  " : "—  ") + Strings.Get("steps").Split('|')[1];
            install.Enabled = result.WindowsSupported && result.Matches == 1;
            restore.Enabled = install.Enabled;
#if FINESSE_INTERNAL
            backupCurrent.Enabled = install.Enabled && result.Backup == BackupStatus.Eligible;
#endif
            activity.Text = "";
        }
        catch (Exception ex)
        {
            if (!(ex is System.Management.ManagementException || ex is COMException ||
                ex is UnauthorizedAccessException || ex is System.IO.IOException)) throw;
            if (IsDisposed) return;
            snapshot = null;
            device.Text = driver.Text = health.Text = adrenalin.Text = Strings.Get("unknown");
            support.Text = "";
            activity.Text = Strings.Get("unknown") + " (0x" + ex.HResult.ToString("X8") + ")";
        }
        finally { if (!IsDisposed) verify.Enabled = true; }
    }

    private void SetChoice(bool show)
    {
        choosing = show;
#if FINESSE_INTERNAL
        if (!show) installSession.Dispose();
        stageDriver = prepareSoftware = backupOnly = false;
#endif
        if (!show) ReleasePackage();
        choiceHeading.Text = Strings.Get("choice");
        choiceDescription.Text = Strings.Get("description");
        Control panel = choiceHeading.Parent;
        panel.SuspendLayout();
        actions.SuspendLayout();
        try
        {
            foreach (Control control in panel.Controls)
                control.Visible = show == (control == choiceHeading || control == choiceDescription);
            backupProgress.Visible = false;
            packageProgress.Visible = false;
            packageTransfer.Visible = false;
            backupList.Visible = false;
            backupList.Enabled = true;
            actions.Controls.Clear();
#if FINESSE_INTERNAL
            if (show) actions.Controls.AddRange(new Control[] { withAdrenalin, driverOnly, fixAdrenalin, cancelChoice });
#else
            if (show) actions.Controls.AddRange(new Control[] { withAdrenalin, driverOnly, cancelChoice });
#endif
#if FINESSE_INTERNAL
            else actions.Controls.AddRange(new Control[] { install, verify, restore, backupCurrent, openDiscord });
#else
            else actions.Controls.AddRange(new Control[] { install, verify, restore, openDiscord });
#endif
            ShowChecklist(show ? "progress" : "deviceChecks", show ? 3 : 2);
            steps[2].Text = (show ? "●  " : "○  ") + optionsStep;
            steps[3].Text = "○  " + Strings.Get("steps").Split('|')[3];
            steps[4].Text = "○  " + Strings.Get("packageAcquire");
            steps[5].Text = "○  " + Strings.Get("extractOriginal");
            steps[6].Text = "○  " + Strings.Get("candidatePrepare");
            steps[7].Text = "○  " + Strings.Get("catalogGenerate");
            steps[8].Text = "○  " + Strings.Get("catalogSignPreview");
#if FINESSE_INTERNAL
            steps[9].Text = "○  " + Strings.Get("catalogPreflight");
            steps[10].Text = "○  " + Strings.Get("steps").Split('|')[5];
            steps[11].Text = "○  " + Strings.Get("steps").Split('|')[6];
            steps[12].Text = "○  " + Strings.Get("steps").Split('|')[7];
#else
            steps[9].Text = "○  " + Strings.Get("verifyDriverPackage");
#endif
        }
        finally
        {
            actions.ResumeLayout();
            panel.ResumeLayout();
        }
        if (show) withAdrenalin.Focus();
        else if (install.Enabled) install.Focus();
    }

    private void ShowChecklist(string heading, int firstCount, params int[] additional)
    {
        var panel = checklistHeading.Parent;
        panel.SuspendLayout();
        try
        {
            checklistHeading.Text = Strings.Get(heading);
            for (int i = 0; i < steps.Length; i++)
                if (steps[i].Parent != null)
                    steps[i].Visible = i < firstCount || Array.IndexOf(additional, i) >= 0;
            for (int i = 0; i < restoreSteps.Length; i++)
                restoreSteps[i].Visible = heading == "restoreDriver" && (i < 2 || internalRestoreSteps);
        }
        finally { panel.ResumeLayout(); }
    }

#if FINESSE_INTERNAL
    private const bool internalRestoreSteps = true;
#else
    private const bool internalRestoreSteps = false;
#endif

    private void SetRestoreStep(int index, string marker)
    {
        restoreSteps[index].Text = marker + "  " + restoreLabels[index];
    }

    private void ReleasePackage()
    {
        if (acquiredPackage == null) return;
        acquiredPackage.Dispose();
        acquiredPackage = null;
    }

    private void ReviewBackup()
    {
#if !FINESSE_INTERNAL
        ShowChecklist("progress", steps.Length);
#endif
        BackupStatus backup = snapshot == null ? BackupStatus.Unverified : snapshot.Backup;
#if FINESSE_INTERNAL
        if (stageDriver && backup == BackupStatus.BasicDisplay && !snapshot.CanUseBasicDisplay)
        {
            choiceHeading.Text = Strings.Get("backupTitle");
            choiceDescription.Text = Strings.Get("oemBaselineRequired");
            SetActions(backToSummary);
            return;
        }
#endif
        if (backup == BackupStatus.Eligible)
        {
            choiceHeading.Text = Strings.Get("backupConsent");
            choiceDescription.Text = Strings.Get("backupPurpose") + Environment.NewLine +
                snapshot.PublishedInf + " · " + String.Format(Strings.Get("code"), snapshot.ProblemCode);
#if FINESSE_INTERNAL
            if (backupOnly)
            {
                choiceDescription.Text = Strings.Get("backupCurrentPurpose") + Environment.NewLine + choiceDescription.Text;
                SetActions(approveBackup, backToSummary);
                approveBackup.Focus();
                return;
            }
            choiceDescription.Text += Environment.NewLine + Strings.Get("installApproval");
#endif
            SetActions(approveBackup, declineBackup, cancelChoice);
            approveBackup.Focus();
            return;
        }

        string reason = backup == BackupStatus.BasicDisplay ? Strings.Get("backupBasic") :
            backup == BackupStatus.Unhealthy ? String.Format(Strings.Get("backupUnhealthy"), snapshot.ProblemCode) :
            Strings.Get("backupUnknown");
        ShowBackupRisk(reason);
    }

    private void ShowBackupRisk(string reason)
    {
        choiceHeading.Text = Strings.Get("backupTitle");
        choiceDescription.Text = reason + Environment.NewLine + Environment.NewLine + Strings.Get("backupRisk");
#if FINESSE_INTERNAL
        choiceDescription.Text += Environment.NewLine + Strings.Get("installApproval");
#endif
        SetActions(continueWithoutBackup, cancelChoice);
        cancelChoice.Focus();
    }

    private async Task ExportBackupAsync()
    {
        exportingBackup = true;
        steps[2].Text = "✓  " + optionsStep;
        steps[3].Text = "●  " + Strings.Get("steps").Split('|')[3];
        choiceHeading.Text = Strings.Get("backupExporting");
        choiceDescription.Text = Strings.Get("backupPurpose");
        backupProgress.Style = ProgressBarStyle.Marquee;
        backupProgress.Visible = true;
        SetActions();
        try
        {
            string verifyingText = Strings.Get("backupVerifying");
            var progress = new Progress<bool>(verifying =>
            {
                if (!IsDisposed && exportingBackup && backupProgress.Visible && verifying)
                    choiceHeading.Text = verifyingText;
            });
            string path = await exportBackup(snapshot, ((IProgress<bool>)progress).Report);
            if (IsDisposed) return;
            steps[2].Text = "✓  " + optionsStep;
            steps[3].Text = "✓  " + Strings.Get("steps").Split('|')[3];
            backupProgress.Visible = false;
            choiceHeading.Text = Strings.Get("backupSaved");
            choiceDescription.Text = path;
#if FINESSE_INTERNAL
            if (System.IO.File.Exists(System.IO.Path.Combine(path, BackupReceipt.ReceiptName)))
            {
                var before = snapshot;
                try
                {
                    var software = await Task.Run(() =>
                    {
                        var backup = BackupReceipt.List(System.IO.Path.GetDirectoryName(path), before.InstanceId)
                            .Single(item => item.Folder == path);
                        return AdrenalinRollback.Capture(backup);
                    });
                    if (IsDisposed) return;
                    choiceDescription.Text += Environment.NewLine + (software == null
                        ? Strings.Get("noMedia")
                        : String.Format(Strings.Get("savedApps"), software.ProfileCount));
                }
                catch (Exception ex)
                {
                    if (IsDisposed) return;
                    choiceDescription.Text += Environment.NewLine + Strings.Get("noMedia") + " " + ex.Message;
                }
            }
#endif
#if FINESSE_INTERNAL
            if (backupOnly)
            {
                SetActions(backToSummary);
                return;
            }
#endif
            await Task.Delay(3000);
            if (!IsDisposed) ShowDependencyConsent();
        }
        catch (Exception ex)
        {
#if FINESSE_INTERNAL
            installSession.Dispose();
#endif
            if (IsDisposed) return;
            var error = ex.GetBaseException() as System.ComponentModel.Win32Exception;
            bool cancelled = error != null && error.NativeErrorCode == 1223;
            steps[3].Text = (cancelled ? "○  " : "!  ") + Strings.Get("steps").Split('|')[3];
            choiceHeading.Text = Strings.Get(cancelled ? "backupCancelled" : "backupFailed");
            choiceDescription.Text = cancelled ? Strings.Get("backupApproval") : ex.Message;
#if FINESSE_INTERNAL
            if (backupOnly) SetActions(retryBackup, backToSummary);
            else
#endif
                SetActions(retryBackup, declineBackup, cancelChoice);
            cancelChoice.Focus();
        }
        finally
        {
            exportingBackup = false;
            if (!IsDisposed) backupProgress.Visible = false;
        }
    }

    private void SetActions(params Control[] buttons)
    {
        actions.SuspendLayout();
        try
        {
            actions.Controls.Clear();
            actions.Controls.AddRange(buttons);
        }
        finally { actions.ResumeLayout(); }
    }

    private async Task ShowBackupListAsync()
    {
        SetChoice(true);
        ShowChecklist("restoreDriver", 0);
        for (int i = 0; i < restoreSteps.Length; i++) SetRestoreStep(i, i == 0 ? "●" : "○");
        SetActions();
        choiceHeading.Text = Strings.Get("restoreDriver");
        choiceDescription.Text = Strings.Get("backupsReading");
        backupList.Items.Clear();
        var expected = snapshot;
        exportingBackup = true;
        try
        {
            var items = await Task.Run(() => BackupReceipt.List(
                System.IO.Path.Combine(DriverBackup.FinesseRoot(), "Backups"), expected.InstanceId));
            if (IsDisposed || !choosing) return;
            DisplayBackups(items);
        }
        catch (Exception ex)
        {
            if (IsDisposed || !choosing) return;
            choiceDescription.Text = ex.Message;
            SetActions(backToSummary);
        }
        finally { exportingBackup = false; }
    }

#if FINESSE_INTERNAL
    private static string BackupSelectionText { get { return Strings.Get("backupsSelectStaged"); } }
#else
    private static string BackupSelectionText { get { return Strings.Get("backupsSelect"); } }
#endif

    private void DisplayBackups(BackupReceipt[] items)
    {
        ShowChecklist("restoreDriver", 0);
        choiceDescription.Text = items.Length == 0 ? Strings.Get("backupsEmpty") : BackupSelectionText;
        if (items.Length == 0) { SetActions(backToSummary); return; }
        backupList.Items.AddRange(items);
        int textWidth = 0;
        foreach (BackupReceipt item in items)
            textWidth = Math.Max(textWidth, TextRenderer.MeasureText(item.ToString(), backupList.Font).Width);
        backupList.Width = Math.Min(Math.Max(1, backupList.Parent.ClientSize.Width - 42),
            textWidth + 2 * SystemInformation.VerticalScrollBarWidth);
        backupList.DropDownWidth = textWidth + 2 * SystemInformation.VerticalScrollBarWidth;
        backupList.Visible = true;
        backupList.SelectedIndex = 0;
        SetActions(checkBackup, backToSummary);
        backupList.Focus();
    }

    private async Task CheckSelectedBackupAsync()
    {
        var selected = backupList.SelectedItem as BackupReceipt;
        if (selected == null) return;
        var next = checkBackup;
#if FINESSE_INTERNAL
        Button fullRestore = null;
#endif
        SetRestoreStep(0, "✓");
        SetRestoreStep(1, "●");
        exportingBackup = true;
        backupList.Enabled = false;
        choiceDescription.Text = Strings.Get("backupVerifying");
        SetActions();
        try
        {
#if FINESSE_INTERNAL
            var before = snapshot;
            bool alreadyActive = await Task.Run(() => DriverRestore.CheckBackup(selected, before));
            AdrenalinRollback software = null;
            string softwareIssue = null;
            try { software = await Task.Run(() => AdrenalinRollback.Open(selected)); }
            catch (Exception ex) { softwareIssue = ex.Message; }
            if (IsDisposed) return;
            SetRestoreStep(1, "✓");
            if (alreadyActive && software == null)
            {
                choiceDescription.Text = Strings.Get("alreadyMatches");
                return;
            }
            if (before != null && (before.Backup == BackupStatus.Eligible || before.CanUseBasicDisplay))
            {
                choiceDescription.Text = String.Format(Strings.Get("restoreWarning"), selected);
                if (software != null)
                {
                    choiceDescription.Text += Environment.NewLine + Environment.NewLine + String.Format(Strings.Get("restoreAppsWarning"), software.Description, software.ProfileCount);
                    fullRestore = ActionButton(Strings.Get("restoreAll"), true);
                    fullRestore.Click += async (sender, args) => await RestoreSelectedBackupAsync(selected, before, software);
                }
                else choiceDescription.Text += Environment.NewLine + Strings.Get("driverOnlyBackup") +
                    (softwareIssue == null ? "" : " " + softwareIssue);
                next = ActionButton(Strings.Get("restoreChosen"), software == null);
                next.Click += async (sender, args) => await RestoreSelectedBackupAsync(selected, before);
                return;
            }
            choiceDescription.Text = Strings.Get("checkHealth");
#else
            await Task.Run(new Action(selected.Verify));
            if (IsDisposed) return;
            SetRestoreStep(1, "✓");
            choiceDescription.Text = Strings.Get("backupMatches") + Environment.NewLine + selected.Folder;
#endif
        }
        catch (Exception ex)
        {
            if (IsDisposed) return;
            SetRestoreStep(1, "!");
            choiceDescription.Text = Strings.Get("backupFailed") + Environment.NewLine + ex.Message;
        }
        finally
        {
            exportingBackup = false;
            if (!IsDisposed)
            {
                backupList.Enabled = next == checkBackup;
                if (!backupList.Enabled) backupList.Visible = false;
#if FINESSE_INTERNAL
                if (fullRestore != null) SetActions(fullRestore, next, backToSummary);
                else
#endif
                    SetActions(next, backToSummary);
#if FINESSE_INTERNAL
                if (next != checkBackup) FitActions(actions, actions.Controls.OfType<Button>().ToArray());
#endif
            }
        }
    }

#if FINESSE_INTERNAL
    private async Task RestoreSelectedBackupAsync(BackupReceipt selected, DeviceSnapshot before, AdrenalinRollback software = null)
    {
        exportingBackup = true;
        SetRestoreStep(2, "●");
        choiceHeading.Text = Strings.Get("restoreWorking");
        choiceDescription.Text = String.Format(Strings.Get("restoreWait"), Strings.Get("driver"));
        packageProgress.Visible = packageProgress.Indeterminate = true;
        SetActions();
        try
        {
            AdrenalinRollback.Recovery recovery = null;
            if (software != null)
            {
                if (AdrenalinRollback.RestartPending(selected))
                {
                    choiceHeading.Text = Strings.Get("restartRestore");
                    choiceDescription.Text = String.Format(Strings.Get("resumeRestore"), Strings.Get("restoreAll"));
                    OfferRestart();
                    return;
                }
                choiceDescription.Text = Strings.Get("savingRecovery");
                recovery = await Task.Run(() =>
                {
                    AdrenalinRollback.RequireClosed();
                    return software.PrepareRecovery();
                });
                if (IsDisposed) return;
                choiceDescription.Text = String.Format(Strings.Get("restoreWait"), Strings.Get("driver"));
            }
            choiceDescription.Text = Strings.Get("componentsChecking");
            await Task.Run(() => DeviceProbe.PrepareRestoreComponents(selected.DriverVersion));
            if (IsDisposed) return;
            Guid attempt = Guid.NewGuid();
            int code = await TrackRestoreAsync(() => DriverRestore.Restore(before, selected, attempt),
                DriverRestore.ReportPath(attempt) + ".progress");
            if (IsDisposed) return;
            choiceDescription.Text = Strings.Get("restoreChecking");
            await RefreshAsync();
            if (IsDisposed) return;
            var after = snapshot;
            bool verified = code == 0 && await Task.Run(() => DriverRestore.CheckBackup(selected, after));
            if (IsDisposed) return;
            SetRestoreStep(2, code == 0 && verified ? "✓" : code == 3010 ? "●" : "!");
            SetRestoreStep(3, verified && code == 0 ? "✓" : code == 3010 ? "○" : "!");
            if (code == 3010)
            {
                if (software != null) AdrenalinRollback.RecordRestart(selected);
                choiceHeading.Text = Strings.Get("restartRestore");
                choiceDescription.Text = software == null
                    ? String.Format(Strings.Get("verifyVersion"), selected.DriverVersion)
                    : String.Format(Strings.Get("resumeRestore"), Strings.Get("restoreAll"));
                OfferRestart();
            }
            else if (code == 0 && verified)
            {
                choiceHeading.Text = Strings.Get("restoreOK");
                choiceDescription.Text = Strings.Get("activeOK") + " " + after.Driver + " (" + after.PublishedInf + ").";
                if (software != null)
                    await FinishSoftwareRestoreAsync(selected, software, recovery);
            }
            else
            {
                choiceHeading.Text = Strings.Get("restoreFailed");
                choiceDescription.Text = "Windows " + code + ". " + Strings.Get("reviewAgain");
                string report = DriverRestore.ReportPath(attempt);
                if (System.IO.File.Exists(report)) choiceDescription.Text += Environment.NewLine + report;
            }
        }
        catch (Exception ex)
        {
            if (IsDisposed) return;
            SetRestoreStep(2, "!");
            var cancelled = ex as System.ComponentModel.Win32Exception;
            choiceHeading.Text = cancelled != null && cancelled.NativeErrorCode == 1223
                ? Strings.Get("restoreCancelled") : Strings.Get("restoreStopped");
            choiceDescription.Text = ex.Message;
        }
        finally
        {
            exportingBackup = false;
            backupList.Enabled = true;
            if (!IsDisposed)
            {
                packageProgress.Visible = false;
                if (actions.Controls.Count == 0) SetActions(backToSummary);
            }
        }
    }

    private async Task<int> TrackRestoreAsync(Func<int> start, string statusPath)
    {
        var worker = Task.Run(start);
        while (!worker.IsCompleted && !IsDisposed)
        {
            if (await Task.WhenAny(worker, Task.Delay(250)) == worker || IsDisposed) break;
            string status = RestoreProgress.Read(statusPath);
            if (!String.IsNullOrEmpty(status) && choiceDescription.Text != status)
                choiceDescription.Text = status;
        }
        return await worker;
    }

    private async Task FinishSoftwareRestoreAsync(BackupReceipt backup, AdrenalinRollback software, AdrenalinRollback.Recovery snapshot)
    {
        string recovery = snapshot.Folder;
        choiceHeading.Text = Strings.Get("restoreApps");
        choiceDescription.Text = String.Format(Strings.Get("restoreWait"), "AMD Software");
        try
        {
            int result = await TrackRestoreAsync(() =>
            {
                string args = String.Format("--restore-adrenalin-backup {0} {1} \"{2}\" {3}",
                    backup.ReceiptHash, software.ReceiptHash, backup.InstanceId, System.IO.Path.GetFileName(recovery));
                using (var worker = FinesseRuntime.StartElevatedWorker(args))
                {
                    if (worker == null) throw new System.IO.IOException("The AMD Software restore worker did not start.");
                    worker.WaitForExit();
                    return worker.ExitCode;
                }
            }, System.IO.Path.Combine(recovery, "Progress.txt"));
            if (IsDisposed) return;
            if (result == 3010)
            {
                choiceHeading.Text = Strings.Get("restartRestore");
                choiceDescription.Text = String.Format(Strings.Get("resumeRestore"), Strings.Get("restoreAll"));
                OfferRestart();
                return;
            }
            if (result != 0) throw new System.IO.IOException("Windows Installer result: " + result + ".");
            choiceDescription.Text = Strings.Get("checkingProfiles");
            IProgress<string> progress = new Progress<string>(message =>
            {
                if (!IsDisposed && exportingBackup) choiceDescription.Text = message;
            });
            var current = snapshot.CurrentProfiles;
            if (current != null && MessageBox.Show(this, Strings.Get("keepCurrentProfiles"), Program.Title,
                MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button1) != DialogResult.Yes)
                current = null;
            bool opened = await Task.Run(() => software.RestoreProfilesAndOpen(software.ReceiptHash, current, progress.Report, ConfirmProfileRetry));
            if (IsDisposed) return;
            await RefreshAsync();
            if (IsDisposed) return;
            if (!opened) { ShowDashboardTimeout(false); return; }
            choiceHeading.Text = Strings.Get("restoreComplete");
            choiceDescription.Text = String.Format(Strings.Get(current == null ? "restoredApps" : "keptProfiles"), software.Description) + " " + Strings.Get("windowOK");
        }
        catch (Exception ex)
        {
            if (IsDisposed) return;
            choiceHeading.Text = Strings.Get("partialRestore");
            choiceDescription.Text = ex.Message + Environment.NewLine + Strings.Get("recoveryPath") + " " + recovery;
        }
    }
#endif

    private void ShowWithoutBackup()
    {
        steps[2].Text = "✓  " + optionsStep;
        steps[3].Text = "—  " + Strings.Get("steps").Split('|')[3];
        ShowDependencyConsent(Strings.Get("backupAccepted"));
    }

    private void ShowDependencyConsent(string backupStatus = null)
    {
        choiceHeading.Text = Strings.Get("catalogConsentTitle");
        choiceDescription.Text = (backupStatus == null ? "" : backupStatus + Environment.NewLine + Environment.NewLine) +
            Strings.Get("packagePurpose") + Environment.NewLine +
            Strings.Get("dependenciesPurpose") + Environment.NewLine +
#if FINESSE_LOCAL
            (stageDriver ? Strings.Get(snapshot != null && DeviceProfile.IsNative(snapshot.Profile) ? "productionConsent" : "localConsent") : Strings.Get("verifyDriverPackage"));
#elif FINESSE_RELEASE
            Strings.Get("productionConsent");
#else
            Strings.Get("catalogConsentDetails") + Environment.NewLine +
#if FINESSE_INTERNAL
            (prepareSoftware ? "Finesse will extract and verify AMD Settings, DVR and AMD Install Manager from the AMD package. Existing matching components will be kept. Installation requires your approval.\n\n" : "") +
            (stageDriver
                ? "Finesse can add its local signing certificate to the computer-wide Trusted Root and Trusted Publishers stores so Windows can stage the graphics driver. Finesse removes the entries it adds if staging fails. A successfully staged package keeps its certificate. Windows may ask for administrator approval. The current driver stays active until you approve activation."
                : Strings.Get("catalogSigningConsent"));
        if (prepareSoftware && !stageDriver)
            choiceDescription.Text = Strings.Get("packagePurpose") + "\n\n" + Strings.Get("dependenciesPurpose") +
                "\n\nFinesse will extract and verify AMD Settings, DVR and AMD Install Manager. Your driver will stay in place. You can review the software installation before it starts.";
#else
            Strings.Get("catalogSigningConsent");
#endif
#endif
        SetActions(approveDependencies, cancelChoice);
        approveDependencies.Focus();
    }

    private async Task AcquirePackageAsync()
    {
        exportingBackup = true;
        string step = Strings.Get("packageAcquire");
        string verifying = Strings.Get("packageHashing");
        string signature = Strings.Get("signatureWaiting");
        string connecting = Strings.Get("packageConnecting");
        string downloading = Strings.Get("packageDownloading");
        string estimating = Strings.Get("packageEstimating");
        string remaining = Strings.Get("packageRemaining");
        var culture = System.Globalization.CultureInfo.CurrentUICulture;
        var transferClock = new Stopwatch();
        steps[4].Text = "●  " + step;
        choiceHeading.Text = Strings.Get("packageCacheLookup");
        choiceDescription.Text = "";
        FitPackageProgress(packageProgress.Parent);
        packageProgress.Percent = 0;
        packageProgress.Indeterminate = true;
        packageProgress.Visible = true;
        packageTransfer.Text = estimating;
        packageTransfer.Visible = true;
        SetActions();
        bool acquired = false;
        try
        {
            var progress = new Progress<Tuple<AmdTransferPhase, long, long>>(value =>
            {
                if (IsDisposed || !exportingBackup) return;
                long copied = value.Item2;
                long total = value.Item3;
                bool downloadingNow = value.Item1 == AmdTransferPhase.Downloading;
                choiceHeading.Text = value.Item1 == AmdTransferPhase.CheckingSignature ? signature :
                    value.Item1 == AmdTransferPhase.Hashing ? verifying : downloadingNow ? downloading : connecting;
                if (downloadingNow)
                {
                    if (copied == 0 || !transferClock.IsRunning) transferClock.Restart();
                    string estimate = FormatEta(copied, total, transferClock.Elapsed.TotalSeconds, culture);
                    packageTransfer.Text = FormatTransfer(copied, total, culture) + "  ·  " +
                        (estimate == null ? estimating : String.Format(culture, remaining, estimate));
                }
                packageTransfer.Visible = downloadingNow;
                packageProgress.Percent = total > 0 ? (int)(100L * copied / total) : 0;
                packageProgress.Indeterminate = value.Item1 == AmdTransferPhase.CheckingSignature ||
                    value.Item1 == AmdTransferPhase.Connecting;
            });
            var package = await acquirePackage((phase, copied, total) =>
                ((IProgress<Tuple<AmdTransferPhase, long, long>>)progress).Report(Tuple.Create(phase, copied, total)));
            if (IsDisposed) { package.Dispose(); return; }
            acquiredPackage = package;
            steps[4].Text = "✓  " + step;
            acquired = true;
        }
        catch (Exception ex)
        {
            if (IsDisposed) return;
            steps[4].Text = "!  " + step;
            choiceHeading.Text = Strings.Get("packageFailed");
            choiceDescription.Text = ex.Message;
            SetActions(preparePackage, backToSummary);
            preparePackage.Focus();
        }
        finally
        {
            exportingBackup = false;
            if (!IsDisposed && !acquired)
            {
                packageProgress.Visible = false;
                packageTransfer.Visible = false;
            }
        }
        if (acquired && !IsDisposed) await ExtractOriginalAsync();
    }

    private async Task ExtractOriginalAsync()
    {
        exportingBackup = true;
        string step = Strings.Get("extractOriginal");
        string tool = Strings.Get("extractTool");
        string gettingTool = Strings.Get("gettingExtractor");
        string folder = Strings.Get("extractFolder");
        string verification = Strings.Get("extractVerifying");
        steps[5].Text = "●  " + step;
        choiceHeading.Text = tool;
        choiceDescription.Text = Strings.Get("extractPurpose");
        packageTransfer.Visible = false;
        FitPackageProgress(packageProgress.Parent);
        packageProgress.Percent = 0;
        packageProgress.Indeterminate = true;
        packageProgress.Visible = true;
        SetActions();
        string original = null;
        try
        {
            string display = await extractPackage(acquiredPackage, (phase, done, total) =>
            {
                if (IsDisposed || !IsHandleCreated) return;
                BeginInvoke(new Action(() =>
                {
                    if (IsDisposed || !exportingBackup) return;
                    choiceHeading.Text = phase == AmdExtractionPhase.VerifyingFiles ? verification :
                        phase == AmdExtractionPhase.Extracting ? step :
                        phase == AmdExtractionPhase.PreparingFolder ? folder :
                        phase == AmdExtractionPhase.GettingExtractor ? gettingTool : tool;
                    packageProgress.Indeterminate = total == 0;
                    packageTransfer.Visible = phase == AmdExtractionPhase.VerifyingFiles;
                    if (phase == AmdExtractionPhase.VerifyingFiles) packageTransfer.Text = done + " / " + total;
                    if (total > 0) packageProgress.Percent = (int)(100L * done / total);
                }));
            });
            if (IsDisposed) return;
            if (acquiredPackage.NeedsPublishing)
            {
                choiceHeading.Text = Strings.Get("packagePublishing");
                packageProgress.Indeterminate = true;
                packageTransfer.Visible = false;
                await Task.Run(new Action(acquiredPackage.Publish));
                if (IsDisposed) return;
            }
            ReleasePackage();
#if FINESSE_INTERNAL
            if (prepareSoftware)
            {
                packageTransfer.Visible = false;
                packageProgress.Indeterminate = true;
                choiceDescription.Text = Strings.Get("checkMedia");
                await Task.Run(() => AdrenalinPreview.Prepare(display, AdrenalinPreview.Payload(),
                    message => BeginInvoke(new Action(() => choiceHeading.Text = message))));
            }
#endif
            steps[5].Text = "✓  " + step;
            original = display;
        }
        catch (Exception ex)
        {
            if (IsDisposed) return;
            steps[5].Text = "!  " + step;
            choiceHeading.Text = Strings.Get("extractFailed");
            choiceDescription.Text = ex.Message;
            SetActions(preparePackage, backToSummary);
            ReleasePackage();
        }
        finally
        {
            exportingBackup = false;
            if (!IsDisposed && original == null) packageProgress.Visible = packageTransfer.Visible = false;
        }
        if (original == null || IsDisposed) return;
#if FINESSE_INTERNAL
        if (prepareSoftware && !stageDriver)
        {
            packageProgress.Visible = packageTransfer.Visible = false;
            await ReviewAdrenalinAsync(snapshot);
            return;
        }
#endif
        await PrepareCandidateAsync(original);
    }

    private async Task PrepareCandidateAsync(string original)
    {
        exportingBackup = true;
        string step = Strings.Get("candidatePrepare");
        steps[6].Text = "●  " + step;
        choiceHeading.Text = step;
        string profile = snapshot.Profile;
        choiceDescription.Text = profile;
        packageProgress.Indeterminate = true;
        packageProgress.Visible = true;
        packageTransfer.Visible = false;
        string candidate = null;
        try
        {
            string output = await prepareCandidate(original, profile, (done, total) =>
            {
                if (IsDisposed || !IsHandleCreated) return;
                BeginInvoke(new Action(() =>
                {
                    if (IsDisposed || !exportingBackup) return;
                    packageTransfer.Text = done + " / " + total;
                    packageTransfer.Visible = true;
                    packageProgress.Percent = 100 * done / total;
                    packageProgress.Indeterminate = false;
                }));
            });
            if (IsDisposed) return;
            steps[6].Text = "✓  " + step;
            candidate = output;
        }
        catch (Exception ex)
        {
            if (IsDisposed) return;
            steps[6].Text = "!  " + step;
            choiceHeading.Text = Strings.Get("candidateFailed");
            choiceDescription.Text = ex.Message;
        }
        finally
        {
            exportingBackup = false;
            if (!IsDisposed && candidate == null)
            {
                packageProgress.Visible = packageTransfer.Visible = false;
                SetActions(backToSummary);
                backToSummary.Focus();
            }
        }
#if FINESSE_RELEASE || FINESSE_LOCAL
        if (candidate == null || IsDisposed) return;
        exportingBackup = true;
        string signed;
        try
        {
            choiceHeading.Text = Strings.Get("verifyDriverPackage");
            signed = DeviceProfile.IsNative(profile) ? System.IO.Path.Combine(candidate, "u0206916.cat")
                : await extractProductionCatalog(candidate, profile);
        }
        catch (Exception ex)
        {
            if (IsDisposed) return;
            packageProgress.Visible = packageTransfer.Visible = false;
            choiceHeading.Text = Strings.Get("driverPreparationStopped");
            choiceDescription.Text = ex.Message;
            SetActions(backToSummary);
            return;
        }
        finally { exportingBackup = false; }
        if (!IsDisposed) await CheckCatalogsAsync(original, candidate, signed, profile);
    }
#else
        if (candidate != null && !IsDisposed) await GenerateCatalogAsync(original, candidate, profile);
    }

    private async Task GenerateCatalogAsync(string original, string candidate, string profile)
    {
        exportingBackup = true;
        string step = Strings.Get("catalogGenerate");
        string[] operations = {
            Strings.Get("catalogDownload"), Strings.Get("catalogTools"), Strings.Get("catalogInputs"),
            step, Strings.Get("catalogOutput")
        };
        string[] details = {
            Strings.Get("catalogScanning"), Strings.Get("catalogParsing"),
            Strings.Get("catalogTesting"), Strings.Get("catalogWritten")
        };
        string waiting = Strings.Get("catalogWaiting");
        string lastFile = Strings.Get("catalogLastFile");
        steps[7].Text = "●  " + step;
        choiceHeading.Text = operations[1];
        choiceDescription.Text = profile;
        packageProgress.Indeterminate = true;
        packageProgress.Visible = true;
        packageTransfer.Visible = false;
        var culture = System.Globalization.CultureInfo.CurrentUICulture;
        string catalog = null;
        try
        {
            string output = await generateCatalog(candidate, profile, (phase, done, total) =>
            {
                if (IsDisposed || !IsHandleCreated) return;
                BeginInvoke(new Action(() =>
                {
                    if (IsDisposed || !exportingBackup) return;
                    choiceHeading.Text = operations[(int)phase];
                    choiceDescription.Text = phase == CatalogPhase.Generating
                        ? profile + Environment.NewLine + waiting : profile;
                    packageTransfer.Visible = total > 0;
                    if (total == 0) { packageProgress.Indeterminate = true; return; }
                    packageTransfer.Text = phase == CatalogPhase.DownloadingTool
                        ? String.Format(culture, "{0:0.#} / {1:0.#} MB", done / 1000000.0, total / 1000000.0)
                        : done + " / " + total;
                    packageProgress.Percent = (int)(100L * done / total);
                    packageProgress.Indeterminate = false;
                }));
            }, (activity, filename) =>
            {
                if (IsDisposed || !IsHandleCreated) return;
                BeginInvoke(new Action(() =>
                {
                    if (IsDisposed || !exportingBackup) return;
                    choiceDescription.Text = profile + Environment.NewLine + details[(int)activity] +
                        (filename == null ? "" : Environment.NewLine + String.Format(lastFile, filename));
                }));
            });
            if (IsDisposed) return;
            steps[7].Text = "✓  " + step;
            catalog = output;
        }
        catch (Exception ex)
        {
            if (IsDisposed) return;
            steps[7].Text = "!  " + step;
            choiceHeading.Text = Strings.Get("catalogFailed");
            choiceDescription.Text = Strings.Get("catalogFailedExplanation") + Environment.NewLine + Environment.NewLine + ex.Message;
        }
        finally
        {
            exportingBackup = false;
            if (!IsDisposed && catalog == null)
            {
                packageProgress.Visible = packageTransfer.Visible = false;
                SetActions(backToSummary);
                backToSummary.Focus();
            }
        }
        if (catalog != null && !IsDisposed) await SignCatalogAsync(original, candidate, catalog, profile);
    }

    private async Task SignCatalogAsync(string original, string candidate, string catalog, string profile)
    {
        exportingBackup = true;
        string step = Strings.Get("catalogSignPreview");
        string checking = Strings.Get("catalogSignChecking");
        steps[8].Text = "●  " + step;
        choiceHeading.Text = step;
        choiceDescription.Text = Strings.Get("catalogSigningConsent");
        packageProgress.Indeterminate = true;
        packageProgress.Visible = true;
        packageTransfer.Visible = false;
        string signed = null;
        try
        {
            signed = await signCatalog(catalog, () =>
            {
                if (!IsDisposed && IsHandleCreated)
                    BeginInvoke(new Action(() =>
                    {
                        if (!IsDisposed && exportingBackup) choiceHeading.Text = checking;
                    }));
            });
            if (IsDisposed) return;
            steps[8].Text = "✓  " + step;
        }
        catch (Exception ex)
        {
            if (IsDisposed) return;
            steps[8].Text = "!  " + step;
            choiceHeading.Text = Strings.Get("catalogSignFailed");
            choiceDescription.Text = ex.Message;
        }
        finally
        {
            exportingBackup = false;
            if (!IsDisposed && signed == null)
            {
                packageProgress.Visible = packageTransfer.Visible = false;
                SetActions(backToSummary);
                backToSummary.Focus();
            }
        }
        if (signed != null && !IsDisposed) await CheckCatalogsAsync(original, candidate, signed, profile);
    }

#endif
    private async Task CheckCatalogsAsync(string original, string candidate, string signed, string profile)
    {
        exportingBackup = true;
#if FINESSE_INTERNAL
        string step = Strings.Get("catalogPreflight");
#else
        string step = Strings.Get("verifyDriverPackage");
#endif
        steps[9].Text = "●  " + step;
        choiceHeading.Text = step;
        choiceDescription.Text = Strings.Get("catalogPreflightRunning");
        packageProgress.Indeterminate = true;
        packageProgress.Visible = true;
        bool enableAudit = false;
#if FINESSE_INTERNAL
        bool staged = false;
#endif
        try
        {
            var result = await checkCatalogs(original, candidate, signed, profile, (done, total) =>
            {
                if (IsDisposed || !IsHandleCreated) return;
                BeginInvoke(new Action(() =>
                {
                    if (IsDisposed || !exportingBackup) return;
                    packageTransfer.Text = done + " / " + total;
                    packageTransfer.Visible = true;
                    packageProgress.Percent = done * 100 / total;
                    packageProgress.Indeterminate = false;
                }));
            });
            if (IsDisposed) return;
            bool signingChecksPassed = result.CatalogChecksPassed && result.CandidatePolicyPassed;
            steps[9].Text = (signingChecksPassed ? "✓  " : "!  ") + step;
#if FINESSE_INTERNAL
            choiceHeading.Text = Strings.Get(!result.CatalogChecksPassed ? "catalogPreflightFailed" :
                signingChecksPassed ? "catalogPreflightDone" : "catalogPolicyBlocked");
            choiceDescription.Text = String.Format(Strings.Get("catalogPreflightResult"), result.OriginalMembers,
                result.PreparedMembers, result.OriginalDriverPolicy, result.LocalAuthenticodePolicy) + Environment.NewLine +
                String.Format(Strings.Get("catalogPreviewDriverPolicy"), result.LocalDriverPolicy) + Environment.NewLine +
                Environment.NewLine + result.Report;
            enableAudit = snapshot != null && DeviceRules.DriverMatches(snapshot.Driver);
#if FINESSE_RELEASE
            if (stageDriver && signingChecksPassed)
#else
            if (stageDriver && result.CatalogChecksPassed && (!DeviceProfile.IsNative(profile) || signingChecksPassed))
#endif
            {
                await StageApprovedDriverAsync(original, candidate, signed);
                staged = !IsDisposed;
            }
#else
            const int UntrustedRoot = unchecked((int)0x800B0109);
            bool expectedPreviewSigner = result.CatalogChecksPassed &&
                result.LocalAuthenticodePolicy == UntrustedRoot && result.LocalDriverPolicy == UntrustedRoot;
            bool previewComplete = signingChecksPassed || expectedPreviewSigner;
            steps[9].Text = (previewComplete ? "✓  " : "!  ") + step;
            choiceHeading.Text = Strings.Get(previewComplete ? "driverPreviewComplete" : "driverPreparationStopped");
            choiceDescription.Text = Strings.Get("driverPreparationPreview");
#endif
        }
        catch (Exception ex)
        {
            if (IsDisposed) return;
            steps[9].Text = "!  " + step;
#if FINESSE_INTERNAL
            choiceHeading.Text = Strings.Get("catalogPreflightFailed");
            choiceDescription.Text = ex.Message;
#else
            System.Diagnostics.Trace.TraceError(ex.ToString());
            choiceHeading.Text = Strings.Get("driverPreparationStopped");
            choiceDescription.Text = Strings.Get("driverPreparationPreview");
#endif
        }
        finally
        {
            exportingBackup = false;
            if (!IsDisposed)
            {
                packageProgress.Visible = packageTransfer.Visible = false;
                if (enableAudit) SetActions(auditInstalledCatalogs, backToSummary);
                else SetActions(backToSummary);
                backToSummary.Focus();
            }
        }
#if FINESSE_INTERNAL
        if (!staged) installSession.Dispose();
        if (staged && !IsDisposed)
        {
            exportingBackup = true;
            SetActions();
            packageProgress.Visible = packageProgress.Indeterminate = true;
            bool combined = prepareSoftware;
            string instance = snapshot.InstanceId;
            try
            {
                await RefreshAsync();
                if (IsDisposed) return;
                SetActions(backToSummary);
                if (snapshot != null && snapshot.InstanceId == instance)
                    await ReviewStagedActivationAsync(snapshot, combined);
            }
            finally
            {
                exportingBackup = false;
                if (!IsDisposed) packageProgress.Visible = false;
            }
        }
#endif
    }

#if FINESSE_INTERNAL
    private async Task FixAdrenalinAsync()
    {
        if (exportingBackup) return;
        exportingBackup = true;
        SetActions();
        choiceHeading.Text = Strings.Get("fixAdrenalin");
        choiceDescription.Text = Strings.Get("checkCurrent");
        try
        {
            var current = await Task.Run(() => DeviceProbe.ReadForReview());
            if (IsDisposed) return;
            string release = AdrenalinRollback.RepairVersion(current);
            if (release == null) { choiceDescription.Text = Strings.Get("repairUnsupported"); return; }
            choiceHeading.Text += " " + release;
            string plan = await Task.Run(() => AdrenalinRollback.PlanRepair(current));
            if (IsDisposed) return;
            bool settings = AdrenalinRollback.IncludesSettings(current);
            if (plan == "CCC" && !settings) { choiceDescription.Text = Strings.Get("softwareAlready"); return; }
            string details = String.Join(Environment.NewLine, Enumerable.Range(0, InstallManager.Count).Select(i =>
                AdrenalinPreview.ComponentNames[i] + " — " + Strings.Get("repair" + plan[i])));
            if (settings)
                details += Environment.NewLine + Environment.NewLine +
                    "Apply the 16:10 display profile and enable Record & Stream for all users.\r\n" +
                    HandheldModes.Label(DeviceRules.Profile(current.InstanceId)) +
                    "\r\nKeep existing recording choices unless changed below. Fill missing defaults with AV1, in-game resolution and landscape capture. No recording starts." +
                    "\r\nUse only the built-in panel at native resolution. Close games and stop capture and replay first.";
            choiceDescription.Text = details;
            int fps = 0;
            bool landscape = false;
            string question = details + Environment.NewLine + Environment.NewLine +
                (plan == "CCC" ? "AMD packages are current. Apply these settings?" :
                    String.Format(Strings.Get("repairConsent"), release));
            if (settings && GoRecording.OffersRate(current))
            {
                if (!ConfirmRecordingRate(question, out fps, out landscape)) return;
            }
            else if (MessageBox.Show(this, question, choiceHeading.Text, MessageBoxButtons.YesNo,
                MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            choiceDescription.Text = Strings.Get("verifyInstallers");
            if (plan != "CCC") await Task.Run(() => AdrenalinRollback.PrepareRepair(current, plan));
            if (IsDisposed) return;
            choiceDescription.Text = Strings.Get("installWorking");
            int code = await Task.Run(() => {
                using (var session = new InstallSession())
                    return session.Run(InstallSession.Step.Repair, current.Driver, current.PublishedInf, current.InstanceId, plan);
            });
            if (IsDisposed) return;
            if (settings && (code == 0 || code == AdrenalinRollback.DisplaySkipped ||
                code == AdrenalinRollback.RecordingSkipped || code == AdrenalinRollback.BothSkipped ||
                code == AdrenalinRollback.AuditStopped))
            {
                bool modes = code == 0 || code == AdrenalinRollback.RecordingSkipped;
                bool capture = code == 0 || code == AdrenalinRollback.DisplaySkipped;
                string recording = "Recording support could not be verified.";
                if (capture)
                {
                    try
                    {
                        await Task.Run(() => {
                            var verified = DeviceProbe.Read();
                            if (verified.InstanceId != current.InstanceId || verified.PublishedInf != current.PublishedInf)
                                throw new InvalidOperationException("The display adapter changed during repair.");
                            GoRecording.ConfigureUser(verified,true,fps,landscape);
                        });
                        recording = "Record & Stream enabled. Recording preferences verified." +
                            (landscape ? " In-game landscape settings saved." : "") +
                            (fps == 0 ? "" : " Saved " + fps + " FPS target. Restart Windows before testing.");
                    }
                    catch (Exception ex) { recording = "Recording support enabled. Preferences not verified. " + ex.Message; }
                }
                if (IsDisposed) return;
                choiceDescription.Text = code == AdrenalinRollback.AuditStopped ?
                    "AMD packages verified. Driver verification failed, so display and recording settings were skipped." :
                    "AMD packages verified.\r\n" + (modes ? "16:10 display profile verified." :
                    "Display profile not verified. Check the native panel resolution and custom modes.") +
                    "\r\n" + recording + (capture || modes ? "\r\nRestart Windows to refresh settings." : "");
            }
            else choiceDescription.Text = code == 0 ? Strings.Get("softwareDone") + " " + release :
                code == 3010 ? Strings.Get("repairRestart") :
                code == MsiReadException.ExitCode ? Strings.Get("msiUnreadable") :
                code == 1618 ? Strings.Get("msiBusy") :
                Strings.Get("softwareStopped") + " (" + code + ")";
            await RefreshAsync();
        }
        catch (Exception ex) { if (!IsDisposed) choiceDescription.Text = ex.Message; }
        finally
        {
            exportingBackup = false;
            if (!IsDisposed) SetActions(backToSummary);
        }
    }
#endif

    private async Task ResumeDisplayAsync(DeviceSnapshot current)
    {
        if (exportingBackup || MessageBox.Show(this,
            "The driver reset your saved 16:10 display profile. Reapply it on this adapter? Restart Windows afterward.",
            "Display resolutions",MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
        exportingBackup = true;
        SetActions();
        try
        {
            int code = await Task.Run(() => {
                using (var session = new InstallSession())
                    return session.Run(InstallSession.Step.ResumeModes,current.InstanceId,current.PublishedInf);
            });
            if (!IsDisposed) activity.Text = code == 0 ? "Display profile restored. Restart Windows to refresh display modes." :
                "Could not restore the saved display profile. Check Display resolutions.";
        }
        catch (Exception ex) { if (!IsDisposed) activity.Text = ex.Message; }
        finally { exportingBackup = false; if (!IsDisposed) SetChoice(false); }
    }

    private async Task DisplayProfileAsync()
    {
        var current=snapshot;
        if(current==null || exportingBackup) return;
        var profile=DeviceRules.Profile(current.InstanceId);
        if(profile==null) return;
        string modes=HandheldModes.Label(profile);
        var answer=MessageBox.Show(this,current.Profile+"\r\n"+modes+
            "\r\n\r\nYes saves the 16:10 profile for driver upgrades and rollbacks. No restores the previous list and clears the preference. Cancel leaves settings unchanged."+
            "\r\n\r\nUse only the built-in display at native resolution. This changes adapter modes for all users and may affect external displays. Windows may retain extra modes. Restart Windows afterward.",
            "Display resolutions",MessageBoxButtons.YesNoCancel,MessageBoxIcon.Question,MessageBoxDefaultButton.Button3);
        if(answer!=DialogResult.Yes && answer!=DialogResult.No) return;
        bool restoreList=answer==DialogResult.No;
        exportingBackup=true;
        SetActions();
        try
        {
            int code=await Task.Run(()=>{
                using(var session=new InstallSession())
                    return session.Run(restoreList?InstallSession.Step.ResetModes:InstallSession.Step.Modes,current.InstanceId,current.PublishedInf);
            });
            if(IsDisposed) return;
            choiceHeading.Text="Display resolutions";
            choiceDescription.Text=code==0 ?
                (restoreList?"Previous mode list restored or already in place.":"16:10 profile saved.\r\n"+modes)+
                "\r\nRestart Windows to refresh display modes." :
                "Could not verify the display profile. Check the driver, custom modes and native panel resolution. Code 0x"+code.ToString("X8");
        }
        catch(Exception ex){ if(!IsDisposed) choiceDescription.Text=ex.Message; }
        finally{ exportingBackup=false; if(!IsDisposed) SetActions(backToSummary); }
    }

    private bool ConfirmRecordingRate(string question, out int fps, out bool landscape)
    {
        fps = 0;
        landscape = false;
        using (var form = new Form { Text = "Recording defaults", StartPosition = FormStartPosition.CenterParent,
            MinimizeBox = false, MaximizeBox = false, ShowInTaskbar = false, Font = SystemFonts.MessageBoxFont,
            BackColor = BackColor, ForeColor = ForeColor })
        {
            int h = form.Font.Height;
            var area = Screen.FromControl(this).WorkingArea;
            form.ClientSize = new Size(Math.Min(43*h, area.Width - 4*h), Math.Min(29*h, area.Height - 5*h));
            var body = new TextBox { ReadOnly = true, Multiline = true, Text = question, Dock = DockStyle.Fill,
                ScrollBars = ScrollBars.Vertical, BackColor = BackColor, ForeColor = ForeColor, BorderStyle = BorderStyle.None };
            var label = new Label { Text = "Recording target", Dock = DockStyle.Top, Height = 2*h };
            var rates = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Top };
            rates.Items.AddRange(new object[] { "Keep current", "30 FPS", "60 FPS", "120 FPS (experimental, account-wide)", "144 FPS (experimental, account-wide)" });
            rates.SelectedIndex = 0;
            var wide = new CheckBox { Text = "Use in-game resolution and landscape capture", Dock = DockStyle.Top, Height = 3*h };
            var hint = new Label { Text = "Turn off Record Desktop and replay first. AMD's FPS menu may stay blank. Select 30 or 60 to remove the Finesse FPS override.",
                Dock = DockStyle.Top, Height = 5*h };
            rates.SelectedIndexChanged += delegate {
                wide.Enabled = rates.SelectedIndex < 3;
                wide.Checked = !wide.Enabled;
                hint.Text = wide.Enabled ? "Turn off Record Desktop and replay first. Select 30 or 60 to remove the Finesse FPS override." :
                    "All profiles use this target. Switches to Custom AV1, 15 Mbps, 60 FPS base and in-game resolution. Gameplay FPS can drop sharply. AMD may show a blank rate.";
            };
            var bottom = new Panel { Dock = DockStyle.Bottom, Height = 15*h };
            var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 3*h, FlowDirection = FlowDirection.RightToLeft };
            var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, Size = new Size(8*h, 2*h), BackColor = BackColor };
            var apply = new Button { Text = "Apply", DialogResult = DialogResult.OK, Size = cancel.Size, BackColor = Color.FromArgb(86,60,140), ForeColor = Color.White };
            buttons.Controls.AddRange(new Control[] {cancel, apply});
            bottom.Controls.AddRange(new Control[] {hint, wide, rates, label, buttons});
            form.Padding = new Padding(h);
            form.Controls.AddRange(new Control[] {body, bottom});
            form.CancelButton = cancel;
            form.AcceptButton = cancel;
            if(form.ShowDialog(this) != DialogResult.OK) return false;
            landscape = wide.Checked;
            fps = new[] {0,30,60,120,144}[rates.SelectedIndex];
            return true;
        }
    }

    private async Task RecordingDefaultsAsync()
    {
        var current = snapshot;
        if (current == null || exportingBackup) return;
        const string title = "Recording defaults";
        if (MessageBox.Show(this, "Enable Record & Stream on this handheld for all users?\r\n\r\n" +
            "For your account, Finesse fills in missing settings for AV1, in-game resolution and landscape capture. " +
            "Existing choices are preserved. Use AVC in Adrenalin for exact 1600 x 1000 output.\r\n\r\n" +
            "Close games and stop recording first. This does not start recording or enable Instant Replay. Restart Windows afterward.",
            title, MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
        exportingBackup = true;
        SetActions();
        try
        {
            await Task.Run(() => GoRecording.Configure(current));
            if (IsDisposed) return;
            choiceHeading.Text = title;
            choiceDescription.Text = "Recording settings saved. Restart Windows, then check Record & Stream in Adrenalin.";
        }
        catch (Exception ex) { if (!IsDisposed) choiceDescription.Text = ex.Message; }
        finally { exportingBackup = false; if (!IsDisposed) SetActions(backToSummary); }
    }

    private async Task ApplyPreferencesAsync()
    {
        var current = snapshot;
        if (current == null || exportingBackup) return;
        string details = String.Join(Environment.NewLine, AdapterPreferences.Defaults().Select(p => p.Key + " = " + p.Value));
        if (MessageBox.Show(this, current.Profile + Environment.NewLine + Strings.Get("preferenceConsent") +
            Environment.NewLine + Environment.NewLine + details, Program.Title, MessageBoxButtons.YesNo,
            MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
        exportingBackup = true;
        SetActions();
        try
        {
            int status = await Task.Run(() => {
                using (var session = new InstallSession())
                    return session.Run(InstallSession.Step.Preferences, current.InstanceId, current.PublishedInf);
            });
            if (IsDisposed) return;
            choiceHeading.Text = Strings.Get("applyPreferences");
            choiceDescription.Text = status == 0 ? Strings.Get("preferencesSaved") + Environment.NewLine + details :
                "FINESSE_PREFERENCES_FAILED (0x" + status.ToString("X8") + ")";
        }
        catch (Exception ex) { if (!IsDisposed) choiceDescription.Text = ex.Message; }
        finally { exportingBackup = false; if (!IsDisposed) SetActions(backToSummary); }
    }

    private async Task AuditInstalledCatalogsAsync()
    {
        var current = snapshot;
        bool offerPreferences = false;
        exportingBackup = true;
        choiceHeading.Text = Strings.Get("catalogAuditAction");
        choiceDescription.Text = Strings.Get("catalogAuditRunning");
        packageProgress.Indeterminate = true;
        packageProgress.Visible = true;
        SetActions();
        try
        {
            var result = await auditCatalogs(current, (done, total) =>
            {
                if (IsDisposed || !IsHandleCreated) return;
                BeginInvoke(new Action(() =>
                {
                    if (IsDisposed || !exportingBackup) return;
                    packageTransfer.Text = done + " / " + total;
                    packageTransfer.Visible = true;
                    packageProgress.Percent = 100 * done / total;
                    packageProgress.Indeterminate = false;
                }));
            });
            if (IsDisposed) return;
#if FINESSE_LOCAL
            if (result.CanRegisterOriginal && MessageBox.Show(this, Strings.Get("repairOfficial"), Program.Title,
                MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes)
            {
                packageProgress.Indeterminate = true;
                await Task.Run(() => {
                    using (var process = FinesseRuntime.StartElevatedWorker("--repair-original-catalog"))
                    {
                        if (process == null) throw new InvalidOperationException("FINESSE_CATALOG_WORKER_START");
                        process.WaitForExit();
                        if (process.ExitCode != 0) throw new InvalidOperationException("FINESSE_CATALOG_REPAIR_FAILED: " + process.ExitCode);
                    }
                });
                result = await auditCatalogs(current, (done,total) => {});
                if (IsDisposed) return;
            }
#endif
            offerPreferences = result.Complete && current != null && current.ProblemCode == 0;
            choiceHeading.Text = Strings.Get(result.Complete ? "catalogAuditDone" : "catalogPreflightFailed");
            choiceDescription.Text = (result.NativeAmd
                ? String.Format("AMD {0} | u0206916.cat | {1}/14 | 0x{2:X8}", result.PublishedInf, result.OriginalMembers, result.ActiveCatalogPolicy)
                : String.Format(Strings.Get("catalogAuditResult"), result.PublishedInf,
                result.OriginalMembers, result.ActiveMembers, result.ActiveCatalogPolicy)) + Environment.NewLine +
                Strings.Get(result.BridgeCatalogInSeparatePackage ? "catalogBridgeSeparate" :
                    result.BridgeCatalogMatches ? "catalogBridgeMatches" : "catalogBridgeDiffers") +
                Environment.NewLine + Environment.NewLine + result.Report;
        }
        catch (Exception ex)
        {
            if (IsDisposed) return;
            choiceHeading.Text = Strings.Get("catalogPreflightFailed");
            choiceDescription.Text = ex.Message;
        }
        finally
        {
            exportingBackup = false;
            if (!IsDisposed)
            {
                packageProgress.Visible = packageTransfer.Visible = false;
                if (offerPreferences && GoRecording.Eligible(current))
                    SetActions(applyPreferences, displayModes, recordingDefaults, backToSummary);
                else if (offerPreferences) SetActions(applyPreferences, displayModes, backToSummary);
                else SetActions(backToSummary);
                backToSummary.Focus();
            }
        }
    }

    internal static string FormatTransfer(long copied, long total, System.Globalization.CultureInfo culture)
    {
        string completed = copied < 1000000000
            ? String.Format(culture, "{0:0.#} MB", copied / 1000000.0)
            : String.Format(culture, "{0:0.00} GB", copied / 1000000000.0);
        return String.Format(culture, "{0} / {1:0.00} GB", completed, total / 1000000000.0);
    }

    internal static string FormatEta(long copied, long total, double elapsed, System.Globalization.CultureInfo culture)
    {
        if (copied >= total) return "0:00";
        if (copied <= 0 || elapsed < 1) return null;
        var duration = TimeSpan.FromSeconds(Math.Min(359999, Math.Ceiling(elapsed * (total - copied) / copied)));
        return duration.TotalHours >= 1
            ? String.Format(culture, "{0}:{1:00}:{2:00}", (int)duration.TotalHours, duration.Minutes, duration.Seconds)
            : String.Format(culture, "{0}:{1:00}", duration.Minutes, duration.Seconds);
    }

    private void FitPackageProgress(Control panel)
    {
        int available = Math.Max(1, panel.ClientSize.Width - 42);
        packageProgress.Size = new Size(Math.Min(available, Font.Height * 25), Math.Max(32, Font.Height + 12));
    }

    protected override bool ProcessCmdKey(ref Message message, Keys keyData)
    {
        if (choosing && keyData == Keys.Escape)
        {
            if (!exportingBackup) SetChoice(false);
            return true;
        }
        return base.ProcessCmdKey(ref message, keyData);
    }

    private static FlowLayoutPanel Stack()
    {
        return new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true, Dock = DockStyle.Fill };
    }

    private static void FitActions(FlowLayoutPanel actions, Button[] buttons)
    {
        var size = new Size(220, 44);
        foreach (Button button in buttons)
        {
            Size text = TextRenderer.MeasureText(button.Text, button.Font, Size.Empty,
                TextFormatFlags.SingleLine);
            size.Width = Math.Max(size.Width, text.Width + 2 * button.Font.Height);
            size.Height = Math.Max(size.Height, text.Height + button.Font.Height);
        }
        actions.SuspendLayout();
        try
        {
            foreach (Button button in buttons) button.Size = size;
        }
        finally { actions.ResumeLayout(); }
    }

    private static FlowLayoutPanel Panel()
    {
        var panel = Stack();
        panel.AutoSize = false;
        panel.AutoScroll = true;
        panel.BackColor = PanelColor;
        panel.Padding = new Padding(12);
        panel.SizeChanged += (sender, args) =>
        {
            foreach (Control control in panel.Controls)
                control.MaximumSize = new Size(Math.Max(100, panel.ClientSize.Width - 42), 0);
        };
        return panel;
    }

    private static Label Section(string text)
    {
        var label = Line(text, 11, true);
        label.ForeColor = Accent;
        return label;
    }

    private static Label Line(string text, float size, bool bold)
    {
        return new Label { Text = text, AutoSize = true, ForeColor = TextColor,
            Font = new Font("Segoe UI", size, bold ? FontStyle.Bold : FontStyle.Regular), Margin = new Padding(0, 4, 0, 6) };
    }

    private static Button ActionButton(string text, bool primary)
    {
        return new Button { Text = text, TextAlign = ContentAlignment.MiddleCenter,
            AutoSize = false, MinimumSize = new Size(0, 42), Margin = new Padding(0, 0, 8, 4),
            FlatStyle = FlatStyle.Flat, ForeColor = TextColor,
            BackColor = primary ? Color.FromArgb(91, 62, 146) : PanelColor, Padding = new Padding(10, 0, 10, 0) };
    }
}

internal sealed class PackageProgressBar : Control
{
    internal static readonly Color Track = Color.FromArgb(61, 50, 80);
    internal static readonly Color Fill = Color.FromArgb(128, 84, 203);
    private int percent;
    private readonly string progressLabel = Strings.Get("progress");
    private readonly System.Globalization.CultureInfo displayCulture = System.Globalization.CultureInfo.CurrentUICulture;
    private bool indeterminate;
    private readonly Stopwatch elapsed = new Stopwatch();
    private readonly System.Windows.Forms.Timer animation = new System.Windows.Forms.Timer { Interval = 40 };

    internal PackageProgressBar()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
            ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        AccessibleRole = AccessibleRole.ProgressBar;
        animation.Tick += (sender, args) => Invalidate();
    }

    internal bool Indeterminate
    {
        get { return indeterminate; }
        set
        {
            if (value == indeterminate) return;
            indeterminate = value;
            UpdateAccessibleName();
            if (value) elapsed.Restart();
            else elapsed.Reset();
            animation.Enabled = value && Visible;
            Invalidate();
        }
    }

    internal int Percent
    {
        get { return percent; }
        set
        {
            percent = Math.Max(0, Math.Min(100, value));
            UpdateAccessibleName();
            Invalidate();
        }
    }

    private void UpdateAccessibleName()
    {
        AccessibleName = indeterminate ? progressLabel : (percent / 100.0).ToString("P0", displayCulture);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.Clear(Track);
        using (var brush = new SolidBrush(Fill))
        {
            int span = Math.Max(1, Width / 4);
            int offset = (int)(elapsed.ElapsedMilliseconds % 1600 * (Width + span) / 1600) - span;
            e.Graphics.FillRectangle(brush, indeterminate ? offset : 0, 0,
                indeterminate ? span : Width * percent / 100, Height);
        }
        string label = indeterminate ? elapsed.Elapsed.ToString(@"m\:ss") : AccessibleName ?? "0%";
        TextRenderer.DrawText(e.Graphics, label, Font, ClientRectangle,
            Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
    }

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        if (animation != null) animation.Enabled = Visible && indeterminate;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) animation.Dispose();
        base.Dispose(disposing);
    }
}
