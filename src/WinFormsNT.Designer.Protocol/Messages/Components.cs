// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Text.Json;
using System.Text.Json.Serialization;

namespace WinFormsNT.Designer.Protocol.Messages;

/// <summary><c>component/add</c>: into <see cref="ParentId"/>, or the root when null.</summary>
public sealed record ComponentAddParams(int DocumentId, string ToolboxItemId, DesignRect Bounds, string? ParentId = null);

public sealed record ComponentAddResult(string ComponentId)
{
    /// <summary>
    ///  True when the new component's smart tag asks to be shown at once (protocol version 19; a designer's action
    ///  list with AutoShow). Absent means no.
    /// </summary>
    public bool? ShowActions { get; init; }
}

/// <summary><c>clipboard/paste</c>: into <see cref="ParentId"/>, or the root when null.</summary>
public sealed record ClipboardPasteParams(int DocumentId, string? ParentId = null);

public sealed record ClipboardPasteResult(IReadOnlyList<string> ComponentIds);

[JsonConverter(typeof(CamelCaseEnumConverter<PropertyEditorKind>))]
public enum PropertyEditorKind
{
    None,
    DropDown,
    Modal,
}

/// <summary>A property as shown in the property grid. <see cref="Value"/> is the JSON form when the type has one;
/// <see cref="ValueText"/> is always the text shown in the grid.</summary>
public sealed record PropertyItem(
    string Name,
    string DisplayName,
    string Category,
    string TypeName,
    string ValueText,
    bool IsReadOnly,
    bool IsDefault,
    PropertyEditorKind Editor)
{
    public string? Description { get; init; }

    /// <summary>
    ///  A picture of the value as its type editor paints it (a color's swatch, an image's thumbnail): a PNG
    ///  data URI, 20 x 14 device pixels at scale 1; null when the editor paints none.
    /// </summary>
    public string? PaintValue { get; init; }

    public JsonElement? Value { get; init; }

    public IReadOnlyList<string>? StandardValues { get; init; }

    /// <summary>For extender properties, the component that provides them ("ToolTip on toolTip1").</summary>
    public string? ProvidedBy { get; init; }

    /// <summary>The selected components have different values: the grid shows none (<see cref="ValueText"/> is empty).</summary>
    public bool IsMixed { get; init; }

    /// <summary>A flags enumeration: <see cref="StandardValues"/> are its single flags, combined with ", " in the text.</summary>
    public bool IsFlags { get; init; }

    /// <summary>
    ///  The sub-properties of an expandable property (Font, Size, Padding), named by path ("Font.Size"); set them with
    ///  <c>property/set</c> and the path.
    /// </summary>
    public IReadOnlyList<PropertyItem>? Children { get; init; }

    /// <summary>Whether the property is localizable (<c>[Localizable(true)]</c>): its value goes to the .resx of a Localizable form.</summary>
    public bool IsLocalizable { get; init; }

    /// <summary>The property's data binding, "customerBindingSource - Name", or null.</summary>
    public string? BoundTo { get; init; }

    /// <summary>
    ///  The editor the page draws itself in place of the type's own, set only when that is winforms-nt's stock
    ///  editor: <c>color</c> for <c>System.Drawing.Design.ColorEditor</c> (the designers' shared color picker),
    ///  <c>font</c> for <c>System.Drawing.Design.FontEditor</c> (the designers' shared font editor), <c>anchor</c>,
    ///  <c>dock</c> and <c>alignment</c> for <c>AnchorEditor</c>, <c>DockEditor</c> and <c>ContentAlignmentEditor</c>
    ///  (the page's layout drop-downs), and <c>padding</c> for a Padding property, which has no editor of its own
    ///  (the page's drop-down of its four sides). A vendor's editor is never replaced: null. The page sets the value as text with <c>property/set</c>.
    /// </summary>
    public string? WebEditor { get; init; }
}

public sealed record PropertyListResult(IReadOnlyList<PropertyItem> Properties)
{
    /// <summary>
    ///  The one component selected has Property Pages: its own editor of its properties, which the grid's
    ///  Property Pages button opens (<c>property/openEditor</c> with the name <c>(PropertyPages)</c>).
    /// </summary>
    public bool HasPropertyPages { get; init; }
}

/// <summary><c>property/set</c>: <see cref="Value"/> is the JSON form, or a string parsed by the type converter.</summary>
public sealed record PropertySetParams(int DocumentId, IReadOnlyList<string> ComponentIds, string Name, JsonElement Value);

/// <summary><c>property/reset</c>: back to the default value; the statement leaves the source.</summary>
public sealed record PropertyResetParams(int DocumentId, IReadOnlyList<string> ComponentIds, string Name);

/// <summary><c>property/openEditor</c>: opens the property's editor as a streamed surface.</summary>
public sealed record PropertyOpenEditorParams(int DocumentId, IReadOnlyList<string> ComponentIds, string Name)
{
    /// <summary>
    ///  Shown in the page that opened the document (the designer), not in the view that asks (a tool window too narrow
    ///  for a dialog): that page gets <c>editor/shown</c>.
    /// </summary>
    public bool InOwner { get; init; }

    /// <summary>
    ///  The width of the grid's value column (design units, as the editor's surface): a drop-down is made at least as
    ///  wide, as a property grid makes it, and winforms-nt's pickers stretch with it. Absent: the
    ///  drop-down keeps its own width.
    /// </summary>
    public int? DropDownWidth { get; init; }
}

/// <summary><c>designer/openDocument</c>: the IDE is asked to open the form's file in its designer (an agent's open_document).</summary>
public sealed record DesignerOpenDocumentParams(string Path);

/// <summary><c>editor/shown</c>: an editor a view opened with <c>InOwner</c> shows in this page.</summary>
public sealed record EditorShownParams(int DocumentId, int EditorDocumentId, DesignSize Size, string ComponentId, string Property)
{
    /// <summary>
    ///  A dialog's client area in its surface (protocol version 26): what a page shows of it that has a caption of its own.
    /// </summary>
    public DesignRect? Content { get; init; }

    /// <summary>The dialog's user may resize it: a page of its own can give it more room (<c>viewport/set</c>'s Fill).</summary>
    public bool? Resizable { get; init; }
}

/// <summary>
///  The editor surface's own document id: frames and input for the editor use it. <see cref="Native"/>: the
///  editor's dialog opened as a window of the operating system, not as a surface: the page shows nothing for it and
///  waits for <c>editor/closed</c> (<c>document/close</c> with the id still cancels it). <see cref="NativeHandle"/>: that
///  window's handle (an HWND on Windows), which the page passes to its IDE host so that the IDE owns the dialog and is
///  blocked while it is open, as under a modal dialog of its own; absent where the platform has none.
/// </summary>
public sealed record PropertyOpenEditorResult(int EditorDocumentId, DesignSize Size, bool Native = false, long? NativeHandle = null)
{
    /// <summary>A streamed dialog's client area, as <see cref="EditorShownParams.Content"/> (protocol version 26).</summary>
    public DesignRect? Content { get; init; }

    /// <summary>As <see cref="EditorShownParams.Resizable"/> (protocol version 26).</summary>
    public bool? Resizable { get; init; }
}

/// <summary>
///  <c>editor/closed</c> (server notification): an editor surface ended, with its value written to the source
///  (<see cref="Committed"/>) or cancelled; the editor document is closed.
/// </summary>
public sealed record EditorClosedParams(int DocumentId, int EditorDocumentId, bool Committed);

[JsonConverter(typeof(CamelCaseEnumConverter<ActionItemKind>))]
public enum ActionItemKind
{
    Header,
    Text,
    Method,
    Property,
}

/// <summary>A smart-tag entry.</summary>
public sealed record ActionItem(string Id, ActionItemKind Kind, string DisplayName, string Category)
{
    public string? Description { get; init; }

    /// <summary>For property items.</summary>
    public PropertyItem? Property { get; init; }
}

public sealed record ActionListResult(IReadOnlyList<ActionItem> Items)
{
    /// <summary>The panel's title, as Visual Studio's ("Button Tasks"; protocol version 23).</summary>
    public string? Title { get; init; }
}

/// <summary><c>action/invoke</c>: runs a method item, or sets a property item to <see cref="Value"/>.</summary>
public sealed record ActionInvokeParams(int DocumentId, string ComponentId, string ActionId)
{
    public JsonElement? Value { get; init; }
}

public sealed record ToolboxItem(string Id, string DisplayName)
{
    public string? Description { get; init; }

    /// <summary>The type's full name (the toolbox's "full names" view).</summary>
    public string? FullName { get; init; }

    /// <summary>The assembly and its version: "System.Windows.Forms 0.1.0-nt.20261117.8ea3fd0".</summary>
    public string? Assembly { get; init; }

    /// <summary>Where the type comes from: "WinForms-NT", "This project", "NuGet package X 1.2.0", "Project reference X".</summary>
    public string? Origin { get; init; }

    /// <summary>A <c>data:image/png;base64,…</c> URL.</summary>
    public string? Icon { get; init; }

    /// <summary>
    ///  The item is not available where the selection is (the [ToolboxItemFilter]s of the item and of the context, as in
    ///  Visual Studio): the toolbox shows it greyed, and it is not added or dragged (protocol version 24).
    /// </summary>
    public bool? Disabled { get; init; }
}

/// <summary>
///  <c>toolbox/list</c>: the toolbox of a document, for the selection <see cref="ComponentId"/> (protocol version 24):
///  the context the items' filters are matched against is the selected component if it takes children, else its nearest
///  ancestor that does, else the root. Without it, the root.
/// </summary>
public sealed record ToolboxListParams(int DocumentId)
{
    public string? ComponentId { get; init; }
}

public sealed record ToolboxCategory(string Name, IReadOnlyList<ToolboxItem> Items);

public sealed record ToolboxListResult(IReadOnlyList<ToolboxCategory> Categories);
