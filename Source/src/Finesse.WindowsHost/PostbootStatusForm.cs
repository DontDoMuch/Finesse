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

    internal PostbootStatusForm(bool preview = false)
    {
        Text = preview ? "Finesse — Verification preview" : "Finesse — Driver verification";
        BackColor = Color.FromArgb(19, 16, 29);
        ForeColor = Color.FromArgb(244, 239, 251);
        Font = new Font("Segoe UI", 10f);
        ResponsiveLayout.Initialize(this, 680, 430);
        var panel = ResponsiveLayout.ScrollStack(this, BackColor, out var stack);
        Controls.Add(panel);
        var brand = new Label { Text = "Finesse",
            Font = new Font("Segoe UI Semibold", 27f, FontStyle.Bold) };
        ResponsiveLayout.Append(stack, brand);
        _heading.Text = "Verifying your graphics driver";
        _heading.Font = new Font("Segoe UI Semibold", 17f);
        ResponsiveLayout.Append(stack, _heading);
        _detail.Text = "Checking the graphics driver and the selected installation requirements after the Windows restart.";
        _detail.ForeColor = Color.FromArgb(184, 174, 208);
        ResponsiveLayout.Append(stack, _detail);
        ResponsiveLayout.Append(stack, new Label { Text = "Final verification and evidence collection",
            ForeColor = Color.FromArgb(167, 133, 227) });
        _progress.Dock = DockStyle.Top;
        _progress.Height = ResponsiveLayout.Pixels(this, 12);
        int progressRow = stack.RowCount++;
        stack.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        stack.Controls.Add(_progress, 0, progressRow);
        _report.Text = "Diagnostic report: pending";
        _report.ForeColor = Color.FromArgb(184, 174, 208);
        ResponsiveLayout.Append(stack, _report);
        foreach (var button in new[] { _openReports, _close })
        {
            ConfigureButton(button, button == _close ? "Close" : "Open Reports Folder");
            ResponsiveLayout.Button(this, button);
            int row = stack.RowCount++;
            stack.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            stack.Controls.Add(button, 0, row);
        }
        _close.Click += (_, _) => Close();
        if (preview)
        {
            _heading.Text = "Graphics driver verified (preview)";
            _heading.ForeColor = Color.FromArgb(151, 216, 175);
            _detail.Text = "Simulated completion. No driver verification or installation was performed.";
            _report.Text = "Diagnostic report: example only — no report exported.";
            _progress.Value = 100;
            _complete = true;
            _close.Enabled = true;
        }
        else
        {
            _openReports.Click += (_, _) => OpenReports();
            Shown += async (_, _) => await VerifyAsync();
        }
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
