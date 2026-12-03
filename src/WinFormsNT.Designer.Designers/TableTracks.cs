// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.ComponentModel;
using System.ComponentModel.Design;
using System.Globalization;
using System.Windows.Forms;

namespace WinFormsNT.Design.Designers;

/// <summary>
///  The rows and columns ("tracks") of a table layout panel, changed where the user points:
///  the line between two tracks is moved, a track is inserted or deleted where the user points, a
///  track gets another size type, or the type and size the Column and Row Styles dialog gives it. Every method takes
///  <c>rows</c>: true for the rows, false for
///  the columns. The changes go through the design's services (the styles are announced as changed, the counts are set
///  through their descriptors), so called from a designer's callback they are written to the source as one undoable
///  step. Written for this project.
/// </summary>
public static class TableTracks
{
    /// <summary>The size, in design units, a track keeps when the line beside it is dragged.</summary>
    public const int MinimumSize = 8;

    /// <summary>The number of rows or columns.</summary>
    public static int Count(TableLayoutPanel table, bool rows)
    {
        ArgumentNullException.ThrowIfNull(table);
        return rows ? table.RowCount : table.ColumnCount;
    }

    /// <summary>
    ///  The sizes the last layout gave the tracks, in design units: one per track of <see cref="Count"/> (a track the
    ///  layout did not reach has none: 0).
    /// </summary>
    public static int[] Sizes(TableLayoutPanel table, bool rows)
    {
        int[] laid = rows ? table.GetRowHeights() : table.GetColumnWidths();
        int[] sizes = new int[Math.Max(0, Count(table, rows))];
        Array.Copy(laid, sizes, Math.Min(laid.Length, sizes.Length));
        return sizes;
    }

    /// <summary>
    ///  How far the line after track <paramref name="index"/> can be dragged: both neighbours keep
    ///  <see cref="MinimumSize"/> (a track already smaller does not shrink).
    /// </summary>
    public static (int Minimum, int Maximum) Limits(TableLayoutPanel table, bool rows, int index)
    {
        int[] sizes = Sizes(table, rows);
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, sizes.Length - 1);
        return (Math.Min(0, MinimumSize - sizes[index]), Math.Max(0, sizes[index + 1] - MinimumSize));
    }

    /// <summary>
    ///  The width of the border <see cref="TableLayoutPanel.CellBorderStyle"/> draws before each track: the layout
    ///  counts it in the track's size (<see cref="Sizes"/>), and a style's size is without it.
    /// </summary>
    public static int BorderWidth(TableLayoutPanel table)
    {
        ArgumentNullException.ThrowIfNull(table);
        return table.CellBorderStyle switch
        {
            TableLayoutPanelCellBorderStyle.None => 0,
            TableLayoutPanelCellBorderStyle.Single => 1,
            TableLayoutPanelCellBorderStyle.Inset or TableLayoutPanelCellBorderStyle.Outset => 2,
            _ => 3,
        };
    }

    /// <summary>
    ///  Moves the line after track <paramref name="index"/> by <paramref name="delta"/> design units (within
    ///  <see cref="Limits"/>), by the size types of the two tracks beside it: both percent, they split their
    ///  combined share in proportion to their new sizes (the other tracks keep theirs); otherwise each of the two that
    ///  is absolute or auto-size becomes absolute at its new size, and a percent track beside it gets the share that
    ///  gives it its new size among the other percent tracks (alone, it takes what is left anyway). So the line is
    ///  where it was dropped. Tracks without a style get an auto-size one first.
    /// </summary>
    public static void Resize(TableLayoutPanel table, bool rows, int index, int delta)
    {
        (int minimum, int maximum) = Limits(table, rows, index);
        delta = Math.Clamp(delta, minimum, maximum);
        if (delta == 0)
        {
            return;
        }

        // What the styles size: the tracks without their border.
        int border = BorderWidth(table), count = Count(table, rows);
        int[] sizes = [.. Sizes(table, rows).Select(size => Math.Max(0, size - border))];
        int first = Math.Max(0, sizes[index] + delta), second = Math.Max(0, sizes[index + 1] - delta);
        ChangeStyles(table, rows, styles =>
        {
            TableLayoutStyle a = styles[index], b = styles[index + 1];
            if (a.SizeType == SizeType.Percent && b.SizeType == SizeType.Percent)
            {
                float total = Size(a) + Size(b);
                float share = Share(total * first / Math.Max(1, first + second));
                SetSize(a, share);
                SetSize(b, Share(total - share));
                return;
            }

            // The room the percent tracks share, before and after: a track that stops being a percent track is not
            // among them, and the other one of the two takes or gives the distance.
            int room = 0;
            for (int i = 0; i < count; i++)
            {
                room += styles[i].SizeType == SizeType.Percent ? sizes[i] : 0;
            }

            if (a.SizeType == SizeType.Percent)
            {
                Rescale(styles, count, index, first, room + delta);
            }
            else
            {
                a.SizeType = SizeType.Absolute;
                SetSize(a, first);
            }

            if (b.SizeType == SizeType.Percent)
            {
                Rescale(styles, count, index + 1, second, room - delta);
            }
            else
            {
                b.SizeType = SizeType.Absolute;
                SetSize(b, second);
            }
        });
        table.PerformLayout();

        // Gives a percent track the share that is worth <size> when the percent tracks share <room>: the others keep
        // their shares, so the track's share is theirs times its part of the room over their part.
        static void Rescale(TableLayoutStyleCollection styles, int count, int track, int size, int room)
        {
            float others = 0;
            for (int i = 0; i < count; i++)
            {
                others += i != track && styles[i].SizeType == SizeType.Percent ? Size(styles[i]) : 0;
            }

            if (others > 0 && size > 0 && room > size)
            {
                SetSize(styles[track], Share(others * size / (room - size)));
            }
        }
    }

    /// <summary>The size type of track <paramref name="index"/>; a track without a style sizes to its contents.</summary>
    public static SizeType SizeTypeOf(TableLayoutPanel table, bool rows, int index)
    {
        ArgumentNullException.ThrowIfNull(table);
        TableLayoutStyleCollection styles = rows ? table.RowStyles : table.ColumnStyles;
        return index >= 0 && index < styles.Count ? styles[index].SizeType : SizeType.AutoSize;
    }

    /// <summary>
    ///  The controls <see cref="Delete"/> deletes with track <paramref name="index"/>: those in it that span no other
    ///  track (a control that spans several loses one from its span instead). By the cell the last layout gave each
    ///  control, else the cell its code asks for.
    /// </summary>
    public static IReadOnlyList<Control> ControlsIn(TableLayoutPanel table, bool rows, int index)
    {
        ArgumentNullException.ThrowIfNull(table);
        return [.. table.Controls.Cast<Control>().Where(c => Place(table, c) is { } place && (rows ? place.Row : place.Column) == index && (rows ? place.RowSpan : place.ColumnSpan) == 1)];
    }

    /// <summary>
    ///  The tracks of the other axis in which a control spans across the line after track <paramref name="index"/>
    ///  (for the line after a column: the rows where a control covers that column and the next): the line is not
    ///  shown over such a control.
    /// </summary>
    public static IReadOnlySet<int> SpannedAcross(TableLayoutPanel table, bool rows, int index)
    {
        ArgumentNullException.ThrowIfNull(table);
        HashSet<int> spanned = [];
        foreach (Control control in table.Controls)
        {
            if (Place(table, control) is { } place)
            {
                (int start, int span, int across, int acrossSpan) = rows ? (place.Row, place.RowSpan, place.Column, place.ColumnSpan) : (place.Column, place.ColumnSpan, place.Row, place.RowSpan);
                if (start <= index && index + 1 < start + span)
                {
                    spanned.UnionWith(Enumerable.Range(across, acrossSpan));
                }
            }
        }

        return spanned;
    }

    /// <summary>
    ///  Inserts a track before track <paramref name="index"/> (<see cref="Count"/>: after the last). The controls at
    ///  and after it move by one, and a control that spans across the new track spans it too. The new track's style
    ///  follows D-136: when every style is a percent style they all get an equal share, otherwise the new one gets the
    ///  percent styles' average share (100 when there is none). At the end, a style that waits for the new track (a
    ///  table may have more styles than tracks) is used.
    /// </summary>
    public static void Insert(TableLayoutPanel table, bool rows, int index)
    {
        int count = Count(table, rows);
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(index, count);
        Dictionary<Control, Cell> places = Places(table);
        table.SuspendLayout();
        try
        {
            if (index < count || (rows ? table.RowStyles.Count : table.ColumnStyles.Count) <= count)
            {
                ChangeStyles(table, rows, styles =>
                {
                    List<TableLayoutStyle> existing = [.. styles.Cast<TableLayoutStyle>().Take(count)];
                    float share;
                    if (count > 0 && existing.TrueForAll(s => s.SizeType == SizeType.Percent))
                    {
                        share = Share(100F / (count + 1));
                        existing.ForEach(s => SetSize(s, share));
                    }
                    else
                    {
                        List<float> percents = [.. existing.Where(s => s.SizeType == SizeType.Percent).Select(Size)];
                        share = percents.Count > 0 ? Share(percents.Average()) : 100F;
                    }

                    ((System.Collections.IList)styles).Insert(index, rows ? new RowStyle(SizeType.Percent, share) : new ColumnStyle(SizeType.Percent, share));
                });
            }

            SetCount(table, rows, count + 1);
            foreach ((Control control, Cell cell) in places)
            {
                int start = rows ? cell.Row : cell.Column, span = rows ? cell.RowSpan : cell.ColumnSpan;
                MoveTo(table, control, rows, cell, start >= index ? start + 1 : start, start < index && index < start + span ? span + 1 : span);
            }
        }
        finally
        {
            table.ResumeLayout(performLayout: true);
        }
    }

    /// <summary>
    ///  Deletes track <paramref name="index"/> and its style. The controls in it are deleted with it
    ///  (<see cref="ControlsIn"/>; through the designer host, so the deletion is part of the same undoable step), a
    ///  control that spans it loses one from its span, and the controls after it move by one. In a table of percent
    ///  styles only, the two neighbours of a track deleted in the middle take half of its share each; when the first
    ///  or the last is deleted the styles left get an equal share again (the rule of D-144). In every other case the
    ///  percent styles left share 100 in proportion (<see cref="ShareAfterRemoval"/>). The last track of a
    ///  table is not deleted.
    /// </summary>
    public static void Delete(TableLayoutPanel table, bool rows, int index)
    {
        int count = Count(table, rows);
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, count);
        if (count <= 1)
        {
            return;
        }

        IReadOnlyList<Control> deleted = ControlsIn(table, rows, index);
        Dictionary<Control, Cell> places = Places(table);
        IDesignerHost? host = table.Site?.GetService(typeof(IDesignerHost)) as IDesignerHost;
        table.SuspendLayout();
        try
        {
            foreach (Control control in deleted)
            {
                places.Remove(control);
                if (host is not null && control.Site is not null)
                {
                    host.DestroyComponent(control);
                }
                else
                {
                    table.Controls.Remove(control);
                    control.Dispose();
                }
            }

            foreach ((Control control, Cell cell) in places)
            {
                int start = rows ? cell.Row : cell.Column, span = rows ? cell.RowSpan : cell.ColumnSpan;
                MoveTo(table, control, rows, cell, start > index ? start - 1 : start, start <= index && index < start + span ? span - 1 : span);
            }

            ChangeStyles(table, rows, styles =>
            {
                TableLayoutStyle gone = styles[index];
                styles.RemoveAt(index);
                ShareAfterRemoval(gone, [.. styles.Cast<TableLayoutStyle>().Take(count - 1)], index);
            });
            SetCount(table, rows, count - 1);
        }
        finally
        {
            table.ResumeLayout(performLayout: true);
        }
    }

    /// <summary>
    ///  Gives track <paramref name="index"/> another size type, keeping the size it has now: absolute at the size the
    ///  last layout gave it (at least <see cref="MinimumSize"/>); percent with the share that size is worth among the other percent tracks (their average
    ///  share when it has no size, 100 when it is the only one); auto-size. Nothing changes when the track has that
    ///  type already.
    /// </summary>
    public static void SetSizeType(TableLayoutPanel table, bool rows, int index, SizeType type)
    {
        int count = Count(table, rows);
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, count);
        if (SizeTypeOf(table, rows, index) == type)
        {
            return;
        }

        int border = BorderWidth(table);
        int[] sizes = [.. Sizes(table, rows).Select(size => Math.Max(0, size - border))];
        ChangeStyles(table, rows, styles =>
        {
            float size = 0;
            if (type == SizeType.Absolute)
            {
                // A track without a size (an empty auto-size one) would vanish: it gets the smallest a drag leaves.
                size = Math.Max(MinimumSize, sizes[index]);
            }
            else if (type == SizeType.Percent)
            {
                // What a design unit is worth in percent among the other percent tracks, as they are laid out.
                float shares = 0, laid = 0;
                int others = 0;
                for (int i = 0; i < count; i++)
                {
                    if (i != index && styles[i].SizeType == SizeType.Percent)
                    {
                        shares += Size(styles[i]);
                        laid += sizes[i];
                        others++;
                    }
                }

                size = others == 0 ? 100F : laid > 0 && sizes[index] > 0 ? Share(sizes[index] * shares / laid) : Share(shares / others);
            }

            styles[index].SizeType = type;
            SetSize(styles[index], size);
        });
        table.PerformLayout();
    }

    /// <summary>
    ///  Gives track <paramref name="index"/> the size type and the size asked for (the Column and Row Styles dialog,
    ///  step 11): design units for an absolute track, a share for a percent one; an auto-size
    ///  track has no size. Nothing changes, and nothing is announced, when the track has them already (a track
    ///  without a style sizes to its contents).
    /// </summary>
    public static void SetStyle(TableLayoutPanel table, bool rows, int index, SizeType type, float size)
    {
        int count = Count(table, rows);
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, count);
        ArgumentOutOfRangeException.ThrowIfNegative(size);
        size = type == SizeType.AutoSize ? 0 : size;
        TableLayoutStyleCollection existing = rows ? table.RowStyles : table.ColumnStyles;
        if (index < existing.Count ? existing[index].SizeType == type && Size(existing[index]) == size : type == SizeType.AutoSize)
        {
            return;
        }

        ChangeStyles(table, rows, styles =>
        {
            styles[index].SizeType = type;
            SetSize(styles[index], size);
        });
        table.PerformLayout();
    }

    /// <summary>
    ///  The size track <paramref name="index"/>'s style asks for (design units or a share); 0 for an auto-size track
    ///  and for one without a style.
    /// </summary>
    public static float StyleSize(TableLayoutPanel table, bool rows, int index)
    {
        ArgumentNullException.ThrowIfNull(table);
        TableLayoutStyleCollection styles = rows ? table.RowStyles : table.ColumnStyles;
        return index >= 0 && index < styles.Count && styles[index].SizeType != SizeType.AutoSize ? Size(styles[index]) : 0;
    }

    /// <summary>
    ///  Where a control of the table is, as <see cref="Insert"/> and <see cref="Delete"/> see it: the cell the last
    ///  layout gave it, else the one its code asks for, with its spans; null when it has neither.
    /// </summary>
    public static (int Column, int Row, int ColumnSpan, int RowSpan)? CellOf(TableLayoutPanel table, Control control)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(control);
        return Place(table, control) is { } place ? (place.Column, place.Row, place.ColumnSpan, place.RowSpan) : null;
    }

    /// <summary>A control's cell and spans.</summary>
    private readonly record struct Cell(int Column, int Row, int ColumnSpan, int RowSpan);

    /// <summary>Where a control is: the cell the last layout gave it, else the one its code asks for; null when it has neither.</summary>
    private static Cell? Place(TableLayoutPanel table, Control control)
    {
        TableLayoutPanelCellPosition placed = table.GetPositionFromControl(control), asked = table.GetCellPosition(control);
        int column = placed.Column >= 0 ? placed.Column : asked.Column, row = placed.Row >= 0 ? placed.Row : asked.Row;
        return column < 0 || row < 0 ? null : new Cell(column, row, Math.Max(1, table.GetColumnSpan(control)), Math.Max(1, table.GetRowSpan(control)));
    }

    private static Dictionary<Control, Cell> Places(TableLayoutPanel table)
    {
        Dictionary<Control, Cell> places = [];
        foreach (Control control in table.Controls)
        {
            if (Place(table, control) is { } place)
            {
                places[control] = place;
            }
        }

        return places;
    }

    /// <summary>
    ///  Puts a control at <paramref name="start"/> with <paramref name="span"/> along the axis, in the cell it has on
    ///  the other one. Its cell is set when it is not the one its code asks for (a control the layout placed is pinned
    ///  where it was, so the change does not let it flow elsewhere); the host writes the cells and spans that changed.
    /// </summary>
    private static void MoveTo(TableLayoutPanel table, Control control, bool rows, Cell cell, int start, int span)
    {
        TableLayoutPanelCellPosition target = rows ? new(cell.Column, start) : new(start, cell.Row);
        if (table.GetCellPosition(control) != target)
        {
            table.SetCellPosition(control, target);
        }

        if (span != (rows ? cell.RowSpan : cell.ColumnSpan))
        {
            if (rows)
            {
                table.SetRowSpan(control, span);
            }
            else
            {
                table.SetColumnSpan(control, span);
            }
        }
    }

    /// <summary>Sets the number of rows or columns through its descriptor, so the host records it.</summary>
    private static void SetCount(TableLayoutPanel table, bool rows, int count)
        => TypeDescriptor.GetProperties(table)[rows ? nameof(TableLayoutPanel.RowCount) : nameof(TableLayoutPanel.ColumnCount)]!.SetValue(table, count);

    /// <summary>
    ///  Changes the row or column styles in place, announced through the design's change service so the host writes
    ///  them again. Tracks without a style get an auto-size one first (they size to their contents: it keeps
    ///  them so), so every track has its style when <paramref name="change"/> runs.
    /// </summary>
    private static void ChangeStyles(TableLayoutPanel table, bool rows, Action<TableLayoutStyleCollection> change)
    {
        TableLayoutStyleCollection styles = rows ? table.RowStyles : table.ColumnStyles;
        IComponentChangeService? changes = table.Site?.GetService(typeof(IComponentChangeService)) as IComponentChangeService;
        PropertyDescriptor? property = TypeDescriptor.GetProperties(table)[rows ? nameof(TableLayoutPanel.RowStyles) : nameof(TableLayoutPanel.ColumnStyles)];
        changes?.OnComponentChanging(table, property);
        for (int count = Count(table, rows); styles.Count < count;)
        {
            styles.Add(rows ? new RowStyle() : new ColumnStyle());
        }

        change(styles);
        changes?.OnComponentChanged(table, property, null, null);
    }

    /// <summary>
    ///  A share to seven significant digits, as D-136 writes shares (<c>33.33333F</c>). Public for the host's Column
    ///  and Row Styles dialog, which leaves the shares it was given adding up to 100: one rule, in one place.
    /// </summary>
    public static float Share(float percent) => Share((double)percent);

    private static float Share(double percent) => float.Parse(percent.ToString("G7", CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);

    /// <summary>
    ///  What the styles left get when a track's style was removed (Remove Last Row and Column; Delete):
    ///  the one rule of both. <paramref name="gone"/> is the removed style, <paramref name="left"/> the styles
    ///  of the tracks left, in order, and <paramref name="index"/> where the removed one was. When the removed style
    ///  and all those left are percent styles, the two neighbours of one removed in the middle take half of its
    ///  share each, and when the first or the last was removed the styles left get an equal share. In every other
    ///  case the percent styles left share 100 in proportion (<see cref="ShareHundred"/>): nothing changes when they
    ///  add up to 100 already.
    /// </summary>
    internal static void ShareAfterRemoval(TableLayoutStyle gone, IReadOnlyList<TableLayoutStyle> left, int index)
    {
        if (gone.SizeType != SizeType.Percent || left.Any(s => s.SizeType != SizeType.Percent))
        {
            ShareHundred(left);
        }
        else if (index > 0 && index < left.Count)
        {
            // In the middle: the two neighbours take half of its share each, the others keep theirs.
            // (Rounded to four decimals: three shares of 33.33333 leave two of 50, not of 49.99999.)
            float half = Size(gone) / 2;
            SetSize(left[index - 1], Share(MathF.Round(Size(left[index - 1]) + half, 4)));
            SetSize(left[index], Share(MathF.Round(Size(left[index]) + half, 4)));
        }
        else
        {
            float share = Share(100F / left.Count);
            foreach (TableLayoutStyle style in left)
            {
                SetSize(style, share);
            }
        }
    }

    /// <summary>
    ///  Makes the percent styles among <paramref name="styles"/> add up to 100, each keeping its part of their sum
    ///  (<see cref="SharesOfHundred"/>). The layout gives percent tracks room by their part of the sum, so no
    ///  track changes its size by this. The absolute and auto-size styles are never touched.
    /// </summary>
    internal static void ShareHundred(IEnumerable<TableLayoutStyle> styles)
    {
        List<TableLayoutStyle> percents = [.. styles.Where(s => s.SizeType == SizeType.Percent)];
        float[] shares = SharesOfHundred([.. percents.Select(Size)]);
        for (int i = 0; i < shares.Length; i++)
        {
            SetSize(percents[i], shares[i]);
        }
    }

    /// <summary>
    ///  The shares given, made to add up to 100, each keeping its part of their sum: the rule the usual Column and
    ///  Row Styles dialog applies on OK. Computed in double and kept to seven digits (<see cref="Share(float)"/>): 20
    ///  and 40 give 33.33333 and 66.66667. The shares are returned as they are when they add up to 100 already
    ///  (within 0.005), when there is none, or when their sum is 0. Public for the host's Column and Row Styles
    ///  dialog: one rule, in one place.
    /// </summary>
    public static float[] SharesOfHundred(IReadOnlyList<float> shares)
    {
        ArgumentNullException.ThrowIfNull(shares);
        double total = shares.Sum(s => (double)s);
        return total <= 0 || Math.Abs(total - 100) <= 0.005 ? [.. shares] : [.. shares.Select(s => Share((double)s * 100 / total))];
    }

    internal static float Size(TableLayoutStyle style) => style is RowStyle row ? row.Height : ((ColumnStyle)style).Width;

    internal static void SetSize(TableLayoutStyle style, float size)
    {
        if (style is RowStyle row)
        {
            row.Height = size;
        }
        else
        {
            ((ColumnStyle)style).Width = size;
        }
    }
}
