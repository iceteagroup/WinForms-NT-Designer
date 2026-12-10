using System;
using System.ComponentModel;
using System.Drawing;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace NetFrameworkControls;

/// <summary>
///  A custom control that paints itself: a round dial with its value. It is also an <see cref="IAsyncDisposable"/>,
///  which .NET Framework gets from the Microsoft.Bcl.AsyncInterfaces package and .NET has itself.
/// </summary>
public class Dial : Control, IAsyncDisposable
{
    private int _value = 40;

    public Dial()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
        Size = new Size(96, 96);
    }

    /// <summary>The value, 0 to 100.</summary>
    [DefaultValue(40)]
    [Category("Behavior")]
    [Description("The value of the dial, 0 to 100.")]
    public int Value
    {
        get => _value;
        set
        {
            _value = Math.Max(0, Math.Min(100, value));
            Invalidate();
        }
    }

    /// <summary>The color of the arc.</summary>
    [Category("Appearance")]
    public Color ArcColor { get; set; } = Color.SteelBlue;

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        Rectangle bounds = Rectangle.Inflate(ClientRectangle, -4, -4);
        using Pen track = new(Color.Gainsboro, 6);
        using Pen arc = new(ArcColor, 6);
        e.Graphics.DrawEllipse(track, bounds);
        e.Graphics.DrawArc(arc, bounds, -90, 360 * _value / 100);
        TextRenderer.DrawText(e.Graphics, $"{_value}", Font, bounds, ForeColor, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
    }

    public ValueTask DisposeAsync()
    {
        Dispose();
        return default;
    }
}
