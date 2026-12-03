using WinFormsNT.Design;

namespace Vendor.Gauges.Design
{
    /// <summary>The rack's designer: a rack from the toolbox comes with a deck, and the deck with a dial at 25 (API level 2).</summary>
    public class RackDesigner : ParentControlDesigner
    {
        public override void InitializeNewComponent(NewComponentValues values)
        {
            NewComponentValues deck = values.AddChild(typeof(Deck));
            deck.Set("Location", new System.Drawing.Point(8, 8));
            deck.AddChild(typeof(Dial)).Set(nameof(Dial.Value), 25);
        }
    }
}
