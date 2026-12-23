// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.ComponentModel;
using System.Drawing;
using System.Drawing.Design;
using System.Globalization;
using System.Reflection;
using System.Windows.Forms;
using System.Windows.Forms.Design;

namespace WinFormsNT.Designer.Server.Documents;

/// <summary>
///  What the image picker chose: an index (<see cref="int"/>) or a key
///  (<see cref="string"/>) of the related image list, or null for "(none)".
/// </summary>
internal sealed record ImageIndexChoice(object? Value);

/// <summary>
///  The picker of an image of the related image list, for the properties
///  that name one by its index or its key (<c>ImageIndex</c>, <c>ImageKey</c>, <c>SelectedImageIndex</c>,
///  <c>StateImageIndex</c>...). The designer's own editor: the image list is a component of the form, found from the
///  edited component. As a property grid shows them, the drop-down is a list with, for each image, its picture in a
///  small box and its index or key; an index list ends with "(none)", a key list begins with it; the value in the
///  grid is painted as that picture. A click of the left button on a row or Enter chooses, Escape closes. The list
///  is as wide as its longest row needs (160 to 320: the page gives a drop-down no width to follow), ten rows high
///  at most, then it scrolls.
/// </summary>
internal sealed class ImageIndexEditor : UITypeEditor
{
    private const int RowHeight = 20;
    private const int MaxRows = 10;
    private const int MinWidth = 160;
    private const int MaxWidth = 320;
    private static readonly Size s_box = new(20, 14);

    /// <summary>Whether a property names an image of an image list: an index or a key with the image converters, or with the image index editor named.</summary>
    public static bool Edits(PropertyDescriptor property)
    {
        if (property.IsReadOnly)
        {
            return false;
        }

        bool named = EditorCatalog.NamedEditor(property) is "ImageIndexEditor" or "ToolStripImageIndexEditor";
        return (property.PropertyType == typeof(int) && (named || property.Converter is ImageIndexConverter))
            || (property.PropertyType == typeof(string) && (named || property.Converter is ImageKeyConverter));
    }

    /// <summary>The property that names the same image the other way (<c>ImageKey</c> for <c>ImageIndex</c>), or null: choosing one clears the other.</summary>
    public static string? Sibling(string property)
        => property.EndsWith("Index", StringComparison.Ordinal) ? property[..^"Index".Length] + "Key"
            : property.EndsWith("Key", StringComparison.Ordinal) ? property[..^"Key".Length] + "Index"
            : null;

    /// <summary>
    ///  Sets the picker's choice on the component, through the properties' descriptors so that the change is recorded
    ///  and written as a value set in the grid is: the index or the key, or the value that means none (-1, an empty
    ///  key). An image is named one way: the control clears the key when an index is set and the reverse, so the
    ///  other property is set to none first and its statement goes with the same change.
    /// </summary>
    /// <returns>The property set and its value.</returns>
    public static (string Property, object? Value)? Set(IComponent component, string name, ImageIndexChoice choice)
    {
        PropertyDescriptorCollection properties = TypeDescriptor.GetProperties(component);
        PropertyDescriptor property = properties[name] ?? throw new InvalidOperationException($"{name} is not a property of the component.");
        static object None(PropertyDescriptor p) => p.PropertyType == typeof(string) ? "" : -1;
        if (choice.Value is not null && Sibling(name) is { } other && properties[other] is { IsReadOnly: false } sibling && !Equals(sibling.GetValue(component), None(sibling)))
        {
            sibling.SetValue(component, None(sibling));
        }

        object value = choice.Value ?? None(property);
        property.SetValue(component, value);
        return (property.Name, value);
    }

    /// <summary>
    ///  The image list a property's images are of: the one its <c>RelatedImageList</c> attribute leads to (a tool
    ///  strip item's <c>Owner.ImageList</c>, a tree node's <c>TreeView.ImageList</c>), else the component's own
    ///  <c>ImageList</c>, else its parent's (a tab page's images are its tab control's). Null when there is none.
    /// </summary>
    public static ImageList? RelatedList(object? instance, PropertyDescriptor property)
    {
        if (instance is null)
        {
            return null;
        }

        if (property.Attributes.OfType<RelatedImageListAttribute>().FirstOrDefault()?.RelatedImageList is { Length: > 0 } path)
        {
            object? at = instance;
            foreach (string part in path.Split('.'))
            {
                at = at is null ? null : Value(at, part);
            }

            if (at is ImageList related)
            {
                return related;
            }
        }

        // The parent's only for a component that has no ImageList of its own (a tab page): a button without an image
        // list has no images, whatever its parent has.
        return HasProperty(instance, "ImageList")
            ? Value(instance, "ImageList") as ImageList
            : Value(instance, "Parent") is { } parent ? Value(parent, "ImageList") as ImageList : null;
    }

    private static bool HasProperty(object instance, string name)
    {
        if (TypeDescriptor.GetProperties(instance)[name] is not null)
        {
            return true;
        }

        for (Type? type = instance.GetType(); type is not null; type = type.BaseType)
        {
            if (type.GetProperty(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly) is not null)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>A property's value by name: a public property, or one the type keeps to itself (a column header's list).</summary>
    private static object? Value(object instance, string name)
    {
        try
        {
            if (TypeDescriptor.GetProperties(instance)[name] is { } described)
            {
                return described.GetValue(instance);
            }

            for (Type? type = instance.GetType(); type is not null; type = type.BaseType)
            {
                if (type.GetProperty(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly) is { CanRead: true } property && property.GetIndexParameters().Length == 0)
                {
                    return property.GetValue(instance);
                }
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // A getter that fails names no image list.
        }

        return null;
    }

    /// <summary>One row of the list: what it shows, its picture, and the value it chooses (null: "(none)").</summary>
    internal sealed record Entry(string Text, Image? Image, object? Value);

    /// <summary>
    ///  The rows for a property: the images by index (then "(none)"), or "(none)" then the images that have a key.
    ///  A property that always names an image (a tree view's, whose converter leaves "(none)" out) has no "(none)".
    /// </summary>
    internal static List<Entry> Entries(ImageList? images, PropertyDescriptor property)
    {
        bool byKey = property.PropertyType == typeof(string);
        bool none = byKey || property.Converter.GetType().Name != "NoneExcludedImageIndexConverter";
        List<Entry> entries = [];
        if (byKey && none)
        {
            entries.Add(new Entry("(none)", null, null));
        }

        for (int i = 0; images is not null && i < images.Images.Count; i++)
        {
            if (!byKey)
            {
                entries.Add(new Entry(i.ToString(CultureInfo.InvariantCulture), images.Images[i], i));
            }
            else if (images.Images.Keys[i] is { Length: > 0 } key)
            {
                entries.Add(new Entry(key, images.Images[i], key));
            }
        }

        if (!byKey && none)
        {
            entries.Add(new Entry("(none)", null, null));
        }

        return entries;
    }

    public override UITypeEditorEditStyle GetEditStyle(ITypeDescriptorContext? context) => UITypeEditorEditStyle.DropDown;

    /// <summary>The value is painted as its image when the component has an image list to take it from.</summary>
    public override bool GetPaintValueSupported(ITypeDescriptorContext? context)
        => context?.PropertyDescriptor is { } property && RelatedList(context.Instance, property) is not null;

    public override void PaintValue(PaintValueEventArgs e)
    {
        if (e.Context?.PropertyDescriptor is not { } property || RelatedList(e.Context.Instance, property) is not { } images)
        {
            return;
        }

        Image? image = e.Value switch
        {
            int index when index >= 0 && index < images.Images.Count => images.Images[index],
            string { Length: > 0 } key when images.Images.ContainsKey(key) => images.Images[key],
            _ => null,
        };
        if (image is not null)
        {
            Fit(e.Graphics, image, e.Bounds);
        }
    }

    /// <summary>Draws an image in a box, whole and in proportion.</summary>
    internal static void Fit(Graphics g, Image image, Rectangle box)
    {
        float scale = Math.Min((float)box.Width / Math.Max(1, image.Width), (float)box.Height / Math.Max(1, image.Height));
        int width = Math.Max(1, (int)(image.Width * scale)), height = Math.Max(1, (int)(image.Height * scale));
        g.DrawImage(image, new Rectangle(box.X + ((box.Width - width) / 2), box.Y + ((box.Height - height) / 2), width, height));
    }

    public override object? EditValue(ITypeDescriptorContext? context, IServiceProvider provider, object? value)
    {
        if (context?.PropertyDescriptor is not { } property || provider.GetService(typeof(IWindowsFormsEditorService)) is not IWindowsFormsEditorService service)
        {
            return value;
        }

        ImageList? images = RelatedList(context.Instance, property);
        List<Entry> entries = Entries(images, property);

        // Without an image list (or with an empty one) there is nothing to choose from: the list says what to do.
        string? hintText = images is null ? "Set the ImageList property to choose from its images."
            : images.Images.Count == 0 ? "The image list has no images."
            : null;
        int rows = Math.Clamp(entries.Count, 1, MaxRows);
        // As wide as its longest row needs (the box, the text, a scroll bar when the rows do not all fit), between
        // the width the page gives a drop-down under the grid's value column and twice that.
        int width = Math.Clamp(entries.Select(e => TextRenderer.MeasureText(e.Text, Control.DefaultFont).Width).DefaultIfEmpty(0).Max() + s_box.Width + 14
            + (entries.Count > MaxRows ? SystemInformation.VerticalScrollBarWidth : 0), MinWidth, MaxWidth);

        using Panel panel = new() { Name = "imagePicker", Size = new Size(width, (rows * RowHeight) + (hintText is null ? 0 : 36)) };
        ListBox list = new()
        {
            Name = "images",
            Dock = DockStyle.Fill,
            DrawMode = DrawMode.OwnerDrawFixed,
            ItemHeight = RowHeight,
            IntegralHeight = false,
            BorderStyle = BorderStyle.None,
        };
        foreach (Entry entry in entries)
        {
            list.Items.Add(entry);
        }

        list.DrawItem += (_, e) =>
        {
            e.DrawBackground();
            if (e.Index < 0 || e.Index >= entries.Count)
            {
                return;
            }

            // As a property grid draws a list of painted values: the picture in a small black-framed box, then the text.
            Entry entry = entries[e.Index];
            Rectangle box = new(e.Bounds.X + 2, e.Bounds.Y + ((e.Bounds.Height - s_box.Height) / 2), s_box.Width, s_box.Height);
            if (entry.Image is not null)
            {
                Fit(e.Graphics, entry.Image, box);
            }

            e.Graphics.DrawRectangle(Pens.Black, box.X, box.Y, box.Width - 1, box.Height - 1);
            Rectangle text = new(box.Right + 4, e.Bounds.Y, e.Bounds.Right - box.Right - 4, e.Bounds.Height);
            TextRenderer.DrawText(e.Graphics, entry.Text, e.Font ?? list.Font, text, e.ForeColor, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            e.DrawFocusRectangle();
        };
        panel.Controls.Add(list);
        if (hintText is not null)
        {
            panel.Controls.Add(new Label { Name = "hint", Dock = DockStyle.Bottom, Height = 36, Text = hintText, ForeColor = SystemColors.GrayText, Padding = new Padding(2, 2, 2, 0) });
        }

        int current = entries.FindIndex(entry => Equals(entry.Value, value) || (entry.Value is null && value is -1 or "" or null));
        list.SelectedIndex = current;
        object? result = value;
        void Choose(int index)
        {
            if (index >= 0 && index < entries.Count)
            {
                if (index != current)
                {
                    result = new ImageIndexChoice(entries[index].Value);
                }

                service.CloseDropDown();
            }
        }

        // The left button on a row chooses it: not another button, not a press on the scroll bar or under the last row.
        list.MouseUp += (_, e) =>
        {
            int index = e.Button == MouseButtons.Left ? list.IndexFromPoint(e.Location) : -1;
            if (index >= 0 && index < entries.Count && list.GetItemRectangle(index).Contains(e.Location) && e.X < list.ClientSize.Width)
            {
                Choose(index);
            }
        };
        list.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter)
            {
                e.Handled = true;
                Choose(list.SelectedIndex);
            }
            else if (e.KeyCode == Keys.Escape)
            {
                e.Handled = true;
                service.CloseDropDown();
            }
        };
        panel.VisibleChanged += (_, _) => list.Select();
        service.DropDownControl(panel);
        return result;
    }
}
