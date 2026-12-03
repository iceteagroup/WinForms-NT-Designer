using System;
using System.Collections.Generic;
using System.ComponentModel.Design;
using System.Drawing;
using WinFormsNT.Design;

namespace Vendor.Gauges.Design
{
    /// <summary>
    ///  The dial's designer: a dial keeps its size (moved, not resized), snaps by its center lines, starts at 50 when
    ///  added from the toolbox, and has a smart tag. While it is selected, a handle on its rim is dragged around the
    ///  dial to set its value, and a button under it sets 50; the button's menu empties or fills the dial (API level 2).
    /// </summary>
    public class DialDesigner : ControlDesigner
    {
        public override SelectionRules SelectionRules => SelectionRules.Moveable;

        // A hint only: a text baseline or an edge within reach is taken before the dial's middle (API level 2).
        public override IReadOnlyList<SnapLine> SnapLines => [new SnapLine(SnapLineType.Baseline, Control.Height / 2) { Priority = SnapLinePriority.Low }];

        public override IReadOnlyList<DesignerActionList> ActionLists => [new DialActions((Dial)Control)];

        public override IReadOnlyList<Adorner> Adorners => [new ValueBadge((Dial)Control)];

        public override IReadOnlyList<InputAdorner> InputAdorners
        {
            get
            {
                int value = ((Dial)Control).Value;
                Point handle = RimPoint(value);
                return
                [
                    // The handle sits where the value's arc ends; dropped, the point it was dragged to gives the value.
                    new DragAdorner("rim", new Rectangle(handle.X - 5, handle.Y - 5, 10, 10), DragAxis.Both, delta => SetValue(ValueAt(new Point(handle.X + delta.X, handle.Y + delta.Y))))
                    {
                        Look = AdornerLook.Box,
                        Cursor = AdornerCursor.Move,
                        ToolTip = "Drag around the dial to set its value",
                        Minimum = -Control.Width,
                        Maximum = Control.Width,
                    },
                    new ClickAdorner("half", new Rectangle(0, Control.Height + 4, 40, 18), () => SetValue(50))
                    {
                        Look = AdornerLook.Button,
                        Cursor = AdornerCursor.Pointer,
                        Text = "50",
                        ToolTip = "Set the dial to 50",
                        Menu =
                        [
                            new AdornerMenuItem("Empty", () => SetValue(0)) { Enabled = value != 0 },
                            new AdornerMenuItem("Full", () => SetValue(100)) { Checked = value == 100 },
                            AdornerMenuItem.Separator,
                            new AdornerMenuItem("Select", null) { Items = [new AdornerMenuItem("Container", SelectContainer)] },
                        ],
                    },
                ];
            }
        }

        public override void InitializeNewComponent(NewComponentValues values) => values.Set(nameof(Dial.Value), 50);

        /// <summary>Sets the value through its property descriptor, so the designer writes it; an unchanged value is no change.</summary>
        private void SetValue(int value)
        {
            if (value != ((Dial)Control).Value)
            {
                SetProperty(nameof(Dial.Value), value);
            }
        }

        /// <summary>Selects what the dial is in: the selection is the designer's to change too, and nothing is written.</summary>
        private void SelectContainer()
        {
            if (GetService(typeof(ISelectionService)) is ISelectionService selection && Control.Parent != null)
            {
                selection.SetSelectedComponents(new object[] { Control.Parent });
            }
        }

        private Point Center => new(Control.Width / 2, Control.Height / 2);

        /// <summary>Where the arc of <paramref name="value"/> ends on the rim (0 at the top, clockwise), from the dial's corner.</summary>
        private Point RimPoint(int value)
        {
            double angle = 2 * Math.PI * value / 100;
            int radius = Math.Min(Control.Width, Control.Height) / 2 - 4;
            return new Point(Center.X + (int)Math.Round(radius * Math.Sin(angle)), Center.Y - (int)Math.Round(radius * Math.Cos(angle)));
        }

        /// <summary>The value whose arc ends in the direction of <paramref name="point"/>, 0 to 99.</summary>
        private int ValueAt(Point point)
        {
            double angle = Math.Atan2(point.X - Center.X, Center.Y - point.Y);
            return (int)Math.Round((angle < 0 ? angle + 2 * Math.PI : angle) / (2 * Math.PI) * 100) % 100;
        }
    }
}
