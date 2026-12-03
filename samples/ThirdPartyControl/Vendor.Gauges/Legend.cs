using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Drawing;
using System.Windows.Forms;

namespace Vendor.Gauges
{
    /// <summary>
    ///  A legend with entries that are components: its designer gives a new legend its first entry (a child component
    ///  in a collection other than <c>Controls</c>).
    /// </summary>
    [Designer("Vendor.Gauges.Design.LegendDesigner, Vendor.Gauges.Design")]
    public class Legend : Control
    {
        public Legend()
        {
            Size = new Size(120, 40);
        }

        /// <summary>The entries shown.</summary>
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Content)]
        public Collection<LegendEntry> Entries { get; } = new Collection<LegendEntry>();
    }
}
