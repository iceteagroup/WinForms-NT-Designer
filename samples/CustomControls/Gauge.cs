using System;
using System.ComponentModel;
using System.Drawing;
using System.Windows.Forms;

namespace CustomControls;

/// <summary>A custom control that paints itself: a horizontal gauge with a caption.</summary>
public class Gauge : Control
{
    private int _value = 65;

    public Gauge()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
        Size = new Size(240, 48);
    }

    /// <summary>The filled percentage, 0 to 100.</summary>
    [DesignerActionList]
    [DefaultValue(65)]
    [Category("Behavior")]
    public int Value
    {
        get => _value;
        set
        {
            _value = Math.Clamp(value, 0, 100);
            Invalidate();
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        Rectangle bounds = ClientRectangle;
        using SolidBrush track = new(GaugeStyle.TrackColor);
        using SolidBrush fill = new(GaugeStyle.FillColor);
        e.Graphics.FillRectangle(track, bounds);
        e.Graphics.FillRectangle(fill, new Rectangle(bounds.X, bounds.Y, bounds.Width * _value / 100, bounds.Height));
        TextRenderer.DrawText(e.Graphics, $"{_value}%", Font, bounds, Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
    }
}
