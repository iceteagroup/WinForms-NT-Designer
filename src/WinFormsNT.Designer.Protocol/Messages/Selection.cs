// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Text.Json.Serialization;

namespace WinFormsNT.Designer.Protocol.Messages;

/// <summary><c>selection/hitTest</c>.</summary>
public sealed record HitTestParams(int DocumentId, DesignPoint Position);

/// <summary>The topmost component at the point, or null over empty space.</summary>
public sealed record HitTestResult(string? ComponentId = null)
{
    /// <summary>
    ///  Whether the press is on the empty client area of the container hit (protocol version 23): a drag from
    ///  there draws a rubber band among its children, as Visual Studio's ParentControlDesigner does; the container is
    ///  moved by its edge or its move glyph. False for the root (whose empty area always bands) and for a control.
    /// </summary>
    public bool BandsInside { get; init; }
}

/// <summary><c>selection/set</c>.</summary>
public sealed record SelectionSetParams(int DocumentId, IReadOnlyList<string> ComponentIds, string? PrimaryId = null);

/// <summary>
///  <c>selection/selectRect</c>: a rubber band drawn from the root's empty area, in design units. Selects the root's
///  designed children it touches; with <see cref="Toggle"/> (Ctrl or Shift held) they are added to the selection.
/// </summary>
public sealed record SelectionSelectRectParams(int DocumentId, DesignRect Rect, bool Toggle = false)
{
    /// <summary>The container the band was drawn in (protocol version 23): its designed children are selected; absent: the root.</summary>
    public string? ContainerId { get; init; }
}

/// <summary><c>selection/changed</c> (server notification).</summary>
public sealed record SelectionChangedParams(int DocumentId, IReadOnlyList<string> ComponentIds, string? PrimaryId = null)
{
    /// <summary>
    ///  The primary selection's Location in its parent and its Size, for a host's status bar (protocol version 19;
    ///  absent when nothing is selected, and until the server fills it).
    /// </summary>
    public DesignRect? PrimaryBounds { get; init; }
}

[JsonConverter(typeof(CamelCaseEnumConverter<GlyphKind>))]
public enum GlyphKind
{
    SelectionBorder,
    GrabHandle,
    SmartTag,
    ContainerMove,
    /// <summary>
    ///  The padlock of a selected control that cannot be moved or resized (locked, or inherited read-only): at the
    ///  top-left corner of its bounds, a constant size on screen as a grab handle. Not interactive.
    /// </summary>
    Lock,

    /// <summary>Where a designer's own adorner is (it is painted in the server's glyph layer, not by the client).</summary>
    Adorner,

    /// <summary>A control's tab index while the tab order is shown (<see cref="Glyph.Label"/>); a click sets it.</summary>
    TabOrder,

    /// <summary>
    ///  The inheritance glyph (protocol version 23): at the client top-left of every control a base class created,
    ///  selected or not, as Visual Studio draws it; <see cref="Glyph.Label"/> is its tooltip ("Inherited control", or
    ///  "Inherited control (Private)" for one inherited read-only). Not interactive.
    /// </summary>
    Inherited,

    /// <summary>
    ///  The design-time outline of a container that draws no border of its own (protocol version 23): a Panel,
    ///  FlowLayoutPanel, TableLayoutPanel, TabPage or SplitterPanel with no BorderStyle, selected or not, as Visual
    ///  Studio's designers dash it; a TableLayoutPanel's cell lines are glyphs of this kind too, of no width or no
    ///  height. Not interactive.
    /// </summary>
    DesignBorder,
}

/// <summary>A selection adornment. The client draws and hit-tests it locally; <see cref="Rect"/> is in design units,
/// except that grab handles keep a constant size on screen (the client sizes them).</summary>
public sealed record Glyph(string Id, GlyphKind Kind, DesignRect Rect, string Cursor, string ComponentId, bool IsPrimary)
{
    /// <summary>For grab handles: which edge or corner (n, ne, e, se, s, sw, w, nw).</summary>
    public string? Handle { get; init; }

    /// <summary>The text a glyph shows (a tab order badge's index).</summary>
    public string? Label { get; init; }
}

/// <summary><c>glyphs/update</c> (server notification): replaces all glyphs of the document.</summary>
public sealed record GlyphsUpdateParams(int DocumentId, IReadOnlyList<Glyph> Glyphs)
{
    /// <summary>The designers' input adorners, replaced with the glyphs (protocol version 19); absent means none.</summary>
    public IReadOnlyList<InputAdornerInfo>? Adorners { get; init; }
}
