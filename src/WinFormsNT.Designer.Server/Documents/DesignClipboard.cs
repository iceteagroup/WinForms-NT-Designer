// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

namespace WinFormsNT.Designer.Server.Documents;

/// <summary>
///  The designer's clipboard, one per server (copy in one form, paste in another): the copied components as the code
///  that creates them. Not the system clipboard: the server has none, and the client's is a browser's.
/// </summary>
public sealed class DesignClipboard
{
    private IReadOnlyList<ClipboardComponent> _items = [];
    private string? _source;

    /// <summary>The copied components.</summary>
    public IReadOnlyList<ClipboardComponent> Items
    {
        get
        {
            lock (this)
            {
                return _items;
            }
        }
    }

    /// <summary>The copied components and the path of the document they were copied from (pasting there keeps their places).</summary>
    public (IReadOnlyList<ClipboardComponent> Items, string? Source) Content
    {
        get
        {
            lock (this)
            {
                return (_items, _source);
            }
        }
    }

    /// <summary>Replaces the content with components copied from the document at <paramref name="source"/>.</summary>
    public void Set(IReadOnlyList<ClipboardComponent> items, string? source)
    {
        lock (this)
        {
            _items = items;
            _source = source;
        }
    }
}

/// <summary>
///  A copied component: its type, constructor arguments and the code of its properties and other statements as they
///  are in the file, its parent among the copied ones (null: a top-level copy; <c>name.Panel1</c>: a part of a copied
///  one, as a split container's panel), in z-order from back to front.
/// </summary>
public sealed record ClipboardComponent(
    string Name,
    string TypeName,
    string? ConstructorArguments,
    bool IsControl,
    string? Parent,
    IReadOnlyList<(string Property, string Code)> Properties,
    IReadOnlyList<string> Statements)
{
    /// <summary>Whether the type implements ISupportInitialize (its BeginInit and EndInit are written when pasted).</summary>
    public bool SupportsInitialize { get; init; }

    /// <summary>Whether the copied component is a local of InitializeComponent (GenerateMember False): its copy is one too.</summary>
    public bool IsLocal { get; init; }

    /// <summary>Whether the component has a Name property of its own to write (a control, a strip item; not an image list or a timer).</summary>
    public bool HasName { get; init; } = true;

    /// <summary>
    ///  For a top-level copy of a control: the name of the parent it was copied from (the class name for the root), which
    ///  tells a paste into the same parent from one into another.
    /// </summary>
    public string? SourceParent { get; init; }

    /// <summary>A control's bounds in its parent when it was copied: the group's box is made of the top-level ones.</summary>
    public System.Drawing.Rectangle Bounds { get; init; }

    /// <summary>A control's tab index when it was copied: the pasted top-level controls are numbered in this order.</summary>
    public int TabIndex { get; init; }

    /// <summary>Whether the control was docked when it was copied: a paste gives it no place.</summary>
    public bool IsDocked { get; init; }

    /// <summary>
    ///  The component's type by its full name (<see cref="ClipboardComponent.TypeName"/> is the type as the source
    ///  file writes it, which another form's usings may not resolve): written by a paste into another form.
    /// </summary>
    public string? QualifiedTypeName { get; init; }

    /// <summary>
    ///  The values of the source form's .resx the copied code reads with <c>resources.GetObject</c> or
    ///  <c>GetString</c> (an image): a paste writes each under the copy's own key, in the target form's .resx.
    /// </summary>
    public IReadOnlyList<ClipboardResource> Resources { get; init; } = [];

    /// <summary>
    ///  The locals of InitializeComponent that are values the copied code names (a list view's groups, the items of a
    ///  list of plain objects, a cell style): a paste declares each again, under a name of its own.
    /// </summary>
    public IReadOnlyList<ClipboardLocal> Locals { get; init; } = [];
}

/// <summary>
///  A value local copied with the component whose code names it: its declaration's type and the expression that
///  creates it, and its own statements (<c>listViewGroup1.Name = "...";</c>) as the file has them.
/// </summary>
public sealed record ClipboardLocal(string Name, string TypeName, string CreationCode, IReadOnlyList<string> Statements);

/// <summary>A value of a .resx as the file has it (<c>ResxData.GetRaw</c>): its key, the rest of its tag, its escaped value.</summary>
public sealed record ClipboardResource(string Key, string Attributes, string Value);
