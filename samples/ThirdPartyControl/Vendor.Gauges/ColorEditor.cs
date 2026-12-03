using System.ComponentModel;
using System.Drawing.Design;

namespace Vendor.Gauges
{
    /// <summary>
    ///  A vendor's own <see cref="UITypeEditor"/>, in the runtime assembly, with the simple name of an editor
    ///  winforms-nt has (its color editor): a property that names this type gets this one, not winforms-nt's.
    /// </summary>
    public sealed class ColorEditor : UITypeEditor
    {
        public override UITypeEditorEditStyle GetEditStyle(ITypeDescriptorContext? context) => UITypeEditorEditStyle.DropDown;

        public override object? EditValue(ITypeDescriptorContext? context, System.IServiceProvider provider, object? value) => value;
    }
}
