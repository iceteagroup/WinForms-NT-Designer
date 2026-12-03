using System.Collections.Generic;
using WinFormsNT.Design;

namespace Vendor.Gauges.Design
{
    /// <summary>The dial's smart tag: its value, and a reset.</summary>
    public class DialActions : DesignerActionList
    {
        public DialActions(Dial dial)
            : base(dial)
        {
        }

        public int Value
        {
            get => (int)GetProperty(nameof(Dial.Value))!;
            set => SetProperty(nameof(Dial.Value), value);
        }

        public System.Drawing.Color Accent
        {
            get => (System.Drawing.Color)GetProperty(nameof(Dial.Accent))!;
            set => SetProperty(nameof(Dial.Accent), value);
        }

        public void Reset() => SetProperty(nameof(Dial.Value), 0);

        public override IReadOnlyList<DesignerActionItem> GetItems() =>
        [
            new DesignerActionHeaderItem("Dial"),
            new DesignerActionPropertyItem(nameof(Value), "Value"),
            new DesignerActionPropertyItem(nameof(Accent), "Accent"),
            new DesignerActionMethodItem(nameof(Reset), "Reset to zero"),
        ];
    }
}
