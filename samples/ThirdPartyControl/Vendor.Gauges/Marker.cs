using System.ComponentModel;
using System.Drawing;
using System.Windows.Forms;

namespace Vendor.Gauges
{
    /// <summary>A small labelled mark beside a gauge: it shows its text in a box. Its designer is in Vendor.Gauges.Design.</summary>
    [Designer("Vendor.Gauges.Design.MarkerDesigner, Vendor.Gauges.Design")]
    public class Marker : Control
    {
        public Marker()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Size = new Size(80, 22);
        }

        protected override void OnTextChanged(System.EventArgs e)
        {
            base.OnTextChanged(e);
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            using Pen edge = new(Color.SteelBlue);
            e.Graphics.DrawRectangle(edge, 0, 0, Width - 1, Height - 1);
            TextRenderer.DrawText(e.Graphics, Text, Font, new Rectangle(4, 0, Width - 8, Height), ForeColor, TextFormatFlags.VerticalCenter | TextFormatFlags.Left);
        }
    }
}
