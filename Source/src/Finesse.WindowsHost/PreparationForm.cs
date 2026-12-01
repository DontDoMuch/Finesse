using System.Drawing;
using System.Windows.Forms;

namespace Finesse.WindowsHost;

// Presentation only: retention is supplied by the already validated,
// limited-token consent path. A preview has no operation delegate.
internal sealed class PreparationForm : Form
{
    private readonly PurpleProgress _progress = new();
    private bool _complete;

    internal PreparationForm(Func<Task>? operation, bool verificationAccepted)
    {
        bool preview = operation is null;
        Text = preview ? "Finesse — Preparation preview" : "Finesse — Preparing verification";
        BackColor = Color.FromArgb(19, 16, 29);
        ForeColor = Color.FromArgb(244, 239, 251);
        Font = new Font("Segoe UI", 10f);
        FormBorderStyle = FormBorderStyle.Sizable;
        MinimizeBox = false;
        MaximizeBox = false;
        ControlBox = preview;
        ResponsiveLayout.Initialize(this, 560, 290);

        var panel = ResponsiveLayout.ScrollStack(this, BackColor, out var stack);
        panel.Padding = ResponsiveLayout.Insets(this, 24);
        Controls.Add(panel);
        ResponsiveLayout.Append(stack, new Label {
            Text = "Finesse",
            Font = new Font("Segoe UI Semibold", 27f, FontStyle.Bold)
        });
        ResponsiveLayout.Append(stack, new Label {
            Text = verificationAccepted ? "Preparing final verification" : "Preserving installation files",
            Font = new Font("Segoe UI Semibold", 17f)
        });
        ResponsiveLayout.Append(stack, new Label {
            Text = "Preserving your driver backup and installer files.",
            ForeColor = Color.FromArgb(184, 174, 208)
        });
        _progress.Dock = DockStyle.Top;
        _progress.Height = ResponsiveLayout.Pixels(this, 12);
        _progress.Margin = new Padding(0, ResponsiveLayout.Pixels(this, 12), 0,
            ResponsiveLayout.Pixels(this, 12));
        int row = stack.RowCount++;
        stack.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        stack.Controls.Add(_progress, 0, row);
        ResponsiveLayout.Append(stack, new Label {
            Text = preview ? "Preview only — no files are being copied." :
                verificationAccepted ? "Keep Finesse open. Administrator approval is next." :
                "Keep Finesse open. This window closes automatically.",
            ForeColor = Color.FromArgb(184, 174, 208)
        });
        if (preview)
        {
            _complete = true;
            var close = new FinesseActionButton {
                Text = "Close preview", FlatStyle = FlatStyle.Flat,
                BackColor = Color.FromArgb(99, 68, 160), ForeColor = Color.White
            };
            close.FlatAppearance.BorderSize = 0;
            ResponsiveLayout.Button(this, close);
            close.Click += (_, _) => Close();
            int buttonRow = stack.RowCount++;
            stack.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            stack.Controls.Add(close, 0, buttonRow);
        }
        Shown += async (_, _) => {
            _progress.Indeterminate = true;
            if (operation is null) return;
            try { await Task.Run(operation); }
            catch (Exception) { /* Protected originals remain available. */ }
            finally
            {
                _progress.Indeterminate = false;
                _complete = true;
                Close();
            }
        };
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (!_complete) { e.Cancel = true; return; }
        base.OnFormClosing(e);
    }
}
