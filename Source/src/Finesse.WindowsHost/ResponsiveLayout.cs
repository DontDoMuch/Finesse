using System.Drawing;
using System.Windows.Forms;

namespace Finesse.WindowsHost;

// Runtime-created controls are measured in the current device's actual
// pixels. Avoid mixing designer-time scaling with already-scaled fonts.
internal static class ResponsiveLayout
{
    internal static int Pixels(Control c, int logical) =>
        Math.Max(1, (int)Math.Round(logical * c.DeviceDpi / 96.0));

    internal static Padding Insets(Control c, int logical) => new(Pixels(c, logical));

    internal static void Initialize(Form form, int width, int height)
    {
        form.AutoScaleMode = AutoScaleMode.None;
        form.StartPosition = FormStartPosition.CenterScreen;
        // Force DPI discovery before computing runtime layout dimensions.
        _ = form.Handle;
        Rectangle area = Screen.FromControl(form).WorkingArea;
        form.ClientSize = new Size(
            Math.Max(1, Math.Min(Pixels(form, width), area.Width - Pixels(form, 32))),
            Math.Max(1, Math.Min(Pixels(form, height), area.Height - Pixels(form, 72))));
    }

    internal static TableLayoutPanel Table(int columns, int rows)
    {
        var table = new TableLayoutPanel { ColumnCount = columns, RowCount = rows,
            Margin = Padding.Empty, GrowStyle = TableLayoutPanelGrowStyle.FixedSize };
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        return table;
    }

    internal static void Label(Label label)
    {
        label.AutoSize = true;
        label.AutoEllipsis = false;
        label.Dock = DockStyle.Top;
        label.Margin = new Padding(0, 3, 0, 5);
    }

    internal static void Button(Form form, Button button)
    {
        button.AutoSize = true;
        button.AutoSizeMode = AutoSizeMode.GrowAndShrink;
        button.Dock = DockStyle.Top;
        button.Padding = Insets(form, 8);
        button.MinimumSize = new Size(0, Pixels(form, 44));
        button.Margin = new Padding(0, 4, 0, 4);
    }

    internal static Panel ScrollStack(Form form, Color background, out TableLayoutPanel stack)
    {
        var panel = new Panel { Dock = DockStyle.Fill, AutoScroll = true,
            BackColor = background, Padding = Insets(form, 12) };
        var content = new TableLayoutPanel { Dock = DockStyle.Top, ColumnCount = 1,
            RowCount = 0, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Margin = Padding.Empty, GrowStyle = TableLayoutPanelGrowStyle.AddRows };
        content.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        panel.Controls.Add(content);
        void ResizeLabels()
        {
            int width = Math.Max(1, panel.ClientSize.Width - panel.Padding.Horizontal -
                SystemInformation.VerticalScrollBarWidth);
            foreach (Control child in content.Controls)
                if (child is Label label && label.MaximumSize.Width != width)
                    label.MaximumSize = new Size(width, 0);
        }
        panel.ClientSizeChanged += (_, _) => ResizeLabels();
        content.ControlAdded += (_, _) => ResizeLabels();
        form.Shown += (_, _) => ResizeLabels();
        stack = content;
        return panel;
    }

    internal static void Append(TableLayoutPanel stack, Label label)
    {
        Label(label);
        int row = stack.RowCount++;
        stack.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        stack.Controls.Add(label, 0, row);
    }

    internal static void BindWidth(Control outer, TableLayoutPanel table, Label[] labels)
    {
        void ResizeLabels()
        {
            int width = Math.Max(1, outer.ClientSize.Width - outer.Padding.Horizontal -
                table.Padding.Horizontal - SystemInformation.VerticalScrollBarWidth);
            foreach (var label in labels)
                if (label.MaximumSize.Width != width) label.MaximumSize = new Size(width, 0);
        }
        outer.ClientSizeChanged += (_, _) => ResizeLabels();
        table.HandleCreated += (_, _) => ResizeLabels();
        ResizeLabels();
    }
}
