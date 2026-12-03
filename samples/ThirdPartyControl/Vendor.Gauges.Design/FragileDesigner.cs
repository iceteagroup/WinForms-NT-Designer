using System;
using System.Collections.Generic;
using System.Drawing;
using WinFormsNT.Design;

namespace Vendor.Gauges.Design
{
    /// <summary>
    ///  A designer that throws, as a broken vendor designer would: the designer falls back to its default one. Its
    ///  button beside the control (always offered) fails half-way through a change, which is then not written; the
    ///  button's menu and the smart tag fail in other ways.
    /// </summary>
    public class FragileDesigner : ControlDesigner
    {
        public override SelectionRules SelectionRules => throw new InvalidOperationException("The fragile designer failed on purpose.");

        public override IReadOnlyList<DesignerActionList> ActionLists => [new FragileActions(Control)];

        public override IReadOnlyList<InputAdorner> InputAdorners =>
        [
            new ClickAdorner("break", new Rectangle(Control.Width + 4, 3, 18, 18), () =>
            {
                SetProperty(nameof(Control.Enabled), false);
                throw new InvalidOperationException("The fragile adorner failed on purpose.");
            })
            {
                Scope = AdornerScope.Always,
                Look = AdornerLook.Button,
                Cursor = AdornerCursor.Pointer,
                Icon = AdornerIcon.Collapse,

                // A change the designer cannot write: a value that has no code.
                Menu =
                [
                    new AdornerMenuItem("Unwritable", () =>
                    {
                        SetProperty(nameof(Control.Enabled), false);
                        SetProperty(nameof(Control.Tag), new object());
                    }),
                ],
            },
        ];
    }
}
