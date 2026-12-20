// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.ComponentModel;
using System.ComponentModel.Design;
using WinFormsNT.Designer.Serialization;

namespace WinFormsNT.Designer.Server.Documents;

/// <summary>
///  The design's <see cref="IComponentChangeService"/>: property descriptors report the changes designers make
///  (smart-tag properties and methods; Phase 6.2), and the host reports the components it adds, removes and renames.
///  While <see cref="Record"/> runs an action, the changes are collected, and the host writes them to the source as one
///  transaction. Every change made to the live design raises the service's events, as Visual Studio's host does, so a
///  designer that listens for <see cref="ComponentChanged"/> or <see cref="ComponentAdded"/> hears of it; what a handler
///  changes in turn is recorded with the change it heard of. A handler that throws is no longer called, and the others
///  still are; when it is a designer's method, the failure is that designer's (WFD6001). UI thread.
/// </summary>
/// <param name="design">The design whose changes are told; null for a service that only records (tests).</param>
public sealed class DesignChanges(LoadedDesign? design = null) : IComponentChangeService
{
    private readonly List<Exception> _failures = [];
    private List<(IComponent Component, PropertyDescriptor Property)>? _recording;
    private List<IComponent>? _added;
    private List<(IComponent Component, string? Name)>? _removed;

    public event ComponentEventHandler? ComponentAdded;

    public event ComponentEventHandler? ComponentAdding;

    public event ComponentChangedEventHandler? ComponentChanged;

    public event ComponentChangingEventHandler? ComponentChanging;

    public event ComponentEventHandler? ComponentRemoved;

    public event ComponentEventHandler? ComponentRemoving;

    public event ComponentRenameEventHandler? ComponentRename;

    /// <summary>The change service of a design, or null (a design that was not prepared by the host).</summary>
    internal static DesignChanges? Of(LoadedDesign? design) => design?.Container.Services.GetService(typeof(IComponentChangeService)) as DesignChanges;

    /// <summary>
    ///  Runs <paramref name="action"/> and returns the properties it changed, each once. The caller reads their values
    ///  afterwards: a change notification can carry no value (winforms-nt reports layout's size changes that way).
    /// </summary>
    public IReadOnlyList<(IComponent Component, PropertyDescriptor Property)> Record(Action action) => RecordAll(action).Changed;

    /// <summary>
    ///  Runs <paramref name="action"/> and returns what it did: the properties it changed (each once, without those of
    ///  components it added or removed), the components it created with the designer host, in order, and those it
    ///  destroyed, by name (descendants first).
    /// </summary>
    public DesignRecording RecordAll(Action action)
    {
        _recording = [];
        _added = [];
        _removed = [];
        try
        {
            action();
            HashSet<IComponent> gone = [.. _removed.Select(r => r.Component)];
            List<IComponent> added = [.. _added.Where(c => !gone.Contains(c))];
            List<string> removed = [.. _removed.Where(r => !_added.Contains(r.Component) && r.Name is not null).Select(r => r.Name!)];
            return new DesignRecording(
                [.. _recording.Where(c => !_added.Contains(c.Component) && !gone.Contains(c.Component)).DistinctBy(c => (c.Component, c.Property.Name))],
                added,
                removed);
        }
        finally
        {
            _recording = null;
            _added = null;
            _removed = null;
        }
    }

    /// <summary>The designer host is about to add a component (not sited yet): <see cref="ComponentAdding"/>.</summary>
    internal void OnAdding(IComponent component) => Raise(ComponentAdding, h => h(this, new ComponentEventArgs(component)));

    /// <summary>The designer host added a component (recorded while <see cref="RecordAll"/> runs): <see cref="ComponentAdded"/>.</summary>
    internal void OnAdded(IComponent component)
    {
        _added?.Add(component);
        Raise(ComponentAdded, h => h(this, new ComponentEventArgs(component)));
    }

    /// <summary>
    ///  Tells of a component the design was loaded with that a change added (a toolbox drop, a paste): ComponentAdding,
    ///  then ComponentAdded. Not recorded as added: the source has it already.
    /// </summary>
    internal void Announce(IComponent component)
    {
        Raise(ComponentAdding, h => h(this, new ComponentEventArgs(component)));
        Raise(ComponentAdded, h => h(this, new ComponentEventArgs(component)));
    }

    /// <summary>
    ///  A component is about to leave the design, still sited (recorded while <see cref="RecordAll"/> runs, by its name):
    ///  <see cref="ComponentRemoving"/>.
    /// </summary>
    internal void OnRemoving(IComponent component)
    {
        _removed?.Add((component, component.Site?.Name));
        Raise(ComponentRemoving, h => h(this, new ComponentEventArgs(component)));
    }

    /// <summary>A component left the design: <see cref="ComponentRemoved"/>.</summary>
    internal void OnRemoved(IComponent component) => Raise(ComponentRemoved, h => h(this, new ComponentEventArgs(component)));

    /// <summary>A component is renamed: <see cref="ComponentRename"/>.</summary>
    internal void OnRename(IComponent component, string oldName, string newName)
        => Raise(ComponentRename, h => h(this, new ComponentRenameEventArgs(component, oldName, newName)));

    /// <summary>Whether changes are being recorded: the host creates and destroys components only then.</summary>
    internal bool IsRecording => _recording is not null;

    /// <summary>The failures, since the last call, of handlers that are not a designer's own methods, for the host's log.</summary>
    internal IReadOnlyList<Exception> TakeFailures()
    {
        Exception[] failures = [.. _failures];
        _failures.Clear();
        return failures;
    }

    public void OnComponentChanged(object component, MemberDescriptor? member, object? oldValue, object? newValue)
    {
        if (_recording is not null && component is IComponent c && member is PropertyDescriptor property)
        {
            _recording.Add((c, property));
        }

        Raise(ComponentChanged, h => h(this, new ComponentChangedEventArgs(component, member, oldValue, newValue)));
    }

    public void OnComponentChanging(object component, MemberDescriptor? member)
        => Raise(ComponentChanging, h => h(this, new ComponentChangingEventArgs(component, member)));

    /// <summary>
    ///  Each handler on its own, guarded like every call into a designer: one that throws is no longer called (by any
    ///  of the events), the others still are.
    /// </summary>
    private void Raise<THandler>(THandler? handlers, Action<THandler> call)
        where THandler : Delegate
    {
        if (handlers is null)
        {
            return;
        }

        foreach (THandler handler in handlers.GetInvocationList().Cast<THandler>())
        {
            try
            {
                call(handler);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                Unsubscribe(handler);
                if (design is not null && handler.Target is WinFormsNT.Design.ComponentDesigner designer)
                {
                    ComponentDesigners.Failed(design, designer, ex);
                }
                else
                {
                    _failures.Add(ex);
                }
            }
        }
    }

    private void Unsubscribe(Delegate handler)
    {
        ComponentAdded = Without(ComponentAdded, handler);
        ComponentAdding = Without(ComponentAdding, handler);
        ComponentRemoved = Without(ComponentRemoved, handler);
        ComponentRemoving = Without(ComponentRemoving, handler);
        ComponentChanged = Without(ComponentChanged, handler);
        ComponentChanging = Without(ComponentChanging, handler);
        ComponentRename = Without(ComponentRename, handler);
    }

    // Delegate.RemoveAll refuses a handler of another type: only the event of the handler's type can hold it.
    private static T? Without<T>(T? handlers, Delegate handler)
        where T : Delegate
        => handler is T same ? (T?)Delegate.RemoveAll(handlers, same) : handlers;
}

/// <summary>What a recorded change did: properties changed, components added (in order) and removed.</summary>
public sealed record DesignRecording(
    IReadOnlyList<(IComponent Component, PropertyDescriptor Property)> Changed,
    IReadOnlyList<IComponent> Added,
    IReadOnlyList<string> Removed);
