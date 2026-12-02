using System.Drawing;
using System.Text.Json;
using System.Windows.Forms;
using Finesse.Compatibility;

namespace Finesse.WindowsHost;

/// <summary>
/// Single-button user-facing Windows 11 installation host. Technical milestone
/// names and native logs are never displayed in its progress area. This host
/// is draft-only until full physical device validation and signing.
/// </summary>
internal sealed class InstallForm : Form
{
    private static readonly Color Back = Color.FromArgb(19, 16, 29);
    private static readonly Color Surface = Color.FromArgb(33, 27, 48);
    private static readonly Color Secondary = Color.FromArgb(184, 174, 208);
    private static readonly Color Accent = Color.FromArgb(167, 133, 227);
    private static readonly Color Bright = Color.FromArgb(244, 239, 251);
    private static readonly Color Good = Color.FromArgb(151, 216, 175);
    private static readonly Color Warn = Color.FromArgb(243, 191, 139);
    private readonly FinesseActionButton _action = new();
    private readonly Label _status = new();
    private readonly Label _headline = new();
    private readonly Label _device = new();
    private readonly Label _percent = new();
    private readonly PurpleProgress _progress = new();
    private readonly PurpleProgress _operation = new();
    private readonly Label _operationLabel = new();
    private readonly Label[] _rowLabels = new Label[12];
    private readonly string[] _stepTitles = [
        "Identify handheld", "Inspect graphics driver", "Preserve current driver",
        "Acquire and verify AMD driver", "Verify original AMD files",
        "Prepare handheld driver", "Generate driver catalog",
        "Sign and install graphics driver", "Verify pre-restart driver",
        "Install AMD Software", "Prepare one restart", "Verify after restart"
    ];
    private readonly bool _elevated;
    private readonly Program.InstallRequest? _approvedInstall;
    private bool _busy;
    private bool _installAdrenalin = true;
    private readonly System.Diagnostics.Stopwatch _downloadClock = new();
    private long _lastDownloadUpdate;
    private string? _acquisitionPhase;
    private string? _sessionRoot;
    private LifecycleSequence.Step? _activeStep;

    internal int ResultCode { get; private set; }

    internal InstallForm(bool preview = false, bool elevated = false,
        Program.InstallRequest? approvedInstall = null, bool openUpdates = false)
    {
        _elevated = elevated;
        _approvedInstall = approvedInstall;
        Text = preview ? "Finesse — UI preview (no installation)" : "Finesse — AMD Graphics Driver";
        AutoScaleMode = AutoScaleMode.None;
        Font = new Font("Segoe UI", 10f);
        BackColor = Back;
        ForeColor = Bright;
        ResponsiveLayout.Initialize(this, 900, 665);
        var root = ResponsiveLayout.Table(1, 3);
        root.Dock = DockStyle.Fill;
        root.Padding = ResponsiveLayout.Insets(this, 18);
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        Controls.Add(root);
        var header = ResponsiveLayout.Table(1, 2);
        header.Dock = DockStyle.Top;
        header.AutoSize = true;
        header.AutoSizeMode = AutoSizeMode.GrowAndShrink;
        var heading = new Label { Text = "Finesse", Font = new Font("Segoe UI Semibold", 29f, FontStyle.Bold) };
        var sub = new Label { Text = "AMD Adrenalin 26.11.2  •  Legion Go 1, Go S and Go 2", ForeColor = Secondary };
        ResponsiveLayout.Label(heading);
        ResponsiveLayout.Label(sub);
        header.Controls.Add(heading, 0, 0);
        header.Controls.Add(sub, 0, 1);
        root.Controls.Add(header, 0, 0);
        var layout = ResponsiveLayout.Table(2, 1);
        layout.Dock = DockStyle.Fill;
        layout.ColumnStyles.Clear();
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 46));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 54));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.Controls.Add(layout, 0, 1);

        var left = ResponsiveLayout.ScrollStack(this, Surface, out var steps);
        layout.Controls.Add(left, 0, 0);
        var leftHeader = new Label { Text = "INSTALLATION STEPS", ForeColor = Accent,
            Font = new Font("Segoe UI Semibold", 9f) };
        ResponsiveLayout.Append(steps, leftHeader);
        for (int i = 0; i < 12; i++)
        {
            var line = new Label {
                Text = "○  " + _stepTitles[i], ForeColor = Secondary,
                Font = new Font("Segoe UI", 9f)
            };
            _rowLabels[i] = line;
            ResponsiveLayout.Append(steps, line);
        }

        var right = ResponsiveLayout.Table(1, 2);
        right.Dock = DockStyle.Fill;
        right.BackColor = Surface;
        right.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        right.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.Controls.Add(right, 1, 0);
        var details = ResponsiveLayout.ScrollStack(this, Surface, out var detailStack);
        right.Controls.Add(details, 0, 0);
        var deviceHeading = new Label { Text = "DETECTED DEVICE", ForeColor = Accent,
            Font = new Font("Segoe UI Semibold", 9f) };
        ResponsiveLayout.Append(detailStack, deviceHeading);
        _device.Text = "Checked when installation begins";
        _device.ForeColor = Bright;
        _device.Font = new Font("Segoe UI Semibold", 13f);
        ResponsiveLayout.Append(detailStack, _device);
        _headline.Text = "Ready to install";
        _headline.ForeColor = Bright;
        _headline.Font = new Font("Segoe UI Semibold", 18f);
        ResponsiveLayout.Append(detailStack, _headline);
        _status.Text = "Finesse will verify the AMD files, preserve your current driver, and install optional AMD Software before restarting.";
        if (!preview && !_elevated)
            _status.Text += "\n\nWindows will ask for administrator permission after you choose an installation option.";
        _status.ForeColor = Secondary;
        ResponsiveLayout.Append(detailStack, _status);

        var meters = ResponsiveLayout.Table(1, 4);
        meters.AutoSize = true;
        meters.AutoSizeMode = AutoSizeMode.GrowAndShrink;
        meters.Dock = DockStyle.Top;
        meters.Padding = ResponsiveLayout.Insets(this, 12);
        _percent.Text = "Overall • 0 of 12 steps";
        _percent.ForeColor = Accent;
        ResponsiveLayout.Label(_percent);
        meters.Controls.Add(_percent, 0, 0);
        _progress.Dock = DockStyle.Top;
        _progress.Height = ResponsiveLayout.Pixels(this, 12);
        meters.Controls.Add(_progress, 0, 1);
        _operationLabel.Text = "Current operation • Ready";
        _operationLabel.ForeColor = Accent;
        ResponsiveLayout.Label(_operationLabel);
        meters.Controls.Add(_operationLabel, 0, 2);
        _operation.Dock = DockStyle.Top;
        _operation.Height = ResponsiveLayout.Pixels(this, 12);
        meters.Controls.Add(_operation, 0, 3);
        right.Controls.Add(meters, 0, 1);

        var footer = ResponsiveLayout.Table(1, 4);
        footer.AutoSize = true;
        footer.AutoSizeMode = AutoSizeMode.GrowAndShrink;
        footer.Dock = DockStyle.Top;
        _action.Text = "Install AMD Driver";
        _action.FlatStyle = FlatStyle.Flat;
        _action.FlatAppearance.BorderSize = 0;
        _action.BackColor = Color.FromArgb(99, 68, 160);
        _action.ForeColor = Color.White;
        _action.Cursor = Cursors.Hand;
        _action.Font = new Font("Segoe UI Semibold", 10.5f);
        ResponsiveLayout.Button(this, _action);
        if (!preview) _action.Click += async (_, _) => await InstallAsync();
        else _action.Click += (_, _) => Close();
        footer.Controls.Add(_action, 0, 0);
        var footerCopy = new Label {
            Text = preview ? "UI preview only — no driver or software operations." :
                "One verified driver installation · one planned restart",
            ForeColor = Secondary
        };
        ResponsiveLayout.Label(footerCopy);
        footer.Controls.Add(footerCopy, 0, 1);
        root.Controls.Add(footer, 0, 2);
        if (!preview && _approvedInstall is null)
            AddUpdateControls(footer, openUpdates);

        ResponsiveLayout.BindWidth(root, header, [heading, sub]);
        ResponsiveLayout.BindWidth(root, footer, [footerCopy]);
        ResponsiveLayout.BindWidth(right, meters, [_percent, _operationLabel]);
        if (preview) _action.Text = "Close preview";
        else if (_approvedInstall is not null)
            Shown += async (_, _) => await InstallAsync();
    }

    private void AddUpdateControls(TableLayoutPanel footer, bool openUpdates)
    {
        var check = new Button { Text = "Check for updates" };
        var disable = new Button { Text = "Turn off daily update notifications", Visible = false };
        foreach (var button in new[] { check, disable })
        {
            ResponsiveLayout.Button(this, button);
            footer.Controls.Add(button, 0, footer.Controls.Count);
        }

        void OpenUpdates()
        {
            if (_busy) return;
            using var updates = new UpdateForm();
            updates.ShowDialog(this);
            if (updates.UpdateLaunched) Close();
        }

        check.Click += (_, _) => OpenUpdates();
        disable.Click += async (_, _) => {
            disable.Enabled = false;
            try
            {
                await Task.Run(DailyUpdateTask.Disable);
                disable.Visible = false;
                _status.Text = "Daily update notifications are off.";
            }
            catch
            {
                _status.Text = "Windows couldn’t turn off daily update notifications.";
                disable.Enabled = true;
            }
        };
        Shown += async (_, _) => {
            try
            {
                bool enabled = await Task.Run(DailyUpdateTask.Enabled);
                if (IsDisposed) return;
                disable.Visible = enabled;
            }
            catch { /* The manual update check remains available. */ }
            if (openUpdates && !IsDisposed) OpenUpdates();
        };
    }

    private void UpdateStep(LifecycleSequence.Step step, string message)
    {
        if (IsDisposed) return;
        if (InvokeRequired)
        {
            BeginInvoke(new Action(() => UpdateStep(step, message)));
            return;
        }
        int selected = (int)step - 1;
        _activeStep = step;
        if (step == LifecycleSequence.Step.AcquireAmdDriver) { _downloadClock.Restart(); _lastDownloadUpdate = -1000; _acquisitionPhase = null; }
        for (int i = 0; i < _rowLabels.Length; i++)
        {
            _rowLabels[i].Text = (i < selected ? "✓  " :
                i == selected ? "●  " : "○  ") + _stepTitles[i];
            _rowLabels[i].ForeColor = i < selected ? Good :
                i == selected ? Bright : Secondary;
            if (i == 9 && !_installAdrenalin && i < selected)
            {
                _rowLabels[i].Text = "—  " + _stepTitles[i];
                _rowLabels[i].ForeColor = Secondary;
            }
        }
        _headline.Text = _stepTitles[selected];
        _status.Text = message;
        // Overall measures completed lifecycle steps, not elapsed time.
        _progress.Value = selected * 100 / 12;
        _percent.Text = $"Overall • {selected} of 12 steps";
        _operation.Value = 0;
        _operation.Indeterminate = true;
        _operationLabel.Text = "Current operation • Working…";
    }

    private void UpdateDownload((string Phase, long Copied, long Total) p)
    {
        if (IsDisposed || _activeStep != LifecycleSequence.Step.AcquireAmdDriver) return;
        if (_acquisitionPhase != p.Phase)
        {
            _acquisitionPhase = p.Phase;
            _downloadClock.Restart();
            _lastDownloadUpdate = -1000;
        }
        if (p.Total <= 0)
        {
            _status.Text = p.Phase;
            _operation.Value = 0;
            _operation.Indeterminate = true;
            _operationLabel.Text = "Current operation • Working…";
            return;
        }
        long ms = _downloadClock.ElapsedMilliseconds;
        if (p.Copied < p.Total && ms - _lastDownloadUpdate < 250) return;
        _lastDownloadUpdate = ms;
        double rate = p.Copied / Math.Max(0.001, _downloadClock.Elapsed.TotalSeconds);
        int pct = (int)Math.Clamp(100.0 * p.Copied / p.Total, 0, 100);
        _status.Text = $"{p.Phase}\n{p.Copied / 1048576.0:F1} / {p.Total / 1048576.0:F1} MiB ({pct}%)\n{rate / 1048576.0:F1} MiB/s" +
            (rate > 0 ? $" — {Math.Max(0, (p.Total - p.Copied) / rate):F0} seconds remaining" : "");
        _operation.Indeterminate = false;
        _operation.Value = pct;
        _operationLabel.Text = $"Current operation • {pct}%";
    }

    private void UpdatePreparation((string Phase, int Done, int Total) p)
    {
        if (IsDisposed || _activeStep is not (LifecycleSequence.Step.ExtractAmdDriver or
            LifecycleSequence.Step.PrepareDeviceDriver or LifecycleSequence.Step.GenerateCatalog)) return;
        _operation.Indeterminate = p.Total <= 0;
        _operation.Value = p.Total > 0 ? (int)(100L * p.Done / p.Total) : 0;
        _operationLabel.Text = p.Total > 0
            ? $"Current operation • {p.Done} / {p.Total} files" : "Current operation • Working…";
        _status.Text = p.Phase;
    }

    private void UpdateTool(string text)
    {
        if (IsDisposed) return;
        if (InvokeRequired)
        {
            BeginInvoke(new Action(() => UpdateTool(text)));
            return;
        }
        _status.Text = text;
    }

    private void UpdateDevice(string model)
    {
        if (IsDisposed) return;
        if (InvokeRequired)
        {
            BeginInvoke(new Action(() => UpdateDevice(model)));
            return;
        }
        _device.Text = model;
    }

    private bool? SelectInstallationMode()
    {
        while (true)
        {
            using var choice = new InstallationModeDialog(_device.Text, confirmDriverOnly: false, requiresElevation: !_elevated);
            DialogResult selected = choice.ShowDialog(this);
            if (selected == DialogResult.Yes) return true;
            if (selected != DialogResult.No) return null;
            using var confirm = new InstallationModeDialog(_device.Text, confirmDriverOnly: true, requiresElevation: !_elevated);
            DialogResult confirmed = confirm.ShowDialog(this);
            if (confirmed == DialogResult.Yes) return false;
            if (confirmed != DialogResult.No) return null;
        }
    }

    private async Task InstallAsync()
    {
        if (_busy) return;
        string? executable = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(executable))
        {
            _headline.Text = "Finesse host could not be identified";
            _status.Text = "Windows did not provide the running Finesse executable path. " +
                "No installation changes have been made.";
            _operationLabel.Text = "Current operation • Installation not started";
            ResultCode = 1;
            return;
        }
        try { PostbootTicketContract.RequireFinesseHostImage(executable); }
        catch (InvalidDataException)
        {
            _headline.Text = "Finesse host could not be verified";
            _status.Text = "This file does not identify itself as the Finesse installer. " +
                "Use the verified Finesse download. No installation changes have been made.";
            _operationLabel.Text = "Current operation • Installation not started";
            ResultCode = 1;
            return;
        }
        _busy = true;
        _action.Enabled = false;
        _action.Text = "Detecting device…";
        _operation.Indeterminate = true;
        _operationLabel.Text = "Current operation • Detecting…";
        _headline.Text = "Identify handheld";
        _status.Text = "Checking the exact supported graphics adapter. No installation changes have been made.";
        WindowsGpuInventory.ExactGpu detected;
        try
        {
            detected = await Task.Run(async () => WindowsGpuInventory.RequireUniqueExactGpu(
                await WindowsGpuInventory.EnumerateAsync(CancellationToken.None)));
            if (_approvedInstall is not null &&
                !string.Equals(_approvedInstall.InstanceId, detected.Display.InstanceId,
                    StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("The graphics device changed. Reopen Finesse to choose the installation again.");
        }
        catch (Exception error)
        {
            _device.Text = "No supported device confirmed";
            _headline.Text = "Device detection could not finish";
            _status.Text = error.GetBaseException().Message;
            _action.Text = "Retry device detection";
            _operation.Indeterminate = false;
            _operationLabel.Text = "Current operation • Stopped";
            _action.Enabled = true;
            _busy = false;
            ResultCode = 1;
            return;
        }
        _device.Text = Program.DeviceLabel(detected.Profile);
        _operation.Indeterminate = false;
        _operation.Value = 100;
        _operationLabel.Text = "Current operation • Device detected";
        _rowLabels[0].Text = "✓  " + _stepTitles[0];
        _rowLabels[0].ForeColor = Good;
        _headline.Text = "Choose installation mode";
        _status.Text = "Supported handheld confirmed. Choose whether to install AMD Software.";
        bool? selection = _approvedInstall?.InstallAdrenalin ?? SelectInstallationMode();
        if (selection is null)
        {
            ReturnToReady("Installation cancelled before any driver or software changes.");
            return;
        }
        if (!_elevated)
        {
            _headline.Text = "Waiting for administrator approval";
            _status.Text = "Approve the Windows prompt to install your selected AMD driver and software options.";
            _operationLabel.Text = "Current operation • Waiting for approval";
            try
            {
                if (Program.RequestInstallElevation(selection.Value, detected.Display.InstanceId))
                {
                    ResultCode = 0;
                    _busy = false;
                    Close();
                }
                else
                    ReturnToReady("Administrator approval was declined. You can start installation again when ready.");
            }
            catch (System.ComponentModel.Win32Exception error)
            {
                ReturnToReady("Windows could not start the installer. " + error.Message);
            }
            return;
        }
        _installAdrenalin = selection.Value;
        _stepTitles[9] = _installAdrenalin ? "Install AMD Software" : "AMD Software — Skipped by user";
        _action.Text = "Installing…";
        _headline.Text = "Verifying prerequisites";
        _operation.Value = 0;
        _operation.Indeterminate = true;
        _operationLabel.Text = "Current operation • Preparing…";
        _status.Text = "Checking the selected handheld and trusted driver tools.";
        ResultCode = 1;
        IDisposable? runtimeLease = null;
        try
        {
            runtimeLease = FinesseRuntimeWorkspace.AcquireUserRootLease(create: true);
            _sessionRoot = Program.NewSessionRoot();
            var toolsProgress = new Progress<string>(UpdateTool);
            var deviceProgress = new Progress<string>(UpdateDevice);
            var downloadProgress = new Progress<(string Phase, long Copied, long Total)>(UpdateDownload);
            var preparationProgress = new Progress<(string Phase, int Done, int Total)>(UpdatePreparation);
            // Native Windows driver operations, MSI and task registration run
            // off the UI thread, using one already-elevated process.
            LifecycleSequence.PendingPostboot pending =
                await Task.Run(async () => {
                    WindowsFullLifecycleActions actions =
                        await Program.CreateActionsAsync(
                            _sessionRoot, toolsProgress, deviceProgress,
                            CancellationToken.None, null, _installAdrenalin,
                            detected.Display.InstanceId, detected.Profile.Id, preparationProgress, downloadProgress);
                    return await LifecycleSequence.RunPrebootAsync(
                        actions, UpdateStep, CancellationToken.None);
                });
            ResultCode = 0;
            _headline.Text = "Restart scheduled";
            _status.Text = pending.InstallAdrenalin
                ? "AMD Software is installed. Windows will restart once. Finesse will verify the graphics driver after you sign in."
                : "Driver-only installation completed. AMD Software was skipped by request. Windows will restart once for driver verification.";
            _progress.Value = 11 * 100 / 12;
            _percent.Text = "Overall • 11 of 12 steps";
            _operation.Indeterminate = false;
            _operation.Value = 100;
            _operationLabel.Text = "Current operation • Restart scheduled";
            _action.Text = "Restart scheduled";
            _rowLabels[10].Text = "✓  " + _stepTitles[10];
            _rowLabels[10].ForeColor = Good;
            _rowLabels[11].Text = "●  " + _stepTitles[11];
            _rowLabels[11].ForeColor = Bright;
            _device.Text = pending.ExactHardwareId;
        }
        catch (Exception ex)
        {
            ResultCode = 1;
            _headline.Text = "Installation could not finish";
            _headline.ForeColor = Warn;
            _action.Text = "Installation stopped";
            _operation.Indeterminate = false;
            _operationLabel.Text = "Current operation • Stopped";
            string stepName = _activeStep is LifecycleSequence.Step stage
                ? _stepTitles[(int)stage - 1] : "Checking prerequisites";
            string summary = ex.GetBaseException().Message;
            string? sessionFolder = _sessionRoot;
            string? userReport = null;
            if (!string.IsNullOrWhiteSpace(sessionFolder))
            {
                try
                {
                    if (!Directory.Exists(sessionFolder))
                        throw new IOException("Protected session was not created.");
                    FinesseRuntimeWorkspace.VerifySession(sessionFolder);
                    string receipt = Path.Combine(sessionFolder,
                        "Finesse-Host-InstallationFailure.json");
                    await File.WriteAllTextAsync(receipt, JsonSerializer.Serialize(
                        new {
                            Schema = "Finesse.HostFailure.v1",
                            TimestampUtc = DateTimeOffset.UtcNow,
                            FailedStep = stepName,
                            Error = summary,
                            Exception = ex.ToString(),
                            SessionFolder = sessionFolder,
                            LiveInstallSucceeded = false,
                            RestartConfirmed = false
                        }, new JsonSerializerOptions { WriteIndented = true }));
                }
                catch { /* display the real error even if disk logging fails */ }
                try
                {
                    // The previous build kept this inside ProgramData without
                    // showing the location. Create a user-accessible report
                    // with only diagnostic text, never original AMD binaries.
                    string reportDir = FinessePaths.ReportsRoot();
                    Directory.CreateDirectory(reportDir);
                    string output = Path.Combine(reportDir,
                        "Finesse-26.11.2-Failed-" + Path.GetFileName(sessionFolder) + ".txt");
                    var report = new System.Text.StringBuilder();
                    report.AppendLine("Finesse 26.11.2 — failed installation evidence");
                    report.AppendLine("Timestamp UTC: " + DateTimeOffset.UtcNow.ToString("O"));
                    report.AppendLine("Failed step: " + stepName);
                    report.AppendLine("Original session: " + sessionFolder);
                    report.AppendLine("Error: " + summary);
                    report.AppendLine();
                    report.AppendLine("FULL EXCEPTION");
                    report.AppendLine(ex.ToString());
                    report.AppendLine();

                    // Inf2Cat logs exist if Microsoft's process actually
                    // started. Collect only the two exact output filenames;
                    // do not copy AMD source files, driver packages or keys.
                    if (Directory.Exists(sessionFolder)) FinesseRuntimeWorkspace.VerifySession(sessionFolder);
                    foreach (string diagnostic in new[] {
                        "Finesse-Inf2Cat-stdout.txt",
                        "Finesse-Inf2Cat-stderr.txt"
                    })
                    {
                        if (!Directory.Exists(sessionFolder)) break;
                        foreach (string file in Directory.EnumerateFiles(
                            sessionFolder, diagnostic,
                            SearchOption.AllDirectories).Take(5))
                        {
                            report.AppendLine("=== " + file + " ===");
                            long length = new FileInfo(file).Length;
                            if (length > 0 && length <= 1_000_000)
                                report.AppendLine(await File.ReadAllTextAsync(file));
                            else
                                report.AppendLine("Diagnostic file empty or exceeds 1MB limit.");
                        }
                    }
                    await File.WriteAllTextAsync(output, report.ToString());
                    userReport = output;
                }
                catch { /* keep the original installation exception visible */ }
            }
            string shortError = summary.Length > 240
                ? summary[..240] + "…" : summary;
            _status.Text = "Stopped at: " + stepName + Environment.NewLine +
                "Reason: " + shortError + Environment.NewLine +
                (userReport is null
                    ? "Original log: " + (sessionFolder ?? "Unavailable")
                    : "Report: " + userReport);
        }
        finally
        {
            runtimeLease?.Dispose();
            _busy = false;
        }
    }

    private void ReturnToReady(string message)
    {
        _headline.Text = "Ready to install";
        _status.Text = message;
        _action.Text = "Install AMD Driver";
        _operation.Value = 0;
        _operationLabel.Text = "Current operation • Ready";
        _action.Enabled = true;
        _busy = false;
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (_busy)
        {
            e.Cancel = true;
            return;
        }
        base.OnFormClosing(e);
    }
}
