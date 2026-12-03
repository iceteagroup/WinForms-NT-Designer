using WinFormsNT.Design;

namespace Vendor.Gauges.Design
{
    /// <summary>The ruler's designer: a ruler from the toolbox is marked at 0, 50 and 100 (API level 2).</summary>
    public class RulerDesigner : ControlDesigner
    {
        public override void InitializeNewComponent(NewComponentValues values)
        {
            values.AddItem(nameof(Ruler.Marks), 0);
            values.AddItem(nameof(Ruler.Marks), 50);
            values.AddItem(nameof(Ruler.Marks), 100);
        }
    }
}
