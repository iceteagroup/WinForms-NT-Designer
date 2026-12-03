// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Text.Json.Serialization;

namespace WinFormsNT.Designer.Protocol.Messages;

// Input adorners, drop slots' marks and popup surfaces (protocol version 19). The client
// knows three kinds of adorner and runs each gesture locally; one request is sent when the gesture ends. The enums are
// named InputAdorner... so that they do not collide with the public API's (WinFormsNT.Design.AdornerCursor...).

/// <summary>How the client runs an input adorner.</summary>
[JsonConverter(typeof(CamelCaseEnumConverter<InputAdornerKind>))]
public enum InputAdornerKind
{
    /// <summary>Dragged along an axis (<see cref="InputAdornerInfo.Drag"/>); ends with <c>adorner/drag</c>.</summary>
    Drag,

    /// <summary>A click target (<see cref="InputAdornerInfo.Click"/>); a click sends <c>adorner/click</c>.</summary>
    Click,

    /// <summary>In-place text entry (<see cref="InputAdornerInfo.Text"/>); ends with <c>adorner/text</c>.</summary>
    Text,
}

/// <summary>The pointer's cursor over an input adorner.</summary>
[JsonConverter(typeof(CamelCaseEnumConverter<InputAdornerCursor>))]
public enum InputAdornerCursor
{
    Default,
    Pointer,
    SizeHorizontal,
    SizeVertical,
    Move,
    Text,
}

/// <summary>What the client draws for an input adorner, in its theme colors.</summary>
[JsonConverter(typeof(CamelCaseEnumConverter<InputAdornerLook>))]
public enum InputAdornerLook
{
    /// <summary>Nothing: the designer paints it itself (a painted adorner in the glyph layer).</summary>
    None,
    Line,
    Box,
    Button,
    Placeholder,
}

/// <summary>The axis a drag adorner moves along.</summary>
[JsonConverter(typeof(CamelCaseEnumConverter<InputAdornerAxis>))]
public enum InputAdornerAxis
{
    Horizontal,
    Vertical,

    /// <summary>Freely: both coordinates of the delta are used.</summary>
    Both,
}

/// <summary>The icon of a click adorner drawn as a button.</summary>
[JsonConverter(typeof(CamelCaseEnumConverter<InputAdornerIcon>))]
public enum InputAdornerIcon
{
    None,
    Add,
    Expand,
    Collapse,
    DropDown,
}

/// <summary>What opens a text adorner's entry.</summary>
[JsonConverter(typeof(CamelCaseEnumConverter<InputAdornerActivation>))]
public enum InputAdornerActivation
{
    /// <summary>A click on it.</summary>
    Click,

    /// <summary>A click on it while its component is already selected.</summary>
    ClickWhenSelected,

    /// <summary>A character typed while its component is selected.</summary>
    Typing,
}

/// <summary>What ended a text entry.</summary>
[JsonConverter(typeof(CamelCaseEnumConverter<InputAdornerKey>))]
public enum InputAdornerKey
{
    /// <summary>No key: the entry lost the focus.</summary>
    None,
    Enter,
    Tab,

    /// <summary>Shift+Tab.</summary>
    BackTab,
    Up,
    Down,
}

/// <summary>A drag adorner's axis and the delta allowed along it, in design units (the client clamps, the server checks).</summary>
public sealed record InputAdornerDrag(InputAdornerAxis Axis)
{
    /// <summary>The smallest delta allowed (usually negative); absent means no limit.</summary>
    public double? Min { get; init; }

    /// <summary>The largest delta allowed; absent means no limit.</summary>
    public double? Max { get; init; }
}

/// <summary>A click adorner's content when it is drawn as a button.</summary>
public sealed record InputAdornerClick(InputAdornerIcon Icon)
{
    public string? Text { get; init; }
}

/// <summary>A text adorner: the text the entry starts with, and what opens it.</summary>
public sealed record InputAdornerText(string Value, IReadOnlyList<InputAdornerActivation> Activation)
{
    /// <summary>Shown while not editing ("Type Here").</summary>
    public string? Placeholder { get; init; }
}

/// <summary>
///  A region over the surface that a designer declared to take the pointer or the keyboard (<c>glyphs/update</c>).
///  <see cref="Id"/> is unique in the document and stable while the design does not change (the id of the component
///  whose designer declared it, a colon, the designer's own id for it); <see cref="ComponentId"/> is the component
///  the adorner stands for, which scope, activation and the menu follow: the designer's own, or another it names (a
///  strip's item). <see cref="Rect"/> is on the surface, in design units. Exactly one of <see cref="Drag"/>, <see cref="Click"/> and <see cref="Text"/> is
///  set, by <see cref="Kind"/>.
/// </summary>
public sealed record InputAdornerInfo(string Id, string ComponentId, InputAdornerKind Kind, DesignRect Rect, InputAdornerCursor Cursor, InputAdornerLook Look, bool HasMenu)
{
    public string? ToolTip { get; init; }

    public InputAdornerDrag? Drag { get; init; }

    public InputAdornerClick? Click { get; init; }

    public InputAdornerText? Text { get; init; }
}

/// <summary><c>adorner/click</c> and <c>adorner/menu</c>: one input adorner of a document, by its id.</summary>
public sealed record AdornerRef(int DocumentId, string AdornerId);

/// <summary><c>adorner/drag</c>: a drag adorner was dropped <see cref="Delta"/> from where it was (design units).</summary>
public sealed record AdornerDragParams(int DocumentId, string AdornerId, DesignPoint Delta);

/// <summary><c>adorner/text</c>: a text entry ended with <see cref="Text"/>, by <see cref="Key"/>.</summary>
public sealed record AdornerTextParams(int DocumentId, string AdornerId, string Text, InputAdornerKey Key);

/// <summary>The result of <c>adorner/text</c>.</summary>
public sealed record AdornerTextResult
{
    /// <summary>The id of the text adorner to open next (the next "Type Here"), once it arrives with <c>glyphs/update</c>.</summary>
    public string? EditNext { get; init; }
}

/// <summary>An entry of an adorner's menu.</summary>
public sealed record AdornerMenuEntry(string Id, string Label, bool Enabled, bool Checked, bool Separator)
{
    /// <summary>Its sub-menu; absent means none.</summary>
    public IReadOnlyList<AdornerMenuEntry>? Items { get; init; }
}

/// <summary>The result of <c>adorner/menu</c>: the adorner's menu, shown above the surface menu's items.</summary>
public sealed record AdornerMenuResult(IReadOnlyList<AdornerMenuEntry> Items);

/// <summary><c>adorner/menuInvoke</c>: runs the entry <see cref="ItemId"/> of the adorner's menu.</summary>
public sealed record AdornerMenuInvokeParams(int DocumentId, string AdornerId, string ItemId);

/// <summary>
///  A window a designed component shows while designing (a strip's open drop-down), streamed as a surface of its own:
///  frames whose document id is <see cref="SurfaceId"/> are drawn at <see cref="Bounds"/> on the design surface.
/// </summary>
public sealed record SurfacePopup(int SurfaceId, DesignRect Bounds)
{
    /// <summary>
    ///  True for a tooltip of an editor surface's control (protocol version 22): drawn like a popup, but it
    ///  takes no input, is not closed by a press or by Escape, and a press on it goes to what is under it.
    /// </summary>
    public bool? Tooltip { get; init; }
}

/// <summary><c>surface/popups</c> (server notification): replaces the document's open popup surfaces.</summary>
public sealed record SurfacePopupsParams(int DocumentId, IReadOnlyList<SurfacePopup> Popups)
{
    /// <summary>
    ///  The number of this change among the document's (it grows; protocol version 22). For an editor surface
    ///  the page sends the last one it applied back with each pointer event (<see cref="PointerInputParams.PopupsVersion"/>).
    /// </summary>
    public int? Version { get; init; }
}
