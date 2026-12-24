// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

namespace WinFormsNT.Designer.Protocol.Messages;

/// <summary><c>document/open</c>.</summary>
public sealed record DocumentOpenParams(string Path);

public sealed record DocumentOpenResult(int DocumentId, DesignRect RootBounds, IReadOnlyList<Diagnostic> Diagnostics)
{
    /// <summary>The root component's id, for documents that can be edited (forms opened from source).</summary>
    public string? RootComponentId { get; init; }

    /// <summary>Where the root's visible frame starts in its bounds (a form's invisible resize margin).</summary>
    public DesignPoint? FrameOrigin { get; init; }

    /// <summary>The culture the document is shown in (protocol version 19); absent means the default language.</summary>
    public string? Language { get; init; }

    /// <summary>
    ///  Why the document cannot be edited (protocol version 21: a class without InitializeComponent, shown as its
    ///  constructor builds it); absent means it is editable.
    /// </summary>
    public string? ReadOnlyReason { get; init; }
}

/// <summary>
///  <c>document/attach</c>: a second view of a document another session opened (a property grid, an outline or a toolbox
///  in its own tool window). The view gets the document's notifications and no frames; its requests act on the same
///  document, selection and undo history.
/// </summary>
public sealed record DocumentAttachResult(string Path, IReadOnlyList<string> Selection)
{
    /// <summary>The root component's id, for documents that can be edited.</summary>
    public string? RootComponentId { get; init; }

    public string? PrimarySelection { get; init; }

    /// <summary>The culture the document is shown in (protocol version 19); absent means the default language.</summary>
    public string? Language { get; init; }

    /// <summary>Why the document cannot be edited now (protocol version 19); absent means it is editable.</summary>
    public string? ReadOnlyReason { get; init; }

    /// <summary>
    ///  The document is an open editor's surface (protocol version 26): the view shows it from here on, in place of the
    ///  page that did (its frames, popups and input). The session that holds the editor takes it back the same way.
    /// </summary>
    public EditorShownParams? Editor { get; init; }
}

/// <summary>
///  <c>document/setReadOnly</c> (host request) and <c>document/readOnlyChanged</c> (server notification, to the
///  document's owner and its attached views), protocol version 19: the host holds a document read-only (a file under
///  source control, a debug session) or releases it. While it is read-only every edit answers
///  <see cref="JsonRpc.RpcErrorCodes.DocumentReadOnly"/>; <c>document/reload</c> is still taken.
///  <see cref="Reason"/> is shown to the user.
/// </summary>
public sealed record DocumentReadOnlyParams(int DocumentId, bool ReadOnly, string? Reason = null);

/// <summary>
///  <c>document/languageChanged</c> (server notification, protocol version 19): the document is now shown in
///  <see cref="Language"/> (a culture name; absent: the default language). <see cref="Languages"/> are the cultures
///  the form has a resource file for.
/// </summary>
public sealed record DocumentLanguageChangedParams(int DocumentId, IReadOnlyList<string> Languages)
{
    public string? Language { get; init; }
}

/// <summary><c>viewport/set</c>: the visible part of the surface. Scroll offsets are in design units; width and height
/// in CSS pixels of the client's canvas.</summary>
public sealed record ViewportSetParams(int DocumentId, double Zoom, double Dpr, double ScrollX, double ScrollY, double Width, double Height)
{
    /// <summary>
    ///  For an editor surface (protocol version 22): the part of the page that can show the editor and what it
    ///  opens over it, in the surface's design units from the surface's corner (so its x and y are negative when the
    ///  editor is not in the page's corner). The server places the editor's drop-downs and tooltips in it as on a
    ///  screen of that size: a list with no room below opens upwards. Absent: no limit.
    /// </summary>
    public DesignRect? VisibleArea { get; init; }

    /// <summary>
    ///  For a dialog that is all its page shows (protocol version 26): one its user may resize gets the page's size as
    ///  its client area, told with <c>surface/sizeChanged</c>.
    /// </summary>
    public bool? Fill { get; init; }
}

/// <summary>A replacement of the UTF-16 range [<see cref="Start"/>, <see cref="End"/>) of a file.</summary>
public sealed record TextEdit(int Start, int End, string NewText);

/// <summary><c>document/sourceChanged</c> (server notification).</summary>
public sealed record SourceChangedParams(int DocumentId, string Path, IReadOnlyList<TextEdit> Edits);

/// <summary>
///  <c>document/reload</c> (host request, protocol version 11): a file of the form has new text in the host (VS Code's
///  undo, typing in the code editor). The server takes it and reloads the design; its own undo history ends there.
/// </summary>
public sealed record DocumentReloadParams(int DocumentId, string Path, string Text);

/// <summary><c>document/source</c>: the file a form's design is in (Form1.Designer.cs, or Form1.Designer.xaml), as being
/// edited (the toolbar's View Code, standalone; a host opens the file in its own editor instead).</summary>
public sealed record DocumentSourceResult(string Path, string Text)
{
    /// <summary>The form's code-behind file (Form1.cs, Form1.vb), null for a file that is not a form's or a form kept in one file.</summary>
    public string? CodePath { get; init; }
}

/// <summary>
///  <c>project/readFile</c>: a text file of the open project (C#, .resx, the project file), by its path (absolute, or
///  relative to the project's folder), answered as a <see cref="DocumentSourceResult"/>. Files outside the project's
///  folder are refused.
/// </summary>
public sealed record ProjectFileParams(string Path);

/// <summary><c>document/dirtyChanged</c> (server notification).</summary>
public sealed record DirtyChangedParams(int DocumentId, bool IsDirty);

/// <summary><c>diagnostics/update</c> (server notification): replaces the document's diagnostics.</summary>
public sealed record DiagnosticsUpdateParams(int DocumentId, IReadOnlyList<Diagnostic> Diagnostics);

/// <summary><c>surface/sizeChanged</c> (server notification): the design surface's new extent in design units.</summary>
public sealed record SurfaceSizeChangedParams(int DocumentId, double Width, double Height)
{
    /// <summary>Where the root's visible frame starts in its bounds (it changes with the form's border style).</summary>
    public DesignPoint? FrameOrigin { get; init; }
}

/// <summary><c>frame/ack</c> (client notification): the frame with this sequence number was painted.</summary>
public sealed record FrameAckParams(int DocumentId, uint Seq);
