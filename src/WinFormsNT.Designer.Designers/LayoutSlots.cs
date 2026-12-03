// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.ComponentModel;
using System.Drawing;
using System.Windows.Forms;

namespace WinFormsNT.Design.Designers;

/// <summary>
///  The drop slots of the layout panels: where a dragged control may land in a flow
///  layout panel (a position in its reading order, marked by a bar) and in a table layout panel (a cell, marked by its
///  box). Each slot's <see cref="DropSlot.Tag"/> is the place the host puts the control at: an index among the panel's
///  designed controls, or a <see cref="TableLayoutPanelCellPosition"/>.
/// </summary>
internal static class LayoutSlots
{
    /// <summary>The thickness of an insertion bar, in design units.</summary>
    public const int BarSize = 2;

    /// <summary>Where the client area of <paramref name="control"/> begins, from its top-left corner (its border).</summary>
    public static Point ClientOrigin(Control control)
    {
        if (control.Parent is not { } parent)
        {
            return Point.Empty;
        }

        Point client = control.PointToScreen(Point.Empty), corner = parent.PointToScreen(control.Location);
        return new Point(client.X - corner.X, client.Y - corner.Y);
    }

    /// <summary>
    ///  A flow's slots for <paramref name="dragged"/>. The designed controls of the flow, without the dragged one, are
    ///  asked in their order: a point belongs to the first control it comes before, which is one whose line begins
    ///  after the point, or one on the point's line whose middle comes after it (before it, in a reversed flow). So each
    ///  control gives two areas with the same place, and the areas are in the order they are asked: the first that
    ///  holds the pointer is the slot. The last slot is the whole panel: after every control. The rule is the host's
    ///  for a drop without a slot (a toolbox item is added by its point), and a test holds the two together.
    /// </summary>
    public static IReadOnlyList<DropSlot> Flow(FlowLayoutPanel flow, IComponent dragged)
    {
        bool horizontal = flow.FlowDirection is FlowDirection.LeftToRight or FlowDirection.RightToLeft;
        bool reversed = flow.FlowDirection is FlowDirection.RightToLeft or FlowDirection.BottomUp;
        // A horizontal flow whose RightToLeft is Yes is laid out mirrored: it reads the other way.
        reversed ^= horizontal && flow.RightToLeft == RightToLeft.Yes;
        Point origin = ClientOrigin(flow);
        Rectangle client = flow.ClientRectangle;
        List<Control> children = [.. flow.Controls.Cast<Control>().Where(c => !ReferenceEquals(c, dragged) && c.Site is not null)];
        List<DropSlot> slots = [];

        void Add(Rectangle area, Rectangle mark, int index)
        {
            area.Intersect(client);
            if (area.Width <= 0 || area.Height <= 0)
            {
                return;
            }

            Rectangle visible = Rectangle.Intersect(mark, client);
            mark = visible.Width > 0 && visible.Height > 0 ? visible : mark;
            area.Offset(origin);
            mark.Offset(origin);
            slots.Add(new DropSlot(area, mark, index));
        }

        // The bar before a control, or after it (seen from where the flow begins): in the gap its margin leaves.
        Rectangle Bar(Control child, bool before)
        {
            Rectangle b = child.Bounds;
            bool atStart = before != reversed;
            return horizontal
                ? new Rectangle(atStart ? b.Left - child.Margin.Left - (BarSize / 2) : b.Right + child.Margin.Right - (BarSize / 2), b.Top, BarSize, b.Height)
                : new Rectangle(b.Left, atStart ? b.Top - child.Margin.Top - (BarSize / 2) : b.Bottom + child.Margin.Bottom - (BarSize / 2), b.Width, BarSize);
        }

        for (int i = 0; i < children.Count; i++)
        {
            // A hidden control has no place on the surface: it counts for the index and gives no area.
            if (!children[i].Visible)
            {
                continue;
            }

            Rectangle b = children[i].Bounds;
            Rectangle mark = Bar(children[i], before: true);
            if (horizontal)
            {
                int middle = b.X + (b.Width / 2);
                Add(Rectangle.FromLTRB(client.Left, client.Top, client.Right, b.Top), mark, i);
                Add(reversed ? Rectangle.FromLTRB(middle + 1, b.Top, client.Right, b.Bottom) : Rectangle.FromLTRB(client.Left, b.Top, middle, b.Bottom), mark, i);
            }
            else
            {
                int middle = b.Y + (b.Height / 2);
                Add(Rectangle.FromLTRB(client.Left, client.Top, b.Left, client.Bottom), mark, i);
                Add(reversed ? Rectangle.FromLTRB(b.Left, middle + 1, b.Right, client.Bottom) : Rectangle.FromLTRB(b.Left, client.Top, b.Right, middle), mark, i);
            }
        }

        // The end: after the last control that is shown; in a flow that shows none, where its first one goes.
        Control? last = children.LastOrDefault(c => c.Visible);
        Add(client, last is not null ? Bar(last, before: false) : First(flow, dragged, horizontal, reversed), children.Count);
        return slots;
    }

    /// <summary>The bar of an empty flow: where its first control goes, as long as the dragged control is across the flow.</summary>
    private static Rectangle First(FlowLayoutPanel flow, IComponent dragged, bool horizontal, bool reversed)
    {
        Rectangle display = flow.DisplayRectangle;
        Size size = dragged is Control control ? control.Size : new Size(16, 16);
        return horizontal
            ? new Rectangle(reversed ? display.Right - BarSize : display.Left, display.Top, BarSize, Math.Max(BarSize, Math.Min(size.Height, display.Height)))
            : new Rectangle(display.Left, reversed ? display.Bottom - BarSize : display.Top, Math.Max(BarSize, Math.Min(size.Width, display.Width)), BarSize);
    }

    /// <summary>
    ///  A table's slots for <paramref name="dragged"/>: each free cell, and for a control of the table each taken cell
    ///  too (the two swap). The area and the mark are the cell, inside the client area. A control that spans
    ///  takes every cell it covers: none of them is free, and for a control of the table each is a slot of its own,
    ///  where the drop swaps with the spanning control (which goes to the dragged one's cell and keeps its spans) and
    ///  the dragged one takes the cell of the slot. The dragged control's own cells count as free.
    /// </summary>
    public static IReadOnlyList<DropSlot> Table(TableLayoutPanel table, IComponent dragged)
    {
        // TODO(wave-B): a right-to-left table lays its columns out from the right; until its cells are computed that
        // way it offers no slots: the drop is placed as before, without a mark.
        if (table.RightToLeft == RightToLeft.Yes)
        {
            return [];
        }

        Point origin = ClientOrigin(table);
        Point start = table.DisplayRectangle.Location;
        Rectangle client = table.ClientRectangle;
        int[] widths = TableTracks.Sizes(table, rows: false), heights = TableTracks.Sizes(table, rows: true);
        bool own = dragged is Control { Parent: { } parent } && parent == table;

        // Who is where, read once: each control's cell as the last layout placed it, with its spans.
        Dictionary<(int Column, int Row), Control> taken = [];
        foreach (Control child in table.Controls)
        {
            TableLayoutPanelCellPosition at = table.GetPositionFromControl(child);
            if (ReferenceEquals(child, dragged) || at.Column < 0 || at.Row < 0)
            {
                continue;
            }

            int columns = Math.Max(1, table.GetColumnSpan(child)), rows = Math.Max(1, table.GetRowSpan(child));
            for (int r = at.Row; r < at.Row + rows; r++)
            {
                for (int c = at.Column; c < at.Column + columns; c++)
                {
                    taken.TryAdd((c, r), child);
                }
            }
        }

        List<DropSlot> slots = [];
        int y = start.Y;
        for (int row = 0; row < heights.Length; y += heights[row], row++)
        {
            int x = start.X;
            for (int column = 0; column < widths.Length; x += widths[column], column++)
            {
                if (taken.TryGetValue((column, row), out Control? there) && (!own || there.Site is null))
                {
                    continue;
                }

                Rectangle cell = Rectangle.Intersect(new Rectangle(x, y, widths[column], heights[row]), client);
                if (cell.Width <= 0 || cell.Height <= 0)
                {
                    continue;
                }

                cell.Offset(origin);
                slots.Add(new DropSlot(cell, cell, new TableLayoutPanelCellPosition(column, row)));
            }
        }

        return slots;
    }
}
