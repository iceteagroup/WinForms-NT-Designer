// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

namespace WinFormsNT.Design;

/// <summary>Which edge or line of a control a snapline marks.</summary>
public enum SnapLineType
{
    /// <summary>The top edge.</summary>
    Top,

    /// <summary>The bottom edge.</summary>
    Bottom,

    /// <summary>The left edge.</summary>
    Left,

    /// <summary>The right edge.</summary>
    Right,

    /// <summary>The baseline of the control's first line of text.</summary>
    Baseline,
}

/// <summary>
///  Which snapline wins when several are equally near a dragged edge (API level 2). The nearest line within reach is
///  taken; the priority chooses among lines that are as near as each other (within a design unit).
/// </summary>
public enum SnapLinePriority
{
    /// <summary>Taken only when no other line is as near.</summary>
    Low,

    /// <summary>The default: a control's edges.</summary>
    Medium,

    /// <summary>Taken before others as near: text baselines, margins, the form's guides.</summary>
    High,
}

/// <summary>
///  A line of a control that other controls snap to while dragged: an edge, or the baseline of its text. The offset is
///  from the control's top (horizontal lines) or left (vertical lines) edge, in design units. The host adds the edges,
///  margins and container padding of every control; designers add lines of their own, such as text baselines.
/// </summary>
/// <param name="Type">Which edge or line.</param>
/// <param name="Offset">Its position from the control's top or left edge, in design units.</param>
public sealed record SnapLine(SnapLineType Type, int Offset)
{
    /// <summary>Whether the line is horizontal (top, bottom, baseline) rather than vertical.</summary>
    public bool IsHorizontal => Type is SnapLineType.Top or SnapLineType.Bottom or SnapLineType.Baseline;

    /// <summary>
    ///  The line's priority (API level 2; <see cref="SnapLinePriority.Medium"/> by default): the nearest line within
    ///  reach is taken, and among lines as near as it (within a design unit) the one of the highest priority.
    /// </summary>
    public SnapLinePriority Priority { get; init; } = SnapLinePriority.Medium;
}
