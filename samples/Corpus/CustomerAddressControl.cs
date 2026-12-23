using System.Drawing;

namespace Corpus
{
    /// <summary>
    ///  A user control derived from <see cref="AddressControl"/>: it adds a line under the base's, and has a toolbox image
    ///  (the badge's), which the base has not.
    /// </summary>
    [ToolboxBitmap(typeof(Controls.Badge), "Badge.bmp")]
    public partial class CustomerAddressControl : AddressControl
    {
        public CustomerAddressControl()
        {
            InitializeComponent();
        }
    }
}
