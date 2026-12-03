// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Drawing;
using System.Windows.Forms;

namespace WinFormsNT.Design.Designers;

/// <summary>A list view's smart tag: its items, columns and groups (their editors) and its view.</summary>
public sealed class ListViewActions(ListView list) : DesignerActionList(list)
{
    /// <summary>The items (the "…" opens the component's Items editor).</summary>
    public object Items => GetProperty(nameof(ListView.Items))!;

    /// <summary>The columns (the "…" opens the component's Columns editor).</summary>
    public object Columns => GetProperty(nameof(ListView.Columns))!;

    /// <summary>The groups (the "…" opens the component's Groups editor).</summary>
    public object Groups => GetProperty(nameof(ListView.Groups))!;

    /// <summary>How the items are shown.</summary>
    public View View
    {
        get => (View)GetProperty(nameof(ListView.View))!;
        set => SetProperty(nameof(ListView.View), value);
    }

    /// <summary>The image list of the small icons (the property grid's choice of the form's image lists).</summary>
    public ImageList? SmallImageList
    {
        get => (ImageList?)GetProperty(nameof(ListView.SmallImageList));
        set => SetProperty(nameof(ListView.SmallImageList), value);
    }

    /// <summary>The image list of the large icons (the property grid's choice of the form's image lists).</summary>
    public ImageList? LargeImageList
    {
        get => (ImageList?)GetProperty(nameof(ListView.LargeImageList));
        set => SetProperty(nameof(ListView.LargeImageList), value);
    }

    /// <inheritdoc/>
    public override IReadOnlyList<DesignerActionItem> GetItems()
        =>
        [
            new DesignerActionPropertyItem(nameof(Items), "Edit Items"),
            new DesignerActionPropertyItem(nameof(Columns), "Edit Columns"),
            new DesignerActionPropertyItem(nameof(Groups), "Edit Groups"),
            new DesignerActionPropertyItem(nameof(View), "View"),
            // the image lists, as Visual Studio's smart tag has them.
            new DesignerActionPropertyItem(nameof(SmallImageList), "Small Image List"),
            new DesignerActionPropertyItem(nameof(LargeImageList), "Large Image List"),
        ];
}

/// <summary>A tree view's smart tag: its nodes (their editor).</summary>
public sealed class TreeViewActions(TreeView tree) : DesignerActionList(tree)
{
    /// <summary>The nodes (the "…" opens the component's Nodes editor).</summary>
    public object Nodes => GetProperty(nameof(TreeView.Nodes))!;

    /// <inheritdoc/>
    public override IReadOnlyList<DesignerActionItem> GetItems() => [new DesignerActionPropertyItem(nameof(Nodes), "Edit Nodes")];
}

/// <summary>
///  List views: the list view smart tag, and Dock in Parent Container. In Details view with its headers shown, the
///  right edge of each column is dragged to set that column's width.
/// </summary>
public class ListViewDesigner : ControlDesigner
{
    /// <summary>Half the width of a column edge's region, each side of the edge.</summary>
    private const int EdgeReach = 2;

    /// <inheritdoc/>
    public override IReadOnlyList<DesignerActionList> ActionLists => [new ListViewActions((ListView)Control), new DockActions(Control)];

    /// <summary>
    ///  One region per designed column, on its right edge in the header (always offered): the drop sets the column's
    ///  <c>Width</c>. None from the first column whose width the list view chooses itself (a negative <c>Width</c>):
    ///  where the edges are is then not known. The columns of a right-to-left list are laid out as any other's.
    /// </summary>
    public override IReadOnlyList<InputAdorner> InputAdorners
    {
        get
        {
            ListView list = (ListView)Control;
            if (list.View != View.Details || list.HeaderStyle == ColumnHeaderStyle.None || list.Columns.Count == 0)
            {
                return [];
            }

            Point origin = SplitContainerDesigner.ClientOrigin(list);
            Size client = list.ClientSize;
            int header = Math.Clamp(HeaderHeight(list), 0, client.Height);
            List<InputAdorner> adorners = [];
            int edge = 0;
            foreach (ColumnHeader column in list.Columns.Cast<ColumnHeader>().OrderBy(c => c.DisplayIndex))
            {
                int width = column.Width;
                edge += width;
                if (width < 0 || edge > client.Width)
                {
                    // Not known from here on, or not in view: nothing scrolls the list while it is designed.
                    break;
                }

                // A column that is not a component of the list's design (added by the control's own code) has no Width to write.
                if (column.Site is { Name: { Length: > 0 } name, Container: { } container } && ReferenceEquals(container, list.Site?.Container))
                {
                    adorners.Add(new DragAdorner("column:" + name, new Rectangle(origin.X + edge - EdgeReach, origin.Y, 2 * EdgeReach, header), DragAxis.Horizontal,
                        delta => SetProperty(column, nameof(ColumnHeader.Width), Math.Max(0, column.Width + delta.X)))
                    {
                        Component = column,
                        Scope = AdornerScope.Always,
                        Cursor = AdornerCursor.SizeHorizontal,
                        Minimum = -width,
                    });
                }
            }

            return adorners;
        }
    }

    /// <summary>
    ///  How high the header is. The list view has no member for it, so it is estimated: where the first item starts
    ///  when the list has items it lays out itself in one run (no groups, not virtual), else the font's height and
    ///  the 9 pixels the header adds to it (measured with winforms-nt 0.1.0 at three font sizes).
    ///  TODO(winforms-nt request): use the header's rectangle once the list view exposes it.
    /// </summary>
    private static int HeaderHeight(ListView list)
        => !list.VirtualMode && list.Items.Count > 0 && !(list.ShowGroups && list.Groups.Count > 0) && list.Items[0].Bounds.Top is > 0 and var top
            ? top
            : list.Font.Height + 9;
}

/// <summary>
///  Tree views: the tree view smart tag, and Dock in Parent Container. A click on a node's expand button opens or
///  closes the node while designing; which nodes are open is not part of the design.
/// </summary>
public class TreeViewDesigner : ControlDesigner
{
    /// <inheritdoc/>
    public override IReadOnlyList<DesignerActionList> ActionLists => [new TreeViewActions((TreeView)Control), new DockActions(Control)];

    /// <summary>
    ///  One click region per expand button in view (always offered, nothing drawn: the tree shows the button): a
    ///  click opens or closes the node and selects the tree. Nothing is recorded, so nothing is written. A region is
    ///  the indent column left of the node, where the tree itself reports the button.
    /// </summary>
    public override IReadOnlyList<InputAdorner> InputAdorners
    {
        get
        {
            TreeView tree = (TreeView)Control;
            if (!tree.ShowPlusMinus || tree.Nodes.Count == 0)
            {
                return [];
            }

            Point origin = SplitContainerDesigner.ClientOrigin(tree);
            Size client = tree.ClientSize;
            int indent = tree.Indent;
            List<InputAdorner> adorners = [];
            for (TreeNode? node = tree.TopNode ?? tree.Nodes[0]; node is not null; node = node.NextVisibleNode)
            {
                Rectangle row = node.Bounds;
                if (row.Top >= client.Height)
                {
                    break;
                }

                // The button's column: one level left of where the node's own column starts (a tree without root
                // lines has none for its first level). The tree confirms it at the column's middle.
                int left = (tree.ShowRootLines ? node.Level : node.Level - 1) * indent;
                if (node.Nodes.Count == 0 || row.Height <= 0 || indent <= 0 || left < 0 || left >= client.Width
                    || tree.HitTest(left + (indent / 2), row.Top + (row.Height / 2)) is not { Location: TreeViewHitTestLocations.PlusMinus } hit || hit.Node != node)
                {
                    continue;
                }

                TreeNode toggled = node;
                adorners.Add(new ClickAdorner("node:" + PathOf(node), new Rectangle(origin.X + left, origin.Y + row.Top, indent, row.Height), () => Toggle(toggled))
                {
                    Scope = AdornerScope.Always,
                });
            }

            return adorners;
        }
    }

    /// <summary>A node's place in its tree: the indexes on the way to it (<c>0.2</c>). Nodes have no name of their own to go by.</summary>
    private static string PathOf(TreeNode node)
    {
        string index = node.Index.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return node.Parent is { } parent ? PathOf(parent) + "." + index : index;
    }

    /// <summary>Opens or closes a node (view state: nothing is recorded) and selects the tree, as a click on it does.</summary>
    private void Toggle(TreeNode node)
    {
        node.Toggle();
        (GetService(typeof(System.ComponentModel.Design.ISelectionService)) as System.ComponentModel.Design.ISelectionService)?.SetSelectedComponents(new object[] { Control });
    }
}
