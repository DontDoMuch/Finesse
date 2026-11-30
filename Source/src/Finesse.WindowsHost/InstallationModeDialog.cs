using System.Drawing;
using System.Windows.Forms;

namespace Finesse.WindowsHost;

/// <summary>Explicit installation choices; no driver or software operations occur here.</summary>
internal sealed class InstallationModeDialog : Form
{
    private static readonly Color Back = Color.FromArgb(19, 16, 29);
    private static readonly Color Surface = Color.FromArgb(33, 27, 48);
    private static readonly Color Bright = Color.FromArgb(244, 239, 251);
    private static readonly Color Secondary = Color.FromArgb(184, 174, 208);
    private static readonly Color Accent = Color.FromArgb(167, 133, 227);
    private static readonly Color Good = Color.FromArgb(151, 216, 175);

    internal InstallationModeDialog(string device, bool confirmDriverOnly)
    {
        Text = confirmDriverOnly ? "Finesse — Confirm driver-only installation" : "Finesse — Installation options";
        ClientSize = new Size(700, 440);
        MinimumSize = new Size(600, 400);
        AutoScaleMode = AutoScaleMode.Dpi;
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        BackColor = Back;
        ForeColor = Bright;
        Font = new Font("Segoe UI", 10f);

        var root = new TableLayoutPanel {
            Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 6,
            Padding = new Padding(24), BackColor = Back
        };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 49));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 32));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 66));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 50));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 28));
        Controls.Add(root);
        root.Controls.Add(MakeLabel("Finesse", Bright, 25f, true), 0, 0);
        root.Controls.Add(MakeLabel(device + "  •  AMD 26.11.1", Good, 10f), 0, 1);
        root.Controls.Add(MakeLabel(confirmDriverOnly
            ? "Continue with driver-only installation?"
            : "Install AMD Software: Adrenalin Edition?", Bright, 17f, true), 0, 2);
        var detail = MakeLabel(confirmDriverOnly
            ? "The graphics driver will be installed.\n\nAMD Software: Adrenalin Edition, AMD DVR and associated graphics feature, overlay and hotkey configurations will not be applied. Existing AMD Software will not be deliberately removed."
            : "Recommended for users who do not use third-party graphics management solutions such as RadeonTuner.\n\nChoose whether to install AMD Software alongside the graphics driver. Both options retain the same driver installation and verification workflow.",
            Secondary, 11f);
        detail.BackColor = Surface;
        detail.Padding = new Padding(14);
        root.Controls.Add(detail, 0, 3);

        var choices = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = new Padding(0, 6, 0, 0) };
        choices.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        choices.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        var primary = MakeButton(confirmDriverOnly ? "Proceed — Driver Only" : "Yes — Install Adrenalin", DialogResult.Yes, true);
        var secondary = MakeButton(confirmDriverOnly ? "Go Back" : "No — Driver Only", DialogResult.No, false);
        choices.Controls.Add(confirmDriverOnly ? secondary : primary, 0, 0);
        choices.Controls.Add(confirmDriverOnly ? primary : secondary, 1, 0);
        root.Controls.Add(choices, 0, 4);
        var cancel = new Button {
            Text = "Cancel installation", DialogResult = DialogResult.Cancel,
            Dock = DockStyle.Right, Width = 160, FlatStyle = FlatStyle.Flat,
            BackColor = Back, ForeColor = Accent, TabStop = true
        };
        cancel.FlatAppearance.BorderSize = 0;
        root.Controls.Add(cancel, 0, 5);
        CancelButton = cancel;
        AcceptButton = confirmDriverOnly ? secondary : primary;
        Shown += (_, _) => (confirmDriverOnly ? secondary : primary).Focus();
    }

    private static Label MakeLabel(string text, Color color, float size, bool bold = false) =>
        new() {
            Text = text, ForeColor = color, Dock = DockStyle.Fill,
            Font = new Font("Segoe UI", size, bold ? FontStyle.Bold : FontStyle.Regular),
            TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = false
        };

    private static Button MakeButton(string text, DialogResult result, bool primary)
    {
        var button = new Button {
            Text = text, DialogResult = result, Dock = DockStyle.Fill,
            FlatStyle = FlatStyle.Flat, Cursor = Cursors.Hand,
            BackColor = primary ? Color.FromArgb(99, 68, 160) : Surface,
            ForeColor = Bright, Font = new Font("Segoe UI Semibold", 10.5f),
            Margin = new Padding(3)
        };
        button.FlatAppearance.BorderSize = primary ? 0 : 1;
        button.FlatAppearance.BorderColor = Accent;
        return button;
    }
}
