// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.ComponentModel;
using WinFormsNT.Design;

namespace WinFormsNT.Designer.Server.Documents;

/// <summary>
///  The smart-tag items of the properties a component's type marks with <c>[DesignerActionList]</c>
///  (<c>System.Windows.Forms.Design.DesignerActionListAttribute</c>), in the order of their categories. An item is the
///  component's property itself: shown and changed as in the property grid, not through a member of this class.
/// </summary>
internal sealed class MarkedPropertiesActions(IComponent component, PropertyDescriptor[] marked) : DesignerActionList(component)
{
    /// <summary>
    ///  The attribute's name. Matched by name, whatever its namespace, so a library that also builds against a
    ///  WinForms-NT without the attribute can declare its own.
    /// </summary>
    private const string AttributeName = "DesignerActionListAttribute";

    /// <summary>The marked properties of a component that the property grid shows.</summary>
    public static PropertyDescriptor[] Marked(IComponent component)
        => [.. TypeDescriptor.GetProperties(component, [BrowsableAttribute.Yes]).Cast<PropertyDescriptor>()
            .Where(p => p.Attributes.Cast<Attribute>().Any(a => a.GetType().Name == AttributeName))];

    /// <summary>The marked property of an item.</summary>
    public PropertyDescriptor? Find(string name) => marked.FirstOrDefault(p => p.Name == name);

    /// <inheritdoc/>
    public override IReadOnlyList<DesignerActionItem> GetItems()
        => [.. marked.GroupBy(p => p.Category).SelectMany(g => g).Select(p => new DesignerActionPropertyItem(p.Name, p.DisplayName)
        {
            Category = p.Category,
            Description = string.IsNullOrEmpty(p.Description) ? null : p.Description,
        })];
}
