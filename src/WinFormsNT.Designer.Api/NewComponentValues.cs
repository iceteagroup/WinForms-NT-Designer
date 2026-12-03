// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

namespace WinFormsNT.Design;

/// <summary>
///  The property values a new component gets when it is added from the toolbox (see
///  <see cref="ComponentDesigner.InitializeNewComponent"/>). The host writes them to the source, in the order Visual
///  Studio's designer writes properties, after the location and size of the placement. Since API level 2 it also
///  takes child components and items of collections, written in the same undoable step.
/// </summary>
public sealed class NewComponentValues
{
    private readonly List<KeyValuePair<string, object?>> _values = [];
    private readonly List<KeyValuePair<string, object>> _items = [];
    private readonly List<NewComponentChild> _children = [];
    private readonly Func<Type, string>? _nameChild;

    /// <summary>Creates the values of a new component named <paramref name="name"/>.</summary>
    /// <param name="name">The new component's name.</param>
    public NewComponentValues(string name)
    {
        Name = name;
    }

    /// <summary>Creates the values of a new component in a host that names child components (API level 2).</summary>
    /// <param name="name">The new component's name.</param>
    /// <param name="nameChild">Gives the name of a new child component of a type (<c>tabPage1</c>); each call names another one.</param>
    public NewComponentValues(string name, Func<Type, string> nameChild)
        : this(name)
    {
        _nameChild = nameChild ?? throw new ArgumentNullException(nameof(nameChild));
    }

    /// <summary>The new component's name (for example <c>button1</c>).</summary>
    public string Name { get; }

    /// <summary>The values set, in the order they were set.</summary>
    public IReadOnlyList<KeyValuePair<string, object?>> Values => _values;

    /// <summary>The collection items added (API level 2), by the collection property's name, in the order they were added.</summary>
    public IReadOnlyList<KeyValuePair<string, object>> Items => _items;

    /// <summary>The child components added (API level 2), in the order they were added.</summary>
    public IReadOnlyList<NewComponentChild> Children => _children;

    /// <summary>
    ///  Adds a child component that is created with the new one (API level 2): a tab control's first pages. The host
    ///  names it and writes it as a component of the form, added to a collection of the new component, in the same
    ///  undoable step.
    /// </summary>
    /// <param name="type">The child's type: a component with a public parameterless constructor.</param>
    /// <param name="collection">
    ///  The name of the new component's collection property the child is added to (<c>TabPages</c>, <c>Items</c>,
    ///  <c>Columns</c>). Null (the default): <c>Controls</c>, for a child control of a control.
    /// </param>
    /// <returns>The child's values; its <see cref="Name"/> is the name the host gave it.</returns>
    /// <exception cref="NotSupportedException">The host does not write child components.</exception>
    public NewComponentValues AddChild(Type type, string? collection = null)
    {
        ArgumentNullException.ThrowIfNull(type);
        if (_nameChild is null)
        {
            throw new NotSupportedException("This host does not write child components of a new component.");
        }

        NewComponentValues child = new(_nameChild(type), _nameChild);
        _children.Add(new NewComponentChild(type, child, collection));
        return child;
    }

    /// <summary>
    ///  Adds an item to a collection of the new component that its property cannot replace (API level 2): a table
    ///  layout panel's <c>ColumnStyles</c>. The host writes one <c>Add</c> statement per item, with the new component.
    /// </summary>
    /// <param name="collection">The collection property's name.</param>
    /// <param name="item">The item, written to the source as a property value is.</param>
    public void AddItem(string collection, object item)
    {
        ArgumentException.ThrowIfNullOrEmpty(collection);
        ArgumentNullException.ThrowIfNull(item);
        _items.Add(new KeyValuePair<string, object>(collection, item));
    }

    /// <summary>Sets a property's initial value (replacing an earlier one of the same property).</summary>
    /// <param name="property">The property's name.</param>
    /// <param name="value">Its value, written to the source as Visual Studio would write it.</param>
    public void Set(string property, object? value)
    {
        _values.RemoveAll(v => v.Key == property);
        _values.Add(new KeyValuePair<string, object?>(property, value));
    }
}

/// <summary>A child component added with a new one (<see cref="NewComponentValues.AddChild"/>; API level 2).</summary>
/// <param name="Type">The child's type.</param>
/// <param name="Values">The child's name and values (and its own children and items).</param>
/// <param name="Collection">The collection property of the parent it is added to; null: <c>Controls</c>.</param>
public sealed record NewComponentChild(Type Type, NewComponentValues Values, string? Collection);
