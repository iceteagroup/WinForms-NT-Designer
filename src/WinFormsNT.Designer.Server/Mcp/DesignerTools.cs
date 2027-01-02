// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.ComponentModel;
using System.Drawing;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows.Forms;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using WinFormsNT.Designer.Protocol.JsonRpc;
using WinFormsNT.Designer.Protocol.Messages;
using WinFormsNT.Designer.Serialization;
using WinFormsNT.Designer.Server.Documents;

namespace WinFormsNT.Designer.Server.Mcp;

/// <summary>
///  The MCP tools of the designer. They follow the NT designers' shared tool contract (the wpf-nt and maui-nt
///  designers serve the same tools, arguments and results under their own prefix), so one agent instruction works for
///  all three: <c>document</c> is optional and means the designer the user is working in at the time of the call;
///  elements are named by <c>element</c>/<c>elements</c>; every write is one undo step, applied whole or not at all.
///  Reads describe the open forms; writes are the designer's own edits, never source text or pixels.
/// </summary>
[McpServerToolType]
public sealed partial class DesignerTools(McpDesigner designer)
{
    /// <summary>The designer's name in results (<c>get_context</c>), as the other NT designers give theirs.</summary>
    public const string DesignerName = "winforms";

    /// <summary>What the server tells the model about its tools (the MCP initialize result's instructions).</summary>
    public const string Instructions =
        "These tools are the WinForms designer: they see and change the forms the user has open in it. "
        + "Rule: change a form (add, remove, move, resize, rename controls, set properties, wire events) with these tools, never with your file editing tools on its .Designer.cs, .Designer.xaml or .resx, not even for a one-line change: "
        + "the designer writes InitializeComponent (or the XAML) itself, as Visual Studio does, and the IDE shows its changes; an edit to that file by hand races the designer's and is overwritten on its next save. "
        + "Read the designer code with winforms_get_source and the layout with winforms_get_outline. "
        + "Leave out document to act on the form the user is working in now: it follows the user when they switch to another form mid-conversation, and every result names the form it acted on. "
        + "When the user says this, these, here or the selected control, call winforms_get_context first: it gives the active form and the selection. "
        + "To work on a form that is not open, open it with winforms_open_document (not a file edit). "
        + "If other NT designers (wpf_, maui_) are connected too, the user is in the one whose get_context reports the latest activeAt. "
        + "Build or change a layout with winforms_apply: a list of operations in one call and one undo step, with $refs to the controls it adds (set_tab_order sets the tab order). "
        + "A form's design is in code (InitializeComponent) or in XAML (Form1.Designer.xaml): design in winforms_get_context, winforms_list_documents and every result's at says which, code or xaml, and it can change while you work. Every tool but winforms_write_source works the same for both. "
        + "For design xaml, winforms_write_source writes the XAML as text instead, when markup is simpler (a whole new layout): the designer loads it and reports what is wrong with it. "
        + "winforms_convert_design moves a form's design from InitializeComponent to a nested, embedded Form1.Designer.xaml, or back; do it only when the user asks. "
        + "winforms_set_preview draws the forms with another theme without changing the source. "
        + "Every write is one undo step and is applied whole or not at all; winforms_invoke_command undo takes it back. "
        + "winforms_apply returns the problems winforms_check finds (overlaps, clipped text, controls outside their parent, designer errors): fix them, then look with winforms_render. Event handler bodies are written in the form's own .cs file. Nothing is saved until winforms_save.";

    private static readonly JsonSerializerOptions s_json = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = false,
    };

    /// <summary>What every tool says of its document.</summary>
    private const string DocumentHelp = "The document id (from winforms_list_documents); omit it for the form the user is working in now.";

    private const string ElementHelp = "The component's name (the form's own name for the form).";

    // ---- Context ----

    [McpServerTool(Name = "winforms_get_context", Title = "What the user is working on", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("What the user is working on now: the active form (the one the tools act on without a document), when the user last worked in it (activeAt), whether its design is in code or in XAML (design), and the selected controls with their type, bounds and text. Call it first when the user says this, these, here or the selected control.")]
    public async Task<string> GetContext()
    {
        IReadOnlyList<DesignDocument> documents = designer.Documents;
        if (designer.Active is not { } active)
        {
            return Json(new { designer = DesignerName, document = (object?)null, openDocuments = 0, hint = "No form is open in the WinForms designer." });
        }

        IReadOnlyList<string> selected = active.Selection;
        string? primary = active.PrimarySelection;
        object[] selection = active.File?.Design is null ? [] : await designer.ReadAsync(active.Id, (_, design) =>
            selected.Select(id => design.Find(id) is { } component ? Describe(design, component, id, id == primary) : null).OfType<object>().ToArray()).ConfigureAwait(false);
        return Json(new
        {
            designer = DesignerName,
            document = Document(active),
            selection,
            openDocuments = documents.Count,
        });
    }

    private static object Describe(LoadedDesign design, IComponent component, string name, bool primary) => component is Control control
        ? new
        {
            element = name,
            type = control.GetType().FullName,
            bounds = control == design.Root ? null : new { x = control.Left, y = control.Top, width = control.Width, height = control.Height },
            parent = control == design.Root || control.Parent is null ? null : DesignGeometry.Name(design, control.Parent),
            text = string.IsNullOrEmpty(control.Text) ? null : control.Text,
            primary = primary ? true : (bool?)null,
        }
        : new { element = name, type = component.GetType().FullName, bounds = (object?)null, parent = (string?)null, text = (string?)null, primary = primary ? true : (bool?)null };

    private object Document(DesignDocument d) => new
    {
        document = d.Id,
        active = d.Id == designer.Active?.Id ? true : (bool?)null,
        activeAt = designer.ActiveAt(d.Id),
        path = d.File!.DesignerPath,
        design = DesignIn(d.File),
        xamlPath = d.File.IsXaml ? d.File.XamlPath : null,
        root = d.File.Editor.Code.ClassName,
        rootType = d.File.Design?.RootType.FullName,
        unsaved = designer.Unsaved(d.File),
        readOnly = d.ReadOnlyReason,
    };

    /// <summary>Where a form's design is, for the results: <c>xaml</c> (Form1.Designer.xaml) or <c>code</c> (InitializeComponent).</summary>
    private static string DesignIn(DesignerFile file) => file.IsXaml ? "xaml" : "code";

    /// <summary>The document a write acted on, for its result: the agent sees when the user switched forms.</summary>
    private object Where(int doc)
    {
        DesignerFile? file = designer.Document(doc)?.File;
        return new { document = doc, root = file?.Editor.Code.ClassName, path = file?.DesignerPath, design = file is null ? null : DesignIn(file) };
    }

    [McpServerTool(Name = "winforms_open_document", Title = "Open a form in the designer", Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("Opens a form or user control in the designer and makes it the active document, so the other tools act on it (use it instead of editing a form's .Designer.cs): give its .cs (or .vb) file or its .Designer.cs, absolute or relative to the project. With a designer open in the IDE, the IDE opens it (the user sees it); a standalone server with no designer page opens it on its own (headless: the tools see and change it, render shows it, save writes it). An open form is just made active. Returns its document id and whether its design is in code or in XAML (design).")]
    public async Task<string> OpenDocument(
        [Description("The form's .cs, .vb or .Designer.cs file.")] string path,
        CancellationToken cancellationToken = default)
    {
        (DesignDocument d, string shownIn, bool alreadyOpen) = await designer.OpenAsync(path, cancellationToken).ConfigureAwait(false);
        return Json(new
        {
            document = d.Id,
            path = d.File!.DesignerPath,
            design = DesignIn(d.File),
            xamlPath = d.File.IsXaml ? d.File.XamlPath : null,
            root = d.File.Editor.Code.ClassName,
            rootType = d.File.Design?.RootType.FullName,
            shownIn,
            alreadyOpen = alreadyOpen ? true : (bool?)null,
            note = shownIn == "headless" ? "No IDE view shows this form: it is open in the designer server only. Save it with winforms_save; winforms_render shows it." : null,
            problems = d.File.Design is null ? new[] { "The form did not load; winforms_check says why." } : null,
        });
    }

    [McpServerTool(Name = "winforms_list_documents", Title = "List open forms", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("Lists the forms and user controls open in the WinForms designer: their document id, designer file, whether the design is in code or in XAML (design), root component, whether they have unsaved changes, their selection, and which one is active (the one the user is working in, which the other tools act on when they are given no document).")]
    public string ListDocuments() => Json(new
    {
        documents = designer.Documents.Select(d => new
        {
            document = d.Id,
            active = d.Id == designer.Active?.Id ? true : (bool?)null,
            activeAt = designer.ActiveAt(d.Id),
            path = d.File!.DesignerPath,
            design = DesignIn(d.File),
            xamlPath = d.File.IsXaml ? d.File.XamlPath : null,
            root = d.File.Editor.Code.ClassName,
            rootType = d.File.Design?.RootType.FullName,
            unsaved = designer.Unsaved(d.File),
            selection = d.Selection.Count > 0 ? d.Selection : null,
        }),
    });

    [McpServerTool(Name = "winforms_set_selection", Title = "Select controls", Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("Selects controls in the user's designer (the first is the primary selection), to show the user what you mean or what you changed. Not an edit: nothing is written and nothing is added to undo.")]
    public async Task<string> SetSelection([Description("The components to select; empty to clear the selection.")] string[] elements, [Description(DocumentHelp)] int? document = null)
    {
        int doc = designer.Resolve(document);
        await designer.RequestAsync(RpcMethods.SelectionSet, new SelectionSetParams(doc, elements, elements.FirstOrDefault()), doc, default).ConfigureAwait(false);
        return Json(new { selected = elements, at = Where(doc) });
    }

    // ---- Read ----

    [McpServerTool(Name = "winforms_get_outline", Title = "Get the component tree", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("The component tree of a form: each control's name, type, bounds in its parent's client area (x, y, width, height), Dock, Anchor, Visible and children (front of the z-order first), and the non-visual components of the tray.")]
    public async Task<string> GetOutline([Description(DocumentHelp)] int? document = null)
    {
        int doc = designer.Resolve(document);
        return await designer.ReadAsync(doc, (_, design) =>
        {
            object Node(Control control, string name)
            {
                List<object> children = [];
                void Collect(Control parent)
                {
                    foreach (Control child in parent.Controls)
                    {
                        if (DesignGeometry.Name(design, child) is { } childName)
                        {
                            children.Add(Node(child, childName));
                        }
                        else
                        {
                            Collect(child);
                        }
                    }
                }

                Collect(control);
                bool root = control == design.Root;
                return new
                {
                    name,
                    type = control.GetType().FullName,
                    bounds = root ? null : new { x = control.Left, y = control.Top, width = control.Width, height = control.Height },
                    clientSize = root ? new { width = control.ClientSize.Width, height = control.ClientSize.Height } : null,
                    dock = root || control.Dock == DockStyle.None ? null : control.Dock.ToString(),
                    anchor = root || control.Anchor == (AnchorStyles.Top | AnchorStyles.Left) ? null : control.Anchor.ToString(),
                    visible = McpDesigner.Value(control, "Visible") is false ? false : (bool?)null,
                    text = string.IsNullOrEmpty(control.Text) ? null : control.Text,
                    acceptsChildren = root || DesignGeometry.IsContainer(design, control) ? true : (bool?)null,
                    children = children.Count > 0 ? children : null,
                };
            }

            object root = design.Root is Control control
                ? Node(control, design.Code.ClassName)
                : new { name = design.Code.ClassName, type = design.RootType.FullName };
            object[] tray = [.. design.Container.Components.Cast<IComponent>()
                .Where(c => DesignGeometry.InTray(c) && c != design.Root && DesignGeometry.Name(design, c) is not null
                    && TypeDescriptor.GetAttributes(c)[typeof(DesignTimeVisibleAttribute)] is not DesignTimeVisibleAttribute { Visible: false })
                .Select(c => new { name = DesignGeometry.Name(design, c), type = c.GetType().FullName })];
            return Json(new { document = doc, root, tray });
        }).ConfigureAwait(false);
    }

    [McpServerTool(Name = "winforms_get_properties", Title = "Get properties", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("The properties of a component as the property grid shows them: name, type, value (the text winforms_set_properties takes), whether it is the default, read-only, the allowed values of enums and lists, and sub-properties (Font.Size). Extender properties are named like 'ToolTip@toolTip1'.")]
    public async Task<string> GetProperties(
        [Description(ElementHelp)] string element,
        [Description("Only properties whose name contains this text (case-insensitive); empty for all.")] string? filter = null,
        [Description("Only properties that differ from their default (the ones written in the designer file).")] bool changedOnly = false,
        [Description(DocumentHelp)] int? document = null)
    {
        int doc = designer.Resolve(document);
        PropertyListResult? result = await designer.RequestAsync<ComponentsRef, PropertyListResult>(RpcMethods.PropertyList, new ComponentsRef(doc, [element]), doc, default).ConfigureAwait(false);
        IEnumerable<PropertyItem> items = result?.Properties ?? [];
        if (!string.IsNullOrEmpty(filter))
        {
            items = items.Where(p => p.Name.Contains(filter, StringComparison.OrdinalIgnoreCase) || p.DisplayName.Contains(filter, StringComparison.OrdinalIgnoreCase));
        }

        if (changedOnly)
        {
            items = items.Where(p => !p.IsDefault);
        }

        return Json(new { element, properties = items.Select(Property) });
    }

    private static object Property(PropertyItem p) => new
    {
        name = p.Name,
        type = p.TypeName,
        value = p.ValueText,
        isDefault = p.IsDefault ? (bool?)null : false,
        readOnly = p.IsReadOnly ? true : (bool?)null,
        category = p.Category,
        allowedValues = p.StandardValues is { Count: > 0 and <= 64 } values ? values : null,
        flags = p.IsFlags ? true : (bool?)null,
        localizable = p.IsLocalizable ? true : (bool?)null,
        boundTo = p.BoundTo,
        providedBy = p.ProvidedBy,
        description = p.Description,
        properties = p.Children is { Count: > 0 } children ? children.Select(Property) : null,
    };

    [McpServerTool(Name = "winforms_list_events", Title = "List events", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("The events of a component: their names, the handler wired to each, and the form's methods that could handle it.")]
    public async Task<string> ListEvents([Description(ElementHelp)] string element, [Description(DocumentHelp)] int? document = null)
    {
        int doc = designer.Resolve(document);
        EventListResult? result = await designer.RequestAsync<ComponentRef, EventListResult>(RpcMethods.EventList, new ComponentRef(doc, element), doc, default).ConfigureAwait(false);
        return Json(new { element, events = (result?.Events ?? []).Select(e => new { name = e.Name, category = e.Category, handler = e.Handler, compatible = e.Compatible.Count > 0 ? e.Compatible : null }) });
    }

    [McpServerTool(Name = "winforms_render", Title = "Render the form", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("A picture of the form as the designer draws it (PNG). Use it to check a layout after changing it.")]
    public async Task<CallToolResult> Render([Description(DocumentHelp)] int? document = null)
    {
        int doc = designer.Resolve(document);
        byte[] png = await designer.RenderAsync(doc).ConfigureAwait(false);
        return new CallToolResult { Content = [ImageContentBlock.FromBytes(png, "image/png")] };
    }

    [McpServerTool(Name = "winforms_get_source", Title = "Get the designer code", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("The text of the file the form's design is in, as the designer has it now, unsaved changes included: C# or VB with InitializeComponent when the form's design is code, the XAML of Form1.Designer.xaml when it is xaml (design in winforms_get_context). Read it to check an edit, or before winforms_write_source replaces the whole XAML; change the form with the other winforms_ tools, not by editing this file.")]
    public async Task<string> GetSource([Description(DocumentHelp)] int? document = null)
    {
        int doc = designer.Resolve(document);
        DocumentSourceResult? result = await designer.RequestAsync<DocumentRef, DocumentSourceResult>(RpcMethods.DocumentSource, new DocumentRef(doc), doc, default).ConfigureAwait(false);
        if (designer.Document(doc)?.File?.IsXaml == true && result is not null)
        {
            designer.LastRead[doc] = result.Text;
        }

        return result?.Text ?? "";
    }

    [McpServerTool(Name = "winforms_write_source", Title = "Write the XAML", Destructive = true, OpenWorld = false)]
    [Description("Changes the XAML of a form whose design is in Form1.Designer.xaml, as text and as one undo step: edits replace text quoted exactly from the XAML now (each oldText found once), or text replaces the whole XAML read last with winforms_get_source. "
        + "The designer loads the result at once and returns the problems winforms_check finds, with their lines. XAML that is not well formed is written too: the form still shows the last XAML that loaded (not-loaded) and takes no other edit until you fix the text with another call. "
        + "WFD4008 is markup the designer cannot read (an unknown element, property or event, a value that does not convert, a name used twice): it is kept as written but not shown, and the app usually fails to open the form with it, so fix it. "
        + "The fields of the components the XAML names are declared and removed in the designer file for you (fieldsAdded, fieldsRemoved); handlers are not written (handler-missing): write them in the form's .cs file. "
        + "A form whose design is in code (InitializeComponent) has no XAML and is refused: use winforms_apply. Prefer winforms_apply for edits of single controls.")]
    public async Task<string> WriteSource(
        [Description("Replacements: [{\"oldText\": \"Text=\\\"OK\\\"\", \"newText\": \"Text=\\\"Save\\\"\"}], applied in order.")] JsonElement[]? edits = null,
        [Description("The whole new XAML (instead of edits); read the XAML with winforms_get_source first.")] string? text = null,
        [Description(DocumentHelp)] int? document = null,
        CancellationToken cancellationToken = default)
    {
        int doc = designer.Resolve(document);
        DesignerFile file = designer.Document(doc)?.File ?? throw new McpDesignerException($"Document {doc} is not open in a designer. winforms_list_documents lists the open ones.");
        if (!file.IsXaml)
        {
            throw new McpDesignerException($"The design of {file.Editor.Code.ClassName} is in code (InitializeComponent in {Path.GetFileName(file.DesignerPath)}), so it has no XAML to write. Change it with winforms_apply; or, if the user wants the design in XAML, move it there first with winforms_convert_design (to: xaml). Nothing was changed.");
        }

        if (edits is null == text is null)
        {
            throw new McpDesignerException("Give either text (the whole XAML) or edits ([{\"oldText\": ..., \"newText\": ...}]). Nothing was changed.");
        }

        string written = "";
        DesignerFile.XamlFields fields = await designer.WriteXamlAsync(doc, current =>
        {
            written = text is not null ? Replaced(current, text, designer.LastRead.GetValueOrDefault(doc)) : Edited(current, edits!);
            return written;
        }, cancellationToken).ConfigureAwait(false);
        if (text is not null)
        {
            // The agent knows this text: it wrote all of it.
            designer.LastRead[doc] = written;
        }

        return Json(new
        {
            written = true,
            path = file.XamlPath,
            length = written.Length,
            fieldsAdded = fields.Added.Count > 0 ? fields.Added : null,
            fieldsRemoved = fields.Removed.Count > 0 ? fields.Removed : null,
            problems = await ProblemsAsync(doc).ConfigureAwait(false),
            at = Where(doc),
        });
    }

    /// <summary>The whole new XAML, when the agent has read the one it replaces.</summary>
    private static string Replaced(string current, string text, string? lastRead)
        => current.Length > 0 && lastRead is null ? throw new McpDesignerException("Read the XAML with winforms_get_source before replacing it. Nothing was changed.")
            : current.Length > 0 && lastRead != current ? throw new McpDesignerException("The XAML changed since you read it: read it again with winforms_get_source and redo the change, or send edits. Nothing was changed.")
            : LineEndings(text, current);

    /// <summary>The XAML with text the agent quotes replaced: each must be found exactly once.</summary>
    private static string Edited(string current, JsonElement[] edits)
    {
        int i = 0;
        foreach (JsonElement edit in edits)
        {
            i++;
            string? Text(string name) => edit.ValueKind == JsonValueKind.Object && edit.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
            string? newText = Text("newText");
            if (Text("oldText") is not { Length: > 0 } oldText || newText is null)
            {
                throw new McpDesignerException($"Edit {i}: give oldText (text of the XAML now) and newText. Nothing was changed.");
            }

            oldText = LineEndings(oldText, current);
            int at = current.IndexOf(oldText, StringComparison.Ordinal);
            if (at < 0 || current.IndexOf(oldText, at + 1, StringComparison.Ordinal) >= 0)
            {
                throw new McpDesignerException($"Edit {i}: oldText is {(at < 0 ? "not in" : "more than once in")} the XAML now; quote it exactly, with enough around it to be unique (winforms_get_source). Nothing was changed.");
            }

            current = string.Concat(current.AsSpan(0, at), LineEndings(newText, current), current.AsSpan(at + oldText.Length));
        }

        return current;
    }

    /// <summary>An agent's text with the line endings of the file it goes into.</summary>
    private static string LineEndings(string text, string file)
        => file.Contains('\n', StringComparison.Ordinal) ? text.ReplaceLineEndings(file.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n") : text;

    [McpServerTool(Name = "winforms_convert_design", Title = "Convert the design to XAML or code", Destructive = false, OpenWorld = false)]
    [Description("Moves a form's design to Form1.Designer.xaml (to: xaml; nested under the form's file and embedded, loaded by InitializeComponent) or back into InitializeComponent (to: code), as one undo step. C# and VB, forms that inherit from another form included. Refused, with nothing changed, when the converted form would not load as the same form. codeLeft lists the statements XAML cannot say: they stay in InitializeComponent after the XAML is loaded, and still work. Only when the user asks for it.")]
    public async Task<string> ConvertDesign(
        [Description("xaml or code.")] string to,
        [Description(DocumentHelp)] int? document = null)
    {
        bool toXaml = string.Equals(to, "xaml", StringComparison.OrdinalIgnoreCase);
        if (!toXaml && !string.Equals(to, "code", StringComparison.OrdinalIgnoreCase))
        {
            throw new McpDesignerException($"Convert to xaml or code, not {to}.");
        }

        int doc = designer.Resolve(document);
        if (designer.Document(doc)?.File is { } current && current.IsXaml == toXaml)
        {
            return Json(new { converted = false, reason = $"The form's design is in {(toXaml ? "XAML" : "code")} already.", at = Where(doc) });
        }

        await designer.RequestAsync(RpcMethods.CommandInvoke, new CommandInvokeParams(doc, toXaml ? DocumentHost.ConvertToXamlCommand : DocumentHost.ConvertToCodeCommand), doc, default).ConfigureAwait(false);
        DesignerFile? file = designer.Document(doc)?.File;
        return Json(new
        {
            converted = true,
            path = toXaml ? file?.XamlPath : file?.DesignerPath,
            codeLeft = toXaml && file is { ConvertedLeftOver.Count: > 0 } ? file.ConvertedLeftOver.Select(l => new { statement = l.Statement, reason = l.Reason }) : null,
            at = Where(doc),
        });
    }

    [McpServerTool(Name = "winforms_list_toolbox", Title = "List the toolbox", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("The controls and components that can be added to the form (winforms_add_component): id, name, full type name and category.")]
    public async Task<string> ListToolbox([Description("Only items whose name contains this text; empty for all.")] string? filter = null, [Description(DocumentHelp)] int? document = null)
    {
        int doc = designer.Resolve(document);
        ToolboxListResult? result = await designer.RequestAsync<DocumentRef, ToolboxListResult>(RpcMethods.ToolboxList, new DocumentRef(doc), doc, default).ConfigureAwait(false);
        return Json(new
        {
            items = (result?.Categories ?? []).SelectMany(c => c.Items.Select(i => (Category: c.Name, Item: i)))
                .Where(e => string.IsNullOrEmpty(filter) || e.Item.DisplayName.Contains(filter, StringComparison.OrdinalIgnoreCase) || (e.Item.FullName ?? e.Item.Id).Contains(filter, StringComparison.OrdinalIgnoreCase))
                .Select(e => new { id = e.Item.Id, name = e.Item.DisplayName, type = e.Item.FullName, category = e.Category }),
        });
    }

    [McpServerTool(Name = "winforms_list_commands", Title = "List designer commands", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("The commands winforms_invoke_command runs: the designer's own (undo, redo, alignment, same size, spacing, centering, z-order, lock) and the smart-tag actions of a component (DataGridView's Add Column, TableLayoutPanel's Add Row...).")]
    public async Task<string> ListCommands(
        [Description("The component whose smart-tag actions to list; omit for the primary selection's.")] string? element = null,
        [Description(DocumentHelp)] int? document = null)
    {
        int doc = designer.Resolve(document);
        CommandListResult? list = await designer.RequestAsync<DocumentRef, CommandListResult>(RpcMethods.CommandList, new DocumentRef(doc), doc, default).ConfigureAwait(false);
        string? target = string.IsNullOrEmpty(element) ? designer.Document(doc)?.PrimarySelection : element;
        ActionItem[] actions = target is null ? [] : await ActionsAsync(doc, target).ConfigureAwait(false);
        return Json(new
        {
            commands = (list?.Commands ?? []).Select(c => new { id = c.Id, label = c.Label.Replace("&", "", StringComparison.Ordinal), group = c.Group }),
            actions = actions.Length == 0 ? null : new { element = target, items = actions.Select(a => new { id = a.Id, name = a.DisplayName, kind = a.Kind == ActionItemKind.Property ? "property" : "method", value = a.Property?.ValueText }) },
        });
    }

    private async Task<ActionItem[]> ActionsAsync(int doc, string element)
    {
        ActionListResult? actions = await designer.RequestAsync<ComponentRef, ActionListResult>(RpcMethods.ActionList, new ComponentRef(doc, element), doc, default).ConfigureAwait(false);
        return [.. (actions?.Items ?? []).Where(a => a.Kind is ActionItemKind.Method or ActionItemKind.Property)];
    }

    // ---- Write ----

    [McpServerTool(Name = "winforms_add_component", Title = "Add a control", Destructive = false, OpenWorld = false)]
    [Description("Adds a control or component from the toolbox (one undo step). The designer names it (button1, ...); rename it with winforms_set_properties Name. Returns the new name.")]
    public async Task<string> AddComponent(
        [Description("The toolbox item: its id, full type name (System.Windows.Forms.Button) or name (Button).")] string type,
        [Description("The container to add it to (a Panel, GroupBox, TabPage...); empty for the form.")] string? parent = null,
        [Description("x in the parent's client area; default 0.")] int? x = null,
        [Description("y in the parent's client area; default 0.")] int? y = null,
        [Description("Width; the control's default size when omitted.")] int? width = null,
        [Description("Height; the control's default size when omitted.")] int? height = null,
        [Description(DocumentHelp)] int? document = null)
    {
        int doc = designer.Resolve(document);
        ToolboxListResult? toolbox = await designer.RequestAsync<DocumentRef, ToolboxListResult>(RpcMethods.ToolboxList, new DocumentRef(doc), doc, default).ConfigureAwait(false);
        ToolboxItem[] items = [.. (toolbox?.Categories ?? []).SelectMany(c => c.Items)];
        ToolboxItem item = items.FirstOrDefault(i => i.Id == type || i.FullName == type)
            ?? items.FirstOrDefault(i => string.Equals(i.DisplayName, type, StringComparison.OrdinalIgnoreCase) || string.Equals(i.FullName?.Split('.')[^1], type, StringComparison.OrdinalIgnoreCase))
            ?? throw new McpDesignerException($"No toolbox item {type}. winforms_list_toolbox lists them.");

        // The request takes surface coordinates: the parent's client area's origin on the surface, plus x and y.
        (Point origin, string parentName) = await designer.ReadAsync(doc, (document, design) =>
        {
            Control container = parent is null or "" ? (Control)design.Root : design.Find(parent) as Control ?? throw new McpDesignerException($"No control {parent}.");
            return (DesignSnapLines.ClientBounds(container, document.Form).Location, parent is null or "" ? design.Code.ClassName : parent);
        }).ConfigureAwait(false);
        DesignRect bounds = new(origin.X + (x ?? 0), origin.Y + (y ?? 0), width ?? 0, height ?? 0);
        ComponentAddResult? result = await designer.RequestAsync<ComponentAddParams, ComponentAddResult>(RpcMethods.ComponentAdd, new ComponentAddParams(doc, item.Id, bounds, parent is "" ? null : parent), doc, default).ConfigureAwait(false);
        return Json(new { element = result?.ComponentId, type = item.FullName ?? item.Id, parent = parentName, at = Where(doc) });
    }

    [McpServerTool(Name = "winforms_set_properties", Title = "Set properties", Destructive = false, OpenWorld = false)]
    [Description("Sets properties of a component through the designer (validated, serialized as Visual Studio does, Localizable forms included), all as one undo step: when one value is refused nothing is changed. Values are the property grid's text: \"Hello\", \"10, 20\" (Point, Size), \"Segoe UI, 9pt, style=Bold\", \"Top, Left\" (flags), \"Fill\", \"True\", \"Red\" or \"#3366CC\"; sub-properties by path (\"Font.Size\": \"12\"); null resets a property to its default. Location and Size move and resize. Returns the values the designer now shows.")]
    public async Task<string> SetProperties(
        [Description(ElementHelp)] string element,
        [Description("Property names and their values as text, e.g. {\"Text\": \"OK\", \"Location\": \"12, 40\"}; null resets one.")] Dictionary<string, string?> values,
        [Description(DocumentHelp)] int? document = null)
    {
        int doc = designer.Resolve(document);
        if (values.Count == 0)
        {
            throw new McpDesignerException("No properties to set.");
        }

        string id = await designer.BatchAsync(doc, $"Set {string.Join(", ", values.Keys)} of {element}", async () =>
        {
            string current = element;
            foreach ((string name, string? value) in values)
            {
                try
                {
                    if (value is null)
                    {
                        await designer.RequestAsync(RpcMethods.PropertyReset, new PropertyResetParams(doc, [current], name), doc, default).ConfigureAwait(false);
                    }
                    else
                    {
                        await designer.RequestAsync(RpcMethods.PropertySet, new PropertySetParams(doc, [current], name, JsonSerializer.SerializeToElement(value)), doc, default).ConfigureAwait(false);
                    }
                }
                catch (McpDesignerException ex)
                {
                    throw new McpDesignerException($"{name}: {ex.Message} Nothing was changed.");
                }

                // A new name names the component for the next properties.
                if (name == "Name" && value is not null)
                {
                    current = value;
                }
            }

            return current;
        }).ConfigureAwait(false);

        return Json(new { element = id, values = await ShownAsync(doc, id, values.Keys).ConfigureAwait(false), at = Where(doc) });
    }

    /// <summary>The values the grid shows now for some properties of a component (after the designer's conversion).</summary>
    private async Task<Dictionary<string, string>> ShownAsync(int doc, string element, IEnumerable<string> names)
    {
        PropertyListResult? result = await designer.RequestAsync<ComponentsRef, PropertyListResult>(RpcMethods.PropertyList, new ComponentsRef(doc, [element]), doc, default).ConfigureAwait(false);
        Dictionary<string, string> shown = [];
        List<string> unlisted = [];
        foreach (string name in names)
        {
            if (Find(result?.Properties ?? [], name)?.ValueText is { } text)
            {
                shown[name] = text;
            }
            else
            {
                unlisted.Add(name);
            }
        }

        // A property the grid does not list (a form's ClientSize): its value as its converter writes it.
        if (unlisted.Count > 0)
        {
            Dictionary<string, string> read = await designer.ReadAsync(doc, (_, design) =>
            {
                Dictionary<string, string> values = [];
                if (design.Find(element) is { } component)
                {
                    PropertyDescriptorCollection properties = TypeDescriptor.GetProperties(component);
                    foreach (string name in unlisted)
                    {
                        if (properties[name] is { } property)
                        {
                            try
                            {
                                values[name] = property.Converter.ConvertToInvariantString(property.GetValue(component)) ?? "";
                            }
                            catch (Exception ex) when (ex is not OutOfMemoryException)
                            {
                            }
                        }
                    }
                }

                return values;
            }).ConfigureAwait(false);
            foreach (string name in unlisted)
            {
                shown[name] = read.GetValueOrDefault(name, "");
            }
        }

        return shown;
    }

    private static PropertyItem? Find(IEnumerable<PropertyItem> items, string path)
    {
        foreach (PropertyItem item in items)
        {
            if (item.Name == path)
            {
                return item;
            }

            if (item.Children is { } children && path.StartsWith(item.Name + ".", StringComparison.Ordinal) && Find(children, path) is { } child)
            {
                return child;
            }
        }

        return null;
    }

    [McpServerTool(Name = "winforms_move", Title = "Move controls", Destructive = false, OpenWorld = false)]
    [Description("Moves controls into another container, or changes their z-order in their own (one undo step); they keep their place on screen. To move a control within its parent, set its Location with winforms_set_properties.")]
    public async Task<string> Move(
        [Description("The controls to move.")] string[] elements,
        [Description("The container (the form's own name for the form).")] string parent,
        [Description("The position in the container's Controls: 0 is the front of the z-order.")] int index = 0,
        [Description(DocumentHelp)] int? document = null)
    {
        int doc = designer.Resolve(document);
        await designer.RequestAsync(RpcMethods.ComponentMove, new ComponentMoveParams(doc, elements, parent, index), doc, default).ConfigureAwait(false);
        return Json(new { moved = elements, parent, index, at = Where(doc) });
    }

    [McpServerTool(Name = "winforms_resize", Title = "Resize a control", Destructive = false, OpenWorld = false)]
    [Description("Sets a control's width and/or height in pixels (its Size; one undo step). A side not given keeps its size. Returns the size the designer now shows.")]
    public async Task<string> Resize(
        [Description(ElementHelp)] string element,
        [Description("The width in pixels (optional).")] int? width = null,
        [Description("The height in pixels (optional).")] int? height = null,
        [Description(DocumentHelp)] int? document = null)
    {
        int doc = designer.Resolve(document);
        if (width is null && height is null)
        {
            throw new McpDesignerException("Give width and/or height.");
        }

        if (width < 0 || height < 0)
        {
            throw new McpDesignerException("A size cannot be negative.");
        }

        Size size = await designer.ReadAsync(doc, (_, design) => design.Find(element) is Control control ? control.Size : throw new McpDesignerException($"No control {element}.")).ConfigureAwait(false);
        Size wanted = new(width ?? size.Width, height ?? size.Height);
        string value = $"{wanted.Width}, {wanted.Height}";
        await designer.RequestAsync(RpcMethods.PropertySet, new PropertySetParams(doc, [element], "Size", JsonSerializer.SerializeToElement(value)), doc, default).ConfigureAwait(false);

        // A control that sizes itself (AutoSize, a docked edge) keeps its own size: said, not passed off as done.
        (Size now, bool autoSize, DockStyle dock) = await designer.ReadAsync(doc, (_, design) => design.Find(element) is Control control ? (control.Size, control.AutoSize, control.Dock) : (Size.Empty, false, DockStyle.None)).ConfigureAwait(false);
        string? note = now == wanted ? null
            : autoSize ? $"{element} was not resized: AutoSize is on, so its size follows its content. Set AutoSize to false first to give it a size."
            : dock != DockStyle.None ? $"{element} is {now.Width} x {now.Height}, not {wanted.Width} x {wanted.Height}: Dock {dock} decides part of its size."
            : $"{element} is {now.Width} x {now.Height}, not {wanted.Width} x {wanted.Height}: the control or its parent limits its size.";
        return Json(new { element, values = await ShownAsync(doc, element, ["Size"]).ConfigureAwait(false), note, at = Where(doc) });
    }

    [McpServerTool(Name = "winforms_delete", Title = "Delete components", Destructive = true, OpenWorld = false)]
    [Description("Deletes components with their children (one undo step; winforms_invoke_command undo restores them).")]
    public async Task<string> Delete([Description("The components to delete.")] string[] elements, [Description(DocumentHelp)] int? document = null)
    {
        int doc = designer.Resolve(document);
        await designer.RequestAsync(RpcMethods.ComponentDelete, new ComponentsRef(doc, elements), doc, default).ConfigureAwait(false);
        return Json(new { deleted = elements, at = Where(doc) });
    }

    [McpServerTool(Name = "winforms_set_event", Title = "Wire an event", Destructive = false, OpenWorld = false)]
    [Description("Wires a handler to a component's event (one undo step). A new method is created in the form's code file as an empty stub; write its body there afterwards. Returns the method and where it is.")]
    public async Task<string> SetEvent(
        [Description(ElementHelp)] string element,
        [Description("The event (Click, TextChanged...); empty for the component's default event.")] string? @event = null,
        [Description("The method; empty for the default name (okButton_Click).")] string? handler = null,
        [Description(DocumentHelp)] int? document = null)
    {
        int doc = designer.Resolve(document);
        EventSetResult? result = await designer.RequestAsync<EventSetParams, EventSetResult>(RpcMethods.EventSet, new EventSetParams(doc, element, @event ?? "", handler ?? ""), doc, default).ConfigureAwait(false);
        return Json(new { element, @event, handler = result?.Handler, path = result?.Path, line = result?.Line, at = Where(doc) });
    }

    [McpServerTool(Name = "winforms_invoke_command", Title = "Run a designer command", Destructive = false, OpenWorld = false)]
    [Description("Runs a designer command (one undo step): undo, redo, alignment (Align Lefts...), same size, spacing, centering, Bring to Front, Send to Back, Lock Controls, or a smart-tag action of a component (Add Column, Dock in Parent Container...). winforms_list_commands lists them.")]
    public async Task<string> InvokeCommand(
        [Description("The command's id or label (\"format.alignLeft\", \"Align Lefts\", \"undo\"), or a smart-tag action's id or name.")] string command,
        [Description("The components it acts on, the first one the reference (alignment) or the one whose action runs; empty to keep the current selection.")] string[]? elements = null,
        [Description("For a smart-tag property (Dock, Multiline...): the value to set, as text.")] string? value = null,
        [Description(DocumentHelp)] int? document = null)
    {
        int doc = designer.Resolve(document);
        CommandListResult? list = await designer.RequestAsync<DocumentRef, CommandListResult>(RpcMethods.CommandList, new DocumentRef(doc), doc, default).ConfigureAwait(false);
        CommandInfo[] commands = [.. list?.Commands ?? []];
        CommandInfo? info = commands.FirstOrDefault(c => string.Equals(c.Id, command, StringComparison.OrdinalIgnoreCase))
            ?? commands.FirstOrDefault(c => string.Equals(c.Label.Replace("&", "", StringComparison.Ordinal), command, StringComparison.OrdinalIgnoreCase))
            ?? commands.FirstOrDefault(c => string.Equals(c.Id.Split('.')[^1], command, StringComparison.OrdinalIgnoreCase));
        if (info is not null)
        {
            if (elements is { Length: > 0 })
            {
                await designer.RequestAsync(RpcMethods.SelectionSet, new SelectionSetParams(doc, elements, elements[0]), doc, default).ConfigureAwait(false);
            }

            await designer.RequestAsync(RpcMethods.CommandInvoke, new CommandInvokeParams(doc, info.Id), doc, default).ConfigureAwait(false);
            return Json(new { invoked = info.Id, at = Where(doc) });
        }

        // A smart-tag action of the component named, or of the primary selection.
        string? target = elements is { Length: > 0 } ? elements[0] : designer.Document(doc)?.PrimarySelection;
        ActionItem[] actions = target is null ? [] : await ActionsAsync(doc, target).ConfigureAwait(false);
        ActionItem? action = actions.FirstOrDefault(a => string.Equals(a.Id, command, StringComparison.OrdinalIgnoreCase))
            ?? actions.FirstOrDefault(a => string.Equals(a.DisplayName.Replace("&", "", StringComparison.Ordinal), command, StringComparison.OrdinalIgnoreCase));
        if (action is null)
        {
            string available = string.Join(", ", commands.Select(c => $"{c.Id} ({c.Label.Replace("&", "", StringComparison.Ordinal)})"));
            string ofTarget = actions.Length == 0 ? "" : $" {target}'s smart-tag actions: {string.Join(", ", actions.Select(a => a.DisplayName))}.";
            throw new McpDesignerException($"No command {command}. The commands: {available}.{ofTarget} winforms_list_commands lists them.");
        }

        if (action.Kind == ActionItemKind.Property && value is null)
        {
            throw new McpDesignerException($"{action.DisplayName} is a smart-tag property: give its value.");
        }

        await designer.RequestAsync(RpcMethods.ActionInvoke, new ActionInvokeParams(doc, target!, action.Id) { Value = value is null ? null : JsonSerializer.SerializeToElement(value) }, doc, default).ConfigureAwait(false);
        return Json(new { invoked = action.DisplayName, element = target, at = Where(doc) });
    }

    [McpServerTool(Name = "winforms_save", Title = "Save the form", Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("Saves the form's files (designer file, code file, .resx). The other tools only change the open form; nothing reaches the disk until this.")]
    public async Task<string> Save([Description(DocumentHelp)] int? document = null)
    {
        int doc = designer.Resolve(document);
        await designer.RequestAsync(RpcMethods.DocumentSave, new DocumentRef(doc), doc, default).ConfigureAwait(false);
        if (designer.HostOwnsText && designer.Document(doc)?.File is { } file)
        {
            // The IDE saves its documents of the form: the result says what is on disk once it has.
            bool unsaved = true;
            for (int i = 0; i < 50 && (unsaved = designer.Unsaved(file)); i++)
            {
                await Task.Delay(100).ConfigureAwait(false);
            }

            return unsaved
                ? Json(new { saved = (string?)null, note = "The IDE was asked to save the form, but its files on disk still differ from the designer's text after 5 seconds (a save dialog, a read-only file, or the form's view is not open). winforms_list_documents shows when it is saved.", at = Where(doc) })
                : Json(new { saved = file.DesignerPath, at = Where(doc) });
        }

        return Json(new { saved = designer.Document(doc)?.File?.DesignerPath, at = Where(doc) });
    }

    private static string Json(object value) => JsonSerializer.Serialize(value, s_json);
}
