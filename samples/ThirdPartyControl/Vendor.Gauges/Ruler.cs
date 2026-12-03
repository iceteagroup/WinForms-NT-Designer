using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Windows.Forms;

namespace Vendor.Gauges
{
    /// <summary>A ruler with marks: its designer gives a new ruler its first marks (items of a collection).</summary>
    [Designer("Vendor.Gauges.Design.RulerDesigner, Vendor.Gauges.Design")]
    public class Ruler : Control
    {
        public Ruler()
        {
            Size = new Size(160, 16);
        }

        /// <summary>The values marked on the ruler.</summary>
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Content)]
        public List<int> Marks { get; } = new List<int>();
    }
}
