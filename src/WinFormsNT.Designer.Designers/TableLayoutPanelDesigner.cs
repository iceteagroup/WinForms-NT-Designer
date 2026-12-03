// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.ComponentModel;
using System.ComponentModel.Design;
using System.Drawing;
using System.Windows.Forms;
using System.Windows.Forms.Design;

namespace WinFormsNT.Design.Designers;

/// <summary>
///  Table layout panels: containers whose children go in cells; a smart tag adds rows and columns. While the table or
///  something inside it is selected, the lines between its rows and columns are shown and can be dragged
///  (<see cref="TableTracks.Resize"/>), and a zone per column along its top edge and per
///  row along its left edge has the menu that inserts or deletes a track there and sets its size type (step 8). The
///  Column and Row Styles dialog (step 11) is the host's: the smart tag offers it as the editor of the table's
///  <c>ColumnStyles</c>, and a track's menu asks the host for it (<see cref="IUIService.ShowComponentEditor"/>).
/// </summary>
public class TableLayoutPanelDesigner : ParentControlDesigner
{
    /// <inheritdoc/>
    public override IReadOnlyList<DesignerActionList> ActionLists => [new TableLayoutPanelActions((TableLayoutPanel)Control), new DockActions(Control)];

    /// <inheritdoc/>
    /// <remarks>A new table is two by two, each row and column with half of it.</remarks>
    public override void InitializeNewComponent(NewComponentValues values)
    {
        ArgumentNullException.ThrowIfNull(values);
        values.Set(nameof(TableLayoutPanel.ColumnCount), 2);
        values.Set(nameof(TableLayoutPanel.RowCount), 2);
        for (int i = 0; i < 2; i++)
        {
            values.AddItem(nameof(TableLayoutPanel.ColumnStyles), new ColumnStyle(SizeType.Percent, 50F));
            values.AddItem(nameof(TableLayoutPanel.RowStyles), new RowStyle(SizeType.Percent, 50F));
        }
    }

    /// <inheritdoc/>
    /// <remarks>The cells a dragged control may take: the free ones, and for a control of the table the taken ones too (a swap).</remarks>
    public override IReadOnlyList<DropSlot> GetDropSlots(IComponent dragged)
    {
        ArgumentNullException.ThrowIfNull(dragged);
        return LayoutSlots.Table((TableLayoutPanel)Control, dragged);
    }

    /// <inheritdoc/>
    public override IReadOnlyList<InputAdorner> InputAdorners
    {
        get
        {
            TableLayoutPanel table = (TableLayoutPanel)Control;
            if (!IsSelectedWithin(table))
            {
                return [];
            }

            // Where the tracks begin: the display rectangle's corner (after the padding, moved by scrolling). A track's
            // size counts the cell border before it, so the tracks meet where a border begins. Nothing is offered
            // outside the client area (a table whose tracks overflow it, or scrolled).
            Point origin = table.DisplayRectangle.Location;
            Rectangle client = table.ClientRectangle;
            int[] widths = TableTracks.Sizes(table, rows: false), heights = TableTracks.Sizes(table, rows: true);
            List<InputAdorner> adorners = [];

            // TODO(wave-B): a right-to-left table lays its columns out from the right: until the lines and zones of
            // its columns are computed that way, only its rows are offered.
            if (table.RightToLeft != RightToLeft.Yes)
            {
                AddLines(adorners, table, rows: false, widths, heights, origin, client);
                AddZones(adorners, table, rows: false, widths, origin, client);
            }

            AddLines(adorners, table, rows: true, heights, widths, origin, client);
            AddZones(adorners, table, rows: true, heights, origin, client);
            return adorners;
        }
    }

    /// <summary>
    ///  Whether the table's adorners can be in scope: it, or a control inside it, is selected. The host asks every
    ///  designer after every change, so nothing is built for a table the selection is not in (a selection of
    ///  components that are not controls, such as the items of a strip inside the table, shows none).
    /// </summary>
    private bool IsSelectedWithin(TableLayoutPanel table)
        => GetService(typeof(ISelectionService)) is not ISelectionService selection
            || selection.GetSelectedComponents().OfType<Control>().Any(control => control == table || table.Contains(control));

    /// <summary>
    ///  The thickness, in design units, of the zones along the table's top and left edges: inside the margin a control
    ///  keeps from its cell by default, so a zone does not lie over the controls of the first row and column.
    /// </summary>
    private const int ZoneSize = 3;

    /// <summary>
    ///  One zone per track along the client area's edge (the columns' along the top, the rows' along the left): a
    ///  click selects the table, a right-click shows the track's menu. The part of a zone outside the client
    ///  area is cut off, and a track that lies outside it has none.
    /// </summary>
    private void AddZones(List<InputAdorner> adorners, TableLayoutPanel table, bool rows, int[] sizes, Point origin, Rectangle client)
    {
        int offset = 0;
        for (int i = 0; i < sizes.Length; i++)
        {
            string name = (rows ? "Row " : "Column ") + (i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture);
            // The corner belongs to the first column: the rows' zones begin under it.
            int start = rows ? Math.Max(origin.Y + offset, client.Top + ZoneSize) : Math.Max(origin.X + offset, client.Left);
            int end = Math.Min((rows ? origin.Y : origin.X) + offset + sizes[i], rows ? client.Bottom : client.Right);
            offset += sizes[i];
            if (end < start || (end == start && sizes[i] > 0))
            {
                continue;
            }

            adorners.Add(new ClickAdorner(rows ? $"row:{i}" : $"column:{i}",
                rows ? new Rectangle(client.Left, start, Math.Min(ZoneSize, client.Width), end - start) : new Rectangle(start, client.Top, end - start, Math.Min(ZoneSize, client.Height)),
                () => (GetService(typeof(ISelectionService)) as ISelectionService)?.SetSelectedComponents(new IComponent[] { table }))
            {
                Cursor = AdornerCursor.Pointer,
                Look = AdornerLook.Box,
                Scope = AdornerScope.SelectedWithin,
                ToolTip = name + ": right-click to insert, delete or change its size type",
                Menu = [new AdornerMenuItem(name, null) { Items = TrackMenu(table, rows, i, () => EditStyles(table, rows)) }],
            });
        }
    }

    /// <summary>
    ///  Asks the host for the Column and Row Styles dialog, on the rows or the columns: the host shows the
    ///  editor of the styles once this callback has returned, and what the dialog does is an undo step of its own.
    ///  A host without the service shows nothing.
    /// </summary>
    private void EditStyles(TableLayoutPanel table, bool rows)
        => (GetService(typeof(IUIService)) as IUIService)?.ShowComponentEditor(rows ? table.RowStyles : table.ColumnStyles, table);

    /// <summary>
    ///  A track's menu: insert before and after, delete (the text says how many controls go with it), its
    ///  size type, checked, and the Column and Row Styles dialog.
    /// </summary>
    private static List<AdornerMenuItem> TrackMenu(TableLayoutPanel table, bool rows, int index, Action editStyles)
    {
        string track = rows ? "Row" : "Column";
        int going = TableTracks.ControlsIn(table, rows, index).Count;
        SizeType type = TableTracks.SizeTypeOf(table, rows, index);
        AdornerMenuItem Type(string text, SizeType value) => new(text, () => TableTracks.SetSizeType(table, rows, index, value)) { Checked = type == value };
        return
        [
            new AdornerMenuItem($"Insert {track} Before", () => TableTracks.Insert(table, rows, index)),
            new AdornerMenuItem($"Insert {track} After", () => TableTracks.Insert(table, rows, index + 1)),
            new AdornerMenuItem(going switch { 0 => $"Delete {track}", 1 => $"Delete {track} and 1 Control", _ => $"Delete {track} and {going} Controls" },
                () => TableTracks.Delete(table, rows, index)) { Enabled = TableTracks.Count(table, rows) > 1 },
            AdornerMenuItem.Separator,
            Type("Absolute", SizeType.Absolute),
            Type("Percent", SizeType.Percent),
            Type("AutoSize", SizeType.AutoSize),
            AdornerMenuItem.Separator,
            new AdornerMenuItem("Edit Rows and Columns...", editStyles),
        ];
    }

    /// <summary>
    ///  The lines to drag between each two tracks that can give or take room, across the other axis' tracks. A line is
    ///  not offered over a control that spans across it: it is cut into the pieces beside such controls (the first
    ///  piece is <c>column-line:0</c>, the next ones <c>column-line:0:1</c>...). Pieces are cut at the client area.
    /// </summary>
    private static void AddLines(List<InputAdorner> adorners, TableLayoutPanel table, bool rows, int[] sizes, int[] across, Point origin, Rectangle client)
    {
        int offset = 0;
        for (int i = 0; i < sizes.Length - 1; i++)
        {
            offset += sizes[i];
            (int minimum, int maximum) = TableTracks.Limits(table, rows, i);
            if (minimum == 0 && maximum == 0)
            {
                continue;
            }

            // The pieces: runs of the other axis' tracks in which no control spans across the line.
            IReadOnlySet<int> spanned = TableTracks.SpannedAcross(table, rows, i);
            int index = i, piece = 0, from = 0, at = 0;
            for (int j = 0; j <= across.Length; j++)
            {
                if (j == across.Length || spanned.Contains(j))
                {
                    Rectangle bounds = Rectangle.Intersect(client, rows ? new Rectangle(origin.X + from, origin.Y + offset, at - from, 1) : new Rectangle(origin.X + offset, origin.Y + from, 1, at - from));
                    if (bounds.Width > 0 && bounds.Height > 0)
                    {
                        string id = (rows ? "row-line:" : "column-line:") + i.ToString(System.Globalization.CultureInfo.InvariantCulture)
                            + (piece == 0 ? "" : ":" + piece.ToString(System.Globalization.CultureInfo.InvariantCulture));
                        piece++;
                        adorners.Add(new DragAdorner(id, bounds, rows ? DragAxis.Vertical : DragAxis.Horizontal, delta => TableTracks.Resize(table, rows, index, rows ? delta.Y : delta.X))
                        {
                            Cursor = rows ? AdornerCursor.SizeVertical : AdornerCursor.SizeHorizontal,
                            Look = AdornerLook.Line,
                            Scope = AdornerScope.SelectedWithin,
                            Minimum = minimum,
                            Maximum = maximum,
                            ToolTip = rows ? "Drag to resize the rows" : "Drag to resize the columns",
                        });
                    }

                    from = at + (j < across.Length ? across[j] : 0);
                }

                at += j < across.Length ? across[j] : 0;
            }
        }
    }
}

/// <summary>
///  A table layout panel's smart tag: Edit Rows and Columns (the "…" opens the Column and Row Styles dialog, the
///  editor of the table's <c>ColumnStyles</c>), Add Row and Add Column. The new row or column gets a percent style:
///  when every existing one is a percent style they all get an equal share, otherwise the new one gets the existing
///  percent styles' average share (100 when there is none), and the absolute and auto-size ones keep their size. In a
///  Localizable form whose table keeps its styles in the .resx, the server writes no style statements.
/// </summary>
public sealed class TableLayoutPanelActions(TableLayoutPanel table) : DesignerActionList(table)
{
    /// <inheritdoc/>
    /// <remarks>A new table shows its smart tag: rows and columns are what it needs first.</remarks>
    public override bool AutoShow => true;

    /// <summary>The columns' styles (the "…" opens the Column and Row Styles dialog, on the columns).</summary>
    public object ColumnStyles => table.ColumnStyles;

    /// <summary>Adds a row at the bottom.</summary>
    public void AddRow() => Add(rows: true);

    /// <summary>Adds a column at the right.</summary>
    public void AddColumn() => Add(rows: false);

    private void Add(bool rows)
    {
        TableLayoutStyleCollection styles = rows ? table.RowStyles : table.ColumnStyles;
        int count = rows ? table.RowCount : table.ColumnCount;
        string stylesName = rows ? nameof(TableLayoutPanel.RowStyles) : nameof(TableLayoutPanel.ColumnStyles);

        // Only when no style waits for the new track already (a table may have more styles than tracks).
        if (styles.Count <= count)
        {
            // The styles are a collection, changed in place: the change is announced so the host writes them again.
            IComponentChangeService? changes = GetService(typeof(IComponentChangeService)) as IComponentChangeService;
            PropertyDescriptor? stylesProperty = TypeDescriptor.GetProperties(table)[stylesName];
            changes?.OnComponentChanging(table, stylesProperty);

            // Tracks without a style size to their contents: an auto-size style each keeps them so.
            while (styles.Count < count)
            {
                styles.Add(rows ? new RowStyle() : new ColumnStyle());
            }

            List<TableLayoutStyle> existing = [.. styles.Cast<TableLayoutStyle>()];
            float share;
            if (count > 0 && existing.TrueForAll(s => s.SizeType == SizeType.Percent))
            {
                share = TableTracks.Share(100F / (count + 1));
                foreach (TableLayoutStyle style in existing)
                {
                    TableTracks.SetSize(style, share);
                }
            }
            else
            {
                List<float> percents = [.. existing.Where(s => s.SizeType == SizeType.Percent).Select(TableTracks.Size)];
                share = percents.Count > 0 ? TableTracks.Share(percents.Average()) : 100F;
            }

            styles.Add(rows ? new RowStyle(SizeType.Percent, share) : new ColumnStyle(SizeType.Percent, share));
            changes?.OnComponentChanged(table, stylesProperty, null, null);
        }

        SetProperty(rows ? nameof(TableLayoutPanel.RowCount) : nameof(TableLayoutPanel.ColumnCount), count + 1);
    }

    /// <summary>Removes the bottom row (offered when there are several and the last holds no control).</summary>
    public void RemoveLastRow() => RemoveLast(rows: true);

    /// <summary>Removes the right column (offered when there are several and the last holds no control).</summary>
    public void RemoveLastColumn() => RemoveLast(rows: false);

    /// <summary>
    ///  Removes the last row or column and its style; when it and the styles left are all percent styles they
    ///  get an equal share again, as Add does; otherwise the percent styles left share 100 in proportion
    ///  (<see cref="TableTracks.ShareAfterRemoval"/>). A last track without a style leaves the styles alone.
    /// </summary>
    private void RemoveLast(bool rows)
    {
        int count = rows ? table.RowCount : table.ColumnCount;
        if (count <= 1 || HasControlIn(rows, count - 1))
        {
            return;
        }

        TableLayoutStyleCollection styles = rows ? table.RowStyles : table.ColumnStyles;
        if (styles.Count >= count)
        {
            IComponentChangeService? changes = GetService(typeof(IComponentChangeService)) as IComponentChangeService;
            PropertyDescriptor? stylesProperty = TypeDescriptor.GetProperties(table)[rows ? nameof(TableLayoutPanel.RowStyles) : nameof(TableLayoutPanel.ColumnStyles)];
            changes?.OnComponentChanging(table, stylesProperty);
            TableLayoutStyle gone = styles[count - 1];
            styles.RemoveAt(count - 1);
            TableTracks.ShareAfterRemoval(gone, [.. styles.Cast<TableLayoutStyle>().Take(count - 1)], count - 1);

            changes?.OnComponentChanged(table, stylesProperty, null, null);
        }

        SetProperty(rows ? nameof(TableLayoutPanel.RowCount) : nameof(TableLayoutPanel.ColumnCount), count - 1);
    }

    /// <summary>
    ///  Whether a control of the table covers row (or column) <paramref name="index"/>: from the cell the layout gave it,
    ///  and from the cell its code asks for (the layout may not have run since it changed), through its span.
    /// </summary>
    private bool HasControlIn(bool rows, int index)
    {
        foreach (Control control in table.Controls)
        {
            int span = Math.Max(1, rows ? table.GetRowSpan(control) : table.GetColumnSpan(control));
            TableLayoutPanelCellPosition placed = table.GetPositionFromControl(control), asked = table.GetCellPosition(control);
            foreach (int start in (int[])[rows ? placed.Row : placed.Column, rows ? asked.Row : asked.Column])
            {
                if (start >= 0 && start <= index && index < start + span)
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <inheritdoc/>
    public override IReadOnlyList<DesignerActionItem> GetItems()
    {
        List<DesignerActionItem> items =
        [
            new DesignerActionMethodItem(nameof(AddColumn), "Add Column"),
            new DesignerActionMethodItem(nameof(AddRow), "Add Row"),
        ];
        if (table.ColumnCount > 1 && !HasControlIn(rows: false, table.ColumnCount - 1))
        {
            items.Add(new DesignerActionMethodItem(nameof(RemoveLastColumn), "Remove Last Column"));
        }

        if (table.RowCount > 1 && !HasControlIn(rows: true, table.RowCount - 1))
        {
            items.Add(new DesignerActionMethodItem(nameof(RemoveLastRow), "Remove Last Row"));
        }

        // Last, as the usual smart tag has it under the tasks that add and remove.
        items.Add(new DesignerActionPropertyItem(nameof(ColumnStyles), "Edit Rows and Columns"));
        return items;
    }
}
