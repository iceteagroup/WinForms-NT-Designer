// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Drawing;
using System.Windows.Forms;
using WinFormsNT.Designer.Protocol.JsonRpc;
using WinFormsNT.Designer.Serialization;
using WinFormsNT.Designer.Server.Rpc;

namespace WinFormsNT.Designer.Server.Documents;

/// <summary>
///  Drops into layout panels (Phase 8.1): a table layout panel puts the control in the cell under the drop
///  (<c>Controls.Add(this.x, column, row)</c>); a control dropped on another one's cell of the same table swaps cells
///  with it. A flow layout panel puts the control at the drop's place in the flow (its index in <c>Controls</c>).
/// </summary>
public sealed partial class DocumentHost
{
    /// <summary>
    ///  Where a layout panel puts a dropped control: a cell (<paramref name="Column"/>, <paramref name="Row"/>) of a table,
    ///  or an index in a flow (<paramref name="Index"/>); <paramref name="Swap"/> is the control moved to the dropped
    ///  control's old cell.
    /// </summary>
    internal sealed record LayoutPlace(string Parent, int? Index, (int Column, int Row)? Cell, (string Id, int Column, int Row)? Swap)
    {
        public void Apply(DesignerCodeEditor editor, string id)
        {
            if (Cell is { } cell)
            {
                editor.SetCell(id, Parent, cell.Column, cell.Row);
                if (Swap is { } swap)
                {
                    editor.SetCell(swap.Id, Parent, swap.Column, swap.Row);
                }
            }
            else if (Index is { } index)
            {
                editor.SetParent(id, Parent, index);
            }
        }
    }

    /// <summary>
    ///  The place a drop slot names for a control the host places itself, read
    ///  from the slot's <see cref="WinFormsNT.Design.DropSlot.Tag"/>: an <see cref="int"/> is the index among a flow
    ///  layout panel's designed controls, counted without the dragged one (honoured for a
    ///  <see cref="FlowLayoutPanel"/> only: another container's index waits for a tag type of its own); a
    ///  <see cref="TableLayoutPanelCellPosition"/> is a table's cell.
    /// </summary>
    internal sealed record SlotPlace(int? Index, (int Column, int Row)? Cell)
    {
        /// <summary>The place of <paramref name="slot"/>, or null when its tag names none: the slot only drew a mark, and the drop is placed by its bounds.</summary>
        public static SlotPlace? Of(WinFormsNT.Design.DropSlot slot) => slot.Tag switch
        {
            int index => new SlotPlace(Math.Max(0, index), null),
            TableLayoutPanelCellPosition cell => new SlotPlace(null, (cell.Column, cell.Row)),
            _ => null,
        };
    }

    /// <summary>The cell a slot names, when the table has it.</summary>
    private static (int Column, int Row) CellOf(TableLayoutPanel table, (int Column, int Row) cell, string id)
        => cell.Column >= 0 && cell.Row >= 0 && cell.Column < Math.Max(1, table.ColumnCount) && cell.Row < Math.Max(1, table.RowCount)
            ? cell
            : throw new RpcException(RpcErrorCodes.InvalidParams, $"The table has no cell ({cell.Column}, {cell.Row}) for {id}.");

    /// <summary>
    ///  A slot's index for a copy: the slots count the flow's controls without the dragged one, and a copy leaves its
    ///  original where it is, so a place at or after the original's is one further.
    /// </summary>
    private static int CopyIndex(LoadedDesign design, Control parent, int index, Control? original)
    {
        if (original?.Parent != parent)
        {
            return index;
        }

        int at = parent.Controls.Cast<Control>().Where(c => DesignGeometry.Name(design, c) is not null).ToList().IndexOf(original);
        return at >= 0 && index >= at ? index + 1 : index;
    }

    private static Point Center(Rectangle r) => new(r.X + (r.Width / 2), r.Y + (r.Height / 2));

    /// <summary>The cell of <paramref name="table"/> under <paramref name="point"/> (surface coordinates), clamped to the table.</summary>
    internal static (int Column, int Row) CellAt(TableLayoutPanel table, Form host, Point point)
    {
        // The tracks begin at the display rectangle's corner: after the table's padding, moved by scrolling.
        Rectangle client = DesignSnapLines.ClientBounds(table, host);
        Point start = table.DisplayRectangle.Location;
        return (Index(table.GetColumnWidths(), point.X - client.X - start.X), Index(table.GetRowHeights(), point.Y - client.Y - start.Y));

        static int Index(int[] sizes, int offset)
        {
            int end = 0;
            for (int i = 0; i < sizes.Length; i++)
            {
                end += sizes[i];
                if (offset < end)
                {
                    return i;
                }
            }

            return Math.Max(0, sizes.Length - 1);
        }
    }

    /// <summary>The cell a control dropped at <paramref name="point"/> takes, swapping with the control there when it comes from the same table.</summary>
    private static LayoutPlace TablePlace(LoadedDesign design, TableLayoutPanel table, Form host, Control control, Point point, string tableName)
        => TablePlace(design, table, control, CellAt(table, host, point), tableName);

    /// <summary>The same for a cell that is known (the slot the control was dropped in).</summary>
    private static LayoutPlace TablePlace(LoadedDesign design, TableLayoutPanel table, Control control, (int Column, int Row) cell, string tableName)
    {
        (int column, int row) = cell;
        Control? other = table.GetControlFromPosition(column, row);
        if (other is null || other == control)
        {
            return new LayoutPlace(tableName, null, (column, row), null);
        }

        if (control.Parent != table || DesignGeometry.Name(design, other) is not { } otherName)
        {
            throw new RpcException(RpcErrorCodes.InvalidParams, $"The cell ({column}, {row}) of {tableName} is taken.");
        }

        TableLayoutPanelCellPosition from = table.GetPositionFromControl(control);
        return new LayoutPlace(tableName, null, (column, row), (otherName, from.Column, from.Row));
    }

    /// <summary>
    ///  The index in <paramref name="flow"/>'s controls (counted without <paramref name="moving"/>) of a drop at
    ///  <paramref name="point"/>: before the first control the point comes before, in the flow's reading order. A
    ///  horizontal flow whose <c>RightToLeft</c> is Yes is laid out mirrored, so it reads the other way. A hidden
    ///  control has no place on the surface: it counts for the index and is not asked.
    /// </summary>
    internal static int FlowIndexAt(LoadedDesign design, FlowLayoutPanel flow, Form host, Point point, Control? moving)
    {
        bool horizontal = flow.FlowDirection is FlowDirection.LeftToRight or FlowDirection.RightToLeft;
        bool reversed = flow.FlowDirection is FlowDirection.RightToLeft or FlowDirection.BottomUp;
        reversed ^= horizontal && flow.RightToLeft == RightToLeft.Yes;
        List<Control> children = [.. flow.Controls.Cast<Control>().Where(c => c != moving && DesignGeometry.Name(design, c) is not null)];
        for (int i = 0; i < children.Count; i++)
        {
            if (!children[i].Visible)
            {
                continue;
            }

            Rectangle b = DesignGeometry.Bounds(children[i], host);
            // Across the flow: an earlier line; along it: before the control's middle (after it for a reversed flow).
            (int across, int acrossStart, int acrossEnd, int along, int middle) = horizontal
                ? (point.Y, b.Top, b.Bottom, point.X, b.X + (b.Width / 2))
                : (point.X, b.Left, b.Right, point.Y, b.Y + (b.Height / 2));
            if (across < acrossStart || (across < acrossEnd && (reversed ? along > middle : along < middle)))
            {
                return i;
            }
        }

        return children.Count;
    }
}
