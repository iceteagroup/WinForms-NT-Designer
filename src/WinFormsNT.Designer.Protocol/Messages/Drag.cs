// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Text.Json.Serialization;

namespace WinFormsNT.Designer.Protocol.Messages;

[JsonConverter(typeof(CamelCaseEnumConverter<DragKind>))]
public enum DragKind
{
    Move,
    Resize,
    Create,
}

/// <summary><c>drag/begin</c>. <see cref="Handle"/> is set for resizes (n, ne, e, se, s, sw, w, nw);
/// <see cref="ToolboxItemId"/> for creations.</summary>
public sealed record DragBeginParams(int DocumentId, DragKind Kind, IReadOnlyList<string> ComponentIds, DesignPoint Pointer)
{
    public string? Handle { get; init; }

    public string? ToolboxItemId { get; init; }
}

[JsonConverter(typeof(CamelCaseEnumConverter<SnapLineOrientation>))]
public enum SnapLineOrientation
{
    Horizontal,
    Vertical,
}

[JsonConverter(typeof(CamelCaseEnumConverter<SnapLineType>))]
public enum SnapLineType
{
    Top,
    Bottom,
    Left,
    Right,
    Horizontal,
    Vertical,
    Baseline,
}

/// <summary>Which line wins among those equally near (within a design unit of the nearest): the highest priority.</summary>
[JsonConverter(typeof(CamelCaseEnumConverter<SnapLinePriority>))]
public enum SnapLinePriority
{
    Low,
    Medium,
    High,
}

/// <summary>A line a dragged edge can snap to. <see cref="Offset"/> is in design units, from the surface origin.
/// <see cref="Filter"/> narrows which edges match (for example margin or padding lines).</summary>
public sealed record SnapLine(string ComponentId, SnapLineOrientation Orientation, double Offset, SnapLineType Type)
{
    public string? Filter { get; init; }

    /// <summary>The line's priority (protocol version 19); absent means <see cref="SnapLinePriority.Medium"/>.</summary>
    public SnapLinePriority? Priority { get; init; }
}

public sealed record GridSettings(double Size, bool SnapToGrid);

/// <summary>
///  A place a drop target offers the dragged components (a table's cell, a position in a flow, a gap between a strip's
///  items): while the pointer is in <see cref="Area"/> the client draws <see cref="Mark"/> (both on the surface, in
///  design units). <see cref="Index"/> identifies the slot within its target.
/// </summary>
public sealed record DropSlotInfo(int Index, DesignRect Area, DesignRect Mark);

public sealed record DropTarget(string ComponentId, DesignRect Bounds, bool AcceptsChildren)
{
    /// <summary>Where a drop lands in this target (protocol version 19); absent means the target shows no mark.</summary>
    public IReadOnlyList<DropSlotInfo>? Slots { get; init; }

    /// <summary>
    ///  A toolbox item's drag (<c>create</c>, protocol 23): the lines the new control snaps to inside this target, a
    ///  container that places its controls where they are dropped (its padding, its controls' edges and margins).
    ///  Absent in other drags, and in a target with slots.
    /// </summary>
    public IReadOnlyList<SnapLine>? SnapLines { get; init; }
}

public sealed record DragConstraints(DesignSize MinSize, bool Locked, IReadOnlyList<string> ResizeHandles)
{
    public DesignSize? MaxSize { get; init; }
}

/// <summary>The bitmap of the dragged components: a frame with the drag-preview flag and this sequence number.</summary>
public sealed record DragPreview(uint FrameSeq, DesignRect Bounds);

/// <summary>The result of <c>drag/begin</c>: everything the client needs to run the drag locally.</summary>
public sealed record DragPackage(
    string SessionId,
    IReadOnlyList<SnapLine> SnapLines,
    GridSettings Grid,
    IReadOnlyList<DropTarget> DropTargets,
    DragConstraints Constraints)
{
    /// <summary>Null when the client draws the preview from glyph outlines only.</summary>
    public DragPreview? Preview { get; init; }

    /// <summary>
    ///  A toolbox item's drag (<c>create</c>, protocol 23): the new control's size, which its outline has while it is
    ///  dragged over a container that places it where it is dropped. Absent in other drags.
    /// </summary>
    public DesignSize? ItemSize { get; init; }
}

public sealed record ComponentBounds(string ComponentId, DesignRect Bounds);

/// <summary>A slot of a drop target, named at <c>drag/commit</c>: <see cref="Index"/> is its <see cref="DropSlotInfo.Index"/>.</summary>
public sealed record DragCommitSlot(string TargetId, int Index);

/// <summary><c>drag/commit</c>.</summary>
public sealed record DragCommitParams(string SessionId, IReadOnlyList<ComponentBounds> Bounds, string? TargetParentId = null)
{
    /// <summary>
    ///  True for a Ctrl-drag (protocol version 19): the dragged components stay where they were and copies are added at
    ///  <see cref="Bounds"/>. Absent means a move. Only a move can copy.
    /// </summary>
    public bool? Copy { get; init; }

    /// <summary>
    ///  The slot the components were dropped in (protocol version 19), for components the target's designer places
    ///  itself (a strip's items). Absent: the server decides the place from the bounds, as before.
    /// </summary>
    public DragCommitSlot? Slot { get; init; }
}

/// <summary><c>drag/cancel</c>.</summary>
public sealed record DragSessionRef(string SessionId);

/// <summary>
///  <c>snapLines/flash</c> (server notification, protocol version 19): a keyboard move or resize ended on these lines;
///  the client draws them for a moment.
/// </summary>
public sealed record SnapLinesFlashParams(int DocumentId, IReadOnlyList<SnapLine> Lines);

/// <summary>
///  A custom snap line of the form: a line across the form's client area, vertical at x or horizontal at y
///  (<see cref="Position"/>, in the root's client coordinates), kept in the form's .resx. Controls snap to it.
/// </summary>
public sealed record Guide(SnapLineOrientation Orientation, double Position);

/// <summary><c>guide/list</c>: the form's snap lines, and where its client area is on the surface.</summary>
public sealed record GuideListResult(DesignPoint ClientOrigin, IReadOnlyList<Guide> Guides);

/// <summary><c>guide/set</c>: the form's snap lines from now on (one added or removed); one transaction.</summary>
public sealed record GuideSetParams(int DocumentId, IReadOnlyList<Guide> Guides);

/// <summary>
///  <c>guide/move</c>: a snap line moved to <see cref="To"/>; the controls whose edges are on it move with it, or are
///  resized when their other edge is on another snap line; one transaction.
/// </summary>
public sealed record GuideMoveParams(int DocumentId, Guide From, double To);
