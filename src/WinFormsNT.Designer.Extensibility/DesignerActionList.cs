// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.ComponentModel;

namespace WinFormsNT.Design;

/// <summary>
///  A smart tag's content for a component: headers, text, properties and methods of this class, shown by the client
///  from data (no UI code). Property items name properties of the action list, method items its public methods; they
///  change the component through its property descriptors (<see cref="SetProperty"/>), which the host records and
///  writes to the source as one undoable change.
/// </summary>
public abstract class DesignerActionList
{
    /// <summary>Creates the action list of <paramref name="component"/>.</summary>
    /// <param name="component">The component the smart tag belongs to.</param>
    protected DesignerActionList(IComponent component)
    {
        Component = component ?? throw new ArgumentNullException(nameof(component));
    }

    /// <summary>The component the smart tag belongs to.</summary>
    public IComponent Component { get; }

    /// <summary>
    ///  Whether the smart tag opens by itself when the component is added from the toolbox (API level 2; true by
    ///  default). The panel opens when any of the component's lists that has items says so.
    /// </summary>
    public virtual bool AutoShow => true;

    /// <summary>The items, in the order they are shown.</summary>
    /// <returns>Headers, text, property and method items.</returns>
    public abstract IReadOnlyList<DesignerActionItem> GetItems();

    /// <summary>
    ///  A service of the design the component is in, such as <see cref="System.ComponentModel.Design.IDesignerHost"/>
    ///  (which creates and destroys components in a method item: a tab control's Add Tab).
    /// </summary>
    /// <param name="serviceType">The service's type.</param>
    /// <returns>The service, or null when the design has none (or the component is not sited).</returns>
    protected object? GetService(Type serviceType) => Component.Site?.GetService(serviceType);

    /// <summary>A property of the component, read through its descriptor.</summary>
    /// <param name="name">The property's name.</param>
    /// <returns>Its value.</returns>
    protected object? GetProperty(string name)
        => (TypeDescriptor.GetProperties(Component)[name] ?? throw new ArgumentException($"{Component.GetType().Name} has no property {name}.", nameof(name))).GetValue(Component);

    /// <summary>Sets a property of the component through its descriptor, so the host records the change.</summary>
    /// <param name="name">The property's name.</param>
    /// <param name="value">Its new value.</param>
    protected void SetProperty(string name, object? value)
        => (TypeDescriptor.GetProperties(Component)[name] ?? throw new ArgumentException($"{Component.GetType().Name} has no property {name}.", nameof(name))).SetValue(Component, value);
}

/// <summary>An entry of a smart tag.</summary>
/// <param name="DisplayName">The text shown.</param>
public abstract record DesignerActionItem(string DisplayName)
{
    /// <summary>A longer explanation (a tooltip).</summary>
    public string? Description { get; init; }

    /// <summary>The group the item belongs to (items of a category follow its header).</summary>
    public string? Category { get; init; }
}

/// <summary>A heading that starts a group of items.</summary>
/// <param name="DisplayName">The heading.</param>
public sealed record DesignerActionHeaderItem(string DisplayName) : DesignerActionItem(DisplayName);

/// <summary>A line of text.</summary>
/// <param name="DisplayName">The text.</param>
public sealed record DesignerActionTextItem(string DisplayName) : DesignerActionItem(DisplayName);

/// <summary>A property of the action list, edited in the smart tag (a check box, a list of standard values or text).</summary>
/// <param name="MemberName">The name of a public property of the action list.</param>
/// <param name="DisplayName">The label.</param>
public sealed record DesignerActionPropertyItem(string MemberName, string DisplayName) : DesignerActionItem(DisplayName);

/// <summary>A public method of the action list, run from the smart tag as one undoable change.</summary>
/// <param name="MemberName">The name of a public parameterless method of the action list.</param>
/// <param name="DisplayName">The link text.</param>
public sealed record DesignerActionMethodItem(string MemberName, string DisplayName) : DesignerActionItem(DisplayName);
