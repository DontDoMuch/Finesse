using System.ComponentModel;
using System.Drawing;
using System.Windows.Forms;

namespace Finesse.WindowsHost;

internal sealed class PurpleProgress : Control
{
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 35 };
    private int _value;
    private int _phase;
    private bool _indeterminate;
    internal PurpleProgress()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
            ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        AccessibleRole = AccessibleRole.ProgressBar;
        _timer.Tick += (_, _) => { _phase = (_phase + 4) % 160; Invalidate(); };
    }
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal int Value
    {
        get => _value;
        set { _value = Math.Clamp(value, 0, 100); Invalidate(); }
    }
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal bool Indeterminate
    {
        get => _indeterminate;
        set
        {
            _indeterminate = value;
            _timer.Enabled = value;
            Invalidate();
        }
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        using var track = new SolidBrush(Color.FromArgb(57, 47, 76));
        using var fill = new SolidBrush(Color.FromArgb(167, 133, 227));
        e.Graphics.FillRectangle(track, ClientRectangle);
        if (_indeterminate)
        {
            int width = Math.Max(1, Width / 4);
            int x = (int)((Width + width) * (_phase / 160.0)) - width;
            e.Graphics.FillRectangle(fill, x, 0, width, Height);
        }
        else
            e.Graphics.FillRectangle(fill, 0, 0, Width * _value / 100, Height);
    }
    protected override void Dispose(bool disposing)
    {
        if (disposing) _timer.Dispose();
        base.Dispose(disposing);
    }
}

internal sealed class FinesseActionButton : Button
{
    protected override void OnPaint(PaintEventArgs e)
    {
        if (Enabled) { base.OnPaint(e); return; }
        using var background = new SolidBrush(Color.FromArgb(62, 49, 85));
        e.Graphics.FillRectangle(background, ClientRectangle);
        TextRenderer.DrawText(e.Graphics, Text, Font, ClientRectangle,
            Color.FromArgb(215, 205, 234),
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
            TextFormatFlags.EndEllipsis);
    }
}
