using System.Drawing;
using System.Windows.Forms;
using Finesse.Compatibility;

namespace Finesse.WindowsHost;

internal sealed class PostbootStatusForm : Form
{
    private readonly Label _heading = new();
    private readonly Label _detail = new();
    private readonly Label _report = new();
    private readonly PurpleProgress _progress = new();
    private readonly FinesseActionButton _close = new();
    private readonly FinesseActionButton _openReports = new();
    private PostbootEvidenceExporter.ExportResult? _export;
    private bool _complete;
    internal int? ResultCode { get; private set; }

    internal PostbootStatusForm()
    {
        Text = "Finesse — Driver verification";
        AutoScaleDimensions = new SizeF(96f, 96f);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(680, 430);
        MinimumSize = new Size(480, 360);
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Color.FromArgb(19, 16, 29);
        ForeColor = Color.FromArgb(244, 239, 251);
        Font = new Font("Segoe UI", 10f);
        var root = new TableLayoutPanel {
            Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 8,
            Padding = new Padding(24, 20, 24, 20), AutoScroll = true
        };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        for (int i = 0; i < 3; i++) root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        Controls.Add(root);
        var brand = new Label {
            Text = "Finesse", Font = new Font("Segoe UI Semibold", 27f, FontStyle.Bold),
            ForeColor = ForeColor
        };
        _heading.Text = "Verifying your graphics driver";
        _heading.Font = new Font("Segoe UI Semibold", 17f);
        _detail.Text = "Checking the graphics driver and the selected installation requirements after the Windows restart.";
        _detail.ForeColor = Color.FromArgb(184, 174, 208);
        var caption = new Label {
            Text = "Final verification and evidence collection",
            ForeColor = Color.FromArgb(167, 133, 227)
        };
        _report.Text = "Diagnostic report: pending";
        _report.ForeColor = Color.FromArgb(184, 174, 208);
        foreach (var label in new[] { brand, _heading, _detail, caption, _report })
        {
            label.AutoSize = true;
            label.Dock = DockStyle.Top;
            label.Margin = new Padding(0, 4, 0, 8);
        }
        root.Controls.Add(brand, 0, 0);
        root.Controls.Add(_heading, 0, 1);
        root.Controls.Add(_detail, 0, 2);
        root.Controls.Add(caption, 0, 4);
        _progress.Dock = DockStyle.Top;
        _progress.Height = 12;
        _progress.Margin = new Padding(0, 0, 0, 8);
        root.Controls.Add(_progress, 0, 5);
        root.Controls.Add(_report, 0, 6);
        var buttons = new TableLayoutPanel {
            Dock = DockStyle.Top, ColumnCount = 2, RowCount = 1,
            AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Margin = new Padding(0, 10, 0, 0)
        };
        buttons.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 65));
        buttons.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 35));
        buttons.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        ConfigureButton(_openReports, "Open Reports Folder");
        ConfigureButton(_close, "Close");
        foreach (var button in new[] { _openReports, _close })
        {
            button.AutoSize = true;
            button.MinimumSize = new Size(0, 44);
            button.Padding = new Padding(6);
        }
        _openReports.Click += (_, _) => OpenReports();
        _close.Click += (_, _) => Close();
        buttons.Controls.Add(_openReports, 0, 0);
        buttons.Controls.Add(_close, 1, 0);
        root.Controls.Add(buttons, 0, 7);
        void WrapLabels()
        {
            int width = Math.Max(1, root.ClientSize.Width - root.Padding.Horizontal -
                SystemInformation.VerticalScrollBarWidth);
            foreach (var label in new[] { brand, _heading, _detail, caption, _report })
                label.MaximumSize = new Size(width, 0);
        }
        root.ClientSizeChanged += (_, _) => WrapLabels();
        WrapLabels();
        Shown += async (_, _) => await VerifyAsync();
    }

    private static void ConfigureButton(Button button, string text)
    {
        button.Text = text;
        button.Enabled = false;
        button.Dock = DockStyle.Fill;
        button.BackColor = Color.FromArgb(99, 68, 160);
        button.ForeColor = Color.White;
        button.FlatStyle = FlatStyle.Flat;
        button.FlatAppearance.BorderSize = 0;
    }

    // Capture the actual result synchronously, not through a queued UI callback.
    private sealed class ExportCapture : IProgress<PostbootEvidenceExporter.ExportResult>
    {
        internal PostbootEvidenceExporter.ExportResult? Result { get; private set; }
        public void Report(PostbootEvidenceExporter.ExportResult value) => Result = value;
    }

    private async Task VerifyAsync()
    {
        var capture = new ExportCapture();
        _progress.Indeterminate = true;
        try
        {
            int? code = await Task.Run(() => PostbootDispatch.TryHandleAsync(
                [PostbootTicketContract.ResumeArgument], reportProgress: capture));
            ResultCode = code ?? 21;
            switch (ResultCode)
            {
                case 0:
                    _heading.Text = "Graphics driver verified";
                    _heading.ForeColor = Color.FromArgb(151, 216, 175);
                    _detail.Text = "The exact AMD graphics driver passed verification, together with the selected installation requirements.";
                    break;
                case 20:
                    _heading.Text = "Original driver restored";
                    _heading.ForeColor = Color.FromArgb(243, 191, 139);
                    _detail.Text = "The new driver did not pass verification. Finesse confirmed restoration of the original driver. This is not a successful new-driver installation.";
                    break;
                default:
                    ShowUnverified();
                    break;
            }
        }
        catch
        {
            ResultCode = 21;
            ShowUnverified();
        }
        finally
        {
            _export = capture.Result;
            _progress.Indeterminate = false;
            _progress.Value = ResultCode == 0 ? 100 : 0;
            _report.Text = _export is null
                ? "Diagnostic report: export not confirmed. Available original evidence is retained."
                : _export.IsPartial
                    ? $"Diagnostic report: partial ZIP exported with SHA-256 sidecar. {_export.FilesIncluded} files included; {_export.OmittedFiles} omitted." +
                        (_export.PrebootSourceRequested && !_export.PrebootSourceAvailable
                            ? " Pre-restart evidence directory unavailable." : "") +
                        " Original evidence retained."
                    : $"Diagnostic report: ZIP and SHA-256 sidecar exported. {_export.FilesIncluded} eligible files included.";
            _report.ForeColor = _export is { IsPartial: false }
                ? Color.FromArgb(151, 216, 175) : Color.FromArgb(243, 191, 139);
            _complete = true;
            _openReports.Enabled = true;
            _close.Enabled = true;
        }
    }

    private void ShowUnverified()
    {
        _heading.Text = "Driver verification needs attention";
        _heading.ForeColor = Color.FromArgb(243, 191, 139);
        _detail.Text = "Finesse could not confirm the new driver or a healthy recovery. Available diagnostic evidence is preserved.";
    }

    private void OpenReports()
    {
        try
        {
            string folder = FinessePaths.ReportsRoot();
            if (!Directory.Exists(folder))
            {
                MessageBox.Show(this, "The Finesse reports folder is not available.", "Finesse");
                return;
            }
            // Open only the dedicated reports folder, never an arbitrary path from a receipt.
            var start = new System.Diagnostics.ProcessStartInfo("explorer.exe") { UseShellExecute = false };
            start.ArgumentList.Add(folder);
            using var process = System.Diagnostics.Process.Start(start);
        }
        catch (Exception)
        {
            MessageBox.Show(this, "Finesse could not open the reports folder.", "Finesse");
        }
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (!_complete) { e.Cancel = true; return; }
        base.OnFormClosing(e);
    }
}
