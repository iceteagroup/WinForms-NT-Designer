// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.ComponentModel;
using System.ComponentModel.Design;
using System.Windows.Forms;
using WinFormsNT.Designer.Serialization;

namespace WinFormsNT.Designer.Server.Documents;

/// <summary>
///  The design's <see cref="IDesignerHost"/> (Phase 8.1), written for this project: what a designer's
///  smart-tag method uses to add or remove components (a tab control's Add Tab and Remove Tab). Components are created
///  and destroyed only while the host records a designer's change (<see cref="DesignChanges.RecordAll"/>): the change
///  is then written to the source as one transaction, and the design is reloaded from it. UI thread.
/// </summary>
internal sealed class DesignHost(LoadedDesign design, DesignChanges changes) : IDesignerHost
{
    private int _transactions;
    private string? _description;

    public event EventHandler? Activated { add { } remove { } }

    public event EventHandler? Deactivated { add { } remove { } }

    /// <summary>Never raised: the host is given to a design once it is loaded.</summary>
    public event EventHandler? LoadComplete { add { } remove { } }

    public event DesignerTransactionCloseEventHandler? TransactionClosed;

    public event DesignerTransactionCloseEventHandler? TransactionClosing;

    public event EventHandler? TransactionOpened;

    public event EventHandler? TransactionOpening;

    public bool InTransaction => _transactions > 0;

    /// <summary>False: the host is given to a design once it is loaded.</summary>
    public bool Loading => false;

    public IContainer Container => design.Container;

    public IComponent RootComponent => design.Root;

    public string RootComponentClassName => design.Code.ClassName;

    public string TransactionDescription => _description ?? "";

    /// <summary>The design has one view, which is always active.</summary>
    public void Activate()
    {
    }

    public IComponent CreateComponent(Type componentClass) => CreateComponent(componentClass, null!);

    public IComponent CreateComponent(Type componentClass, string name)
    {
        ArgumentNullException.ThrowIfNull(componentClass);
        if (!changes.IsRecording)
        {
            throw new InvalidOperationException("Components are created only by a designer's change (a smart-tag method).");
        }

        if (!typeof(IComponent).IsAssignableFrom(componentClass))
        {
            throw new ArgumentException($"{componentClass.FullName} is not a component.", nameof(componentClass));
        }

        name = string.IsNullOrEmpty(name) ? UniqueName(componentClass) : name;
        if (!Microsoft.CodeAnalysis.CSharp.SyntaxFacts.IsValidIdentifier(name) || design.Find(name) is not null || design.Code.Declares(name))
        {
            throw new ArgumentException($"{name} is not a valid, unused name.", nameof(name));
        }

        IComponent component = (IComponent)Activator.CreateInstance(componentClass)!;
        // A Name of the component's own (a control's, a strip item's) is the field's name; one that is the site's is left alone.
        System.Reflection.PropertyInfo? nameProperty = componentClass.GetProperty("Name");
        bool ownName = nameProperty is { CanRead: true, CanWrite: true } && nameProperty.PropertyType == typeof(string) && string.IsNullOrEmpty(nameProperty.GetValue(component) as string);
        design.Container.Add(component, name);
        if (ownName)
        {
            nameProperty!.SetValue(component, name);
        }

        changes.OnAdded(component);
        return component;
    }

    /// <summary>
    ///  Destroys a component with everything the Delete command deletes with it (<see cref="DesignGeometry.WithOwned"/>:
    ///  the controls inside it, also inside its parts, and a strip's items), deepest first; it is removed from its
    ///  parent or strip and disposed.
    /// </summary>
    public void DestroyComponent(IComponent component)
    {
        ArgumentNullException.ThrowIfNull(component);
        if (!changes.IsRecording)
        {
            throw new InvalidOperationException("Components are destroyed only by a designer's change (a smart-tag method).");
        }

        if (component == design.Root)
        {
            throw new InvalidOperationException("The root component cannot be destroyed.");
        }

        foreach (IComponent owned in DesignGeometry.WithOwned(design, component))
        {
            if (!ReferenceEquals(owned, component))
            {
                changes.OnRemoved(owned);
                design.Container.Remove(owned);
            }
        }

        switch (component)
        {
            case Control control:
                control.Parent?.Controls.Remove(control);
                break;
            case ToolStripItem { OwnerItem: ToolStripDropDownItem parent } item when parent.DropDownItems.Contains(item):
                parent.DropDownItems.Remove(item);
                break;
            case ToolStripItem { Owner: { } strip } item:
                strip.Items.Remove(item);
                break;
        }

        changes.OnRemoved(component);
        design.Container.Remove(component);
        component.Dispose();
    }

    public IDesigner? GetDesigner(IComponent component) => ComponentDesigners.Of(design, component);

    /// <summary>A type by its full name, among the design's assemblies (winforms-nt, the project's) and the framework.</summary>
    public Type? GetType(string typeName)
        => Type.GetType(typeName) ?? AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType(typeName)).FirstOrDefault(t => t is not null);

    public DesignerTransaction CreateTransaction() => CreateTransaction("");

    /// <summary>
    ///  A transaction groups a designer's changes; they become one undo step anyway (the whole smart-tag call is one),
    ///  so committing or cancelling only closes it.
    /// </summary>
    public DesignerTransaction CreateTransaction(string description)
    {
        TransactionOpening?.Invoke(this, EventArgs.Empty);
        _transactions++;
        _description = description;
        TransactionOpened?.Invoke(this, EventArgs.Empty);
        return new Transaction(this, description);
    }

    public void AddService(Type serviceType, object serviceInstance) => design.Container.Services.AddService(serviceType, serviceInstance);

    public void AddService(Type serviceType, object serviceInstance, bool promote) => design.Container.Services.AddService(serviceType, serviceInstance, promote);

    public void AddService(Type serviceType, ServiceCreatorCallback callback) => design.Container.Services.AddService(serviceType, callback);

    public void AddService(Type serviceType, ServiceCreatorCallback callback, bool promote) => design.Container.Services.AddService(serviceType, callback, promote);

    public void RemoveService(Type serviceType) => design.Container.Services.RemoveService(serviceType);

    public void RemoveService(Type serviceType, bool promote) => design.Container.Services.RemoveService(serviceType, promote);

    public object? GetService(Type serviceType) => design.Container.Services.GetService(serviceType);

    /// <summary><c>tabPage</c> followed by the first number no component or field uses (Visual Studio's names).</summary>
    private string UniqueName(Type type)
    {
        string baseName = char.ToLowerInvariant(type.Name[0]) + type.Name[1..];
        for (int n = 1; ; n++)
        {
            string name = baseName + n;
            if (design.Find(name) is null && name != "components" && !design.Code.Declares(name))
            {
                return name;
            }
        }
    }

    private void Close(bool commit)
    {
        DesignerTransactionCloseEventArgs args = new(commit, lastTransaction: _transactions == 1);
        TransactionClosing?.Invoke(this, args);
        _transactions--;
        if (_transactions == 0)
        {
            _description = null;
        }

        TransactionClosed?.Invoke(this, args);
    }

    private sealed class Transaction(DesignHost host, string description) : DesignerTransaction(description)
    {
        // DesignerTransaction calls each once, and only one of them.
        protected override void OnCommit() => host.Close(commit: true);

        protected override void OnCancel() => host.Close(commit: false);
    }
}
