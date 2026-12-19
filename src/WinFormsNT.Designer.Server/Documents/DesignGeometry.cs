// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.ComponentModel;
using System.Drawing;
using System.Windows.Forms;
using WinFormsNT.Design;
using WinFormsNT.Designer.Protocol.Messages;
using WinFormsNT.Designer.Serialization;
using Glyph = WinFormsNT.Designer.Protocol.Messages.Glyph;

namespace WinFormsNT.Designer.Server.Documents;

/// <summary>
///  Where components are on the surface, in design units relative to the top-left corner of the root's window (the
///  surface's origin, chrome included), which component is at a point, and the selection's glyphs. UI thread.
/// </summary>
public static class DesignGeometry
{
    /// <summary>
    ///  Whether a component is shown in the component tray rather than on the surface: every component that is
    ///  not a control, and a drop-down (a ContextMenuStrip), which is a top-level control no parent can hold. Visual
    ///  Studio's tray shows it, and its code is <c>new ContextMenuStrip(components)</c>, never a <c>Controls.Add</c>.
    /// </summary>
    public static bool InTray(object component) => component is not Control or ToolStripDropDown;

    /// <summary>The handles, in the order glyphs are sent.</summary>
    private static readonly string[] s_allHandles = ["nw", "n", "ne", "e", "se", "s", "sw", "w"];

    /// <summary>The bounds of <paramref name="control"/> on the surface whose window shows <paramref name="host"/>.</summary>
    public static Rectangle Bounds(Control control, Form host)
    {
        if (control == host)
        {
            return new Rectangle(Point.Empty, host.Size);
        }

        Rectangle screen = control.Parent is { } parent ? parent.RectangleToScreen(control.Bounds) : control.Bounds;
        screen.Offset(-host.Location.X, -host.Location.Y);
        return screen;
    }

    /// <summary>
    ///  The deepest designed component at <paramref name="point"/>: the root over its empty area, null outside it.
    ///  Children are searched front first (z-order); undesigned children (a SplitContainer's panels, a control's inner
    ///  parts) are looked through, so their designed descendants are found and their designed parent stands for them.
    /// </summary>
    public static string? HitTest(LoadedDesign design, Form host, Point point)
    {
        // An open drop-down lies over everything (and may reach beyond the form): the deepest one first.
        if (DropDownItemAt(design, host, point) is { } inDropDown)
        {
            return inDropDown;
        }

        if (design.Root is not Control root || !Bounds(root, host).Contains(point))
        {
            return null;
        }

        Control found = root;
        Control current = root;
        while (Child(current, host, point) is { } child)
        {
            current = child;
            if (IsDesigned(design, child))
            {
                found = child;
            }
        }

        // A strip's item (Phase 8.4): the item under the point, when the strip is the deepest designed control there.
        if (found is ToolStrip strip && StripItemAt(design, strip, host, point) is { } item)
        {
            return item;
        }

        return Name(design, found);
    }

    /// <summary>The designed item of <paramref name="strip"/> at <paramref name="point"/> (surface coordinates), or null.</summary>
    private static string? StripItemAt(LoadedDesign design, ToolStrip strip, Form host, Point point)
    {
        foreach (ToolStripItem item in strip.Items)
        {
            if (item.Visible && Name(design, item) is { } name && ItemBounds(item, host) is { } bounds && bounds.Contains(point))
            {
                return name;
            }
        }

        return null;
    }

    /// <summary>
    ///  The drop-downs of the design's strips that are open over <paramref name="host"/> (step
    ///  10: a strip's designer opens those on the way to the selected item), one before those that hang from it.
    /// </summary>
    public static List<ToolStripDropDown> OpenDropDowns(LoadedDesign design, Form host)
    {
        List<ToolStripDropDown> open = [];
        foreach (ToolStrip strip in design.Container.Components.OfType<ToolStrip>())
        {
            if (strip is not ToolStripDropDown && strip.Visible && strip.FindForm() == host)
            {
                Add(strip.Items);
            }
        }

        return open;

        void Add(ToolStripItemCollection items)
        {
            foreach (ToolStripItem item in items)
            {
                if (item is ToolStripDropDownItem { HasDropDown: true } opener && opener.DropDown is { Visible: true, IsDisposed: false } dropDown && !open.Contains(dropDown))
                {
                    open.Add(dropDown);
                    Add(dropDown.Items);
                }
            }
        }
    }

    /// <summary>An open drop-down's bounds on the surface: it is a window of its own, placed on the screen the form is on.</summary>
    public static Rectangle DropDownBounds(ToolStripDropDown dropDown, Form host)
    {
        Rectangle bounds = dropDown.Bounds;
        bounds.Offset(-host.Location.X, -host.Location.Y);
        return bounds;
    }

    /// <summary>
    ///  What an open drop-down has at <paramref name="point"/>: the designed item there, else the item that opens the
    ///  drop-down (its edge, a separator that is not designed: a press there must not close it). Null outside all.
    /// </summary>
    private static string? DropDownItemAt(LoadedDesign design, Form host, Point point)
    {
        List<ToolStripDropDown> open = OpenDropDowns(design, host);
        for (int i = open.Count - 1; i >= 0; i--)
        {
            Rectangle bounds = DropDownBounds(open[i], host);
            if (!bounds.Contains(point))
            {
                continue;
            }

            foreach (ToolStripItem item in open[i].Items)
            {
                if (item.Visible && Name(design, item) is { } name && new Rectangle(bounds.X + item.Bounds.X, bounds.Y + item.Bounds.Y, item.Bounds.Width, item.Bounds.Height).Contains(point))
                {
                    return name;
                }
            }

            if (open[i].OwnerItem is { } opener && Name(design, opener) is { } openerName)
            {
                return openerName;
            }
        }

        return null;
    }

    /// <summary>
    ///  A strip item's bounds on the surface, or null when it is not shown: an item of a drop-down that is not open, a
    ///  context menu's.
    /// </summary>
    public static Rectangle? ItemBounds(ToolStripItem item, Form host)
    {
        if (item.Owner is ToolStripDropDown { Visible: true, IsDisposed: false } dropDown)
        {
            if (!item.Visible || !OpensOn(dropDown, host))
            {
                return null;
            }

            Rectangle at = DropDownBounds(dropDown, host);
            return new Rectangle(at.X + item.Bounds.X, at.Y + item.Bounds.Y, item.Bounds.Width, item.Bounds.Height);
        }

        if (item.Owner is not { Visible: true } owner || owner is ToolStripDropDown || owner.FindForm() != host)
        {
            return null;
        }

        Rectangle strip = Bounds(owner, host);
        return new Rectangle(strip.X + item.Bounds.X, strip.Y + item.Bounds.Y, item.Bounds.Width, item.Bounds.Height);
    }

    /// <summary>Whether a drop-down hangs, through the items that open it, from a strip on <paramref name="host"/>.</summary>
    private static bool OpensOn(ToolStripDropDown dropDown, Form host)
    {
        ToolStrip? strip = dropDown;
        for (int depth = 0; strip is ToolStripDropDown { OwnerItem: { } opener } && depth < 64; depth++)
        {
            strip = opener.Owner;
        }

        return strip is not null and not ToolStripDropDown && strip.FindForm() == host;
    }

    /// <summary>
    ///  The glyphs of a selection: a border and grab handles per selected control (the client draws the primary
    ///  selection's differently), and the move glyph of a selected container.
    /// </summary>
    public static IReadOnlyList<Glyph> Glyphs(LoadedDesign design, Form host, IReadOnlyList<string> selection, string? primary)
    {
        List<Glyph> glyphs = [];
        foreach (string id in selection)
        {
            // A strip's item: its border, no handles (the strip places it).
            if (design.Find(id) is ToolStripItem item && ItemBounds(item, host) is { } itemBounds)
            {
                glyphs.Add(new Glyph($"{id}:border", GlyphKind.SelectionBorder, Rect(itemBounds), "default", id, id == primary));
                continue;
            }

            if (design.Find(id) is not Control control || !control.Visible && control != design.Root)
            {
                // Components without bounds (Timer...) show in the component tray (Phase 8); hidden pages have none.
                continue;
            }

            bool isRoot = control == design.Root;
            bool isPrimary = id == primary;
            Rectangle bounds = Bounds(control, host);
            glyphs.Add(new Glyph($"{id}:border", GlyphKind.SelectionBorder, Rect(bounds), isRoot ? "default" : "move", id, isPrimary));
            // The smart tag, beside the top-right corner, when the primary selection's designer offers actions (none on a
            // control inherited read-only: it is the base's alone).
            if (isPrimary && !IsReadOnlyInherited(design, control) && ComponentDesigners.ActionLists(design, control).Any(l => ComponentDesigners.Items(design, l).Count > 0))
            {
                glyphs.Add(new Glyph($"{id}:smartTag", GlyphKind.SmartTag, new DesignRect(bounds.Right + 4, bounds.Top - 2, 14, 14), "pointer", id, isPrimary));
            }

            if (!isRoot && isPrimary && HasMoveGlyph(design, control))
            {
                // The move glyph sits above the container's top-left corner, so a click inside selects its children.
                glyphs.Add(new Glyph($"{id}:move", GlyphKind.ContainerMove, new DesignRect(bounds.X - 2, bounds.Y - 18, 16, 16), "move", id, isPrimary));
            }

            // A control inherited read-only is the base's alone: its padlock instead of handles, as Visual Studio's.
            if (!isRoot && IsReadOnlyInherited(design, control))
            {
                glyphs.Add(LockGlyph(id, bounds, isPrimary));
            }

            foreach (string handle in Handles(design, control))
            {
                Point at = HandlePoint(bounds, handle);
                glyphs.Add(new Glyph($"{id}:{handle}", GlyphKind.GrabHandle, new DesignRect(at.X, at.Y, 0, 0), Cursor(handle), id, isPrimary) { Handle = handle });
            }
        }

        return glyphs;
    }

    /// <summary>The padlock at the top-left corner of a control that is neither moved nor resized.</summary>
    public static Glyph LockGlyph(string id, Rectangle bounds, bool isPrimary)
        => new($"{id}:lock", GlyphKind.Lock, new DesignRect(bounds.X, bounds.Y, 0, 0), "default", id, isPrimary);

    /// <summary>The tooltip of an inheritance glyph, as Visual Studio's.</summary>
    public static string InheritanceText(System.ComponentModel.InheritanceLevel level)
        => level == System.ComponentModel.InheritanceLevel.InheritedReadOnly ? "Inherited control (Private)" : "Inherited control";

    /// <summary>The outline's mark of a component's inheritance: null for the form's own and the root.</summary>
    public static string? InheritanceMark(LoadedDesign design, IComponent component)
        => component == design.Root ? null : design.InheritanceOf(component) switch
        {
            System.ComponentModel.InheritanceLevel.Inherited => "inherited",
            System.ComponentModel.InheritanceLevel.InheritedReadOnly => "inheritedReadOnly",
            _ => null,
        };

    /// <summary>
    ///  The inheritance glyphs: one at the client top-left of every visible control a base class created (not
    ///  the root), selected or not, as Visual Studio's ControlDesigner paints it; a tray component's mark is the tray's.
    /// </summary>
    public static IReadOnlyList<Glyph> InheritanceGlyphs(LoadedDesign design, Form host)
    {
        List<Glyph> glyphs = [];
        foreach ((IComponent component, System.ComponentModel.InheritanceLevel level) in design.Inheritance)
        {
            if (component == design.Root || level == System.ComponentModel.InheritanceLevel.NotInherited || InTray(component)
                || component is not Control { Visible: true } control || Name(design, control) is not { } id || control.FindForm() != host)
            {
                continue;
            }

            Rectangle client = DesignSnapLines.ClientBounds(control, host);
            glyphs.Add(new Glyph($"{id}:inherited", GlyphKind.Inherited, new DesignRect(client.X, client.Y, 8, 8), "default", id, false) { Label = InheritanceText(level) });
        }

        return glyphs;
    }

    /// <summary>
    ///  The design borders: a dashed outline on every visible container of the form that draws no border of its
    ///  own (a Panel and the panels built on it: FlowLayoutPanel, TableLayoutPanel, TabPage, with BorderStyle None,
    ///  and a split container's panels, which are its parts, not designed components), and a TableLayoutPanel's cell
    ///  lines, so an empty one can be seen and dropped into; and the modern controls that draw nothing of their extent
    ///  while empty (<see cref="IsEmptyModern"/>), until they have items.
    /// </summary>
    public static IReadOnlyList<Glyph> DesignBorderGlyphs(LoadedDesign design, Form host)
    {
        List<Glyph> glyphs = [];
        IEnumerable<IComponent> parts = design.Container.Components.OfType<Control>()
            .SelectMany(c => c.Controls.Cast<Control>()).Where(c => IsPart(design, c));
        foreach (IComponent component in design.Container.Components.Cast<IComponent>().Concat(parts))
        {
            if (component == design.Root || component is not Control { Visible: true } panel
                || panel is not (Panel { BorderStyle: BorderStyle.None }) && !IsEmptyModern(panel)
                || panel.FindForm() != host || Name(design, panel) is not { } id)
            {
                continue;
            }

            Rectangle bounds = Bounds(panel, host);
            glyphs.Add(new Glyph($"{id}:designBorder", GlyphKind.DesignBorder, Rect(bounds), "default", id, false));
            if (panel is TableLayoutPanel { CellBorderStyle: TableLayoutPanelCellBorderStyle.None } table)
            {
                Rectangle client = DesignSnapLines.ClientBounds(table, host);
                int x = client.X;
                int[] widths = table.GetColumnWidths();
                for (int i = 0; i < widths.Length - 1; i++)
                {
                    x += widths[i];
                    glyphs.Add(new Glyph($"{id}:column{i}", GlyphKind.DesignBorder, new DesignRect(x, client.Y, 0, client.Height), "default", id, false));
                }

                int y = client.Y;
                int[] heights = table.GetRowHeights();
                for (int i = 0; i < heights.Length - 1; i++)
                {
                    y += heights[i];
                    glyphs.Add(new Glyph($"{id}:row{i}", GlyphKind.DesignBorder, new DesignRect(client.X, y, client.Width, 0), "default", id, false));
                }
            }
        }

        return glyphs;
    }

    /// <summary>
    ///  The modern controls that draw nothing that shows their extent while they are empty, by type (a derived type
    ///  too: ChipGroup is a SegmentedButton), with what they show: the collections (or the array) that are empty
    ///  and, where it has one, a DataSource that is not set.
    /// </summary>
    private static readonly Dictionary<string, string[]> s_emptyModern = new(StringComparer.Ordinal)
    {
        ["System.Windows.Forms.ActionCardList"] = [],
        ["System.Windows.Forms.AvatarGroup"] = ["Items"],
        ["System.Windows.Forms.ChartView"] = ["Series"],
        ["System.Windows.Forms.KanbanBoard"] = ["Columns"],
        ["System.Windows.Forms.OrgChart"] = ["Nodes"],
        ["System.Windows.Forms.SegmentedButton"] = ["Items"],
        ["System.Windows.Forms.Sparkline"] = ["Values"],
        ["System.Windows.Forms.Stepper"] = ["Steps"],
        ["System.Windows.Forms.Timeline"] = ["Items"],
    };

    /// <summary>
    ///  Whether a control is one of the modern controls that are invisible on the surface while empty (no items, no
    ///  data source), and is empty: it gets a design border, as a borderless panel does, until it shows something.
    /// </summary>
    public static bool IsEmptyModern(Control control)
    {
        for (Type? type = control.GetType(); type is not null && type != typeof(Control); type = type.BaseType)
        {
            if (type.FullName is { } name && s_emptyModern.TryGetValue(name, out string[]? shown))
            {
                foreach (string property in shown)
                {
                    object? value = type.GetProperty(property)?.GetValue(control);
                    if (value is System.Collections.ICollection { Count: > 0 })
                    {
                        return false;
                    }
                }

                return type.GetProperty("DataSource")?.GetValue(control) is null;
            }
        }

        return false;
    }

    /// <summary>The handles of a control: the edges and corners its designer's selection rules let it be resized from.</summary>
    public static IReadOnlyList<string> Handles(LoadedDesign design, Control control)
    {
        // A control inherited from a private field of the base class is the base's alone: no handles.
        if (IsReadOnlyInherited(design, control))
        {
            return [];
        }

        SelectionRules rules = ComponentDesigners.Rules(design, control);
        bool n = rules.HasFlag(SelectionRules.TopSizeable), s = rules.HasFlag(SelectionRules.BottomSizeable);
        bool w = rules.HasFlag(SelectionRules.LeftSizeable), e = rules.HasFlag(SelectionRules.RightSizeable);
        return [.. s_allHandles.Where(h => h switch
        {
            "nw" => n && w,
            "n" => n,
            "ne" => n && e,
            "e" => e,
            "se" => s && e,
            "s" => s,
            "sw" => s && w,
            _ => w,
        })];
    }

    /// <summary>
    ///  Whether a selected control shows the container move glyph, as Visual Studio's ParentControlDesigner: a container
    ///  (or a control whose parts are, such as a split container) that its designer lets move. Not a part placed by its
    ///  control (a split container's panel, a tab page) nor a docked container: they are not moved.
    /// </summary>
    public static bool HasMoveGlyph(LoadedDesign design, Control control)
        => CanMove(design, control) && (IsContainer(design, control) || control.Controls.Cast<Control>().Any(part => IsPart(design, part) && IsContainer(design, part)));

    /// <summary>Whether controls can be dropped in it: its designer is a container's (the root's included), not read-only inherited.</summary>
    public static bool IsContainer(LoadedDesign design, Control control) => !IsReadOnlyInherited(design, control) && ComponentDesigners.Of(design, control) is ParentControlDesigner;

    /// <summary>Whether its designer lets it be moved (not the root, a tab page or a docked control, nor read-only inherited).</summary>
    public static bool CanMove(LoadedDesign design, Control control) => !IsReadOnlyInherited(design, control) && ComponentDesigners.Rules(design, control).HasFlag(SelectionRules.Moveable);

    /// <summary>A component inherited from a private field of the base class: shown, never changed.</summary>
    public static bool IsReadOnlyInherited(LoadedDesign design, IComponent component) => design.InheritanceOf(component) == System.ComponentModel.InheritanceLevel.InheritedReadOnly;

    /// <summary>
    ///  A component with everything that goes when it is deleted, deepest first and itself last: the controls inside
    ///  it at any depth (also those inside a part of it, such as a split container's panel, which is not designed
    ///  itself), a strip's items and a menu item's drop-down items (Phase 8.4). Only designed components are listed
    ///  (the root too, when it is asked for), each once. The one closure of the Delete command and of a designer's
    ///  <c>IDesignerHost.DestroyComponent</c>.
    /// </summary>
    public static List<IComponent> WithOwned(LoadedDesign design, IComponent component)
    {
        List<IComponent> ordered = [];
        Add(component);
        return ordered;

        void Add(IComponent owner)
        {
            if (owner is Control control)
            {
                foreach (Control child in control.Controls)
                {
                    Add(child);
                }
            }

            IEnumerable<ToolStripItem> items = owner switch
            {
                ToolStrip strip => strip.Items.Cast<ToolStripItem>(),
                ToolStripDropDownItem dropDown when dropDown.HasDropDownItems => dropDown.DropDownItems.Cast<ToolStripItem>(),
                _ => [],
            };
            foreach (ToolStripItem item in items.ToArray())
            {
                Add(item);
            }

            // A part goes with its control; its children are listed.
            if (!IsPart(design, owner) && Name(design, owner) is not null && !ordered.Contains(owner))
            {
                ordered.Add(owner);
            }
        }
    }

    /// <summary>The designed name of a component, the class name for the root.</summary>
    public static string? Name(LoadedDesign design, IComponent component)
        => component == design.Root ? design.Code.ClassName
            : component.Site is { Container: var container, Name: { } name } && container == design.Container ? name
            : component is Control { Site: null, Parent: { } parent } part && Name(design, parent) is { } parentName && PartProperty(parent, part) is { } property ? $"{parentName}.{property}"
            : null;

    /// <summary>
    ///  Whether a control is a part of a designed control (Phase 8.1): a split container's <c>Panel1</c>, created
    ///  by its control and reached through a read-only property. Parts are selected and take children; they are not moved,
    ///  deleted, renamed or copied.
    /// </summary>
    public static bool IsPart(LoadedDesign design, IComponent component)
        => component is Control { Site: null, Parent: { } parent } part && Name(design, parent) is not null && PartProperty(parent, part) is not null;

    /// <summary>The read-only public property of <paramref name="parent"/> whose value is <paramref name="child"/> (<c>Panel1</c>), or null.</summary>
    private static string? PartProperty(Control parent, Control child)
    {
        foreach (System.Reflection.PropertyInfo property in parent.GetType().GetProperties(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance))
        {
            if (!property.CanWrite && property.GetIndexParameters().Length == 0 && property.PropertyType.IsInstanceOfType(child)
                && typeof(Control).IsAssignableFrom(property.PropertyType) && ReferenceEquals(property.GetValue(parent), child))
            {
                return property.Name;
            }
        }

        return null;
    }

    private static bool IsDesigned(LoadedDesign design, Control control) => Name(design, control) is not null;

    private static Control? Child(Control parent, Form host, Point point)
    {
        foreach (Control child in parent.Controls)
        {
            if (child.Visible && Bounds(child, host).Contains(point))
            {
                return child;
            }
        }

        return null;
    }

    private static Point HandlePoint(Rectangle r, string handle) => handle switch
    {
        "nw" => new(r.Left, r.Top),
        "n" => new(r.Left + r.Width / 2, r.Top),
        "ne" => new(r.Right, r.Top),
        "e" => new(r.Right, r.Top + r.Height / 2),
        "se" => new(r.Right, r.Bottom),
        "s" => new(r.Left + r.Width / 2, r.Bottom),
        "sw" => new(r.Left, r.Bottom),
        _ => new(r.Left, r.Top + r.Height / 2),
    };

    private static string Cursor(string handle) => handle switch
    {
        "n" or "s" => "ns-resize",
        "e" or "w" => "ew-resize",
        "nw" or "se" => "nwse-resize",
        _ => "nesw-resize",
    };

    private static DesignRect Rect(Rectangle r) => new(r.X, r.Y, r.Width, r.Height);
}
