// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.ComponentModel;
using System.ComponentModel.Design;

namespace WinFormsNT.Design;

/// <summary>
///  The designer of a component: how the component behaves while it is designed. The designer server creates one per
///  designed component (the one its <see cref="DesignerAttribute"/> names, or a built-in one) and calls it on its own
///  thread, the UI thread of the designed components. A designer is a single .NET class: the web client and the IDEs
///  only see the data it returns.
/// </summary>
public class ComponentDesigner : IDesigner
{
    private IComponent? _component;

    /// <summary>The designed component (set by <see cref="Initialize"/>).</summary>
    public IComponent Component => _component ?? throw new InvalidOperationException("The designer is not initialized.");

    /// <summary>Commands shown with the component (none by default).</summary>
    public virtual DesignerVerbCollection Verbs { get; } = [];

    /// <summary>Called once, before anything else, with the component this designer designs.</summary>
    /// <param name="component">The designed component, sited in the design container.</param>
    public virtual void Initialize(IComponent component)
    {
        ArgumentNullException.ThrowIfNull(component);
        _component = component;
    }

    /// <summary>
    ///  The initial property values of a component the user adds from the toolbox, written to the source with it
    ///  (for example a button's <c>Text</c> set to its name). The default sets none.
    /// </summary>
    /// <param name="values">
    ///  The values to write; <see cref="NewComponentValues.Name"/> is the new component's name. Since API level 2 it
    ///  also takes child components (<see cref="NewComponentValues.AddChild"/>: a tab control's first pages) and
    ///  collection items (<see cref="NewComponentValues.AddItem"/>: a table's styles).
    /// </param>
    public virtual void InitializeNewComponent(NewComponentValues values)
    {
    }

    /// <summary>The component's smart tag: its action lists (none by default).</summary>
    public virtual IReadOnlyList<DesignerActionList> ActionLists => [];

    /// <summary>The default action (double-click); none by default.</summary>
    public virtual void DoDefaultAction()
    {
    }

    /// <summary>A service of the design host (the selection, component changes...), or null.</summary>
    /// <param name="serviceType">The service's type.</param>
    /// <returns>The service, or null when the host has none of that type.</returns>
    protected object? GetService(Type serviceType) => Component.Site?.GetService(serviceType);

    /// <summary>A property of the designed component, read through its descriptor (API level 2).</summary>
    /// <param name="name">The property's name.</param>
    /// <returns>Its value.</returns>
    protected object? GetProperty(string name) => Descriptor(Component, name).GetValue(Component);

    /// <summary>
    ///  Sets a property of the designed component through its descriptor, so the host records the change and writes it
    ///  to the source (API level 2; as <see cref="DesignerActionList.SetProperty"/>).
    /// </summary>
    /// <param name="name">The property's name.</param>
    /// <param name="value">Its new value.</param>
    protected void SetProperty(string name, object? value) => SetProperty(Component, name, value);

    /// <summary>
    ///  Sets a property of another component of the design through its descriptor (a column header's width, a strip
    ///  item's text), so the host records the change (API level 2).
    /// </summary>
    /// <param name="component">The component.</param>
    /// <param name="name">The property's name.</param>
    /// <param name="value">Its new value.</param>
    protected static void SetProperty(IComponent component, string name, object? value)
    {
        ArgumentNullException.ThrowIfNull(component);
        Descriptor(component, name).SetValue(component, value);
    }

    private static PropertyDescriptor Descriptor(IComponent component, string name)
        => TypeDescriptor.GetProperties(component)[name] ?? throw new ArgumentException($"{component.GetType().Name} has no property {name}.", nameof(name));

    /// <summary>Releases what the designer holds; the host calls it when the component leaves the design.</summary>
    public void Dispose()
    {
        Dispose(true);
        GC.SuppressFinalize(this);
    }

    /// <summary>Releases what the designer holds.</summary>
    /// <param name="disposing">True when called from <see cref="Dispose()"/>.</param>
    protected virtual void Dispose(bool disposing)
    {
    }
}
