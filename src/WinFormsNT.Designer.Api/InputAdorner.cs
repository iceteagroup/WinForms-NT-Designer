// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.ComponentModel;
using System.Drawing;

namespace WinFormsNT.Design;

/// <summary>The pointer's cursor over an input adorner (API level 2).</summary>
public enum AdornerCursor
{
    /// <summary>The surface's own cursor.</summary>
    Default,

    /// <summary>A hand: something to click.</summary>
    Pointer,

    /// <summary>A horizontal resize cursor.</summary>
    SizeHorizontal,

    /// <summary>A vertical resize cursor.</summary>
    SizeVertical,

    /// <summary>A move cursor.</summary>
    Move,

    /// <summary>A text cursor.</summary>
    Text,
}

/// <summary>What the designer's page draws for an input adorner, in its theme colors (API level 2).</summary>
public enum AdornerLook
{
    /// <summary>Nothing: pair it with a painted <see cref="Adorner"/>, or leave the region invisible.</summary>
    None,

    /// <summary>A line along the adorner's longer side.</summary>
    Line,

    /// <summary>An outlined box.</summary>
    Box,

    /// <summary>A button, with the text or icon of a <see cref="ClickAdorner"/>.</summary>
    Button,

    /// <summary>A dashed box with the placeholder of a <see cref="TextAdorner"/>.</summary>
    Placeholder,
}

/// <summary>When an input adorner is offered (API level 2).</summary>
public enum AdornerScope
{
    /// <summary>While the designer's component is selected.</summary>
    Selected,

    /// <summary>While the component, or something it contains or owns, is selected.</summary>
    SelectedWithin,

    /// <summary>Whenever the component is visible on the surface.</summary>
    Always,
}

/// <summary>The axis a <see cref="DragAdorner"/> moves along (API level 2).</summary>
public enum DragAxis
{
    /// <summary>Left and right: only the delta's X is used.</summary>
    Horizontal,

    /// <summary>Up and down: only the delta's Y is used.</summary>
    Vertical,

    /// <summary>Freely: both coordinates of the delta are used.</summary>
    Both,
}

/// <summary>The icon of a <see cref="ClickAdorner"/> drawn as a button (API level 2).</summary>
public enum AdornerIcon
{
    /// <summary>No icon.</summary>
    None,

    /// <summary>A plus sign.</summary>
    Add,

    /// <summary>An expand mark.</summary>
    Expand,

    /// <summary>A collapse mark.</summary>
    Collapse,

    /// <summary>A drop-down arrow.</summary>
    DropDown,
}

/// <summary>What opens the entry of a <see cref="TextAdorner"/> (API level 2).</summary>
[Flags]
public enum TextActivation
{
    /// <summary>Nothing opens it but <see cref="TextEntry.EditNext"/>.</summary>
    None = 0,

    /// <summary>A click on the adorner.</summary>
    Click = 1,

    /// <summary>A click on the adorner while its component is already selected.</summary>
    ClickWhenSelected = 2,

    /// <summary>A character typed while its component is selected (the character starts the text).</summary>
    Typing = 4,
}

/// <summary>What ended a text entry (API level 2).</summary>
public enum TextEntryKey
{
    /// <summary>No key: the entry lost the focus.</summary>
    None,

    /// <summary>Enter.</summary>
    Enter,

    /// <summary>Tab.</summary>
    Tab,

    /// <summary>Shift+Tab.</summary>
    BackTab,

    /// <summary>The up arrow.</summary>
    Up,

    /// <summary>The down arrow.</summary>
    Down,
}

/// <summary>
///  A region over a designer's control that takes the pointer or the keyboard (API level 2): it is dragged
///  (<see cref="DragAdorner"/>), clicked (<see cref="ClickAdorner"/>) or typed into (<see cref="TextAdorner"/>), and
///  may open a menu. The designer's page draws it and runs the gesture; the designer's callback then runs in the
///  designer server, inside a recorded change: whatever it changes through property descriptors,
///  <see cref="System.ComponentModel.Design.IDesignerHost"/> and
///  <see cref="System.ComponentModel.Design.IComponentChangeService"/> is written to the source as one undoable step.
///  A callback that changes nothing (it only opened a drop-down or expanded a node) writes nothing and adds no undo
///  step. The kinds are fixed: a vendor composes them and writes no client code.
/// </summary>
public abstract class InputAdorner
{
    private protected InputAdorner(string id, Rectangle bounds)
    {
        ArgumentException.ThrowIfNullOrEmpty(id);
        Id = id;
        Bounds = bounds;
    }

    /// <summary>
    ///  The adorner's name, unique and stable within its designer (for example <c>column:1</c>): it must name the same
    ///  thing each time the designer returns its adorners. The host prefixes the component's id.
    /// </summary>
    public string Id { get; }

    /// <summary>
    ///  Where the adorner is, relative to its control's top-left corner, in design units (as
    ///  <see cref="Adorner.Bounds"/>); it may lie outside the control.
    /// </summary>
    public Rectangle Bounds { get; }

    /// <summary>
    ///  The component the adorner stands for, when it is not the designer's own: a strip's designer declares the
    ///  caption entry and the menu of each of its items, and names the item here. <see cref="Scope"/>,
    ///  <see cref="TextActivation"/> ("while its component is selected") and the right-click <see cref="Menu"/> then
    ///  follow that component. Null (the default): the designer's component.
    /// </summary>
    public IComponent? Component { get; init; }

    /// <summary>The pointer's cursor over the adorner.</summary>
    public AdornerCursor Cursor { get; init; }

    /// <summary>What is drawn for the adorner (nothing by default).</summary>
    public AdornerLook Look { get; init; }

    /// <summary>When the adorner is offered (while the component is selected by default).</summary>
    public AdornerScope Scope { get; init; }

    /// <summary>A tooltip, or null.</summary>
    public string? ToolTip { get; init; }

    /// <summary>The items a right-click on the adorner shows, above the surface menu's own items (none by default).</summary>
    public IReadOnlyList<AdornerMenuItem> Menu { get; init; } = [];
}

/// <summary>
///  An input adorner dragged along an axis (a grid line, a splitter, a column's edge; API level 2). The page shows a
///  line or box following the pointer; on release <see cref="Dropped"/> runs with the distance dragged.
/// </summary>
public sealed class DragAdorner : InputAdorner
{
    /// <summary>Creates a drag adorner.</summary>
    /// <param name="id">The adorner's name, unique and stable within its designer.</param>
    /// <param name="bounds">Where it is, relative to the control's top-left corner, in design units.</param>
    /// <param name="axis">The axis it moves along.</param>
    /// <param name="dropped">Called with the distance dragged, in design units, clamped to <see cref="Minimum"/> and <see cref="Maximum"/>.</param>
    public DragAdorner(string id, Rectangle bounds, DragAxis axis, Action<Point> dropped)
        : base(id, bounds)
    {
        Axis = axis;
        Dropped = dropped ?? throw new ArgumentNullException(nameof(dropped));
    }

    /// <summary>The axis the adorner moves along.</summary>
    public DragAxis Axis { get; }

    /// <summary>
    ///  The designer's callback, with the distance dragged in design units. Called by the host, inside one recorded
    ///  change; a designer does not call it.
    /// </summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public Action<Point> Dropped { get; }

    /// <summary>
    ///  The smallest delta allowed along the axis (each axis for <see cref="DragAxis.Both"/>), usually negative; the
    ///  page clamps the drag to it and the host checks it again. Null by default: no limit.
    /// </summary>
    public int? Minimum { get; init; }

    /// <summary>The largest delta allowed along the axis. Null by default: no limit.</summary>
    public int? Maximum { get; init; }
}

/// <summary>
///  An input adorner that is clicked (API level 2). With <see cref="AdornerLook.Button"/> it shows <see cref="Text"/>
///  or <see cref="Icon"/>.
/// </summary>
public sealed class ClickAdorner : InputAdorner
{
    /// <summary>Creates a click adorner.</summary>
    /// <param name="id">The adorner's name, unique and stable within its designer.</param>
    /// <param name="bounds">Where it is, relative to the control's top-left corner, in design units.</param>
    /// <param name="clicked">Called when the adorner is clicked.</param>
    public ClickAdorner(string id, Rectangle bounds, Action clicked)
        : base(id, bounds)
    {
        Clicked = clicked ?? throw new ArgumentNullException(nameof(clicked));
    }

    /// <summary>The designer's callback. Called by the host, inside one recorded change; a designer does not call it.</summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public Action Clicked { get; }

    /// <summary>The button's text, or null.</summary>
    public string? Text { get; init; }

    /// <summary>The button's icon (none by default).</summary>
    public AdornerIcon Icon { get; init; }
}

/// <summary>
///  An input adorner for text typed in place (a caption edited on the surface, a "Type Here" entry; API level 2). The
///  page opens an entry over the adorner; when it ends <see cref="Entered"/> runs with the text and the key. Escape
///  cancels the entry without a call.
/// </summary>
public sealed class TextAdorner : InputAdorner
{
    /// <summary>Creates a text adorner.</summary>
    /// <param name="id">The adorner's name, unique and stable within its designer.</param>
    /// <param name="bounds">Where it is, relative to the control's top-left corner, in design units.</param>
    /// <param name="entered">Called when the entry ends (a key, or the focus lost).</param>
    public TextAdorner(string id, Rectangle bounds, Action<TextEntry> entered)
        : base(id, bounds)
    {
        Entered = entered ?? throw new ArgumentNullException(nameof(entered));
    }

    /// <summary>The designer's callback. Called by the host, inside one recorded change; a designer does not call it.</summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public Action<TextEntry> Entered { get; }

    /// <summary>The text the entry starts with (empty by default).</summary>
    public string Text { get; init; } = "";

    /// <summary>The text shown while not editing (for example "Type Here"), or null.</summary>
    public string? Placeholder { get; init; }

    /// <summary>What opens the entry (a click by default).</summary>
    public TextActivation Activation { get; init; } = TextActivation.Click;
}

/// <summary>The outcome of a text entry, given to <see cref="TextAdorner.Entered"/> (API level 2).</summary>
public sealed class TextEntry
{
    /// <summary>Creates the outcome of a text entry (the host does).</summary>
    /// <param name="text">The text entered.</param>
    /// <param name="key">What ended the entry.</param>
    public TextEntry(string text, TextEntryKey key)
    {
        Text = text ?? throw new ArgumentNullException(nameof(text));
        Key = key;
    }

    /// <summary>The text entered.</summary>
    public string Text { get; }

    /// <summary>What ended the entry; <see cref="TextEntryKey.None"/> when it lost the focus.</summary>
    public TextEntryKey Key { get; }

    /// <summary>
    ///  Set by the callback: the <see cref="InputAdorner.Id"/> of the text adorner to open once the change is written
    ///  (the next "Type Here"), exactly as its designer gives it (<c>new:1</c>): never prefixed, whatever colons it
    ///  holds. The adorner is one of this designer's unless <see cref="EditNextComponent"/> says otherwise. Null: none.
    /// </summary>
    public string? EditNext { get; set; }

    /// <summary>
    ///  Set by the callback with <see cref="EditNext"/>: the component whose designer declares that adorner, when it
    ///  is not this one's (a menu item just created, whose own designer offers the next entry). Null: the component of
    ///  the designer that declared the adorner being answered.
    /// </summary>
    public IComponent? EditNextComponent { get; set; }
}

/// <summary>An item of an input adorner's menu (API level 2).</summary>
/// <param name="DisplayName">The item's text.</param>
/// <param name="Invoked">
///  The designer's callback for the item, or null for an item that only opens <see cref="Items"/>. Called by the host
///  when the item is chosen, inside one recorded change, as an adorner's callback is; a designer does not call it.
/// </param>
public sealed record AdornerMenuItem(string DisplayName, [property: EditorBrowsable(EditorBrowsableState.Never)] Action? Invoked)
{
    /// <summary>Whether the item can be chosen (true by default).</summary>
    public bool Enabled { get; init; } = true;

    /// <summary>Whether the item shows a check mark.</summary>
    public bool Checked { get; init; }

    /// <summary>Whether the item is a separating line: true for <see cref="Separator"/> only.</summary>
    public bool IsSeparator { get; private init; }

    /// <summary>The items of its sub-menu (none by default).</summary>
    public IReadOnlyList<AdornerMenuItem> Items { get; init; } = [];

    /// <summary>A separating line.</summary>
    public static AdornerMenuItem Separator { get; } = new("", null) { IsSeparator = true, Enabled = false };
}
