using System;
using System.Collections.Generic;
using System.ComponentModel.Design;
using System.Drawing;
using System.Linq;
using WinFormsNT.Design;

namespace Vendor.Gauges.Design
{
    /// <summary>
    ///  The marker's designer: its text is typed on the design surface (API level 2). While a marker is selected, a
    ///  click on it or a character typed opens an entry over it that sets its <c>Text</c>; Tab and the down arrow go on
    ///  to the next marker's entry, Shift+Tab and the up arrow to the one before. A "Type Here" entry beside it adds a
    ///  marker under the last one with the text typed; Enter then opens the new marker's own "Type Here", so a list of
    ///  markers is typed one after the other.
    /// </summary>
    public class MarkerDesigner : ControlDesigner
    {
        public override IReadOnlyList<InputAdorner> InputAdorners =>
        [
            new TextAdorner("caption", new Rectangle(0, 0, Control.Width, Control.Height), EnterCaption)
            {
                Text = Control.Text,
                Activation = TextActivation.ClickWhenSelected | TextActivation.Typing,
            },
            new TextAdorner("new", new Rectangle(Control.Width + 6, 0, 70, Control.Height), EnterNew)
            {
                Placeholder = "Type Here",
                Look = AdornerLook.Placeholder,
                Cursor = AdornerCursor.Text,
                ToolTip = "Type the text of a new marker",
            },
        ];

        private IDesignerHost Host => (IDesignerHost)GetService(typeof(IDesignerHost))!;

        /// <summary>The markers beside this one (those of its parent), from the top.</summary>
        private List<Marker> Markers => Control.Parent == null ? [] : [.. Control.Parent.Controls.OfType<Marker>().Where(m => m.Site != null).OrderBy(m => m.Top).ThenBy(m => m.Left)];

        /// <summary>The caption's entry ended: the text is set when it differs (one undo step), and a key may go on to a neighbour's entry.</summary>
        private void EnterCaption(TextEntry entry)
        {
            if (entry.Text != Control.Text)
            {
                SetProperty(nameof(Marker.Text), entry.Text);
            }

            int step = entry.Key is TextEntryKey.Tab or TextEntryKey.Down ? 1 : entry.Key is TextEntryKey.BackTab or TextEntryKey.Up ? -1 : 0;
            List<Marker> markers = Markers;
            int next = markers.IndexOf((Marker)Control) + step;
            if (step != 0 && next >= 0 && next < markers.Count)
            {
                EditNext(entry, markers[next], "caption");
            }
        }

        /// <summary>The "Type Here" entry ended: a text creates a marker under the last one; without one nothing happens.</summary>
        private void EnterNew(TextEntry entry)
        {
            if (entry.Text.Trim().Length == 0 || Control.Parent == null)
            {
                return;
            }

            Marker marker = (Marker)Host.CreateComponent(typeof(Marker));
            marker.Location = new Point(Control.Left, Markers.Max(m => m.Bottom) + 6);
            marker.Text = entry.Text;
            Control.Parent.Controls.Add(marker);

            // Enter goes on with the new marker's own "Type Here"; Tab opens its caption again. Other ends select it only.
            string? opens = entry.Key == TextEntryKey.Enter ? "new" : entry.Key == TextEntryKey.Tab ? "caption" : null;
            if (opens != null)
            {
                EditNext(entry, marker, opens);
            }
            else
            {
                Select(marker);

                // Shift+Tab asks for this marker's caption again, which is not offered once the new marker is the
                // selection: an entry that is not offered is not opened, and nothing else happens.
                if (entry.Key == TextEntryKey.BackTab)
                {
                    entry.EditNext = "caption";
                }
            }
        }

        /// <summary>Selects a marker (its entries are offered while it is selected) and asks for one of them to open.</summary>
        private void EditNext(TextEntry entry, Marker marker, string adorner)
        {
            Select(marker);
            entry.EditNext = adorner;
            entry.EditNextComponent = marker;
        }

        private void Select(Marker marker)
            => (GetService(typeof(ISelectionService)) as ISelectionService)?.SetSelectedComponents(new object[] { marker });
    }
}
