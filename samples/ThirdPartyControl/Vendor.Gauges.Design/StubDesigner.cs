using WinFormsNT.Design;

namespace Vendor.Gauges.Design
{
    /// <summary>
    ///  A designer that sets a value and then adds a child the designer cannot write (a type that is not a component):
    ///  the whole of it counts as failed, and the control is added with its default designer's values.
    /// </summary>
    public class StubDesigner : ControlDesigner
    {
        public override void InitializeNewComponent(NewComponentValues values)
        {
            values.Set("Text", "never written");
            values.AddChild(typeof(System.Text.StringBuilder));
        }
    }
}
