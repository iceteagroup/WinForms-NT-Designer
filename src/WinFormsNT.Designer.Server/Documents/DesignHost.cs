// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.ComponentModel;
using System.ComponentModel.Design;
using System.ComponentModel.Design.Serialization;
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

    private bool _loaded;
    private bool _active;

    /// <summary>Raised once the design is shown (after <see cref="LoadComplete"/>), and again by <see cref="Activate"/> after a deactivation.</summary>
    public event EventHandler? Activated;

    /// <summary>Raised when the design stops being the document's: it is reloaded from the source (after every change) or closed.</summary>
    public event EventHandler? Deactivated;

    /// <summary>
    ///  Raised once per load, when every component's designer has been created and the design is about to be shown,
    ///  so a designer that subscribes in <see cref="WinFormsNT.Design.ComponentDesigner.Initialize"/> hears it. The
    ///  design is loaded again from the source after every change: each load is a new host, which raises it again.
    /// </summary>
    public event EventHandler? LoadComplete;

    public event DesignerTransactionCloseEventHandler? TransactionClosed;

    public event DesignerTransactionCloseEventHandler? TransactionClosing;

    public event EventHandler? TransactionOpened;

    public event EventHandler? TransactionOpening;

    public bool InTransaction => _transactions > 0;

    /// <summary>True until the design's designers have been created and <see cref="LoadComplete"/> raised.</summary>
    public bool Loading => !_loaded;

    public IContainer Container => design.Container;

    public IComponent RootComponent => design.Root;

    public string RootComponentClassName => design.Code.ClassName;

    public string TransactionDescription => _description ?? "";

    /// <summary>The designer host of a design, or null (a design that was not prepared by the host).</summary>
    internal static DesignHost? Of(LoadedDesign? design) => design?.Container.Services.GetService(typeof(IDesignerHost)) as DesignHost;

    /// <summary>The design has one view: activating it again after a deactivation raises <see cref="Activated"/>.</summary>
    public void Activate()
    {
        if (_loaded && !_active)
        {
            _active = true;
            Raise(Activated);
        }
    }

    /// <summary>
    ///  The design's designers exist and it is about to be shown: <see cref="LoadComplete"/>, then
    ///  <see cref="Activated"/>, once. The host calls it when it first tells the designers the selection.
    /// </summary>
    internal void OnLoaded()
    {
        if (_loaded)
        {
            return;
        }

        _loaded = true;
        Raise(LoadComplete);
        Activate();
    }

    /// <summary>The design is replaced (reloaded) or closed: <see cref="Deactivated"/>, once.</summary>
    internal void Deactivate()
    {
        if (_active)
        {
            _active = false;
            Raise(Deactivated);
        }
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
        changes.OnAdding(component);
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
                changes.OnRemoving(owned);
                design.Container.Remove(owned);
                changes.OnRemoved(owned);
            }
        }

        changes.OnRemoving(component);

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

        design.Container.Remove(component);
        changes.OnRemoved(component);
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

    /// <summary>Each handler on its own: one that throws is no longer called; a designer's failure is that designer's (WFD6001).</summary>
    private void Raise(EventHandler? handlers)
    {
        foreach (EventHandler handler in handlers?.GetInvocationList().Cast<EventHandler>() ?? [])
        {
            try
            {
                handler(this, EventArgs.Empty);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                Activated -= handler;
                Deactivated -= handler;
                LoadComplete -= handler;
                if (handler.Target is WinFormsNT.Design.ComponentDesigner designer)
                {
                    ComponentDesigners.Failed(design, designer, ex);
                }
            }
        }
    }

    /// <summary>The name the design's <see cref="INameCreationService"/> gives (<c>tabPage</c> followed by the first free number).</summary>
    private string UniqueName(Type type)
        => (GetService(typeof(INameCreationService)) as INameCreationService ?? new DesignNames(design)).CreateName(design.Container, type);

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
