// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.ComponentModel;
using WinFormsNT.Designer.Protocol.JsonRpc;
using WinFormsNT.Designer.Protocol.Messages;
using WinFormsNT.Designer.Serialization;
using WinFormsNT.Designer.Server.Rpc;

namespace WinFormsNT.Designer.Server.Documents;

/// <summary>
///  The editing rules of inherited components. A component a base class created belongs
///  to the base's code: it is never deleted, cut, renamed, re-parented or reordered here. One kept in a field the designed
///  class cannot name (private, or internal to another assembly: InheritedReadOnly) is shown and selected only: no
///  handles, no moves, its properties read-only, no editors, events, tab order, smart tags or children. One kept
///  in a field it can name (Inherited) is otherwise edited as the form's own; the derived file holds its changes.
/// </summary>
public sealed partial class DocumentHost
{
    private static InheritanceLevel InheritanceOf(DesignerFile file, string id)
        => file.Design is { } design && design.Find(id) is { } component && component != design.Root ? design.InheritanceOf(component) : InheritanceLevel.NotInherited;

    /// <summary>Refuses an action that changes an inherited component's place in the code (delete, cut, rename, re-parent, reorder).</summary>
    private static void RefuseInherited(DesignerFile file, IEnumerable<string> ids, string action)
    {
        if (ids.FirstOrDefault(id => InheritanceOf(file, id) != InheritanceLevel.NotInherited) is { } inherited)
        {
            throw new RpcException(RpcErrorCodes.InvalidParams, $"{inherited} is inherited from the base class and cannot be {action} here; change it in the base class.");
        }
    }

    /// <summary>Refuses any change to a component inherited from a private field of the base class.</summary>
    private static void RefuseReadOnlyInherited(DesignerFile file, IEnumerable<string> ids)
    {
        if (ids.FirstOrDefault(id => InheritanceOf(file, id) == InheritanceLevel.InheritedReadOnly) is { } readOnly)
        {
            throw new RpcException(RpcErrorCodes.InvalidParams, $"{readOnly} is inherited read-only (a private field of the base class); change it in the base class.");
        }
    }

    /// <summary>The grid's items made read-only and without editors, sub-properties included (a read-only inherited selection).</summary>
    private static List<PropertyItem> ReadOnlyItems(IEnumerable<PropertyItem> items)
        => [.. items.Select(i => i with { IsReadOnly = true, Editor = PropertyEditorKind.None, Children = i.Children is null ? null : ReadOnlyItems(i.Children) })];

    /// <summary>
    ///  Why a collection of an inherited component is not edited here, or null when it is (or is none). A collection its
    ///  property cannot replace (a list box's Items, a list view's Columns, a tab control's pages) is the base class's
    ///  to fill; the designed class adds to it, and the editors write only the items after the base's. Still
    ///  refused, each for its reason: an image list's images (TODO(phase-8)), a table layout panel's
    ///  rows and columns, a collection whose editor writes it in another way than as added items, and one whose base
    ///  items the loader could not read.
    /// </summary>
    private static string? InheritedCollectionRefusal(LoadedDesign design, IComponent component, PropertyDescriptor property)
    {
        if ((!property.IsReadOnly && !EditorCatalog.IsPlainList(property.PropertyType)) || property.PropertyType == typeof(string) || !typeof(System.Collections.IEnumerable).IsAssignableFrom(property.PropertyType)
            || component == design.Root || design.InheritanceOf(component) == InheritanceLevel.NotInherited)
        {
            return null;
        }

        // TODO(phase-8): an image list's images are one value of the .resx (its ImageStream) or statements that name
        // the .resx entries of the form that wrote them; the images this form adds would need both forms' resources.
        if (component is System.Windows.Forms.ImageList)
        {
            return "its images are kept in the base class's resources, and this form's file cannot add to them.";
        }

        if (TableStylesEditor.Edits(component, property))
        {
            return "its rows and columns are written one by one from the first, so the base's would be written again here.";
        }

        // A list of plain objects: its items have no code of their own, each is a local of the form
        // that wrote it with statements on it, so what D-343 does for values (the base's items compared by their code,
        // the added ones written alone) has nothing to compare the base's items by, and a property the dialog's grid
        // changes on one of them has no statement of this form to go to.
        if (EditorCatalog.IsPlainList(property.PropertyType))
        {
            return "its items are plain objects, written as locals of the form that fills the list: the base's items would be written again here, and a change to one of them could not be written at all.";
        }

        if (!IsValueCollection(property.PropertyType) && !IsComponentCollection(property.PropertyType) && !IsControlCollection(property.PropertyType))
        {
            return "its editor would write the base's items again here.";
        }

        if (design.BaseItems(component, property.Name) is not { } baseItems)
        {
            return "the base's items could not be read, so the editor would write them again here.";
        }

        // A column or a page the base class keeps in no field is no component of the design: the editor's result could
        // not tell it from one added here, and it would be written as this form's own.
        return !IsValueCollection(property.PropertyType) && baseItems.OfType<IComponent>().Any(item => item.Site is null)
            ? "the base class keeps some of its items in no field, so they cannot be told from items added here."
            : null;
    }
}
