using System.Drawing;
using System.Windows.Forms;
using WinFormsNT.Design;

namespace Vendor.Gauges.Design
{
    /// <summary>The dial's color editor: a strip of swatches; a click picks one. A winforms-nt control, streamed by the designer.</summary>
    public class AccentEditor : PropertyEditor
    {
        private static readonly Color[] s_colors = [Color.SteelBlue, Color.Crimson, Color.SeaGreen, Color.DarkOrange];

        public override Control CreateEditor(PropertyEditorContext context)
        {
            FlowLayoutPanel strip = new() { Size = new Size(s_colors.Length * 34 + 4, 38), Padding = new Padding(2), BackColor = SystemColors.Window };
            foreach (Color color in s_colors)
            {
                Button swatch = new() { Size = new Size(30, 30), Margin = new Padding(2), BackColor = color, FlatStyle = FlatStyle.Flat, Name = color.Name };
                swatch.Click += (_, _) => context.Commit(color);
                strip.Controls.Add(swatch);
            }

            return strip;
        }
    }
}
