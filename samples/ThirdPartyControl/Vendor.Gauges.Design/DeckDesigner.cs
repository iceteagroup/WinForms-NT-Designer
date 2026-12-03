using System.Collections.Generic;
using System.ComponentModel.Design;
using System.Drawing;
using System.Linq;
using WinFormsNT.Design;

namespace Vendor.Gauges.Design
{
    /// <summary>
    ///  The deck's designer: a deck from the toolbox comes with a first dial in it, at 50 (API level 2). While the deck
    ///  or one of its dials is selected, a button above its corner adds a dial; a selected dial of the deck has a button
    ///  that removes it, which the deck's designer declares for it.
    /// </summary>
    public class DeckDesigner : ParentControlDesigner
    {
        public override void InitializeNewComponent(NewComponentValues values)
            => values.AddChild(typeof(Dial)).Set(nameof(Dial.Value), 50);

        public override IReadOnlyList<InputAdorner> InputAdorners
        {
            get
            {
                List<InputAdorner> adorners =
                [
                    new ClickAdorner("add", new Rectangle(Control.Width - 18, -22, 18, 18), AddDial)
                    {
                        Scope = AdornerScope.SelectedWithin,
                        Look = AdornerLook.Button,
                        Cursor = AdornerCursor.Pointer,
                        Icon = AdornerIcon.Add,
                        ToolTip = "Add a dial",
                    },
                ];
                foreach (Dial dial in Control.Controls.OfType<Dial>().Where(d => d.Site != null))
                {
                    // Stands for the dial: offered while that dial is selected, under the dial's name.
                    adorners.Add(new ClickAdorner("remove:" + dial.Site!.Name, new Rectangle(dial.Right + 2, dial.Top, 14, 14), () => Host.DestroyComponent(dial))
                    {
                        Component = dial,
                        Look = AdornerLook.Button,
                        Cursor = AdornerCursor.Pointer,
                        Text = "x",
                        ToolTip = "Remove the dial",
                    });
                }

                return adorners;
            }
        }

        private IDesignerHost Host => (IDesignerHost)GetService(typeof(IDesignerHost))!;

        /// <summary>Creates a dial beside the last one, at 50, and selects it: one change, one undo.</summary>
        private void AddDial()
        {
            Dial dial = (Dial)Host.CreateComponent(typeof(Dial));
            dial.Location = new Point(Control.Controls.OfType<Dial>().Select(d => d.Right).DefaultIfEmpty(0).Max() + 8, 8);
            dial.Value = 50;
            Control.Controls.Add(dial);
            (GetService(typeof(ISelectionService)) as ISelectionService)?.SetSelectedComponents(new object[] { dial });
        }
    }
}
