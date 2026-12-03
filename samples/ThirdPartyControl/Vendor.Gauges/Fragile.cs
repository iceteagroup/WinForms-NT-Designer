using System.ComponentModel;
using System.Drawing;
using System.Windows.Forms;

namespace Vendor.Gauges
{
    /// <summary>A control whose designer fails: it shows how the designer keeps working when a vendor's designer throws.</summary>
    [Designer("Vendor.Gauges.Design.FragileDesigner, Vendor.Gauges.Design")]
    public class Fragile : Control
    {
        public Fragile()
        {
            Size = new Size(80, 24);
        }
    }
}
