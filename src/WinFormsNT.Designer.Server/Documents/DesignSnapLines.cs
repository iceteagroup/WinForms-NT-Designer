// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Drawing;
using System.Windows.Forms;
using WinFormsNT.Design;
using WinFormsNT.Designer.Protocol.Messages;
using SnapLine = WinFormsNT.Designer.Protocol.Messages.SnapLine;
using SnapLinePriority = WinFormsNT.Designer.Protocol.Messages.SnapLinePriority;
using SnapLineType = WinFormsNT.Designer.Protocol.Messages.SnapLineType;
using WinFormsNT.Designer.Serialization;

namespace WinFormsNT.Designer.Server.Documents;

/// <summary>
///  The snaplines of a drag, in design units on the surface. The dragged control's own lines carry its id and
///  are moved by the client with the drag; the others are where its lines may snap:
///  <list type="bullet">
///   <item>edges (no filter): a sibling's left, right, top and bottom; the same edge of the dragged control snaps;</item>
///   <item>margins (<c>margin.left</c>...): beside a sibling, at the sum of both margins (Visual Studio's spacing); the
///   filter names the dragged control's edge that snaps there;</item>
///   <item>padding (<c>padding.left</c>...): inside the parent, at its designer's padding plus the dragged control's
///   margin (the root without padding at Visual Studio's 9 pixels: <see cref="DocumentDesigner"/>);</item>
///   <item>the designers' own lines: the first line of text of controls that show text (baselines).</item>
///  </list>
///  Priorities: margin and padding lines are High, edges Medium (sent without a
///  priority), a designer's line what its designer gave it (the built-in baselines are High); the client takes the
///  nearest line and lets the priority break ties. A control placed by a
///  flow or table layout panel gets its own lines only: the panel places it, so nothing there is worth snapping to.
///  UI thread.
/// </summary>
public static class DesignSnapLines
{
    /// <summary>The lines for dragging <paramref name="dragged"/> (the primary selection) inside its parent.</summary>
    public static IReadOnlyList<SnapLine> For(LoadedDesign design, Form host, Control dragged, IReadOnlyCollection<Control> moving)
    {
        List<SnapLine> lines = [];
        string draggedId = DesignGeometry.Name(design, dragged)!;
        Rectangle self = DesignGeometry.Bounds(dragged, host);
        lines.AddRange(Edges(draggedId, self));
        lines.AddRange(DesignerLines(design, dragged, draggedId, self));

        if (dragged.Parent is not { } parent || parent is TableLayoutPanel or FlowLayoutPanel)
        {
            return lines;
        }

        lines.AddRange(Inside(design, host, parent, dragged.Margin, c => c == dragged || moving.Contains(c), draggedId));
        return lines;
    }

    /// <summary>
    ///  The lines a new control of margin <paramref name="m"/> snaps to inside <paramref name="parent"/> (a toolbox
    ///  item dragged over it): its padding, its controls' edges and margins. None in a flow or table panel.
    /// </summary>
    public static IReadOnlyList<SnapLine> ForNew(LoadedDesign design, Form host, Control parent, Padding m)
        => parent is TableLayoutPanel or FlowLayoutPanel || DesignGeometry.Name(design, parent) is not { } parentId
            ? []
            : [.. Inside(design, host, parent, m, _ => false, parentId)];

    private static IEnumerable<SnapLine> Inside(LoadedDesign design, Form host, Control parent, Padding m, Func<Control, bool> skip, string fallbackId)
    {
        List<SnapLine> lines = [];
        Rectangle client = ClientBounds(parent, host);
        Padding padding = ComponentDesigners.Of(design, parent) is ParentControlDesigner
            ? ComponentDesigners.Call<ParentControlDesigner, Padding>(design, parent, d => d.DesignPadding)
            : parent.Padding;
        string parentId = DesignGeometry.Name(design, parent) ?? fallbackId;
        lines.Add(new SnapLine(parentId, SnapLineOrientation.Vertical, client.Left + padding.Left + m.Left, SnapLineType.Left) { Filter = "padding.left", Priority = SnapLinePriority.High });
        lines.Add(new SnapLine(parentId, SnapLineOrientation.Vertical, client.Right - padding.Right - m.Right, SnapLineType.Right) { Filter = "padding.right", Priority = SnapLinePriority.High });
        lines.Add(new SnapLine(parentId, SnapLineOrientation.Horizontal, client.Top + padding.Top + m.Top, SnapLineType.Top) { Filter = "padding.top", Priority = SnapLinePriority.High });
        lines.Add(new SnapLine(parentId, SnapLineOrientation.Horizontal, client.Bottom - padding.Bottom - m.Bottom, SnapLineType.Bottom) { Filter = "padding.bottom", Priority = SnapLinePriority.High });

        foreach (Control sibling in parent.Controls)
        {
            if (skip(sibling) || !sibling.Visible || DesignGeometry.Name(design, sibling) is not { } id)
            {
                continue;
            }

            Rectangle r = DesignGeometry.Bounds(sibling, host);
            Padding s = sibling.Margin;
            lines.AddRange(Edges(id, r));
            lines.Add(new SnapLine(id, SnapLineOrientation.Vertical, r.Left - s.Left - m.Right, SnapLineType.Left) { Filter = "margin.right", Priority = SnapLinePriority.High });
            lines.Add(new SnapLine(id, SnapLineOrientation.Vertical, r.Right + s.Right + m.Left, SnapLineType.Right) { Filter = "margin.left", Priority = SnapLinePriority.High });
            lines.Add(new SnapLine(id, SnapLineOrientation.Horizontal, r.Top - s.Top - m.Bottom, SnapLineType.Top) { Filter = "margin.bottom", Priority = SnapLinePriority.High });
            lines.Add(new SnapLine(id, SnapLineOrientation.Horizontal, r.Bottom + s.Bottom + m.Top, SnapLineType.Bottom) { Filter = "margin.top", Priority = SnapLinePriority.High });
            lines.AddRange(DesignerLines(design, sibling, id, r));
        }

        return lines;
    }

    /// <summary>A control's client area on the surface.</summary>
    public static Rectangle ClientBounds(Control control, Form host)
    {
        Point origin = control.PointToScreen(Point.Empty);
        return new Rectangle(origin.X - host.Location.X, origin.Y - host.Location.Y, control.ClientSize.Width, control.ClientSize.Height);
    }

    /// <summary>The control's own lines from its designer (baselines), on the surface.</summary>
    private static IEnumerable<SnapLine> DesignerLines(LoadedDesign design, Control control, string id, Rectangle bounds)
        => ComponentDesigners.SnapLines(design, control).Select(l => l.IsHorizontal
            ? new SnapLine(id, SnapLineOrientation.Horizontal, bounds.Top + l.Offset, Type(l.Type)) { Priority = Priority(l.Priority) }
            : new SnapLine(id, SnapLineOrientation.Vertical, bounds.Left + l.Offset, Type(l.Type)) { Priority = Priority(l.Priority) });

    /// <summary>A designer's priority as the protocol's; Medium is the default and is not sent.</summary>
    private static SnapLinePriority? Priority(Design.SnapLinePriority priority) => priority switch
    {
        Design.SnapLinePriority.Low => SnapLinePriority.Low,
        Design.SnapLinePriority.High => SnapLinePriority.High,
        _ => null,
    };

    private static SnapLineType Type(Design.SnapLineType type) => type switch
    {
        Design.SnapLineType.Top => SnapLineType.Top,
        Design.SnapLineType.Bottom => SnapLineType.Bottom,
        Design.SnapLineType.Left => SnapLineType.Left,
        Design.SnapLineType.Right => SnapLineType.Right,
        _ => SnapLineType.Baseline,
    };

    private static IEnumerable<SnapLine> Edges(string id, Rectangle r) =>
    [
        new SnapLine(id, SnapLineOrientation.Vertical, r.Left, SnapLineType.Left),
        new SnapLine(id, SnapLineOrientation.Vertical, r.Right, SnapLineType.Right),
        new SnapLine(id, SnapLineOrientation.Horizontal, r.Top, SnapLineType.Top),
        new SnapLine(id, SnapLineOrientation.Horizontal, r.Bottom, SnapLineType.Bottom),
    ];
}
