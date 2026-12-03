using System;
using System.Collections.Generic;
using System.Windows.Forms;
using WinFormsNT.Design;

namespace Vendor.Gauges.Design
{
    /// <summary>The fragile control's smart tag: its one item changes the control, then throws.</summary>
    public class FragileActions : DesignerActionList
    {
        public FragileActions(Control control)
            : base(control)
        {
        }

        public void Break()
        {
            SetProperty(nameof(Control.Enabled), false);
            throw new InvalidOperationException("The fragile action failed on purpose.");
        }

        public override IReadOnlyList<DesignerActionItem> GetItems() => [new DesignerActionMethodItem(nameof(Break), "Break")];
    }
}
