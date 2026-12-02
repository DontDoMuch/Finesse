using System.Drawing;
using System.Windows.Forms;

namespace Finesse.WindowsHost;

internal sealed class UpdateForm : Form
{
    private static readonly TimeSpan MinimumVisibleTime = TimeSpan.FromSeconds(5);
    private readonly CancellationTokenSource _cancel = new(TimeSpan.FromMinutes(5));
    private bool _finished;
    internal bool UpdateLaunched { get; private set; }

    internal UpdateForm()
    {
        Text = "Finesse update";
        BackColor = Color.FromArgb(19, 16, 29);
        ForeColor = Color.White;
        Font = new Font("Segoe UI", 10f);
        ResponsiveLayout.Initialize(this, 450, 200);
        var panel = ResponsiveLayout.ScrollStack(this, BackColor, out var stack);
        panel.Padding = ResponsiveLayout.Insets(this, 20);
        Controls.Add(panel);
        var status = new Label { Text = "Checking for a Finesse update…" };
        ResponsiveLayout.Append(stack, status);
        var progress = new PurpleProgress { Indeterminate = true, Dock = DockStyle.Top };
        stack.Controls.Add(progress, 0, stack.RowCount++);
        var skip = new FinesseActionButton {
            Text = "Continue with this version", FlatStyle = FlatStyle.Flat,
            BackColor = Color.FromArgb(99, 68, 160), ForeColor = Color.White
        };
        ResponsiveLayout.Button(this, skip);
        stack.Controls.Add(skip, 0, stack.RowCount++);
        skip.Click += (_, _) => _cancel.Cancel();

        Shown += async (_, _) => {
            Task minimumVisible = Task.Delay(MinimumVisibleTime);
            try
            {
                using var updater = new FinesseUpdater();
                var version = typeof(UpdateForm).Assembly.GetName().Version!;
                UpdateLaunched = await updater.TryLaunchUpdateAsync(version,
                    message => status.Text = message, minimumVisible, _cancel.Token);
                if (!UpdateLaunched)
                    status.Text = "No newer Finesse update is available.";
            }
            catch (Exception error) when (error is HttpRequestException or IOException or
                UnauthorizedAccessException or InvalidDataException or
                System.Security.Cryptography.CryptographicException or
                System.Text.Json.JsonException or System.ComponentModel.Win32Exception or
                OperationCanceledException or ArgumentException or FormatException or
                KeyNotFoundException or InvalidOperationException)
            {
                if (!_cancel.IsCancellationRequested)
                    status.Text = "Update check unavailable. Continuing with this version.";
            }
            finally
            {
                try { await minimumVisible.WaitAsync(_cancel.Token); }
                catch (OperationCanceledException) when (_cancel.IsCancellationRequested) { }
                _finished = true;
                Close();
            }
        };
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (!_finished && e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            _cancel.Cancel();
        }
        base.OnFormClosing(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _cancel.Dispose();
        base.Dispose(disposing);
    }
}
