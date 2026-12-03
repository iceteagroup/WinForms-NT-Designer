// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.ComponentModel;
using System.ComponentModel.Design;

namespace WinFormsNT.Designer.Server.Documents;

/// <summary>
///  The design's <see cref="IComponentChangeService"/>: property descriptors report the changes designers make
///  (smart-tag properties and methods; Phase 6.2). While <see cref="Record"/> runs an action, the changes are collected,
///  and the host writes them to the source as one transaction; outside it (loading) they are ignored. UI thread.
/// </summary>
public sealed class DesignChanges : IComponentChangeService
{
    private List<(IComponent Component, PropertyDescriptor Property)>? _recording;

    event ComponentEventHandler? IComponentChangeService.ComponentAdded { add { } remove { } }

    event ComponentEventHandler? IComponentChangeService.ComponentAdding { add { } remove { } }

    event ComponentChangedEventHandler? IComponentChangeService.ComponentChanged { add { } remove { } }

    event ComponentChangingEventHandler? IComponentChangeService.ComponentChanging { add { } remove { } }

    event ComponentEventHandler? IComponentChangeService.ComponentRemoved { add { } remove { } }

    event ComponentEventHandler? IComponentChangeService.ComponentRemoving { add { } remove { } }

    event ComponentRenameEventHandler? IComponentChangeService.ComponentRename { add { } remove { } }

    private List<IComponent>? _added;
    private List<(IComponent Component, string? Name)>? _removed;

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

    /// <summary>The designer host created a component (recorded while <see cref="RecordAll"/> runs).</summary>
    internal void OnAdded(IComponent component) => _added?.Add(component);

    /// <summary>The designer host destroys a component (recorded while <see cref="RecordAll"/> runs).</summary>
    internal void OnRemoved(IComponent component) => _removed?.Add((component, component.Site?.Name));

    /// <summary>Whether changes are being recorded: the host creates and destroys components only then.</summary>
    internal bool IsRecording => _recording is not null;

    public void OnComponentChanged(object component, MemberDescriptor? member, object? oldValue, object? newValue)
    {
        if (_recording is not null && component is IComponent c && member is PropertyDescriptor property)
        {
            _recording.Add((c, property));
        }
    }

    public void OnComponentChanging(object component, MemberDescriptor? member)
    {
    }
}

/// <summary>What a recorded change did: properties changed, components added (in order) and removed.</summary>
public sealed record DesignRecording(
    IReadOnlyList<(IComponent Component, PropertyDescriptor Property)> Changed,
    IReadOnlyList<IComponent> Added,
    IReadOnlyList<string> Removed);
