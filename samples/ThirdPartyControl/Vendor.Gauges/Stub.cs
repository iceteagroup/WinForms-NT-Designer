using System.ComponentModel;
using System.Drawing;
using System.Windows.Forms;

namespace Vendor.Gauges
{
    /// <summary>A control whose designer asks for a child that cannot be written: the designer falls back to its default one.</summary>
    [Designer("Vendor.Gauges.Design.StubDesigner, Vendor.Gauges.Design")]
    public class Stub : Control
    {
        public Stub()
        {
            Size = new Size(80, 24);
        }
    }
}
