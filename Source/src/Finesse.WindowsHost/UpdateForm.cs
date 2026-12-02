using System.Drawing;
using System.Windows.Forms;

namespace Finesse.WindowsHost;

internal sealed class UpdateForm : Form
{
    private readonly CancellationTokenSource _cancel = new(TimeSpan.FromMinutes(5));
    private bool _busy;
    private bool _closeRequested;
    internal bool UpdateLaunched { get; private set; }

    internal UpdateForm()
    {
        Text = "Finesse updates";
        BackColor = Color.FromArgb(19, 16, 29);
        ForeColor = Color.White;
        Font = new Font("Segoe UI", 10f);
        ResponsiveLayout.Initialize(this, 490, 240);
        StartPosition = FormStartPosition.CenterParent;
        var panel = ResponsiveLayout.ScrollStack(this, BackColor, out var stack);
        panel.Padding = ResponsiveLayout.Insets(this, 20);
        Controls.Add(panel);
        var status = new Label { Text = "Checking for a Finesse update…" };
        ResponsiveLayout.Append(stack, status);
        var download = new FinesseActionButton {
            Text = "Download and open update", Visible = false, FlatStyle = FlatStyle.Flat,
            BackColor = Color.FromArgb(99, 68, 160), ForeColor = Color.White
        };
        var close = new Button { Text = "Close", DialogResult = DialogResult.Cancel };
        foreach (var button in new[] { (Button)download, close })
        {
            ResponsiveLayout.Button(this, button);
            stack.Controls.Add(button, 0, stack.RowCount++);
        }
        CancelButton = close;
        FinesseUpdater.VerifiedUpdate? available = null;
        Shown += async (_, _) => {
            _busy = true;
            try
            {
                using var updater = new FinesseUpdater();
                var version = typeof(UpdateForm).Assembly.GetName().Version!;
                available = await updater.CheckAsync(version, _cancel.Token);
                status.Text = available is null ? "You’re up to date." :
                    $"Finesse {available.Version} is available. You’re using {version.ToString(3)}.";
                download.Visible = available is not null;
            }
            catch (System.Security.Cryptography.CryptographicException)
            {
                status.Text = "The update could not be verified.";
            }
            catch (Exception error) when (FinesseUpdater.IsUpdateError(error))
            {
                status.Text = "Couldn’t check for updates. You can continue with this version.";
            }
            finally
            {
                _busy = false;
                if (_closeRequested) Close();
            }
        };
        download.Click += async (_, _) => {
            if (available is null || _busy) return;
            _busy = true;
            download.Enabled = false;
            try
            {
                using var updater = new FinesseUpdater();
                UpdateLaunched = await updater.DownloadAndOpenAsync(available,
                    message => status.Text = message, _cancel.Token);
                if (UpdateLaunched) Close();
                else status.Text = "Couldn’t open the update. You can continue with this version.";
            }
            catch (System.Security.Cryptography.CryptographicException)
            {
                status.Text = "The update could not be verified.";
            }
            catch (Exception error) when (FinesseUpdater.IsUpdateError(error))
            {
                status.Text = "Couldn’t open the update. You can continue with this version.";
            }
            finally
            {
                _busy = false;
                download.Enabled = !_cancel.IsCancellationRequested;
                if (_closeRequested) Close();
            }
        };
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (_busy && !UpdateLaunched)
        {
            e.Cancel = true;
            _closeRequested = true;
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
