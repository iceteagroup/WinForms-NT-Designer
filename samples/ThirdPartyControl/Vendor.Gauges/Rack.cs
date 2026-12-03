using System.ComponentModel;
using System.Drawing;
using System.Windows.Forms;

namespace Vendor.Gauges
{
    /// <summary>A panel of decks: its designer adds a first deck with a dial in it (a child of a child of a new component).</summary>
    [Designer("Vendor.Gauges.Design.RackDesigner, Vendor.Gauges.Design")]
    public class Rack : Panel
    {
        public Rack()
        {
            Size = new Size(200, 120);
        }
    }
}
