using System.Drawing;
using WinFormsNT.Design;

namespace Vendor.Gauges.Design
{
    /// <summary>An adorner: the dial's value in a badge at its bottom-right corner, painted by the designer.</summary>
    public class ValueBadge : Adorner
    {
        private readonly Dial _dial;

        public ValueBadge(Dial dial)
        {
            _dial = dial;
        }

        public override Rectangle Bounds => new(_dial.Width - 28, _dial.Height - 16, 28, 16);

        public override void Paint(Graphics graphics)
        {
            using Brush back = new SolidBrush(Color.FromArgb(0xE0, 0x20, 0x20, 0x20));
            graphics.FillRectangle(back, 0, 0, 28, 16);
            using Font font = new("Segoe UI", 7.5f);
            graphics.DrawString(_dial.Value.ToString(System.Globalization.CultureInfo.InvariantCulture), font, Brushes.White, 3, 1);
        }
    }
}
