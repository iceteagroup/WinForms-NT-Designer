// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Windows.Forms;

namespace WinFormsNT.Design.Designers;

/// <summary>
///  The designer of the <see cref="DataRepeater"/>. The repeater takes no controls itself: they are dropped on its item
///  template (<see cref="DataRepeater.ItemTemplate"/>, designed by <see cref="DataRepeaterItemDesigner"/>), which the
///  designer shows as the first item. The smart tag has the layout style, the item header and what the user may do.
/// </summary>
public class DataRepeaterDesigner : ControlDesigner
{
    /// <summary>The designed repeater.</summary>
    protected DataRepeater DataRepeater => (DataRepeater)Control;

    /// <inheritdoc/>
    public override IReadOnlyList<DesignerActionList> ActionLists => [new DataRepeaterActionList(DataRepeater)];

    /// <summary>
    ///  A new repeater shows its template as an item among others: a third of its size, at most 200 by 100 (the default
    ///  item size would fill it).
    /// </summary>
    /// <inheritdoc/>
    public override void InitializeNewComponent(NewComponentValues values)
    {
        ArgumentNullException.ThrowIfNull(values);
        Size size = Control.Size;
        values.Set(nameof(DataRepeater.ItemSize), new Size(Math.Max(20, Math.Min(200, size.Width / 3)), Math.Max(20, Math.Min(100, size.Height / 3))));
    }
}

/// <summary>The smart tag of a <see cref="DataRepeater"/>: layout style, item header, adding and deleting.</summary>
public sealed class DataRepeaterActionList : DesignerActionList
{
    /// <summary>Creates the action list of <paramref name="repeater"/>.</summary>
    /// <param name="repeater">The designed repeater.</param>
    public DataRepeaterActionList(DataRepeater repeater) : base(repeater)
    {
    }

    /// <summary>Whether the items are displayed in a vertical or horizontal list.</summary>
    public DataRepeaterLayoutStyles LayoutStyle
    {
        get => (DataRepeaterLayoutStyles)GetProperty(nameof(DataRepeater.LayoutStyle))!;
        set => SetProperty(nameof(DataRepeater.LayoutStyle), value);
    }

    /// <summary>Whether the items show their header.</summary>
    public bool ItemHeaderVisible
    {
        get => (bool)GetProperty(nameof(DataRepeater.ItemHeaderVisible))!;
        set => SetProperty(nameof(DataRepeater.ItemHeaderVisible), value);
    }

    /// <summary>Whether the user can add an item with the Insert key.</summary>
    public bool AllowUserToAddItems
    {
        get => (bool)GetProperty(nameof(DataRepeater.AllowUserToAddItems))!;
        set => SetProperty(nameof(DataRepeater.AllowUserToAddItems), value);
    }

    /// <summary>Whether the user can delete the current item with the Delete key.</summary>
    public bool AllowUserToDeleteItems
    {
        get => (bool)GetProperty(nameof(DataRepeater.AllowUserToDeleteItems))!;
        set => SetProperty(nameof(DataRepeater.AllowUserToDeleteItems), value);
    }

    /// <inheritdoc/>
    public override IReadOnlyList<DesignerActionItem> GetItems() =>
    [
        new DesignerActionPropertyItem(nameof(LayoutStyle), "Layout Style") { Category = "Appearance", Description = "Whether the items are displayed in a vertical or horizontal list." },
        new DesignerActionPropertyItem(nameof(ItemHeaderVisible), "Show Item Header") { Category = "Appearance", Description = "Whether the items show their header." },
        new DesignerActionPropertyItem(nameof(AllowUserToAddItems), "Enable Adding") { Category = "Behavior", Description = "Whether the user can add an item with the Insert key." },
        new DesignerActionPropertyItem(nameof(AllowUserToDeleteItems), "Enable Deleting") { Category = "Behavior", Description = "Whether the user can delete the current item with the Delete key." },
    ];
}

/// <summary>
///  The designer of the item template of a <see cref="DataRepeater"/> (<see cref="DataRepeater.ItemTemplate"/>): a
///  container placed by its repeater. It is not moved, and it is resized along the list only: from its bottom edge in a
///  vertical list, from its right edge in a horizontal list (its size is the size of the items,
///  <see cref="DataRepeater.ItemSize"/>). An empty template says where the controls go.
/// </summary>
public class DataRepeaterItemDesigner : ParentControlDesigner
{
    /// <summary>The repeater of the designed template, or null.</summary>
    protected DataRepeater? DataRepeater => Control.Parent as DataRepeater;

    /// <inheritdoc/>
    public override SelectionRules SelectionRules => DataRepeater switch
    {
        null => SelectionRules.None,
        { LayoutStyle: DataRepeaterLayoutStyles.Horizontal } => SelectionRules.RightSizeable,
        _ => SelectionRules.BottomSizeable,
    };

    /// <summary>Any control but an item (and a form): items belong to their repeater.</summary>
    /// <inheritdoc/>
    public override bool CanParent(Control control) => base.CanParent(control) && control is not DataRepeaterItem;

    /// <inheritdoc/>
    public override IReadOnlyList<Adorner> Adorners => Control.Controls.Count == 0 ? [new DropHint(Control)] : [];

    /// <summary>The text of an empty template, in its client area (beside the item header).</summary>
    private sealed class DropHint(Control template) : Adorner
    {
        private const string Text = "Drop controls to the item template.";

        public override Rectangle Bounds
        {
            get
            {
                // The client area, from the top-left corner of the template (the header is around the client area).
                Point origin = template.Parent is { } parent ? parent.PointToScreen(template.Location) : template.PointToScreen(Point.Empty);
                Point client = template.PointToScreen(Point.Empty);
                return new Rectangle(client.X - origin.X, client.Y - origin.Y, template.ClientSize.Width, template.ClientSize.Height);
            }
        }

        public override void Paint(Graphics graphics)
        {
            Size size = template.ClientSize;
            if (size.Width < 20 || size.Height < 12)
            {
                return;
            }

            using StringFormat format = new() { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter };
            using SolidBrush brush = new(SystemColors.GrayText);
            graphics.DrawString(Text, template.Font, brush, new RectangleF(2, 2, size.Width - 4, size.Height - 4), format);
        }
    }
}
