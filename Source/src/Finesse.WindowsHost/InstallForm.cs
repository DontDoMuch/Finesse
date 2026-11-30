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
    private bool _busy;
    private bool _installAdrenalin = true;
    private readonly System.Diagnostics.Stopwatch _downloadClock = new();
    private long _lastDownloadUpdate;
    private string? _acquisitionPhase;
    private string? _sessionRoot;
    private LifecycleSequence.Step? _activeStep;

    internal int ResultCode { get; private set; }

    internal InstallForm()
    {
        Text = "Finesse — AMD Graphics Driver";
        ClientSize = new Size(900, 665);
        MinimumSize = new Size(770, 580);
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = new Font("Segoe UI", 10f);
        BackColor = Back;
        ForeColor = Bright;

        var root = new TableLayoutPanel {
            ColumnCount = 1, RowCount = 4,
            Dock = DockStyle.Fill, Padding = new Padding(26, 22, 26, 19),
            BackColor = Back
        };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 63));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 35));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 75));
        Controls.Add(root);
        var heading = new Label {
            Text = "Finesse", Dock = DockStyle.Top, Height = 63,
            Font = new Font("Segoe UI Semibold", 29f, FontStyle.Bold),
            ForeColor = Bright
        };
        root.Controls.Add(heading, 0, 0);
        var sub = new Label {
            Text = "AMD Adrenalin 26.11.1  •  Legion Go 1, Go S and Go 2",
            Dock = DockStyle.Top, Height = 35,
            ForeColor = Secondary, Font = new Font("Segoe UI", 10f)
        };
        root.Controls.Add(sub, 0, 1);
        // Reverse docking order is not assumed: use explicit child indices.


        var footer = new Panel { Dock = DockStyle.Bottom, Height = 75 };
        root.Controls.Add(footer, 0, 3);
        _action.Text = "Install AMD Driver";
        _action.Size = new Size(235, 47);
        _action.Location = new Point(0, 10);
        _action.FlatStyle = FlatStyle.Flat;
        _action.FlatAppearance.BorderSize = 0;
        _action.BackColor = Color.FromArgb(99, 68, 160);
        _action.ForeColor = Color.White;
        _action.Cursor = Cursors.Hand;
        _action.Font = new Font("Segoe UI Semibold", 10.5f);
        _action.Click += async (_, _) => await InstallAsync();
        footer.Controls.Add(_action);
        var footerCopy = new Label {
            Text = "One verified driver installation · one planned restart",
            Location = new Point(255, 12),
            Size = new Size(510, 42),
            ForeColor = Secondary,
            TextAlign = ContentAlignment.MiddleLeft
        };
        footer.Controls.Add(footerCopy);

        var layout = new TableLayoutPanel {
            Dock = DockStyle.Fill, ColumnCount = 2,
            RowCount = 1, BackColor = Back,
            Padding = new Padding(0, 13, 0, 9)
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 46));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 54));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.Controls.Add(layout, 0, 2);

        var left = new TableLayoutPanel {
            ColumnCount = 1, RowCount = 2,
            Dock = DockStyle.Fill, BackColor = Surface,
            Padding = new Padding(17, 15, 15, 15),
            Margin = new Padding(0, 0, 9, 0)
        };
        layout.Controls.Add(left, 0, 0);
        var leftHeader = new Label {
            Text = "INSTALLATION STEPS", Dock = DockStyle.Top,
            Height = 32, ForeColor = Accent,
            Font = new Font("Segoe UI Semibold", 9f)
        };
        left.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        left.RowStyles.Add(new RowStyle(SizeType.Absolute, 32));
        left.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        left.Controls.Add(leftHeader, 0, 0);
        var steps = new TableLayoutPanel {
            Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 12,
            AutoScroll = true, Margin = Padding.Empty
        };
        steps.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        for (int i = 0; i < 12; i++)
        {
            steps.RowStyles.Add(new RowStyle(SizeType.Absolute, 33));
            var line = new Label {
                Text = "○  " + _stepTitles[i], Dock = DockStyle.Fill,
                ForeColor = Secondary, TextAlign = ContentAlignment.MiddleLeft,
                AutoEllipsis = true, Margin = new Padding(1, 2, 1, 0),
                Font = new Font("Segoe UI", 9f)
            };
            _rowLabels[i] = line;
            steps.Controls.Add(line, 0, i);
        }
        left.Controls.Add(steps, 0, 1);

        var right = new TableLayoutPanel {
            ColumnCount = 1, RowCount = 8,
            Dock = DockStyle.Fill, BackColor = Surface,
            Padding = new Padding(22, 21, 22, 21),
            Margin = new Padding(9, 0, 0, 0)
        };
        layout.Controls.Add(right, 1, 0);
        var deviceHeading = new Label {
            Text = "DETECTED DEVICE", Dock = DockStyle.Top,
            Height = 31, ForeColor = Accent,
            Font = new Font("Segoe UI Semibold", 9f)
        };
        right.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        foreach (int h in new[] {31, 63, 54}) right.RowStyles.Add(new RowStyle(SizeType.Absolute, h));
        right.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        right.RowStyles.Add(new RowStyle(SizeType.Absolute, 29));
        right.RowStyles.Add(new RowStyle(SizeType.Absolute, 24));
        right.RowStyles.Add(new RowStyle(SizeType.Absolute, 29));
        right.RowStyles.Add(new RowStyle(SizeType.Absolute, 24));
        right.Controls.Add(deviceHeading, 0, 0);
        _device.Text = "Checked when installation begins";
        _device.ForeColor = Bright;
        _device.Font = new Font("Segoe UI Semibold", 13f);
        _device.AutoEllipsis = true;
        _device.Dock = DockStyle.Top;
        _device.Height = 63;
        right.Controls.Add(_device, 0, 1);
        _headline.Text = "Ready to install";
        _headline.Dock = DockStyle.Top;
        _headline.Height = 54;
        _headline.ForeColor = Bright;
        _headline.Font = new Font("Segoe UI Semibold", 18f);
        right.Controls.Add(_headline, 0, 2);
        _status.Text = "Finesse will verify the AMD files, preserve your current driver, and install optional AMD Software before restarting.";
        _status.ForeColor = Secondary;
        _status.AutoSize = false;
        _status.Dock = DockStyle.Fill;
        _status.AutoEllipsis = false;
        right.Controls.Add(_status, 0, 3);
        _percent.Text = "Overall • 0 of 12 steps";
        _percent.ForeColor = Accent;
        _percent.Dock = DockStyle.Top;
        _percent.Height = 29;
        _percent.TextAlign = ContentAlignment.MiddleRight;
        right.Controls.Add(_percent, 0, 4);
        _progress.Dock = DockStyle.Fill;
        right.Controls.Add(_progress, 0, 5);
        _operationLabel.Text = "Current operation • Ready";
        _operationLabel.ForeColor = Accent;
        _operationLabel.Dock = DockStyle.Fill;
        _operationLabel.TextAlign = ContentAlignment.MiddleRight;
        right.Controls.Add(_operationLabel, 0, 6);
        _operation.Dock = DockStyle.Fill;
        right.Controls.Add(_operation, 0, 7);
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
            using var choice = new InstallationModeDialog(_device.Text, confirmDriverOnly: false);
            DialogResult selected = choice.ShowDialog(this);
            if (selected == DialogResult.Yes) return true;
            if (selected != DialogResult.No) return null;
            using var confirm = new InstallationModeDialog(_device.Text, confirmDriverOnly: true);
            DialogResult confirmed = confirm.ShowDialog(this);
            if (confirmed == DialogResult.Yes) return false;
            if (confirmed != DialogResult.No) return null;
        }
    }

    private async Task InstallAsync()
    {
        if (_busy) return;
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
        bool? selection = SelectInstallationMode();
        if (selection is null)
        {
            _headline.Text = "Ready to install";
            _status.Text = "Installation cancelled before any driver or software changes.";
            _action.Text = "Install AMD Driver";
            _operation.Value = 0;
            _operationLabel.Text = "Current operation • Ready";
            _action.Enabled = true;
            _busy = false;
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
                        "Finesse-26.11.1-Failed-" + Path.GetFileName(sessionFolder) + ".txt");
                    var report = new System.Text.StringBuilder();
                    report.AppendLine("Finesse 26.11.1 — failed installation evidence");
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
