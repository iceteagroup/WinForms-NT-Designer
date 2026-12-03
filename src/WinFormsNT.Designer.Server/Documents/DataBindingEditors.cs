// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Collections;
using System.ComponentModel;
using System.Drawing;
using System.Drawing.Design;
using System.Windows.Forms;
using System.Windows.Forms.Design;

namespace WinFormsNT.Designer.Server.Documents;

/// <summary>What the DataSource picker chose.</summary>
internal abstract record DataSourceChoice
{
    /// <summary>"(none)": the property is reset.</summary>
    public sealed record None : DataSourceChoice;

    /// <summary>One of the form's list instances (a BindingSource), by name.</summary>
    public sealed record Component(string Name) : DataSourceChoice;

    /// <summary>A project type: a new BindingSource on <c>typeof(Type)</c>, which the property is bound to.</summary>
    public sealed record ProjectType(Type Type) : DataSourceChoice;
}

/// <summary>
///  The DataSource picker (DB.2), as Visual Studio's: a tree with "(none)", the form's list instances and the project's
///  types (its data sources). The designer's own editor: only the designer knows the form's components and the project.
/// </summary>
internal sealed class DataSourceEditor(IReadOnlyList<(string Name, IComponent Component)> instances, IReadOnlyList<Type> projectTypes, string formName) : UITypeEditor
{
    /// <summary>Whether a property is a data source the picker edits: <c>object DataSource</c>, settable.</summary>
    public static bool IsDataSource(PropertyDescriptor property) => property is { Name: "DataSource", IsReadOnly: false } && property.PropertyType == typeof(object);

    /// <summary>Whether a component can be a list a control binds to (a BindingSource, a DataSet, any list).</summary>
    public static bool IsListInstance(IComponent component) => component is IListSource or IList or BindingSource;

    /// <summary>The project's types offered as data sources: public classes with readable properties, not components.</summary>
    public static IReadOnlyList<Type> DataSourceTypes(IEnumerable<System.Reflection.Assembly> assemblies)
    {
        List<Type> types = [];
        foreach (System.Reflection.Assembly assembly in assemblies)
        {
            Type[] exported;
            try
            {
                exported = assembly.GetExportedTypes();
            }
            catch (Exception ex) when (ex is System.Reflection.ReflectionTypeLoadException or NotSupportedException)
            {
                continue;
            }

            types.AddRange(exported.Where(t => t is { IsClass: true, IsAbstract: false, IsGenericTypeDefinition: false, IsNested: false }
                && !typeof(IComponent).IsAssignableFrom(t) && !typeof(Attribute).IsAssignableFrom(t) && !typeof(Exception).IsAssignableFrom(t)
                && t.GetProperties(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance).Any(p => p.CanRead && p.GetIndexParameters().Length == 0)));
        }

        return [.. types.OrderBy(t => t.Namespace, StringComparer.Ordinal).ThenBy(t => t.Name, StringComparer.Ordinal)];
    }

    public override UITypeEditorEditStyle GetEditStyle(ITypeDescriptorContext? context) => UITypeEditorEditStyle.DropDown;

    public override object? EditValue(ITypeDescriptorContext? context, IServiceProvider provider, object? value)
    {
        if (provider.GetService(typeof(IWindowsFormsEditorService)) is not IWindowsFormsEditorService service)
        {
            return value;
        }

        TreeView tree = new() { Name = "sources", Size = new Size(260, 280), HideSelection = false, BorderStyle = BorderStyle.None };
        TreeNode? current = null;
        tree.Nodes.Add(new TreeNode("(none)") { Name = "(none)", Tag = new DataSourceChoice.None() });
        TreeNode own = tree.Nodes.Add("instances", $"{formName} List Instances");
        foreach ((string name, IComponent component) in instances)
        {
            TreeNode node = own.Nodes.Add(name, name);
            node.Tag = new DataSourceChoice.Component(name);
            if (ReferenceEquals(component, value))
            {
                current = node;
            }
        }

        TreeNode project = tree.Nodes.Add("project", "Project Data Sources");
        foreach (IGrouping<string, Type> group in projectTypes.GroupBy(t => t.Namespace ?? "(global)"))
        {
            TreeNode ns = project.Nodes.Add(group.Key, group.Key);
            foreach (Type type in group)
            {
                TreeNode node = ns.Nodes.Add(type.FullName, type.Name);
                node.Tag = new DataSourceChoice.ProjectType(type);
                if (value is Type currentType && currentType == type)
                {
                    current = node;
                }
            }
        }

        tree.ExpandAll();
        tree.SelectedNode = current; // after expanding: the current source is selected and shown
        object? result = value;
        void Choose(TreeNode? node)
        {
            if (node?.Tag is DataSourceChoice choice)
            {
                result = choice;
                service.CloseDropDown();
            }
        }

        tree.NodeMouseClick += (_, e) => Choose(e.Node);
        tree.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter)
            {
                Choose(tree.SelectedNode);
            }
        };
        service.DropDownControl(tree);
        tree.Dispose();
        return result;
    }
}

/// <summary>
///  The member pickers (DB.2): DisplayMember, ValueMember, DataPropertyName list the data source's item properties;
///  DataMember lists its lists (the members a list can be bound to). "(none)" clears the member.
/// </summary>
internal sealed class DataMemberEditor(object? dataSource, string? dataMember, bool listsOnly) : UITypeEditor
{
    /// <summary>The members picker of a property, or null: string DisplayMember, ValueMember, DataMember or DataPropertyName.</summary>
    public static DataMemberEditor? For(object? instance, PropertyDescriptor property)
    {
        if (property.IsReadOnly || property.PropertyType != typeof(string) || instance is null)
        {
            return null;
        }

        return property.Name switch
        {
            "DisplayMember" or "ValueMember" => new DataMemberEditor(DataSourceOf(instance), null, listsOnly: false),
            "DataMember" => new DataMemberEditor(DataSourceOf(instance), null, listsOnly: true),
            "DataPropertyName" when instance is DataGridViewColumn column => new DataMemberEditor(column.DataGridView?.DataSource, column.DataGridView?.DataMember, listsOnly: false),
            _ => null,
        };
    }

    private static object? DataSourceOf(object instance) => TypeDescriptor.GetProperties(instance)["DataSource"]?.GetValue(instance);

    /// <summary>The members the picker offers, in order.</summary>
    public IReadOnlyList<string> Members()
    {
        if (dataSource is null)
        {
            return [];
        }

        PropertyDescriptorCollection properties;
        try
        {
            properties = string.IsNullOrEmpty(dataMember) ? ListBindingHelper.GetListItemProperties(dataSource) : ListBindingHelper.GetListItemProperties(dataSource, dataMember, null);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or NotSupportedException)
        {
            return [];
        }

        return [.. properties.Cast<PropertyDescriptor>()
            .Where(p => !listsOnly || (p.PropertyType != typeof(string) && (typeof(IList).IsAssignableFrom(p.PropertyType) || typeof(IListSource).IsAssignableFrom(p.PropertyType) || IsEnumerableOfItems(p.PropertyType))))
            .Select(p => p.Name)];
    }

    private static bool IsEnumerableOfItems(Type type) => type.IsGenericType && type.GetGenericTypeDefinition() is { } d && (d == typeof(IEnumerable<>) || d == typeof(ICollection<>) || d == typeof(IList<>) || d == typeof(List<>));

    public override UITypeEditorEditStyle GetEditStyle(ITypeDescriptorContext? context) => UITypeEditorEditStyle.DropDown;

    public override object? EditValue(ITypeDescriptorContext? context, IServiceProvider provider, object? value)
    {
        if (provider.GetService(typeof(IWindowsFormsEditorService)) is not IWindowsFormsEditorService service)
        {
            return value;
        }

        TreeView tree = new() { Name = "members", Size = new Size(220, 220), HideSelection = false, BorderStyle = BorderStyle.None };
        tree.Nodes.Add(new TreeNode("(none)") { Name = "(none)", Tag = "" });
        TreeNode? current = null;
        foreach (string member in Members())
        {
            TreeNode node = tree.Nodes.Add(member, member);
            node.Tag = member;
            if (member == value as string)
            {
                current = node;
            }
        }

        tree.SelectedNode = current;

        object? result = value;
        void Choose(TreeNode? node)
        {
            if (node?.Tag is string member)
            {
                result = member;
                service.CloseDropDown();
            }
        }

        tree.NodeMouseClick += (_, e) => Choose(e.Node);
        tree.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter)
            {
                Choose(tree.SelectedNode);
            }
        };
        service.DropDownControl(tree);
        tree.Dispose();
        return result;
    }
}

/// <summary>What a property's binding picker chose (DB.3): no binding, or a member of a form's source or of a project type.</summary>
internal sealed record BindingChoice(string Property, string? Source, Type? NewSourceType, string? Member)
{
    public bool IsNone => Member is null;
}

/// <summary>
///  The picker of a property's binding in the grid's (DataBindings) (DB.3), as Visual Studio's: "(none)", the form's
///  list instances and the project's types, each with its members as the leaves. A member of a project type adds a
///  BindingSource on the type.
/// </summary>
internal sealed class BindingPickerEditor(string property, IReadOnlyList<(string Name, IComponent Component)> instances, IReadOnlyList<Type> projectTypes, string formName) : UITypeEditor
{
    public override UITypeEditorEditStyle GetEditStyle(ITypeDescriptorContext? context) => UITypeEditorEditStyle.DropDown;

    private static IEnumerable<string> MembersOf(object source)
    {
        try
        {
            return ListBindingHelper.GetListItemProperties(source).Cast<PropertyDescriptor>().Select(p => p.Name).ToList();
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or NotSupportedException)
        {
            return [];
        }
    }

    public override object? EditValue(ITypeDescriptorContext? context, IServiceProvider provider, object? value)
    {
        if (provider.GetService(typeof(IWindowsFormsEditorService)) is not IWindowsFormsEditorService service)
        {
            return value;
        }

        Binding? current = value as Binding;
        string? currentSource = current?.DataSource is IComponent { Site.Name: { } n } ? n : null;
        string? currentMember = current?.BindingMemberInfo.BindingMember;
        TreeView tree = new() { Name = "bindings", Size = new Size(260, 300), HideSelection = false, BorderStyle = BorderStyle.None };
        TreeNode? selected = null;
        tree.Nodes.Add(new TreeNode("(none)") { Name = "(none)", Tag = new BindingChoice(property, null, null, null) });
        TreeNode own = tree.Nodes.Add("instances", $"{formName} List Instances");
        foreach ((string name, IComponent component) in instances)
        {
            TreeNode source = own.Nodes.Add(name, name);
            foreach (string member in MembersOf(component))
            {
                TreeNode node = source.Nodes.Add(member, member);
                node.Tag = new BindingChoice(property, name, null, member);
                if (name == currentSource && member == currentMember)
                {
                    selected = node;
                }
            }
        }

        TreeNode project = tree.Nodes.Add("project", "Project Data Sources");
        foreach (IGrouping<string, Type> group in projectTypes.GroupBy(t => t.Namespace ?? "(global)"))
        {
            TreeNode ns = project.Nodes.Add(group.Key, group.Key);
            foreach (Type type in group)
            {
                TreeNode typeNode = ns.Nodes.Add(type.FullName, type.Name);
                foreach (string member in MembersOf(type))
                {
                    typeNode.Nodes.Add(new TreeNode(member) { Name = member, Tag = new BindingChoice(property, null, type, member) });
                }
            }
        }

        // The form's sources open; the project's types closed (a type opens to its members), as Visual Studio shows them.
        own.ExpandAll();
        project.Expand();
        foreach (TreeNode ns in project.Nodes)
        {
            ns.Expand();
        }

        tree.SelectedNode = selected;

        object? result = value;
        void Choose(TreeNode? node)
        {
            if (node?.Tag is BindingChoice choice)
            {
                result = choice;
                service.CloseDropDown();
            }
        }

        tree.NodeMouseClick += (_, e) =>
        {
            if (e.Node?.Tag is BindingChoice)
            {
                Choose(e.Node);
            }
        };
        tree.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter)
            {
                Choose(tree.SelectedNode);
            }
        };
        service.DropDownControl(tree);
        tree.Dispose();
        return result;
    }
}
