// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.ComponentModel.Design;
using System.Drawing;
using System.Windows.Forms;

namespace WinFormsNT.Design.Designers;

// Smart tags for the common controls, written for this project. A property item
// named like a property of the component that has an editor (Items, Image, Images) gets that editor's "…" in the panel.

/// <summary>
///  Dock in Parent Container and Undock, for controls a user often fills their container with (panels, layout panels, tab
///  controls, split containers, picture boxes, rich text boxes, list and tree views, grids). Not offered on the root.
/// </summary>
public sealed class DockActions(Control control) : DesignerActionList(control)
{
    /// <summary>Fills the parent (Dock Fill).</summary>
    public void DockInParent() => SetProperty(nameof(Control.Dock), DockStyle.Fill);

    /// <summary>Stops filling the parent (Dock None).</summary>
    public void Undock() => SetProperty(nameof(Control.Dock), DockStyle.None);

    /// <inheritdoc/>
    public override IReadOnlyList<DesignerActionItem> GetItems()
    {
        if (GetService(typeof(IDesignerHost)) is IDesignerHost host && host.RootComponent == control)
        {
            return [];
        }

        return control.Dock == DockStyle.Fill
            ? [new DesignerActionMethodItem(nameof(Undock), "Undock in Parent Container")]
            : [new DesignerActionMethodItem(nameof(DockInParent), "Dock in Parent Container")];
    }
}

/// <summary>A list box's, checked list box's or combo box's smart tag: its items, its style, its data source and the bound members.</summary>
public sealed class ListControlActions(ListControl list) : DesignerActionList(list)
{
    /// <summary>The items (the "…" opens the component's Items editor).</summary>
    public object Items => GetProperty("Items")!;

    /// <summary>A combo box's style (simple, drop-down, drop-down list).</summary>
    public ComboBoxStyle DropDownStyle
    {
        get => (ComboBoxStyle)GetProperty(nameof(ComboBox.DropDownStyle))!;
        set => SetProperty(nameof(ComboBox.DropDownStyle), value);
    }

    /// <summary>
    ///  The data source (the "…" opens the component's DataSource picker, which writes what it writes from the
    ///  property grid: no text names a data source, so no setter).
    /// </summary>
    public object? DataSource => GetProperty(nameof(ListControl.DataSource));

    /// <summary>The member of the data source shown for each item.</summary>
    public string DisplayMember
    {
        get => (string)GetProperty(nameof(ListControl.DisplayMember))!;
        set => SetProperty(nameof(ListControl.DisplayMember), value);
    }

    /// <summary>The member of the data source used as each item's value.</summary>
    public string ValueMember
    {
        get => (string)GetProperty(nameof(ListControl.ValueMember))!;
        set => SetProperty(nameof(ListControl.ValueMember), value);
    }

    private bool IsBrowsable(string property) => System.ComponentModel.TypeDescriptor.GetProperties(list)[property] is { IsBrowsable: true };

    /// <inheritdoc/>
    public override IReadOnlyList<DesignerActionItem> GetItems()
    {
        List<DesignerActionItem> items = [new DesignerActionPropertyItem(nameof(Items), "Edit Items")];
        if (list is ComboBox)
        {
            items.Add(new DesignerActionPropertyItem(nameof(DropDownStyle), "Drop-down style"));
        }

        // The data source and the bound members, where the control shows them (a checked list box hides them: it is not
        // bound).
        List<DesignerActionItem> data = [];
        if (IsBrowsable(nameof(ListControl.DataSource)))
        {
            data.Add(new DesignerActionPropertyItem(nameof(DataSource), "Data source"));
        }

        if (IsBrowsable(nameof(ListControl.DisplayMember)))
        {
            data.Add(new DesignerActionPropertyItem(nameof(DisplayMember), "Display member"));
        }

        if (IsBrowsable(nameof(ListControl.ValueMember)))
        {
            data.Add(new DesignerActionPropertyItem(nameof(ValueMember), "Value member"));
        }

        if (data.Count > 0)
        {
            items.Add(new DesignerActionHeaderItem("Data"));
            items.AddRange(data);
        }

        return items;
    }
}

/// <summary>A picture box's smart tag: its image and how it is sized.</summary>
public sealed class PictureBoxActions(PictureBox picture) : DesignerActionList(picture)
{
    /// <summary>The image (the "…" opens the image dialog, which writes it: no text names an image, so no setter).</summary>
    public Image? Image => (Image?)GetProperty(nameof(PictureBox.Image));

    /// <summary>How the image is sized in the box.</summary>
    public PictureBoxSizeMode SizeMode
    {
        get => (PictureBoxSizeMode)GetProperty(nameof(PictureBox.SizeMode))!;
        set => SetProperty(nameof(PictureBox.SizeMode), value);
    }

    /// <inheritdoc/>
    public override IReadOnlyList<DesignerActionItem> GetItems()
        => [new DesignerActionPropertyItem(nameof(Image), "Choose Image"), new DesignerActionPropertyItem(nameof(SizeMode), "Size mode")];
}

/// <summary>A masked text box's smart tag: its mask.</summary>
public sealed class MaskedTextBoxActions(MaskedTextBox box) : DesignerActionList(box)
{
    /// <summary>The input mask.</summary>
    public string Mask
    {
        get => (string)GetProperty(nameof(MaskedTextBox.Mask))!;
        set => SetProperty(nameof(MaskedTextBox.Mask), value);
    }

    /// <inheritdoc/>
    public override IReadOnlyList<DesignerActionItem> GetItems() => [new DesignerActionPropertyItem(nameof(Mask), "Set Mask")];
}

/// <summary>A flow layout panel's smart tag: the direction its children flow in, and whether they wrap.</summary>
public sealed class FlowLayoutPanelActions(FlowLayoutPanel flow) : DesignerActionList(flow)
{
    /// <summary>The direction the children flow in.</summary>
    public FlowDirection FlowDirection
    {
        get => (FlowDirection)GetProperty(nameof(FlowLayoutPanel.FlowDirection))!;
        set => SetProperty(nameof(FlowLayoutPanel.FlowDirection), value);
    }

    /// <summary>Whether the children wrap to a new row or column.</summary>
    public bool WrapContents
    {
        get => (bool)GetProperty(nameof(FlowLayoutPanel.WrapContents))!;
        set => SetProperty(nameof(FlowLayoutPanel.WrapContents), value);
    }

    /// <inheritdoc/>
    public override IReadOnlyList<DesignerActionItem> GetItems()
        => [new DesignerActionPropertyItem(nameof(FlowDirection), "Flow direction"), new DesignerActionPropertyItem(nameof(WrapContents), "Wrap contents")];
}

/// <summary>An image list's smart tag (in the component tray): the size and depth of its images, and the images.</summary>
public sealed class ImageListActions(ImageList images) : DesignerActionList(images)
{
    /// <summary>The size of the images.</summary>
    public Size ImageSize
    {
        get => (Size)GetProperty(nameof(ImageList.ImageSize))!;
        set => SetProperty(nameof(ImageList.ImageSize), value);
    }

    /// <summary>The color depth of the images.</summary>
    public ColorDepth ColorDepth
    {
        get => (ColorDepth)GetProperty(nameof(ImageList.ColorDepth))!;
        set => SetProperty(nameof(ImageList.ColorDepth), value);
    }

    /// <summary>The images (the "…" opens the image list's editor).</summary>
    public object Images => GetProperty(nameof(ImageList.Images))!;

    /// <inheritdoc/>
    public override IReadOnlyList<DesignerActionItem> GetItems()
        => [new DesignerActionPropertyItem(nameof(ImageSize), "Image size"), new DesignerActionPropertyItem(nameof(ColorDepth), "Image bit depth"), new DesignerActionPropertyItem(nameof(Images), "Choose Images")];
}

/// <summary>List boxes and checked list boxes: the list smart tag; a new one formats its items.</summary>
public class ListBoxDesigner : ControlDesigner
{
    /// <inheritdoc/>
    public override IReadOnlyList<DesignerActionList> ActionLists => [new ListControlActions((ListControl)Control)];

    /// <inheritdoc/>
    /// <remarks>A new one formats its items (FormattingEnabled), as the form designers have always written it.</remarks>
    public override void InitializeNewComponent(NewComponentValues values)
    {
        ArgumentNullException.ThrowIfNull(values);
        values.Set(nameof(ListControl.FormattingEnabled), true);
    }
}

/// <summary>Combo boxes: fixed height (FixedHeightDesigner), and the list smart tag; a new one formats its items.</summary>
public class ComboBoxDesigner : FixedHeightDesigner
{
    /// <inheritdoc/>
    public override IReadOnlyList<DesignerActionList> ActionLists => [new ListControlActions((ListControl)Control)];

    /// <inheritdoc/>
    /// <remarks>A new one formats its items (FormattingEnabled), as the form designers have always written it.</remarks>
    public override void InitializeNewComponent(NewComponentValues values)
    {
        ArgumentNullException.ThrowIfNull(values);
        values.Set(nameof(ListControl.FormattingEnabled), true);
    }
}

/// <summary>Picture boxes: the image smart tag, and Dock in Parent Container.</summary>
public class PictureBoxDesigner : ControlDesigner
{
    /// <inheritdoc/>
    public override IReadOnlyList<DesignerActionList> ActionLists => [new PictureBoxActions((PictureBox)Control), new DockActions(Control)];
}

/// <summary>
///  Flow layout panels: containers (as panels) with the flow smart tag and Dock in Parent Container. A control dragged
///  over one sees a bar where it will go.
/// </summary>
public class FlowLayoutPanelDesigner : PanelDesigner
{
    /// <inheritdoc/>
    public override IReadOnlyList<DesignerActionList> ActionLists => [new FlowLayoutPanelActions((FlowLayoutPanel)Control), new DockActions(Control)];

    /// <inheritdoc/>
    /// <remarks>One place per position in the flow's reading order, each marked by a bar before the control there.</remarks>
    public override IReadOnlyList<DropSlot> GetDropSlots(System.ComponentModel.IComponent dragged)
    {
        ArgumentNullException.ThrowIfNull(dragged);
        return LayoutSlots.Flow((FlowLayoutPanel)Control, dragged);
    }
}

/// <summary>Image lists (tray components): the image list smart tag.</summary>
public class ImageListDesigner : ComponentDesigner
{
    /// <inheritdoc/>
    public override IReadOnlyList<DesignerActionList> ActionLists => [new ImageListActions((ImageList)Component)];
}

/// <summary>A grid's smart tag: its data source (the picker), its columns (their editor) and what its user may do with the rows and columns.</summary>
public sealed class DataGridViewActions(DataGridView grid) : DesignerActionList(grid)
{
    /// <summary>The data source (the "…" opens the grid's DataSource picker, which writes it and, for a grid without columns, a column per member).</summary>
    public object? DataSource => GetProperty(nameof(DataGridView.DataSource));

    /// <summary>The columns (the "…" opens the component's Columns editor).</summary>
    public object Columns => GetProperty(nameof(DataGridView.Columns))!;

    /// <summary>
    ///  Adds a text box column at the end, named and titled as Visual Studio names a new one (<c>Column1</c>, its header
    ///  <c>Column1</c>). Its type and header are changed in Edit Columns.
    /// </summary>
    public void AddColumn()
    {
        IDesignerHost host = (IDesignerHost)(GetService(typeof(IDesignerHost)) ?? throw new InvalidOperationException("The design has no designer host."));
        string name = Enumerable.Range(1, int.MaxValue).Select(n => $"Column{n}").First(n => host.Container.Components[n] is null && host.Container.Components[char.ToLowerInvariant(n[0]) + n[1..]] is null);
        DataGridViewTextBoxColumn column = (DataGridViewTextBoxColumn)host.CreateComponent(typeof(DataGridViewTextBoxColumn), name);
        column.HeaderText = name;
        grid.Columns.Add(column);
        StripItems.Announce(grid, grid, nameof(DataGridView.Columns));
    }

    /// <summary>Whether the user can add rows.</summary>
    public bool EnableAdding
    {
        get => (bool)GetProperty(nameof(DataGridView.AllowUserToAddRows))!;
        set => SetProperty(nameof(DataGridView.AllowUserToAddRows), value);
    }

    /// <summary>Whether the user can delete rows.</summary>
    public bool EnableDeleting
    {
        get => (bool)GetProperty(nameof(DataGridView.AllowUserToDeleteRows))!;
        set => SetProperty(nameof(DataGridView.AllowUserToDeleteRows), value);
    }

    /// <summary>Whether the user can edit cells (the grid is not read-only).</summary>
    public bool EnableEditing
    {
        get => !(bool)GetProperty(nameof(DataGridView.ReadOnly))!;
        set => SetProperty(nameof(DataGridView.ReadOnly), !value);
    }

    /// <summary>Whether the user can reorder the columns.</summary>
    public bool EnableColumnReordering
    {
        get => (bool)GetProperty(nameof(DataGridView.AllowUserToOrderColumns))!;
        set => SetProperty(nameof(DataGridView.AllowUserToOrderColumns), value);
    }

    /// <inheritdoc/>
    public override IReadOnlyList<DesignerActionItem> GetItems()
        =>
        [
            new DesignerActionPropertyItem(nameof(DataSource), "Choose Data Source") { Category = "Data" },
            new DesignerActionPropertyItem(nameof(Columns), "Edit Columns") { Category = "Columns" },
            new DesignerActionMethodItem(nameof(AddColumn), "Add Column") { Category = "Columns" },
            new DesignerActionPropertyItem(nameof(EnableAdding), "Enable adding") { Category = "Behavior" },
            new DesignerActionPropertyItem(nameof(EnableEditing), "Enable editing") { Category = "Behavior" },
            new DesignerActionPropertyItem(nameof(EnableDeleting), "Enable deleting") { Category = "Behavior" },
            new DesignerActionPropertyItem(nameof(EnableColumnReordering), "Enable column reordering") { Category = "Behavior" },
        ];
}

/// <summary>Grids: the grid smart tag, and Dock in Parent Container.</summary>
public class DataGridViewDesigner : ControlDesigner
{
    /// <inheritdoc/>
    public override IReadOnlyList<DesignerActionList> ActionLists => [new DataGridViewActions((DataGridView)Control), new DockActions(Control)];
}
