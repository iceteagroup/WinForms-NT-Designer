// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.ComponentModel;
using System.Drawing;
using System.Drawing.Design;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Windows.Forms;
using System.Windows.Forms.Design;
using WinFormsNT.Design.Designers;
using WinFormsNT.Designer.Protocol.JsonRpc;
using WinFormsNT.Designer.Server.Rpc;

namespace WinFormsNT.Designer.Server.Documents;

/// <summary>
///  One row or column as the Column and Row Styles dialog left it: the track of the table it was
///  (<paramref name="Origin"/>, -1 for a new one), whether it was deleted, and its size type and size. The tracks of
///  an axis are in the dialog's order, the deleted ones still where they were.
/// </summary>
internal sealed record TableStyleTrack(int Origin, bool Deleted, SizeType Type, float Size);

/// <summary>
///  What the Column and Row Styles dialog left: the tracks of each axis it changed
///  (null: untouched), and what the table was when the dialog opened (<see cref="Snapshot"/>).
/// </summary>
internal sealed record TableStylesChange(string Opened, IReadOnlyList<TableStyleTrack>? Columns, IReadOnlyList<TableStyleTrack>? Rows)
{
    /// <summary>
    ///  What the dialog reads of a table, as one text: the counts, every track's size type and size, and the cell and
    ///  spans of every control. Two tables with the same text are the same to the dialog. UI thread.
    /// </summary>
    public static string Snapshot(TableLayoutPanel table)
    {
        System.Text.StringBuilder text = new();
        foreach (bool rows in (bool[])[false, true])
        {
            int count = TableTracks.Count(table, rows);
            text.Append(rows ? "rows " : "columns ").Append(count.ToString(CultureInfo.InvariantCulture));
            for (int i = 0; i < count; i++)
            {
                text.Append(' ').Append(TableTracks.SizeTypeOf(table, rows, i)).Append(':').Append(TableTracks.StyleSize(table, rows, i).ToString("R", CultureInfo.InvariantCulture));
            }

            text.Append("; ");
        }

        foreach (Control control in table.Controls)
        {
            text.Append(control.Name).Append('@').Append(TableTracks.CellOf(table, control)?.ToString() ?? "-").Append(' ');
        }

        return text.ToString();
    }

    /// <summary>
    ///  Refuses when the table is no longer what the dialog was opened on (an undo, a reload, a change from the
    ///  surface or by another view while it was open): the dialog's tracks would be applied to other tracks. Called
    ///  before anything is changed.
    /// </summary>
    public void Check(TableLayoutPanel table, string name)
    {
        if (Snapshot(table) != Opened)
        {
            throw new RpcException(RpcErrorCodes.InvalidParams,
                $"The rows, columns or cells of {name} were changed while the Column and Row Styles dialog was open: what the dialog did was not applied. Open the dialog again.");
        }
    }

    /// <summary>
    ///  Makes the table what the dialog shows, through <see cref="TableTracks"/>: the new tracks are inserted where
    ///  they are, the deleted ones deleted from the last to the first (their controls go with them), and every
    ///  track left gets its size type and size. Called inside a designer's recorded change, so all of it is written as
    ///  one transaction; <see cref="Check"/> has been called. UI thread.
    /// </summary>
    public void Apply(TableLayoutPanel table)
    {
        Apply(table, rows: false, Columns);
        Apply(table, rows: true, Rows);
    }

    private static void Apply(TableLayoutPanel table, bool rows, IReadOnlyList<TableStyleTrack>? tracks)
    {
        if (tracks is null)
        {
            return;
        }

        // Every track before a new one is in the table when it is inserted (those to delete too): its place in the
        // list is its place in the table.
        for (int place = 0; place < tracks.Count; place++)
        {
            if (tracks[place].Origin < 0)
            {
                TableTracks.Insert(table, rows, place);
            }
        }

        for (int place = tracks.Count - 1; place >= 0; place--)
        {
            if (tracks[place].Deleted)
            {
                TableTracks.Delete(table, rows, place);
            }
        }

        int index = 0;
        foreach (TableStyleTrack track in tracks.Where(t => !t.Deleted))
        {
            TableTracks.SetStyle(table, rows, index++, track.Type, track.Size);
        }
    }
}

/// <summary>
///  The editor of a table layout panel's <c>ColumnStyles</c> and <c>RowStyles</c>: the Column and Row Styles dialog,
///  opened on the columns or on the rows. It changes nothing itself: OK returns a <see cref="TableStylesChange"/>,
///  which the host applies and writes as one transaction; Cancel, and OK without a change, return the value given.
/// </summary>
internal sealed class TableStylesEditor : UITypeEditor
{
    /// <summary>Whether a property is edited by this editor: the row or column styles of a table layout panel.</summary>
    public static bool Edits(object? instance, PropertyDescriptor property)
        => instance is TableLayoutPanel && property.Name is nameof(TableLayoutPanel.ColumnStyles) or nameof(TableLayoutPanel.RowStyles)
            && typeof(TableLayoutStyleCollection).IsAssignableFrom(property.PropertyType);

    public override UITypeEditorEditStyle GetEditStyle(ITypeDescriptorContext? context) => UITypeEditorEditStyle.Modal;

    public override object? EditValue(ITypeDescriptorContext? context, IServiceProvider provider, object? value)
    {
        if (context?.Instance is not TableLayoutPanel table)
        {
            return value;
        }

        using TableStylesDialog dialog = new(table, rows: context.PropertyDescriptor?.Name == nameof(TableLayoutPanel.RowStyles));
        DialogResult result = provider.GetService(typeof(IWindowsFormsEditorService)) is IWindowsFormsEditorService service ? service.ShowDialog(dialog) : dialog.ShowDialog();
        return result == DialogResult.OK && dialog.Result() is { } change ? change : value;
    }
}

/// <summary>
///  The Column and Row Styles dialog, laid out and behaving as is usual:
///  Show (Columns or Rows) over the list of tracks (Member, Size Type, Value) with Add, Delete and Insert under it;
///  beside it the Size Type box (Absolute with its pixels, Percent with its share, AutoSize), two hints, and OK and
///  Cancel. Several tracks can be selected and changed together. The dialog works on a copy: the table is read once,
///  when it opens, and <see cref="Result"/> says what to do to it. Layout in a 612 x 383 client area. Written for this
///  project.
/// </summary>
internal sealed class TableStylesDialog : Form
{
    /// <summary>The size a new track gets, and the size the boxes show for a type that is not the selected track's.</summary>
    private const int NewAbsoluteSize = 20;

    private const int NewPercentSize = 50;

    /// <summary>A track in the dialog; a deleted one of the table stays in its place, hidden.</summary>
    private sealed class Track
    {
        public int Origin { get; init; } = -1;

        public bool Deleted { get; set; }

        public SizeType Type { get; set; }

        public float Size { get; set; }
    }

    /// <summary>The tracks of the columns (0) and of the rows (1).</summary>
    private readonly List<Track>[] _axes;

    /// <summary>The size type and size every track had when the dialog opened, per axis: what "changed" is measured against.</summary>
    private readonly (SizeType Type, float Size)[][] _opened;

    /// <summary>The table when the dialog opened (<see cref="TableStylesChange.Snapshot"/>).</summary>
    private readonly string _snapshot;

    /// <summary>
    ///  The tracks whose size type and size the box shows: the selection when it was last shown. A number typed in a
    ///  box goes to these, whatever is selected by the time the box gives it up.
    /// </summary>
    private List<Track> _boxed = [];

    /// <summary>The boxed tracks have one size type and different sizes: the number is blank until one is typed, and then goes to all.</summary>
    private bool _sizesDiffer;

    private readonly Bitmap _mark;

    /// <summary>The cells of the table's controls when the dialog opened: to say how many controls a deletion takes.</summary>
    private readonly (int Column, int Row, int ColumnSpan, int RowSpan)[] _cells;

    private readonly ComboBox _axis;
    private readonly ListView _list;
    private readonly Button _add;
    private readonly Button _delete;
    private readonly Button _insert;
    private readonly GroupBox _sizeType;
    private readonly RadioButton _absolute;
    private readonly RadioButton _percent;
    private readonly RadioButton _autoSize;
    private readonly NumericUpDown _pixels;
    private readonly NumericUpDown _share;
    private readonly Label _going;
    private bool _showing;

    public TableStylesDialog(TableLayoutPanel table, bool rows)
    {
        ArgumentNullException.ThrowIfNull(table);
        _snapshot = TableStylesChange.Snapshot(table);
        _axes =
        [
            [.. Enumerable.Range(0, TableTracks.Count(table, rows: false)).Select(i => new Track { Origin = i, Type = TableTracks.SizeTypeOf(table, rows: false, i), Size = TableTracks.StyleSize(table, rows: false, i) })],
            [.. Enumerable.Range(0, TableTracks.Count(table, rows: true)).Select(i => new Track { Origin = i, Type = TableTracks.SizeTypeOf(table, rows: true, i), Size = TableTracks.StyleSize(table, rows: true, i) })],
        ];
        _opened = [.. _axes.Select(axis => axis.Select(t => (t.Type, t.Size)).ToArray())];
        _cells = [.. table.Controls.Cast<Control>().Select(c => TableTracks.CellOf(table, c)).Where(c => c is not null).Select(c => c!.Value)];

        Text = "Column and Row Styles";
        FormBorderStyle = FormBorderStyle.Sizable;
        ClientSize = new Size(612, 383);
        MinimumSize = Size;
        MinimizeBox = false;
        MaximizeBox = false;
        ShowIcon = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;

        // The left side: what is shown, the tracks, and the buttons that add and remove them.
        Label show = new() { Text = "&Show:", Name = "showLabel", Bounds = new Rectangle(12, 16, 42, 17) };
        _axis = new ComboBox { Name = "axis", Bounds = new Rectangle(54, 12, 275, 23), Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right, DropDownStyle = ComboBoxStyle.DropDownList };
        _axis.Items.AddRange(["Columns", "Rows"]);
        _list = new ListView
        {
            Name = "tracks",
            Bounds = new Rectangle(12, 41, 317, 269),
            Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right,
            View = View.Details,
            FullRowSelect = true,
            HideSelection = false,
            MultiSelect = true,
            HeaderStyle = ColumnHeaderStyle.Nonclickable,
        };
        _list.Columns.Add("Member", 105);
        _list.Columns.Add("Size Type", 105);
        _list.Columns.Add("Value", 103);
        _list.ClientSizeChanged += (_, _) =>
        {
            // The columns share the list's width, as they do at first.
            int third = (_list.ClientSize.Width + 2) / 3;
            _list.Columns[0].Width = _list.Columns[1].Width = third;
            _list.Columns[2].Width = _list.ClientSize.Width - (2 * third);
        };
        _add = new Button { Text = "&Add", Name = "add", Bounds = new Rectangle(12, 316, 75, 23), Anchor = AnchorStyles.Bottom | AnchorStyles.Left };
        _delete = new Button { Text = "&Delete", Name = "delete", Bounds = new Rectangle(93, 316, 75, 23), Anchor = AnchorStyles.Bottom | AnchorStyles.Left };
        _insert = new Button { Text = "&Insert", Name = "insert", Bounds = new Rectangle(174, 316, 75, 23), Anchor = AnchorStyles.Bottom | AnchorStyles.Left };

        // The right side: the size type of the selected tracks.
        _sizeType = new HeaderGroup { Text = "Size Type", Name = "sizeType", Bounds = new Rectangle(338, 12, 262, 108), Anchor = AnchorStyles.Top | AnchorStyles.Right };
        _absolute = new RadioButton { Text = "A&bsolute", Name = "absolute", Bounds = new Rectangle(9, 24, 76, 21) };
        _pixels = new NumericUpDown { Name = "pixels", Bounds = new Rectangle(88, 23, 118, 23), Maximum = 99999, TextAlign = HorizontalAlignment.Right };
        Label pixels = new() { Text = "pixels", Name = "pixelsLabel", Bounds = new Rectangle(212, 26, 44, 17) };
        _percent = new RadioButton { Text = "&Percent", Name = "percent", Bounds = new Rectangle(9, 51, 76, 21) };
        _share = new NumericUpDown { Name = "share", Bounds = new Rectangle(88, 50, 118, 23), Maximum = 9999, DecimalPlaces = 2, TextAlign = HorizontalAlignment.Right };
        Label percent = new() { Text = "%", Name = "percentLabel", Bounds = new Rectangle(212, 53, 44, 17) };
        _autoSize = new RadioButton { Text = "A&utoSize", Name = "autoSize", Bounds = new Rectangle(9, 78, 76, 21) };
        _sizeType.Controls.AddRange([_absolute, _pixels, pixels, _percent, _share, percent, _autoSize]);

        // The hints, each with its mark; under them, what a deletion takes with it.
        _mark = InfoMark();
        PictureBox mark1 = new() { Name = "mark1", Image = _mark, Bounds = new Rectangle(341, 132, 16, 16), Anchor = AnchorStyles.Top | AnchorStyles.Right, TabStop = false };
        Label hint1 = new()
        {
            Name = "hint1",
            Text = "Column and row spanning: a control covers several cells when its ColumnSpan and RowSpan properties say so.",
            Bounds = new Rectangle(363, 130, 237, 50),
            Anchor = AnchorStyles.Top | AnchorStyles.Right,
        };
        PictureBox mark2 = new() { Name = "mark2", Image = _mark, Bounds = new Rectangle(341, 190, 16, 16), Anchor = AnchorStyles.Top | AnchorStyles.Right, TabStop = false };
        Label hint2 = new()
        {
            Name = "hint2",
            Text = "Alignment and stretching: a control's Anchor and Dock properties place it in its cell and stretch it.",
            Bounds = new Rectangle(363, 188, 237, 50),
            Anchor = AnchorStyles.Top | AnchorStyles.Right,
        };
        _going = new Label { Name = "going", Bounds = new Rectangle(341, 246, 259, 64), Anchor = AnchorStyles.Top | AnchorStyles.Right, ForeColor = Color.Firebrick };

        Button ok = new() { Text = "OK", Name = "ok", DialogResult = DialogResult.OK, Bounds = new Rectangle(444, 348, 75, 23), Anchor = AnchorStyles.Bottom | AnchorStyles.Right };
        Button cancel = new() { Text = "Cancel", Name = "cancel", DialogResult = DialogResult.Cancel, Bounds = new Rectangle(525, 348, 75, 23), Anchor = AnchorStyles.Bottom | AnchorStyles.Right };
        Controls.AddRange([show, _axis, _list, _add, _delete, _insert, _sizeType, mark1, hint1, mark2, hint2, _going, ok, cancel]);
        AcceptButton = ok;
        CancelButton = cancel;

        _axis.SelectedIndexChanged += (_, _) =>
        {
            // The box is drawn again: winforms-nt leaves the entry it showed when the keys choose another. A number
            // being typed for a track of the axis left is kept (Fill shows the selection, which gives it first).
            _axis.Invalidate();
            Unless(() => Fill(0));
        };

        // The Show box drops its list down as any such box does: a streamed dialog shows its controls' popups.
        _list.SelectedIndexChanged += (_, _) => Unless(ShowSelection);
        _add.Click += (_, _) => Insert(Listed().Count);
        _insert.Click += (_, _) => Insert(Selected().FirstOrDefault(-1));
        _delete.Click += (_, _) => Delete();
        _absolute.CheckedChanged += (_, _) => Chosen(_absolute, SizeType.Absolute);
        _percent.CheckedChanged += (_, _) => Chosen(_percent, SizeType.Percent);
        _autoSize.CheckedChanged += (_, _) => Chosen(_autoSize, SizeType.AutoSize);
        _pixels.ValueChanged += (_, _) => Unless(() => Sized(_absolute, SizeType.Absolute, _pixels, NewAbsoluteSize));
        _share.ValueChanged += (_, _) => Unless(() => Sized(_percent, SizeType.Percent, _share, NewPercentSize));

        _showing = true;
        _axis.SelectedIndex = rows ? 1 : 0;
        _showing = false;
        Fill(0);
        ActiveControl = _list;
    }

    private int Axis => Math.Max(0, _axis.SelectedIndex);

    /// <summary>The tracks shown: those of the axis that are not deleted.</summary>
    private List<Track> Listed() => [.. _axes[Axis].Where(t => !t.Deleted)];

    private List<int> Selected() => [.. _list.SelectedIndices.Cast<int>().Order()];

    /// <summary>Runs a handler unless the dialog itself is changing its controls.</summary>
    private void Unless(Action handler)
    {
        if (!_showing)
        {
            handler();
        }
    }

    /// <inheritdoc/>
    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _mark.Dispose();
        }

        base.Dispose(disposing);
    }

    /// <summary>
    ///  Whether an axis is not what it was when the dialog opened: a track added or deleted, or a size type or size
    ///  that differs. Measured against the opening state, so a track added and deleted again, or a size changed and
    ///  changed back, is no change.
    /// </summary>
    private bool Changed(int axis)
    {
        List<Track> tracks = _axes[axis];
        (SizeType Type, float Size)[] opened = _opened[axis];
        return tracks.Count != opened.Length || tracks.Exists(t => t.Deleted || t.Origin < 0 || t.Type != opened[t.Origin].Type || t.Size != opened[t.Origin].Size);
    }

    /// <summary>
    ///  What OK means for the table, or null when nothing was changed: the tracks of each axis that was changed. The
    ///  percent tracks of such an axis share 100 (the shares typed are kept in proportion, to seven digits as D-136
    ///  writes them), as the usual dialog leaves them; an axis that was not changed is left as it is, whatever its
    ///  shares add up to.
    /// </summary>
    public TableStylesChange? Result()
    {
        // A number still being typed counts.
        Commit();
        if (!Changed(0) && !Changed(1))
        {
            return null;
        }

        return new TableStylesChange(_snapshot, Tracks(0), Tracks(1));

        List<TableStyleTrack>? Tracks(int axis)
        {
            if (!Changed(axis))
            {
                return null;
            }

            // The rule of the surface's Remove Last and Delete, in one place.
            float[] shares = TableTracks.SharesOfHundred([.. _axes[axis].Where(t => !t.Deleted && t.Type == SizeType.Percent).Select(t => t.Size)]);
            int next = 0;
            List<TableStyleTrack> tracks = [];
            foreach (var t in _axes[axis])
            {
                tracks.Add(new TableStyleTrack(t.Origin, t.Deleted, t.Type, t.Type == SizeType.Percent && !t.Deleted ? shares[next++] : t.Size));
            }

            return tracks;
        }
    }

    /// <summary>
    ///  How many controls the deletions take with them: a control goes when every column it covers is deleted,
    ///  or every row, and no new track was put between them (it would then cover the new one).
    /// </summary>
    public int Going => _cells.Count(c => Goes(_axes[0], c.Column, c.ColumnSpan) || Goes(_axes[1], c.Row, c.RowSpan));

    private static bool Goes(List<Track> tracks, int start, int span)
    {
        int first = tracks.FindIndex(t => t.Origin == start), last = tracks.FindIndex(t => t.Origin == start + span - 1);
        return first >= 0 && last >= first && tracks.Skip(first).Take(last - first + 1).All(t => t.Deleted);
    }

    /// <summary>Fills the list with the tracks of the axis shown and selects one (none when there is none).</summary>
    private void Fill(int select)
    {
        _showing = true;
        try
        {
            List<Track> tracks = Listed();
            _list.BeginUpdate();
            _list.Items.Clear();
            for (int i = 0; i < tracks.Count; i++)
            {
                _list.Items.Add(new ListViewItem([MemberName(i), tracks[i].Type.ToString(), ValueText(tracks[i])]));
            }

            select = Math.Min(select, tracks.Count - 1);
            if (select >= 0)
            {
                _list.Items[select].Selected = true;
                _list.Items[select].Focused = true;
                _list.EnsureVisible(select);
            }

            _list.EndUpdate();
            int going = Going;
            _going.Text = going switch
            {
                0 => "",
                1 => "1 control is in a deleted row or column: OK deletes it too.",
                _ => $"{going.ToString(CultureInfo.InvariantCulture)} controls are in deleted rows or columns: OK deletes them too.",
            };
        }
        finally
        {
            _showing = false;
        }

        ShowSelection();
    }

    /// <summary>Column1, Column2... or Row1, Row2..., as is usual names them.</summary>
    private string MemberName(int index) => (Axis == 1 ? "Row" : "Column") + (index + 1).ToString(CultureInfo.InvariantCulture);

    private static string ValueText(Track track) => track.Type switch
    {
        SizeType.Absolute => track.Size.ToString(CultureInfo.InvariantCulture),
        SizeType.Percent => track.Size.ToString("0.00", CultureInfo.InvariantCulture) + "%",
        _ => "",
    };

    /// <summary>
    ///  Shows the selected tracks' size type and size in the box: those of one track, or of several that agree. When
    ///  they have one size type and different sizes the type is checked and the number is blank until one is typed;
    ///  when their types differ nothing is checked. Without a selection the box, Insert and Delete are off; Delete is
    ///  also off when it would leave no track. A number typed for the tracks shown before is given to them first.
    /// </summary>
    private void ShowSelection()
    {
        Commit();
        List<Track> tracks = Listed();
        List<Track> selected = [.. Selected().Where(i => i < tracks.Count).Select(i => tracks[i])];
        _showing = true;
        try
        {
            _boxed = selected;
            _sizeType.Enabled = selected.Count > 0;
            _insert.Enabled = selected.Count > 0;
            _delete.Enabled = selected.Count > 0 && selected.Count < tracks.Count;
            SizeType? type = selected.Count > 0 && selected.TrueForAll(t => t.Type == selected[0].Type) ? selected[0].Type : null;
            _sizesDiffer = type is SizeType.Absolute or SizeType.Percent && !selected.TrueForAll(t => t.Size == selected[0].Size);
            _absolute.Checked = type == SizeType.Absolute;
            _percent.Checked = type == SizeType.Percent;
            _autoSize.Checked = type == SizeType.AutoSize;
            Show(_pixels, type == SizeType.Absolute, NewAbsoluteSize);
            Show(_share, type == SizeType.Percent, NewPercentSize);
        }
        finally
        {
            _showing = false;
        }

        void Show(NumericUpDown box, bool chosen, int otherwise)
        {
            box.Enabled = chosen;
            decimal number = chosen && !_sizesDiffer ? Within(box, selected[0].Size, otherwise) : otherwise;
            box.Value = number;

            // Blank for tracks of different sizes; a box left blank shows its number again (setting the number it
            // has already does not write its text).
            box.Text = chosen && _sizesDiffer ? "" : number.ToString("F" + box.DecimalPlaces.ToString(CultureInfo.InvariantCulture), CultureInfo.CurrentCulture);
        }
    }

    /// <summary>
    ///  Gives the boxed tracks the number being typed in the chosen type's box, if any: asked before the box shows
    ///  other tracks or another axis, and on OK (a box gives its text up only when it is asked for its value or
    ///  loses the keys, which may be after the selection has moved on).
    /// </summary>
    private void Commit()
    {
        if (!_showing && _boxed.Count > 0)
        {
            Sized(_absolute, SizeType.Absolute, _pixels, NewAbsoluteSize);
            Sized(_percent, SizeType.Percent, _share, NewPercentSize);
        }
    }

    /// <summary>A size as a box can show it, or the box's default when it is outside what the box takes.</summary>
    private static decimal Within(NumericUpDown box, float size, int otherwise)
        => !float.IsFinite(size) || (decimal)size < box.Minimum || (decimal)size > box.Maximum ? otherwise : Math.Round((decimal)size, box.DecimalPlaces);

    /// <summary>
    ///  A size type was chosen: the boxed tracks that have another type get it, with the size its box shows (a track
    ///  that has the type already keeps its size: the box may not show it exactly).
    /// </summary>
    private void Chosen(RadioButton radio, SizeType type)
    {
        if (_showing || !radio.Checked)
        {
            return;
        }

        float size = type switch { SizeType.Absolute => (float)_pixels.Value, SizeType.Percent => (float)_share.Value, _ => 0 };
        foreach (Track track in _boxed.Where(t => t.Type != type))
        {
            Set(track, type, size);
        }

        ShowSelection();
    }

    /// <summary>
    ///  The number of the chosen type's box, given to the boxed tracks: only a number the user put there. A box
    ///  shows a track's size as well as it can (33.33333 as 33.33, 20.5 as 20, a size outside its range as its
    ///  default), and a track whose size the box still shows that way keeps its size exactly. A
    ///  blank box (tracks of different sizes) gives nothing until a number is typed, which then goes to all.
    /// </summary>
    private void Sized(RadioButton radio, SizeType type, NumericUpDown box, int otherwise)
    {
        if (!radio.Checked || !box.Enabled || box.Text.Length == 0)
        {
            return;
        }

        decimal number = box.Value;
        bool all = _sizesDiffer;
        foreach (Track track in _boxed.Where(t => t.Type == type))
        {
            if (all || number != Within(box, track.Size, otherwise))
            {
                Set(track, type, (float)number);
            }
        }

        _sizesDiffer = false;
    }

    /// <summary>Gives a track a size type and a size, and shows them in its row of the list when its axis is the one shown.</summary>
    private void Set(Track track, SizeType type, float size)
    {
        track.Type = type;
        track.Size = size;
        int index = Listed().IndexOf(track);
        if (index >= 0 && index < _list.Items.Count)
        {
            _list.Items[index].SubItems[1].Text = type.ToString();
            _list.Items[index].SubItems[2].Text = ValueText(track);
        }
    }

    /// <summary>
    ///  Puts a new track before the shown track <paramref name="index"/> (after the last when there is none there):
    ///  an absolute one of 20, as the usual dialog adds them. It is selected.
    /// </summary>
    private void Insert(int index)
    {
        List<Track> tracks = Listed();
        if (index < 0)
        {
            return;
        }

        List<Track> all = _axes[Axis];
        all.Insert(index < tracks.Count ? all.IndexOf(tracks[index]) : all.Count, new Track { Type = SizeType.Absolute, Size = NewAbsoluteSize });
        Fill(Math.Min(index, tracks.Count));
        _list.Focus();
    }

    /// <summary>Deletes the selected tracks (never all of them); the one that takes the first one's place is selected.</summary>
    private void Delete()
    {
        List<Track> tracks = Listed();
        List<int> selected = Selected();
        if (selected.Count == 0 || selected.Count >= tracks.Count)
        {
            return;
        }

        foreach (int index in selected)
        {
            // A track added in this dialog was never in the table: it is forgotten.
            if (tracks[index].Origin < 0)
            {
                _axes[Axis].Remove(tracks[index]);
            }
            else
            {
                tracks[index].Deleted = true;
            }
        }

        Fill(selected[0]);
        _list.Focus();
    }

    /// <summary>The mark before a hint: a blue disc with a white i, drawn here (16 x 16).</summary>
    private static Bitmap InfoMark()
    {
        Bitmap mark = new(16, 16);
        using Graphics g = Graphics.FromImage(mark);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using SolidBrush disc = new(Color.FromArgb(0, 102, 204));
        g.FillEllipse(disc, 0.5f, 0.5f, 15, 15);
        g.SmoothingMode = SmoothingMode.None;
        g.FillRectangle(Brushes.White, 7, 3, 2, 2);
        g.FillRectangle(Brushes.White, 7, 7, 2, 6);
        return mark;
    }
}

/// <summary>A group of controls under its caption and a thin line, without a group box's frame.</summary>
internal sealed class HeaderGroup : GroupBox
{
    protected override void OnPaint(PaintEventArgs e)
    {
        Size text = TextRenderer.MeasureText(e.Graphics, Text, Font, Size, TextFormatFlags.NoPadding);
        TextRenderer.DrawText(e.Graphics, Text, Font, Point.Empty, ForeColor, TextFormatFlags.NoPadding);
        using SolidBrush line = new(Color.FromArgb(70, ForeColor));
        e.Graphics.FillRectangle(line, text.Width + 8, (text.Height / 2) + 1, Math.Max(0, Width - text.Width - 8), 1);
    }
}
