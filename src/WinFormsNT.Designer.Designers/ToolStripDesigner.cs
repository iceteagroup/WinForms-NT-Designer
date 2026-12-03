// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.ComponentModel;
using System.ComponentModel.Design;
using System.Drawing;
using System.Windows.Forms;
using System.Windows.Forms.Design;

namespace WinFormsNT.Design.Designers;

/// <summary>
///  Tool strips, menu strips and status strips: a smart tag adds items, and the drop-downs on the way to a
///  selected item are open while designing: the designer follows the selection
///  service, shows the drop-down of every item between the strip and the selected item, and the selected item's own
///  when it has items; when the selection leaves the strip they close. An open drop-down is view state: nothing is
///  written, and no property of a drop-down is changed (it may be a designed component, a context menu strip given
///  to an item): while one is open for the designer, its closing is cancelled unless the designer closes it.
///  <para>
///   Menus and strips are edited in place, with input
///   adorners only. Each level shown (the strip, and every drop-down open on the way to the selection) ends in a
///   "Type Here" entry with a drop-down button beside it that lists the kinds of item the level takes; a selected item
///   that can have a sub-menu and has none gets the entry of that future menu (under an item of a strip across the
///   form, beside an item of a menu). A text typed creates an item, "-" a separator. A selected item's caption is
///   typed over it (a click on it, or a character typed), and its menu inserts an item before it, toggles Enabled
///   and Checked and opens the editor of its drop-down items. Adorners of an item name the item as their component.
///  </para>
///  <para>
///   An item is dragged to another place as a component: the strip offers it drop slots, one for each place
///   in every level shown that takes its kind, marked by a bar where it would come to lie, and the drop puts it
///   there (<see cref="GetDropSlots"/>, <see cref="OnDrop"/>). On a strip that lays its items out from both ends
///   (<c>Alignment</c>) a place belongs to one end, and the item dropped there is aligned to it.
///  </para>
///  <para>
///   An inherited strip is offered what the derived form can write: the "Type Here" entries and the kinds'
///   buttons of the levels whose items the base class gives (they add after the base's items), and the
///   captions, menus and drags of the form's own items; nothing for an item of the base class. While a language other
///   than the default is shown, no level has an entry (the structure is the default language's).
///  </para>
/// </summary>
public class ToolStripDesigner : ControlDesigner, IInheritedAdorners
{
    /// <summary>The adorners of the last <see cref="InputAdorners"/> that are offered on an inherited strip or for an inherited item.</summary>
    private readonly HashSet<InputAdorner> _offeredWhenInherited = new(ReferenceEqualityComparer.Instance);

    /// <summary>The drop-downs this designer opened, in the order it opened them (one before those that hang from it).</summary>
    private readonly List<ToolStripDropDown> _opened = [];

    /// <summary>The drop-down the designer is closing now: the one closing that is not cancelled.</summary>
    private ToolStripDropDown? _closing;
    private ISelectionService? _selection;

    /// <inheritdoc/>
    public override IReadOnlyList<DesignerActionList> ActionLists => [new ToolStripActions((ToolStrip)Control)];

    /// <inheritdoc/>
    public override void Initialize(IComponent component)
    {
        base.Initialize(component);
        _selection = GetService(typeof(ISelectionService)) as ISelectionService;
        if (_selection is not null)
        {
            _selection.SelectionChanged += OnSelectionChanged;
        }
    }

    /// <inheritdoc/>
    protected override void Dispose(bool disposing)
    {
        if (disposing && _selection is not null)
        {
            _selection.SelectionChanged -= OnSelectionChanged;
            _selection = null;
            Show([]);
        }

        base.Dispose(disposing);
    }

    private void OnSelectionChanged(object? sender, EventArgs e)
        => Show(_selection is null ? [] : OpenFor((ToolStrip)Control, [.. _selection.GetSelectedComponents().OfType<ToolStripItem>()]));

    /// <summary>
    ///  The items of <paramref name="strip"/> whose drop-downs are open for a selection, from the strip outwards: for
    ///  each selected item of the strip (at any depth), the items between the strip and it, and the item itself when
    ///  it has drop-down items. None for a strip that is not shown (on a hidden tab page) or is itself a drop-down
    ///  (a context menu strip of the tray has no place on the form), and none for an item that is not shown.
    /// </summary>
    private static IReadOnlyList<ToolStripDropDownItem> OpenFor(ToolStrip strip, IReadOnlyList<ToolStripItem> selected)
    {
        List<ToolStripDropDownItem> open = [];
        if (strip is ToolStripDropDown || !strip.Visible)
        {
            return open;
        }

        foreach (ToolStripItem item in selected)
        {
            // The way from the strip down to the item, through the drop-downs of its items (found from the strip: a
            // drop-down that was never shown does not say which item opens it). An item of another strip opens nothing here.
            List<ToolStripDropDownItem> path = [];
            if (!item.Available || !Find(strip.Items, item, path, 0))
            {
                continue;
            }

            if (item is ToolStripDropDownItem own && own.HasDropDownItems)
            {
                path.Add(own);
            }

            open.AddRange(path.Where(p => !open.Contains(p)));
        }

        return open;

        // Whether the item is among these items or below one of them that is shown; the items on the way are added to the path.
        static bool Find(ToolStripItemCollection items, ToolStripItem item, List<ToolStripDropDownItem> path, int depth)
        {
            if (items.Contains(item))
            {
                return true;
            }

            foreach (ToolStripDropDownItem opener in items.OfType<ToolStripDropDownItem>())
            {
                if (depth < 64 && opener.Available && opener.HasDropDown)
                {
                    path.Add(opener);
                    if (Find(opener.DropDown.Items, item, path, depth + 1))
                    {
                        return true;
                    }

                    path.RemoveAt(path.Count - 1);
                }
            }

            return false;
        }
    }

    /// <summary>Shows the drop-downs of <paramref name="items"/> (in their order: a parent before its child) and closes the others this designer opened.</summary>
    private void Show(IReadOnlyList<ToolStripDropDownItem> items)
    {
        // The deepest first: a drop-down goes before the one it hangs from.
        for (int i = _opened.Count - 1; i >= 0; i--)
        {
            ToolStripDropDown dropDown = _opened[i];
            if (items.Any(item => item.HasDropDown && item.DropDown == dropDown))
            {
                continue;
            }

            _opened.RemoveAt(i);
            dropDown.Closing -= OnClosing;
            if (!dropDown.IsDisposed)
            {
                _closing = dropDown;
                try
                {
                    dropDown.Close();
                }
                finally
                {
                    _closing = null;
                }
            }
        }

        foreach (ToolStripDropDownItem item in items)
        {
            ToolStripDropDown dropDown = item.DropDown;
            if (!_opened.Contains(dropDown))
            {
                // Nothing closes it but this designer: not a click elsewhere, nor another window taking the focus.
                _opened.Add(dropDown);
                dropDown.Closing += OnClosing;
            }

            if (!dropDown.Visible)
            {
                item.ShowDropDown();
            }
        }
    }

    private void OnClosing(object? sender, ToolStripDropDownClosingEventArgs e)
    {
        if (!ReferenceEquals(sender, _closing))
        {
            e.Cancel = true;
        }
    }

    /// <summary>The text of a "Type Here" entry.</summary>
    internal const string TypeHere = "Type Here";

    /// <summary>The size of a "Type Here" entry that has no item to take its size from, and the width of the drop-down button beside one.</summary>
    private const int EntryWidth = 84, EntryHeight = 22, KindWidth = 16;

    /// <summary>
    ///  A level of the strip that is shown: the strip itself (<see cref="Opener"/> is null), or the drop-down of an
    ///  item. <see cref="Offset"/> is where its top-left corner is from the strip's; <see cref="Shown"/> is false for
    ///  the menu an item does not have yet (its first item creates it).
    /// </summary>
    private sealed record Level(ToolStripDropDownItem? Opener, ToolStrip Strip, Point Offset, bool Shown)
    {
        public ToolStripItemCollection Items => Opener is { } opener && !Shown ? opener.DropDownItems : Strip.Items;

        /// <summary>Whether the items lie side by side: a strip across the form; never a drop-down.</summary>
        public bool Horizontal => Opener is null && Strip.Orientation == Orientation.Horizontal;

        /// <summary>Whether the items of a strip across the form run from right to left.</summary>
        public bool Reversed => Horizontal && Strip.RightToLeft == RightToLeft.Yes;

        public Rectangle Bounds => new(Offset, Strip.Size);

        public Rectangle BoundsOf(ToolStripItem item) => new(Offset.X + item.Bounds.X, Offset.Y + item.Bounds.Y, item.Bounds.Width, item.Bounds.Height);

        /// <summary>The kinds of item the level takes.</summary>
        public IReadOnlyList<StripItemKind> Kinds => StripItems.Kinds(Opener is null ? Strip : null);
    }

    /// <summary>The design's values the built-in designers read; null outside the designer server.</summary>
    private IDesignValues? Values => GetService(typeof(IDesignValues)) as IDesignValues;

    /// <summary>
    ///  How many of a level's first items are the base class's: 0 when its collection is not an
    ///  inherited component's, null when nothing can be added to it here (the base keeps it read-only, its items could
    ///  not be read, or a language other than the default is shown).
    /// </summary>
    private int? BaseCount(Level level)
    {
        if (Values is not { } values)
        {
            return 0;
        }

        if (values.StructureFixed)
        {
            return null;
        }

        (IComponent owner, string member) = CollectionOf(level);
        return values.InheritanceOf(owner) switch
        {
            InheritanceLevel.NotInherited => 0,
            InheritanceLevel.Inherited => values.BaseItems(owner, member)?.Count,
            _ => null,
        };
    }

    /// <summary>Whether a component comes from the base class (an item of the base's strip: nothing of it is changed here).</summary>
    private bool IsInherited(IComponent component) => Values?.InheritanceOf(component) is { } level && level != InheritanceLevel.NotInherited;

    /// <inheritdoc/>
    bool IInheritedAdorners.OfferedWhenInherited(InputAdorner adorner) => _offeredWhenInherited.Contains(adorner);

    private IDesignerHost Host => (IDesignerHost)(GetService(typeof(IDesignerHost)) ?? throw new InvalidOperationException("The design has no designer host."));

    private bool IsDesigned(IComponent component) => component.Site is { } site && ReferenceEquals(site.Container, Component.Site?.Container);

    private static string NameOf(IComponent component) => component.Site!.Name!;

    /// <summary>The designed items of a level that are shown, in their order.</summary>
    private List<ToolStripItem> ShownItems(Level level) => [.. level.Items.Cast<ToolStripItem>().Where(i => i.Visible && IsDesigned(i))];

    /// <summary>The levels shown: the strip, then the drop-downs this designer has open, one before those that hang from it.</summary>
    private List<Level> Levels()
    {
        ToolStrip strip = (ToolStrip)Control;
        List<Level> levels = [new Level(null, strip, Point.Empty, Shown: true)];
        Point origin = Control.Parent is { } parent ? parent.PointToScreen(Control.Location) : Control.Location;
        foreach (ToolStripDropDown dropDown in _opened)
        {
            if (dropDown is { Visible: true, IsDisposed: false, OwnerItem: ToolStripDropDownItem opener } && IsDesigned(opener))
            {
                levels.Add(new Level(opener, dropDown, new Point(dropDown.Left - origin.X, dropDown.Top - origin.Y), Shown: true));
            }
        }

        return levels;
    }

    /// <summary>Whether an item is among these items or in a menu below one of them.</summary>
    private static bool Holds(ToolStripItemCollection items, ToolStripItem item, int depth)
        => items.Contains(item) || (depth < 64 && items.OfType<ToolStripDropDownItem>().Any(opener => opener.HasDropDown && Holds(opener.DropDown.Items, item, depth + 1)));

    /// <summary>The level an item's first drop-down item goes into: the menu it does not show yet.</summary>
    private static Level FutureLevel(ToolStripDropDownItem opener) => new(opener, opener.Owner!, Point.Empty, Shown: false);

    /// <summary>
    ///  The component whose property holds a level's items, and that property: the item that opens the menu
    ///  (<c>DropDownItems</c>), or the strip (<c>Items</c>): also a designed context menu strip an item has as its
    ///  drop-down, shown or not, whose items are its own.
    /// </summary>
    private (IComponent Owner, string Member) CollectionOf(Level level)
        => level.Opener is not { } opener ? (level.Strip, nameof(ToolStrip.Items))
            : opener.HasDropDown && IsDesigned(opener.DropDown) ? (opener.DropDown, nameof(ToolStrip.Items))
            : (opener, nameof(ToolStripDropDownItem.DropDownItems));

    /// <inheritdoc/>
    public override IReadOnlyList<InputAdorner> InputAdorners
    {
        get
        {
            _offeredWhenInherited.Clear();

            // A context menu strip has no place on the form; a strip that is not shown has nothing to type on.
            if (Control is ToolStripDropDown || !Control.Visible || !IsDesigned(Control))
            {
                return [];
            }

            // Every adorner here is offered while the strip or something in it is selected: nothing is built otherwise.
            ToolStrip strip = (ToolStrip)Control;
            if (_selection is null || !_selection.GetSelectedComponents().Cast<object>().Any(s => ReferenceEquals(s, strip) || (s is ToolStripItem item && Holds(strip.Items, item, 0))))
            {
                return [];
            }

            List<InputAdorner> adorners = [];
            foreach (Level level in Levels())
            {
                List<ToolStripItem> shown = ShownItems(level);
                bool canAdd = BaseCount(level) is not null;
                foreach (ToolStripItem item in shown)
                {
                    Rectangle bounds = level.BoundsOf(item);
                    string name = NameOf(item);
                    IReadOnlyList<AdornerMenuItem> menu = ItemMenu(level, item, canAdd);
                    TextAdorner adorner = StripItems.HasCaption(item)
                        ? new TextAdorner("text:" + name, bounds, entry => EnterCaption(level, item, entry))
                        {
                            Component = item,
                            Text = item.Text ?? "",
                            Activation = TextActivation.ClickWhenSelected | TextActivation.Typing,
                            Menu = menu,
                        }
                        // No caption to type (a separator, a combo box): the region only carries the item's menu.
                        : new TextAdorner("menu:" + name, bounds, _ => { }) { Component = item, Activation = TextActivation.None, Menu = menu };
                    adorners.Add(adorner);

                    // The form's own item on an inherited strip is the form's to change; one of the base class's is not.
                    if (!IsInherited(item))
                    {
                        _offeredWhenInherited.Add(adorner);
                    }
                }

                // After the last item: to its right, or to its left on a strip that runs from right to left.
                Rectangle last = shown.Count > 0 ? level.BoundsOf(shown[^1]) : Rectangle.Empty;
                int width = EntryWidth + KindWidth;
                Rectangle box = level.Opener is not null ? new Rectangle(level.Bounds.Left, level.Bounds.Bottom, Math.Max(level.Bounds.Width, width), EntryHeight)
                    : level.Horizontal ? new Rectangle(shown.Count == 0 ? (level.Reversed ? Control.Width - 4 - width : 4) : level.Reversed ? last.Left - 2 - width : last.Right + 2, shown.Count > 0 ? last.Top : 2, width, shown.Count > 0 ? last.Height : Math.Max(12, Control.Height - 4))
                    : new Rectangle(2, shown.Count > 0 ? last.Bottom + 2 : 4, Math.Max(EntryWidth + KindWidth, Control.Width - 4), EntryHeight);
                AddEntry(adorners, level, box);

                // The menu a selected item does not have yet: under an item of a strip across the form, beside one of a menu.
                foreach (ToolStripDropDownItem opener in shown.OfType<ToolStripDropDownItem>())
                {
                    if (!opener.HasDropDownItems && !(opener.HasDropDown && opener.DropDown.Visible))
                    {
                        Rectangle at = level.BoundsOf(opener);
                        AddEntry(adorners, FutureLevel(opener), level.Horizontal
                            ? new Rectangle(at.Left, level.Bounds.Bottom, EntryWidth + KindWidth, EntryHeight)
                            : new Rectangle(level.Bounds.Right, at.Top, EntryWidth + KindWidth, EntryHeight));
                    }
                }
            }

            return adorners;
        }
    }

    /// <summary>The id of a level's "Type Here" entry: <c>new</c> for the strip's, <c>new:fileMenu</c> for the menu of an item.</summary>
    private static string EntryId(Level level) => level.Opener is { } opener ? "new:" + NameOf(opener) : "new";

    /// <summary>
    ///  A level's "Type Here" entry in <paramref name="box"/>, with the drop-down button that lists the kinds of item
    ///  at its right end. Both are offered while the strip (for a menu: the item that opens it) or something in it is
    ///  selected. A character typed while the strip itself is selected starts its entry.
    /// </summary>
    private void AddEntry(List<InputAdorner> adorners, Level level, Rectangle box)
    {
        // None where the derived form cannot add: a collection the base keeps read-only or whose items could
        // not be read, and any level while a language other than the default is shown. Where it can, the entry is
        // offered on an inherited strip too: what it adds goes after the base's items.
        if (BaseCount(level) is null)
        {
            return;
        }

        string id = EntryId(level);
        TextAdorner entry = new(id, new Rectangle(box.X, box.Y, box.Width - KindWidth, box.Height), entry => EnterNew(level, entry))
        {
            Component = level.Opener,
            Scope = AdornerScope.SelectedWithin,
            Placeholder = TypeHere,
            Look = AdornerLook.Placeholder,
            Cursor = AdornerCursor.Text,
            Activation = level.Opener is null ? TextActivation.Click | TextActivation.Typing : TextActivation.Click,
            ToolTip = "Type the text of a new item (\"-\" for a separator)",
        };

        // Its click is the page's: the button's menu opens; the choice runs the menu item's callback.
        ClickAdorner kinds = new("kind" + id[3..], new Rectangle(box.Right - KindWidth, box.Y, KindWidth, box.Height), () => { })
        {
            Component = level.Opener,
            Scope = AdornerScope.SelectedWithin,
            Look = AdornerLook.Button,
            Icon = AdornerIcon.DropDown,
            Cursor = AdornerCursor.Pointer,
            ToolTip = "Choose the kind of item to add",
            Menu = [.. level.Kinds.Select(kind => new AdornerMenuItem(kind.Label, () => Select(Insert(level, StripItems.Create(Host, kind.Type), null))))],
        };
        adorners.Add(entry);
        adorners.Add(kinds);
        _offeredWhenInherited.Add(entry);
        _offeredWhenInherited.Add(kinds);
    }

    /// <summary>
    ///  A "Type Here" entry ended: a text creates an item at the end of the level and selects it; nothing was typed,
    ///  nothing happens. The item is a menu item in a menu and the first kind the strip takes otherwise. Then the key
    ///: Enter and the down arrow go on downwards (the new item's own menu from a strip across the form, the
    ///  same menu's entry again in a menu), Tab goes on sideways (the strip's entry again, the new item's own menu
    ///  from a menu).
    /// </summary>
    private void EnterNew(Level level, TextEntry entry)
    {
        string text = entry.Text.Trim();
        if (text.Length == 0)
        {
            return;
        }

        ToolStripItem item = Insert(level, StripItems.CreateTyped(Host, level.Kinds[0].Type, text), null);
        Select(item);
        bool down = entry.Key is TextEntryKey.Enter or TextEntryKey.Down;
        if (down || entry.Key == TextEntryKey.Tab)
        {
            entry.EditNext = item is ToolStripDropDownItem own && down == level.Horizontal ? EntryId(FutureLevel(own)) : EntryId(level);
        }
    }

    /// <summary>
    ///  An item's caption entry ended: the text is set when it differs. An entry left empty keeps the caption it had,
    ///  and "-" does not turn an item into a separator (both as is usual: nothing is changed). Then the key:
    ///  Enter, Tab and the down arrow go on to the next item of the level and open its caption (so what is typed next
    ///  goes into it), or the level's "Type Here" after the last one; from an item of a strip across the form, Enter
    ///  and the down arrow go into its menu instead (its first item, or the entry of the menu it does not have yet).
    ///  Shift+Tab and the up arrow go back to the item before. An item without a caption (a separator) is selected only.
    /// </summary>
    private void EnterCaption(Level level, ToolStripItem item, TextEntry entry)
    {
        string text = entry.Text.Trim();
        if (text.Length > 0 && text != "-" && entry.Text != (item.Text ?? ""))
        {
            SetProperty(item, nameof(ToolStripItem.Text), entry.Text);
        }

        if (entry.Key == TextEntryKey.None)
        {
            return;
        }

        List<ToolStripItem> shown = ShownItems(level);
        int index = shown.IndexOf(item);
        if (entry.Key is TextEntryKey.BackTab or TextEntryKey.Up)
        {
            if (index > 0)
            {
                Edit(entry, shown[index - 1]);
            }
        }
        else if (level.Horizontal && entry.Key != TextEntryKey.Tab && item is ToolStripDropDownItem opener)
        {
            if (opener.DropDownItems.Cast<ToolStripItem>().FirstOrDefault(IsDesigned) is { } first)
            {
                Edit(entry, first);
            }
            else
            {
                entry.EditNext = EntryId(FutureLevel(opener));
            }
        }
        else if (index >= 0 && index + 1 < shown.Count)
        {
            Edit(entry, shown[index + 1]);
        }
        else
        {
            entry.EditNext = EntryId(level);
        }
    }

    /// <summary>Selects an item and asks for its caption's entry to open next (it is offered while the item is selected).</summary>
    private void Edit(TextEntry entry, ToolStripItem item)
    {
        Select(item);
        if (StripItems.HasCaption(item))
        {
            entry.EditNext = "text:" + NameOf(item);
        }
    }

    /// <summary>Puts a new item into a level, at <paramref name="index"/> or at its end, and tells the change service.</summary>
    private ToolStripItem Insert(Level level, ToolStripItem item, int? index)
    {
        if (index is { } at)
        {
            level.Items.Insert(at, item);
        }
        else
        {
            level.Items.Add(item);
        }

        Announce(level);
        return item;
    }

    /// <summary>
    ///  The collection of a level changed: its owner's property is announced, which the host writes again in the new
    ///  order. The owner is the item that opens the menu (<c>DropDownItems</c>), or the strip (<c>Items</c>): also a
    ///  designed context menu strip an item has as its drop-down, shown or not, whose items are its own.
    /// </summary>
    private void Announce(Level level)
    {
        (IComponent owner, string member) = CollectionOf(level);
        StripItems.Announce(Component, owner, member);
    }

    private void Select(IComponent component) => _selection?.SetSelectedComponents(new object[] { component });

    /// <summary>A place a dragged item may take (a drop slot's tag): the level, the index among its items counted without the dragged one, and the end the item is aligned to there (null: as it is).</summary>
    private sealed record Place(Level Level, int Index, ToolStripItemAlignment? Alignment);

    /// <summary>
    ///  The places a strip offers one of its items that is dragged: in every
    ///  level shown (the strip, and each open menu: also another than the item's own, but never its own menu or one
    ///  below it) that takes the item's kind, one place before each item and one after the last. A point belongs to
    ///  the place before the first item whose middle lies after it, across the whole level, and the mark is
    ///  a bar where the item would come to lie. The deepest level comes first: where two overlap, the menu on top is
    ///  meant. None for a component that is no item of this strip.
    /// </summary>
    /// <param name="dragged">The component being dragged.</param>
    /// <returns>The slots, the deepest level's first.</returns>
    public override IReadOnlyList<DropSlot> GetDropSlots(IComponent dragged)
    {
        if (dragged is not ToolStripItem item || Control is ToolStripDropDown || !Control.Visible || !IsDesigned(item))
        {
            return [];
        }

        List<Level> levels = Levels();
        if (levels.Find(l => l.Items.Contains(item)) is not { } from)
        {
            return [];
        }

        List<DropSlot> slots = [];
        for (int i = levels.Count - 1; i >= 0; i--)
        {
            Level level = levels[i];
            // Another level takes the kinds of item it offers: no separator on a menu strip, no button in a menu.
            if (IsBelow(level, item) || (!ReferenceEquals(from.Items, level.Items) && !level.Kinds.Any(kind => kind.Type == item.GetType()))
                || BaseCount(level) is not { } baseCount)
            {
                continue;
            }

            AddSlots(slots, level, item, baseCount);
        }

        return slots;
    }

    /// <summary>
    ///  The slots of one level. Its items lie along one axis (across the form, or downwards), and the places are
    ///  worked out from where the items are, so a strip that runs from right to left needs no rule of its own. A strip
    ///  that stacks its items lays those with <c>Alignment = Right</c> out from its far end, the first of them
    ///  outermost: then the level has two groups, each with its own places, and the space between them is
    ///  shared halfway; an item dropped in a group's place is aligned as the group is. A group only exists while an
    ///  item is in it (the dragged one counts), so no drop aligns an item to an end where nothing is.
    /// </summary>
    private void AddSlots(List<DropSlot> slots, Level level, ToolStripItem dragged, int baseCount)
    {
        bool horizontal = level.Horizontal;
        Rectangle bounds = level.Bounds;
        int Start(Rectangle r) => horizontal ? r.X : r.Y;
        int End(Rectangle r) => horizontal ? r.Right : r.Bottom;
        Rectangle Along(int from, int to, Rectangle across) => horizontal ? new Rectangle(from, across.Y, to - from, across.Height) : new Rectangle(across.X, from, across.Width, to - from);
        int Middle(ToolStripItem i)
        {
            Rectangle r = level.BoundsOf(i);
            return Start(r) + ((End(r) - Start(r)) / 2);
        }

        // The collection without the dragged item: a place's index is counted in it.
        List<ToolStripItem> list = [.. level.Items.Cast<ToolStripItem>().Where(i => i != dragged)];
        List<ToolStripItem> shown = [.. ShownItems(level).Where(i => i != dragged)];
        bool grouped = level.Opener is null
            && level.Strip.LayoutStyle is ToolStripLayoutStyle.StackWithOverflow or ToolStripLayoutStyle.HorizontalStackWithOverflow or ToolStripLayoutStyle.VerticalStackWithOverflow
            && ShownItems(level).Any(i => i.Alignment == ToolStripItemAlignment.Right);

        // One group's places, between the coordinates from and to. Its items are put in the order they lie in;
        // ascending: whether that is the order of the collection. atEnd: the group is laid out from the level's end.
        void Group(List<ToolStripItem> group, bool ascending, ToolStripItemAlignment? alignment, int from, int to, bool atEnd)
        {
            group.Sort((a, b) => Start(level.BoundsOf(a)).CompareTo(Start(level.BoundsOf(b))));
            for (int k = 0; k <= group.Count; k++)
            {
                // The index: before the item that follows in the collection, or after the one that goes before.
                int index = group.Count == 0 ? list.Count
                    : ascending ? (k < group.Count ? list.IndexOf(group[k]) : list.IndexOf(group[^1]) + 1)
                    : k > 0 ? list.IndexOf(group[k - 1]) : list.IndexOf(group[0]) + 1;

                // On an inherited strip the base class's items come first: a place before the last of
                // them is taken after it when only items that lie elsewhere (in the other group, or not shown) are
                // between, which shows the item in the same place; otherwise it is not offered.
                if (index < baseCount)
                {
                    if (!list.Skip(index).Take(baseCount - index).All(i => !group.Contains(i)))
                    {
                        continue;
                    }

                    index = baseCount;
                }
                int zoneFrom = k == 0 ? from : Math.Max(from, Middle(group[k - 1])), zoneTo = k == group.Count ? to : Math.Min(to, Middle(group[k]));
                if (zoneTo <= zoneFrom)
                {
                    continue;
                }

                // The bar: before the item that follows, after the last one, or at the group's end of the level when it is empty.
                Rectangle beside = group.Count == 0 ? Rectangle.Inflate(bounds, horizontal ? 0 : -2, horizontal ? -2 : 0) : level.BoundsOf(group[Math.Min(k, group.Count - 1)]);
                int bar = group.Count == 0 ? (atEnd ? to - 2 - LayoutSlots.BarSize : from + 2)
                    : k < group.Count ? Start(beside) - (LayoutSlots.BarSize / 2)
                    : End(beside) - (LayoutSlots.BarSize / 2);
                bar = Math.Clamp(bar, Start(bounds), Math.Max(Start(bounds), End(bounds) - LayoutSlots.BarSize));
                slots.Add(new DropSlot(Along(zoneFrom, zoneTo, bounds), Along(bar, bar + LayoutSlots.BarSize, beside), new Place(level, index, alignment)));
            }
        }

        if (!grouped)
        {
            Group(shown, !level.Reversed, null, Start(bounds), End(bounds), atEnd: level.Reversed);
            return;
        }

        // The group at the level's near end (where its coordinates begin) and the one at its far end: the items
        // aligned Left and Right, the other way round on a strip that runs from right to left.
        ToolStripItemAlignment nearSide = level.Reversed ? ToolStripItemAlignment.Right : ToolStripItemAlignment.Left;
        ToolStripItemAlignment farSide = level.Reversed ? ToolStripItemAlignment.Left : ToolStripItemAlignment.Right;
        List<ToolStripItem> near = [.. shown.Where(i => i.Alignment == nearSide)], far = [.. shown.Where(i => i.Alignment == farSide)];
        bool hasNear = near.Count > 0 || dragged.Alignment == nearSide, hasFar = far.Count > 0 || dragged.Alignment == farSide;
        int split = !hasFar ? End(bounds) : !hasNear ? Start(bounds)
            : ((near.Count > 0 ? near.Max(i => End(level.BoundsOf(i))) : Start(bounds)) + (far.Count > 0 ? far.Min(i => Start(level.BoundsOf(i))) : End(bounds))) / 2;
        if (hasNear)
        {
            // Laid out from the near end in the collection's order.
            Group(near, ascending: true, nearSide, Start(bounds), split, atEnd: false);
        }

        if (hasFar)
        {
            // Laid out from the far end: the first of them in the collection is the outermost.
            Group(far, ascending: false, farSide, split, End(bounds), atEnd: true);
        }
    }

    /// <summary>
    ///  An item was dropped in one of the slots: it goes to the slot's place, in its level or from another, and
    ///  is aligned to the end of the strip the place belongs to. The designer announces the collections it
    ///  changed and the host writes them. A drop on the place the item has changes nothing.
    /// </summary>
    /// <param name="dragged">The item dropped.</param>
    /// <param name="slot">One of the slots <see cref="GetDropSlots"/> returned for it.</param>
    public override void OnDrop(IComponent dragged, DropSlot slot)
    {
        ArgumentNullException.ThrowIfNull(slot);
        if (dragged is not ToolStripItem item || slot.Tag is not Place place || Levels().Find(l => l.Items.Contains(item)) is not { } from)
        {
            return;
        }

        ToolStripItemCollection source = from.Items, target = place.Level.Items;
        if (ReferenceEquals(source, target))
        {
            // The index is counted without the item: the one it has now is no move.
            if (place.Index != source.IndexOf(item))
            {
                source.Remove(item);
                target.Insert(Math.Min(place.Index, target.Count), item);
                Announce(place.Level);
            }
        }
        else
        {
            source.Remove(item);
            target.Insert(Math.Min(place.Index, target.Count), item);
            Announce(from);
            Announce(place.Level);
        }

        if (place.Alignment is { } alignment && item.Alignment != alignment)
        {
            SetProperty(item, nameof(ToolStripItem.Alignment), alignment);
        }
    }

    /// <summary>Whether a level is an item's own menu or one below it: an item is not dropped into itself.</summary>
    private static bool IsBelow(Level level, ToolStripItem item)
    {
        ToolStripItem? opener = level.Opener;
        for (int depth = 0; opener is not null && depth < 64; depth++)
        {
            if (ReferenceEquals(opener, item))
            {
                return true;
            }

            opener = opener.OwnerItem;
        }

        return false;
    }

    /// <summary>
    ///  An item's menu, above the surface menu's own items (which delete it): Insert
    ///  with the kinds the level takes (the new item goes before this one and is selected), Enabled and Checked with
    ///  their marks, and the editor of its drop-down items, which the host opens when the callback has ended.
    /// </summary>
    private List<AdornerMenuItem> ItemMenu(Level level, ToolStripItem item, bool canAdd)
    {
        // Insert only where an item can be added (not in a language), before one of the form's own items.
        List<AdornerMenuItem> menu = !canAdd || IsInherited(item) ? [] :
        [
            new AdornerMenuItem("Insert", null)
            {
                Items = [.. level.Kinds.Select(kind => new AdornerMenuItem(kind.Label, () => Select(Insert(level, StripItems.Create(Host, kind.Type), level.Items.IndexOf(item)))))],
            },
            AdornerMenuItem.Separator,
        ];

        // Enabled is not applied while designing: the design answers what the code sets.
        bool enabled = (GetService(typeof(IDesignValues)) as IDesignValues)?.GetValue(item, nameof(ToolStripItem.Enabled)) as bool? ?? item.Enabled;
        menu.Add(new AdornerMenuItem("Enabled", () => SetProperty(item, nameof(ToolStripItem.Enabled), !enabled)) { Checked = enabled });
        if (TypeDescriptor.GetProperties(item)["Checked"] is { IsReadOnly: false } isChecked && isChecked.PropertyType == typeof(bool))
        {
            bool now = isChecked.GetValue(item) is true;
            menu.Add(new AdornerMenuItem("Checked", () =>
            {
                // With its CheckState, as Visual Studio writes a checked item.
                SetProperty(item, "Checked", !now);
                if (TypeDescriptor.GetProperties(item)["CheckState"] is { IsReadOnly: false } state && state.PropertyType == typeof(CheckState))
                {
                    SetProperty(item, "CheckState", now ? CheckState.Unchecked : CheckState.Checked);
                }
            })
            {
                Checked = now,
            });
        }

        if (item is ToolStripDropDownItem opener)
        {
            menu.Add(AdornerMenuItem.Separator);
            menu.Add(new AdornerMenuItem("Edit DropDownItems...", () => (GetService(typeof(IUIService)) as IUIService)?.ShowComponentEditor(opener.DropDownItems, Control)));
        }

        return menu;
    }
}
