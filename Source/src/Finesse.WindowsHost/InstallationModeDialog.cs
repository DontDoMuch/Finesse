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

    internal InstallationModeDialog(string device, bool confirmDriverOnly, bool requiresElevation = false)
    {
        Text = confirmDriverOnly ? "Finesse — Confirm driver-only installation" : "Finesse — Installation options";
        FormBorderStyle = FormBorderStyle.Sizable;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        BackColor = Back;
        ForeColor = Bright;
        Font = new Font("Segoe UI", 10f);
        ResponsiveLayout.Initialize(this, 700, 440);
        StartPosition = FormStartPosition.CenterParent;
        var panel = ResponsiveLayout.ScrollStack(this, Back, out var root);
        Controls.Add(panel);
        ResponsiveLayout.Append(root, MakeLabel("Finesse", Bright, 25f, true));
        ResponsiveLayout.Append(root, MakeLabel(device + "  •  AMD 26.11.2", Good, 10f));
        ResponsiveLayout.Append(root, MakeLabel(confirmDriverOnly
            ? "Continue with driver-only installation?"
            : "Install AMD Software: Adrenalin Edition?", Bright, 17f, true));
        var detail = MakeLabel(confirmDriverOnly
            ? "The graphics driver will be installed.\n\nAMD Software: Adrenalin Edition, AMD DVR and associated graphics feature, overlay and hotkey configurations will not be applied. Existing AMD Software will not be deliberately removed."
            : "Recommended for users who do not use third-party graphics management solutions such as RadeonTuner.\n\nChoose whether to install AMD Software alongside the graphics driver. Both options retain the same driver installation and verification workflow.",
            Secondary, 11f);
        if (requiresElevation)
            detail.Text += "\n\nWindows will ask for administrator permission when you choose to install the driver.";
        detail.BackColor = Surface;
        detail.Padding = new Padding(14);
        ResponsiveLayout.Append(root, detail);

        var primary = MakeButton(confirmDriverOnly ? "Install Driver Only" : "Install Driver + Adrenalin", DialogResult.Yes, true);
        var secondary = MakeButton(confirmDriverOnly ? "Go Back" : "Driver Only…", DialogResult.No, false);
        var cancel = MakeButton("Cancel installation", DialogResult.Cancel, false);
        foreach (var button in new[] { primary, secondary, cancel })
        {
            ResponsiveLayout.Button(this, button);
            int row = root.RowCount++;
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.Controls.Add(button, 0, row);
        }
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
