using System.ComponentModel;
using System.Drawing;
using System.Windows.Forms;

namespace Vendor.Gauges
{
    /// <summary>A panel of dials: its designer adds a first dial with it (a child component of a new component).</summary>
    [Designer("Vendor.Gauges.Design.DeckDesigner, Vendor.Gauges.Design")]
    public class Deck : Panel
    {
        public Deck()
        {
            Size = new Size(160, 80);
        }
    }
}
