// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.ComponentModel;
using System.Globalization;
using System.Windows.Forms;
using WinFormsNT.Designer.Serialization;

namespace WinFormsNT.Designer.Server.Documents;

/// <summary>
///  The editor of a list view's <c>Groups</c>: winforms-nt's collection
///  editor (its attribute names a group editor winforms-nt does not have). As usual, a group it adds
///  is named <c>listViewGroup1</c>, <c>listViewGroup2</c>... (the first number no group of the list has); its header
///  is the one a new group has by itself.
/// </summary>
internal sealed class ListViewGroupsEditor() : System.ComponentModel.Design.CollectionEditor(typeof(ListViewGroupCollection))
{
    private ListViewGroupCollection? _groups;
    private readonly HashSet<string> _named = new(StringComparer.Ordinal);

    /// <summary>Whether a property is a list view's groups.</summary>
    public static bool Edits(object? instance, PropertyDescriptor property)
        => instance is ListView && property.Name == nameof(ListView.Groups) && typeof(ListViewGroupCollection).IsAssignableFrom(property.PropertyType);

    /// <summary>The list view, when the property is its groups or its items: the two are written together.</summary>
    public static ListView? Grouped(object? instance, PropertyDescriptor property)
        => instance is ListView list && (Edits(instance, property) || (property.Name == nameof(ListView.Items) && typeof(ListView.ListViewItemCollection).IsAssignableFrom(property.PropertyType)))
            ? list
            : null;

    public override object? EditValue(ITypeDescriptorContext? context, IServiceProvider provider, object? value)
    {
        _groups = value as ListViewGroupCollection;
        _named.Clear();
        try
        {
            return base.EditValue(context, provider, value);
        }
        finally
        {
            _groups = null;
        }
    }

    protected override object? CreateInstance(Type itemType)
    {
        object? created = base.CreateInstance(itemType);
        if (created is ListViewGroup group && string.IsNullOrEmpty(group.Name))
        {
            group.Name = Enumerable.Range(1, int.MaxValue).Select(n => "listViewGroup" + n.ToString(CultureInfo.InvariantCulture))
                .First(n => (_groups is null || _groups.Cast<ListViewGroup>().All(g => g.Name != n)) && _named.Add(n));
        }

        return created;
    }
}

/// <summary>
///  What a list view's groups and items are after their editor, written together: the groups as locals of
///  InitializeComponent and one <c>Groups.AddRange</c>; the items as one <c>Items.AddRange</c> of
///  constructor calls, an item in a group with that group's local as its last argument
///  (<c>new ListViewItem("Apple", listViewGroup1)</c>). <paramref name="Items"/> are the items as code without their
///  group, each with the place of its group in <paramref name="Groups"/> (-1: none); <paramref name="GoneGroups"/>
///  the locals of the groups that left.
/// </summary>
internal sealed record ListViewContents(IReadOnlyList<LocalItem> Groups, IReadOnlyList<(string Code, int Group)> Items, IReadOnlyList<string> GoneGroups, bool GroupsEdited)
{
    /// <summary>
    ///  Writes the change. After the groups' editor: the groups, and the items only when their statement names a
    ///  group that left, or a group that had no local until now. After the items' editor: the items, and the groups
    ///  only when an item is in a group that has no local to name it by (groups written in place get locals then).
    /// </summary>
    public void Apply(DesignerCodeEditor editor, string component)
    {
        bool unnamed = Items.Any(i => i.Group >= 0 && Groups[i.Group].Name is null);
        void WriteItems(IReadOnlyList<string?> groups)
            => editor.SetCollection(component, nameof(ListView.Items), [.. Items.Select(i => i.Group >= 0 && groups[i.Group] is { } group ? InGroup(i.Code, group) : i.Code)],
                CodeValueWriter.TypeName(typeof(ListViewItem)));

        if (!GroupsEdited && !unnamed)
        {
            WriteItems([.. Groups.Select(g => g.Name)]);
            return;
        }

        editor.SetCollectionLocals(component, nameof(ListView.Groups), Groups, CodeValueWriter.TypeName(typeof(ListViewGroup)), addRange: true, "listViewGroup", names =>
        {
            if (!GroupsEdited || unnamed || editor.CollectionNames(component, nameof(ListView.Items), [.. GoneGroups]))
            {
                WriteItems(names);
            }
        });
    }

    /// <summary>An item's constructor call with its group as the last argument: every constructor of a list view item has that form.</summary>
    internal static string InGroup(string code, string group)
    {
        int close = code.LastIndexOf(')');
        return close <= 0 ? code : string.Concat(code.AsSpan(0, close), code[close - 1] == '(' ? "" : ", ", group, ")");
    }
}
