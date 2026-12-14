using System.ComponentModel;
using System.Drawing;
using System.Windows.Forms;

namespace Vendor.Gauges
{
    /// <summary>
    ///  A day a gauge is due for calibration, shown as text. Its Due property is edited by a vendor's editor with a
    ///  date picker and a menu (Vendor.Gauges.Design.DueEditor): what such an editor's controls open over it (a
    ///  calendar, a menu's drop-down, a tooltip) is shown by the designer too.
    /// </summary>
    public class Planner : Control
    {
        private string _due = string.Empty;

        public Planner()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Size = new Size(120, 22);
        }

        /// <summary>The day, as yyyy-MM-dd, or empty.</summary>
        [DefaultValue("")]
        [Editor("Vendor.Gauges.Design.DueEditor, Vendor.Gauges.Design", "WinFormsNT.Design.PropertyEditor, WinFormsNT.Designer.Extensibility")]
        public string Due
        {
            get => _due;
            set
            {
                _due = value ?? string.Empty;
                Invalidate();
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            using Pen edge = new(Color.DarkSeaGreen);
            e.Graphics.DrawRectangle(edge, 0, 0, Width - 1, Height - 1);
            TextRenderer.DrawText(e.Graphics, _due.Length == 0 ? "(no day)" : "Due " + _due, Font, new Rectangle(4, 0, Width - 8, Height), ForeColor, TextFormatFlags.VerticalCenter | TextFormatFlags.Left);
        }
    }
}
