// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

namespace WinFormsNT.Designer.Protocol.Messages;

/// <summary>
///  An event of a component as the property grid's events tab shows it: the handler wired to it in the designer file,
///  if any, and the methods of the form's class it could be wired to.
/// </summary>
public sealed record EventItem(string Name, string DisplayName, string Category, string DelegateTypeName)
{
    public string? Description { get; init; }

    /// <summary>The method the designer file wires to the event, or null.</summary>
    public string? Handler { get; init; }

    /// <summary>The form's methods whose parameters match the event's delegate.</summary>
    public IReadOnlyList<string> Compatible { get; init; } = [];

    /// <summary>
    ///  Whether the event cannot be wired (protocol version 23): the component is inherited read-only (a private
    ///  field of the base), as Visual Studio shows its events. Its handler, if any, can still be gone to.
    /// </summary>
    public bool IsReadOnly { get; init; }
}

/// <summary><c>event/list</c>: the events of one component.</summary>
public sealed record EventListResult(IReadOnlyList<EventItem> Events);

/// <summary>
///  <c>event/set</c>: wires <see cref="Handler"/> to an event, as one transaction over the designer file and, when the
///  method does not exist yet, the code-behind file (a stub). An empty handler takes the default name
///  (<c>okButton_Click</c>); null unwires the event (the method stays). An empty event name is the component's default
///  event (a double click on the surface).
/// </summary>
public sealed record EventSetParams(int DocumentId, string ComponentId, string EventName, string? Handler);

/// <summary>Where the handler is (to show the code): the code-behind file and the 1-based first line of the method's body, where the caret goes.</summary>
public sealed record EventSetResult(string? Handler, string? Path, int Line);

/// <summary>A component in the document outline: controls by their <c>Controls</c> order, tray components apart.</summary>
public sealed record OutlineNode(string Id, string TypeName, IReadOnlyList<OutlineNode> Children)
{
    /// <summary>Whether components can be dropped into it (its designer's <c>CanParent</c>; the server checks again).</summary>
    public bool AcceptsChildren { get; init; }

    /// <summary>
    ///  Whether a base class created it (protocol version 23): "inherited" (a field the designed class can name:
    ///  edited here, never deleted, cut, renamed or moved to another parent) or "inheritedReadOnly" (a private field of
    ///  the base: shown and selected only); absent for the form's own components and the root.
    /// </summary>
    public string? Inheritance { get; init; }

    /// <summary>
    ///  Whether the control is hidden on the design surface (the outline's eye; protocol version 25): true or false for
    ///  a control that can be hidden, absent for the root, the tray's components, a strip's items and a control
    ///  inherited read-only. Design time only, kept in the form's .resx (<c>button1.Hidden</c>): the control's
    ///  <c>Visible</c> and the form at run time are not changed.
    /// </summary>
    public bool? IsHidden { get; init; }

    /// <summary>
    ///  Whether the control is locked (its design-time <c>Locked</c>, the outline's padlock; protocol version 25): true
    ///  or false for a control that can be locked, absent otherwise (the root, the tray's components, a strip's items,
    ///  a control inherited read-only, which is always locked).
    /// </summary>
    public bool? IsLocked { get; init; }
}

/// <summary><c>outline/get</c>: the root's tree and the component tray.</summary>
public sealed record OutlineResult(OutlineNode Root, IReadOnlyList<OutlineNode> Tray)
{
    /// <summary>
    ///  The other named components of the design, neither controls nor in the tray: a list view's column headers, a
    ///  strip's items, a grid's columns. The property grid's component list names them, as Visual Studio's does.
    /// </summary>
    public IReadOnlyList<OutlineNode>? Others { get; init; }
}

/// <summary>
///  <c>component/move</c>: moves controls into <see cref="ParentId"/> at <see cref="Index"/> of its <c>Controls</c>
///  (0 is the front of the z-order), keeping them where they are on screen; one transaction.
/// </summary>
public sealed record ComponentMoveParams(int DocumentId, IReadOnlyList<string> ComponentIds, string ParentId, int Index);

/// <summary>
///  <c>component/setDesignFlags</c> (protocol version 25): the outline's eye and padlock. Hides or shows controls on the
///  design surface (<see cref="IsHidden"/>) and locks or unlocks them (<see cref="IsLocked"/>, their design-time
///  <c>Locked</c>); an absent flag is left as it is. Both are kept in the form's .resx (<c>button1.Hidden</c>,
///  <c>button1.Locked</c>), as Visual Studio keeps Locked, and change nothing at run time; one undo step.
/// </summary>
public sealed record ComponentSetDesignFlagsParams(int DocumentId, IReadOnlyList<string> ComponentIds)
{
    public bool? IsHidden { get; init; }

    public bool? IsLocked { get; init; }
}

/// <summary><c>outline/changed</c> (server notification): the tree changed; the client asks for it again.</summary>
public sealed record OutlineChangedParams(int DocumentId);
