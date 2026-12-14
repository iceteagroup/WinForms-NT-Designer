using System.ComponentModel;
using System.Drawing;
using System.Windows.Forms;

namespace Vendor.Gauges
{
    /// <summary>A round dial showing a value from 0 to 100. Its designer is in Vendor.Gauges.Design.</summary>
    [Designer("Vendor.Gauges.Design.DialDesigner, Vendor.Gauges.Design")]
    public class Dial : Control
    {
        private int _value;
        private Color _accent = Color.SteelBlue;

        public Dial()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Size = new Size(64, 64);
        }

        /// <summary>The value shown, from 0 to 100.</summary>
        [DefaultValue(0)]
        public int Value
        {
            get => _value;
            set
            {
                _value = System.Math.Clamp(value, 0, 100);
                Invalidate();
            }
        }

        /// <summary>The dial's color. Its editor (a swatch strip) is in Vendor.Gauges.Design, named by string.</summary>
        [Editor("Vendor.Gauges.Design.AccentEditor, Vendor.Gauges.Design", "WinFormsNT.Design.PropertyEditor, WinFormsNT.Designer.Extensibility")]
        [DefaultValue(typeof(Color), "SteelBlue")]
        public Color Accent
        {
            get => _accent;
            set
            {
                _accent = value;
                Invalidate();
            }
        }

        /// <summary>The color of the rim. Its editor is the vendor's own <see cref="ColorEditor"/>, a type editor named by its type.</summary>
        [Editor(typeof(ColorEditor), typeof(System.Drawing.Design.UITypeEditor))]
        // Color.Empty as Windows Forms writes it ("" converts to Color.Empty; "Empty" is no color name).
        [DefaultValue(typeof(Color), "")]
        public Color Rim { get; set; }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Rectangle r = new(2, 2, Width - 5, Height - 5);
            using Pen ring = new(_accent, 3);
            e.Graphics.DrawEllipse(ring, r);
            using Brush arc = new SolidBrush(_accent);
            e.Graphics.FillPie(arc, r, -90, 360f * _value / 100);
        }
    }
}
