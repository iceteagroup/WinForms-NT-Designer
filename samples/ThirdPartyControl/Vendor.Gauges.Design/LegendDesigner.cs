using WinFormsNT.Design;

namespace Vendor.Gauges.Design
{
    /// <summary>The legend's designer: a legend from the toolbox has a first entry, a component in its Entries (API level 2).</summary>
    public class LegendDesigner : ControlDesigner
    {
        public override void InitializeNewComponent(NewComponentValues values)
            => values.AddChild(typeof(LegendEntry), nameof(Legend.Entries)).Set(nameof(LegendEntry.Text), "First");
    }
}
