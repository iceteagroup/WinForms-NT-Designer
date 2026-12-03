// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Collections;
using System.ComponentModel;
using System.ComponentModel.Design;
using WinFormsNT.Design;
using WinFormsNT.Designer.Serialization;

namespace WinFormsNT.Designer.Server.Documents;

/// <summary>
///  The design's <see cref="ISelectionService"/>, written for this project: the
///  document's selection, as a designer sees it. The selection itself stays the document's (ids, shared by every view,
///  set by requests from their own threads); the service keeps the selection the designers were last told, which is
///  what it answers with. The host brings it up to date each time it tells the client about the selection
///  (<see cref="Sync"/>): <see cref="SelectionChanging"/> is raised while the service still answers with the old
///  selection, <see cref="SelectionChanged"/> once it answers with the new one. A designer that sets the selection
///  changes the document's at once, with both events; the client hears of it when the host's call that the designer
///  runs in ends (an adorner's callback, a smart-tag item, a selection change). UI thread.
/// </summary>
internal sealed class DesignSelection(LoadedDesign design) : ISelectionService
{
    /// <summary>A handler that sets the selection is told of that change inside its own call; this deep, and no further.</summary>
    private const int MaxDepth = 8;

    private readonly List<Exception> _failures = [];
    private DesignDocument? _document;
    private string[] _told = [];
    private string? _toldPrimary;
    private int _depth;

    public event EventHandler? SelectionChanged;

    public event EventHandler? SelectionChanging;

    /// <summary>The selection service of a design, or null (a design that was not prepared by the host).</summary>
    public static DesignSelection? Of(LoadedDesign design) => design.Container.Services.GetService(typeof(ISelectionService)) as DesignSelection;

    /// <summary>Whether the host has told the service its document yet (the designers have heard of a selection).</summary>
    public bool IsBound => _document is not null;

    public object? PrimarySelection => _toldPrimary is { } id ? design.Find(id) : null;

    public int SelectionCount => Selected().Count;

    public bool GetComponentSelected(object component) => Selected().Contains(component);

    public ICollection GetSelectedComponents() => Selected();

    public void SetSelectedComponents(ICollection? components) => SetSelectedComponents(components, SelectionTypes.Auto);

    /// <summary>
    ///  Sets the selection: <see cref="SelectionTypes.Add"/>, <see cref="SelectionTypes.Remove"/> and
    ///  <see cref="SelectionTypes.Toggle"/> change the current one, every other type replaces it (the first component
    ///  becomes the primary one; none selects the root). Components that are not designed are refused.
    /// </summary>
    public void SetSelectedComponents(ICollection? components, SelectionTypes selectionType)
    {
        if (_document is not { } document)
        {
            throw new InvalidOperationException("The selection is set once the design is shown.");
        }

        List<string> ids = [];
        foreach (object? component in components ?? Array.Empty<object>())
        {
            ids.Add(component is IComponent c && DesignGeometry.Name(design, c) is { } id ? id : throw new ArgumentException("A component to select is not part of the design.", nameof(components)));
        }

        string root = design.Code.ClassName;
        (IReadOnlyList<string> current, string? currentPrimary) = document.SelectionNow;
        List<string> next = selectionType switch
        {
            SelectionTypes.Add => [.. current, .. ids],
            SelectionTypes.Remove => [.. current.Where(s => !ids.Contains(s))],
            SelectionTypes.Toggle => [.. current.Where(s => !ids.Contains(s)), .. ids.Where(i => !current.Contains(i))],
            _ => ids,
        };

        // As a click does: the root is never part of a selection of several, and stands for an empty one.
        next = [.. next.Distinct(StringComparer.Ordinal)];
        if (next.Count > 1)
        {
            next.Remove(root);
        }

        if (next.Count == 0)
        {
            next.Add(root);
        }

        string? primary = selectionType is SelectionTypes.Remove ? currentPrimary : ids.FirstOrDefault(next.Contains) ?? currentPrimary;
        primary = primary is not null && next.Contains(primary) ? primary : next[0];
        Tell(document, next, primary, set: true);
    }

    /// <summary>
    ///  Tells the service its document and brings it up to the document's selection, raising the events when that is
    ///  not the selection last told (again while a handler changes it). The host calls it before it builds the glyphs
    ///  it sends. Returns the failures, since the last call, of handlers that are not a designer's own methods, for
    ///  the host's log.
    /// </summary>
    public IReadOnlyList<Exception> Sync(DesignDocument document)
    {
        _document = document;
        (IReadOnlyList<string> ids, string? primary) = document.SelectionNow;
        Tell(document, ids, primary, set: false);
        Exception[] failures = [.. _failures];
        _failures.Clear();
        return failures;
    }

    /// <summary>
    ///  Moves from the selection last told to another: <see cref="SelectionChanging"/> before, then the change (of the
    ///  document too when a designer asked for it), then <see cref="SelectionChanged"/>. A handler may set the
    ///  selection again, which nests.
    /// </summary>
    private void Tell(DesignDocument document, IReadOnlyList<string> ids, string? primary, bool set)
    {
        if (ids.SequenceEqual(_told, StringComparer.Ordinal) && primary == _toldPrimary || _depth >= MaxDepth)
        {
            return;
        }

        _depth++;
        try
        {
            Raise(SelectionChanging);
            if (set)
            {
                document.SetSelection(ids, primary);
            }

            _told = [.. ids];
            _toldPrimary = primary;
            Raise(SelectionChanged);
        }
        finally
        {
            _depth--;
        }

        // A request may have changed the document's selection meanwhile.
        (IReadOnlyList<string> now, string? nowPrimary) = document.SelectionNow;
        Tell(document, now, nowPrimary, set: false);
    }

    /// <summary>
    ///  Each handler on its own, guarded like every call into a designer: one that throws is no longer told, the
    ///  others still are. When it is a designer's method, the failure is that designer's (its component gets the
    ///  built-in designer, WFD6001).
    /// </summary>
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
                SelectionChanging -= handler;
                SelectionChanged -= handler;
                if (handler.Target is ComponentDesigner designer)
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

    // The primary selection first, as designers expect of the service.
    private List<IComponent> Selected() => [.. _told.OrderBy(id => id == _toldPrimary ? 0 : 1).Select(design.Find).OfType<IComponent>()];
}
