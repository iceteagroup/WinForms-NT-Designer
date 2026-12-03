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
///  The MCP tools of the designer. The names are shared with the wpf-nt designer. Reads
///  describe the open forms; writes are the designer's own edits (one undo step each), never source text or pixels.
/// </summary>
[McpServerToolType]
public sealed class DesignerTools(McpDesigner designer)
{
    /// <summary>What the server tells the model about its tools (the MCP initialize result's instructions).</summary>
    public const string Instructions =
        "These tools are the WinForms designer: they see and change the forms the user has open in it. "
        + "Change a form (add, remove, move, rename controls, set properties, wire events) with these tools, never by editing its .Designer.cs file: "
        + "the designer writes InitializeComponent itself, as Visual Studio does, and the IDE shows its changes; an edit to that file by hand races the designer's. "
        + "The tools act on the designer the user is working in when they are given no documentId; winforms_list_documents lists the open ones. "
        + "Check a layout with winforms_render or winforms_get_outline after changing it. Event handler bodies are written in the form's own .cs file.";

    private static readonly JsonSerializerOptions s_json = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = false,
    };

    /// <summary>What every tool says of its documentId.</summary>
    private const string DocumentHelp = "The document (from winforms_list_documents); omit it for the designer the user is working in (the active one).";

    // ---- Read ----

    [McpServerTool(Name = "winforms_list_documents", ReadOnly = true, Idempotent = true)]
    [Description("Lists the forms and user controls open in the WinForms designer: their documentId, designer file, root component, whether they have unsaved changes, and which one is active (the one the user is working in, which the other tools act on when they are given no documentId).")]
    public string ListDocuments()
    {
        int? active = designer.Active?.Id;
        return Json(designer.Documents.Select(d => new
        {
            documentId = d.Id,
            active = d.Id == active ? true : (bool?)null,
            path = d.File!.DesignerPath,
            root = d.File.Editor.Code.ClassName,
            rootType = d.File.Design?.RootType.FullName,
            dirty = d.File.IsDirty,
            selection = d.Selection,
        }));
    }

    [McpServerTool(Name = "winforms_get_outline", ReadOnly = true, Idempotent = true)]
    [Description("The component tree of a form: each control's name, type, bounds in its parent's client area (x, y, width, height), Dock, Anchor, Visible and children (front of the z-order first), and the non-visual components of the tray.")]
    public async Task<string> GetOutline([Description(DocumentHelp)] int? documentId = null)
    {
        int doc = designer.Resolve(documentId);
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
            return Json(new { root, tray });
        }).ConfigureAwait(false);
    }

    [McpServerTool(Name = "winforms_get_properties", ReadOnly = true, Idempotent = true)]
    [Description("The properties of a component as the property grid shows them: name, type, value (the text winforms_set_properties takes), whether it is the default, read-only, the allowed values of enums and lists, and sub-properties (Font.Size). Extender properties are named like 'ToolTip@toolTip1'.")]
    public async Task<string> GetProperties(
        [Description("The component's name (the form's own name for the form).")] string componentId,
        [Description("Only properties whose name contains this text (case-insensitive); empty for all.")] string? filter = null,
        [Description("Only properties that differ from their default (the ones written in the designer file).")] bool changedOnly = false,
        [Description(DocumentHelp)] int? documentId = null)
    {
        int doc = designer.Resolve(documentId);
        PropertyListResult? result = await designer.RequestAsync<ComponentsRef, PropertyListResult>(RpcMethods.PropertyList, new ComponentsRef(doc, [componentId]), doc, default).ConfigureAwait(false);
        IEnumerable<PropertyItem> items = result?.Properties ?? [];
        if (!string.IsNullOrEmpty(filter))
        {
            items = items.Where(p => p.Name.Contains(filter, StringComparison.OrdinalIgnoreCase) || p.DisplayName.Contains(filter, StringComparison.OrdinalIgnoreCase));
        }

        if (changedOnly)
        {
            items = items.Where(p => !p.IsDefault);
        }

        return Json(items.Select(Property));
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

    [McpServerTool(Name = "winforms_list_events", ReadOnly = true, Idempotent = true)]
    [Description("The events of a component: their names, the handler wired to each, and the form's methods that could handle it.")]
    public async Task<string> ListEvents([Description("The component's name.")] string componentId, [Description(DocumentHelp)] int? documentId = null)
    {
        int doc = designer.Resolve(documentId);
        EventListResult? result = await designer.RequestAsync<ComponentRef, EventListResult>(RpcMethods.EventList, new ComponentRef(doc, componentId), doc, default).ConfigureAwait(false);
        return Json((result?.Events ?? []).Select(e => new { name = e.Name, category = e.Category, handler = e.Handler, compatible = e.Compatible.Count > 0 ? e.Compatible : null }));
    }

    [McpServerTool(Name = "winforms_render", ReadOnly = true, Idempotent = true)]
    [Description("A picture of the form as the designer draws it (PNG). Use it to check a layout after changing it.")]
    public async Task<CallToolResult> Render([Description(DocumentHelp)] int? documentId = null)
    {
        int doc = designer.Resolve(documentId);
        byte[] png = await designer.RenderAsync(doc).ConfigureAwait(false);
        return new CallToolResult { Content = [ImageContentBlock.FromBytes(png, "image/png")] };
    }

    [McpServerTool(Name = "winforms_get_source", ReadOnly = true, Idempotent = true)]
    [Description("The designer file's text (InitializeComponent) as the designer has it now, unsaved changes included. Read it to check an edit; change the form with the other winforms_ tools, not by editing this file.")]
    public async Task<string> GetSource([Description(DocumentHelp)] int? documentId = null)
    {
        int doc = designer.Resolve(documentId);
        DocumentSourceResult? result = await designer.RequestAsync<DocumentRef, DocumentSourceResult>(RpcMethods.DocumentSource, new DocumentRef(doc), doc, default).ConfigureAwait(false);
        return result?.Text ?? "";
    }

    [McpServerTool(Name = "winforms_list_toolbox", ReadOnly = true, Idempotent = true)]
    [Description("The controls and components that can be added to the form (winforms_add_component): id, name, full type name and category.")]
    public async Task<string> ListToolbox([Description("Only items whose name contains this text; empty for all.")] string? filter = null, [Description(DocumentHelp)] int? documentId = null)
    {
        int doc = designer.Resolve(documentId);
        ToolboxListResult? result = await designer.RequestAsync<DocumentRef, ToolboxListResult>(RpcMethods.ToolboxList, new DocumentRef(doc), doc, default).ConfigureAwait(false);
        return Json((result?.Categories ?? []).SelectMany(c => c.Items.Select(i => (Category: c.Name, Item: i)))
            .Where(e => string.IsNullOrEmpty(filter) || e.Item.DisplayName.Contains(filter, StringComparison.OrdinalIgnoreCase) || (e.Item.FullName ?? e.Item.Id).Contains(filter, StringComparison.OrdinalIgnoreCase))
            .Select(e => new { id = e.Item.Id, name = e.Item.DisplayName, type = e.Item.FullName, category = e.Category }));
    }

    // ---- Write ----

    [McpServerTool(Name = "winforms_add_component", Destructive = false)]
    [Description("Adds a control or component from the toolbox (one undo step). The designer names it (button1, ...); rename it with winforms_set_properties Name. Returns the new name.")]
    public async Task<string> AddComponent(
        [Description("The toolbox item: its id, full type name (System.Windows.Forms.Button) or name (Button).")] string type,
        [Description("The container to add it to (a Panel, GroupBox, TabPage...); empty for the form.")] string? parentId = null,
        [Description("x in the parent's client area; default 0.")] int? x = null,
        [Description("y in the parent's client area; default 0.")] int? y = null,
        [Description("Width; the control's default size when omitted.")] int? width = null,
        [Description("Height; the control's default size when omitted.")] int? height = null,
        [Description(DocumentHelp)] int? documentId = null)
    {
        int doc = designer.Resolve(documentId);
        ToolboxListResult? toolbox = await designer.RequestAsync<DocumentRef, ToolboxListResult>(RpcMethods.ToolboxList, new DocumentRef(doc), doc, default).ConfigureAwait(false);
        ToolboxItem[] items = [.. (toolbox?.Categories ?? []).SelectMany(c => c.Items)];
        ToolboxItem item = items.FirstOrDefault(i => i.Id == type || i.FullName == type)
            ?? items.FirstOrDefault(i => string.Equals(i.DisplayName, type, StringComparison.OrdinalIgnoreCase) || string.Equals(i.FullName?.Split('.')[^1], type, StringComparison.OrdinalIgnoreCase))
            ?? throw new McpDesignerException($"No toolbox item {type}. winforms_list_toolbox lists them.");

        // The request takes surface coordinates: the parent's client area's origin on the surface, plus x and y.
        Point origin = await designer.ReadAsync(doc, (document, design) =>
        {
            Control parent = parentId is null or "" ? (Control)design.Root : design.Find(parentId) as Control ?? throw new McpDesignerException($"No control {parentId}.");
            return DesignSnapLines.ClientBounds(parent, document.Form).Location;
        }).ConfigureAwait(false);
        DesignRect bounds = new(origin.X + (x ?? 0), origin.Y + (y ?? 0), width ?? 0, height ?? 0);
        ComponentAddResult? result = await designer.RequestAsync<ComponentAddParams, ComponentAddResult>(RpcMethods.ComponentAdd, new ComponentAddParams(doc, item.Id, bounds, parentId is "" ? null : parentId), doc, default).ConfigureAwait(false);
        return Json(new { added = result?.ComponentId, type = item.FullName ?? item.Id });
    }

    [McpServerTool(Name = "winforms_set_properties", Destructive = false)]
    [Description("Sets properties of a component, each one undo step, through the designer (validated, serialized as Visual Studio does, Localizable forms included). Values are the property grid's text: \"Hello\", \"10, 20\" (Point, Size), \"Segoe UI, 9pt, style=Bold\", \"Top, Left\" (flags), \"Fill\", \"True\", \"Red\" or \"#3366CC\"; sub-properties by path (\"Font.Size\": \"12\"). Location and Size move and resize. Returns the values the designer now shows.")]
    public async Task<string> SetProperties(
        [Description("The component's name.")] string componentId,
        [Description("Property names and their values as text, e.g. {\"Text\": \"OK\", \"Location\": \"12, 40\"}.")] Dictionary<string, string> properties,
        [Description(DocumentHelp)] int? documentId = null)
    {
        int doc = designer.Resolve(documentId);
        if (properties.Count == 0)
        {
            throw new McpDesignerException("No properties to set.");
        }

        string id = componentId;
        foreach ((string name, string value) in properties)
        {
            try
            {
                await designer.RequestAsync(RpcMethods.PropertySet, new PropertySetParams(doc, [id], name, JsonSerializer.SerializeToElement(value)), doc, default).ConfigureAwait(false);
            }
            catch (McpDesignerException ex)
            {
                throw new McpDesignerException($"{name}: {ex.Message}");
            }

            // A new name names the component for the next properties.
            if (name == "Name")
            {
                id = value;
            }
        }

        PropertyListResult? result = await designer.RequestAsync<ComponentsRef, PropertyListResult>(RpcMethods.PropertyList, new ComponentsRef(doc, [id]), doc, default).ConfigureAwait(false);
        Dictionary<string, string> shown = [];
        foreach (string name in properties.Keys)
        {
            PropertyItem? item = Find(result?.Properties ?? [], name);
            shown[name] = item?.ValueText ?? "";
        }

        return Json(new { component = id, values = shown });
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

    [McpServerTool(Name = "winforms_reset_property", Destructive = false)]
    [Description("Resets a property to its default (the grid's Reset; one undo step): its line leaves the designer file.")]
    public async Task<string> ResetProperty([Description("The component's name.")] string componentId, [Description("The property.")] string name, [Description(DocumentHelp)] int? documentId = null)
    {
        int doc = designer.Resolve(documentId);
        await designer.RequestAsync(RpcMethods.PropertyReset, new PropertyResetParams(doc, [componentId], name), doc, default).ConfigureAwait(false);
        return Json(new { reset = name });
    }

    [McpServerTool(Name = "winforms_move", Destructive = false)]
    [Description("Moves controls into another container, or changes their z-order in their own (one undo step); they keep their place on screen. To move a control within its parent, set its Location.")]
    public async Task<string> Move(
        [Description("The controls to move.")] string[] componentIds,
        [Description("The container (the form's own name for the form).")] string parentId,
        [Description("The position in the container's Controls: 0 is the front of the z-order.")] int index = 0,
        [Description(DocumentHelp)] int? documentId = null)
    {
        int doc = designer.Resolve(documentId);
        await designer.RequestAsync(RpcMethods.ComponentMove, new ComponentMoveParams(doc, componentIds, parentId, index), doc, default).ConfigureAwait(false);
        return Json(new { moved = componentIds, parent = parentId, index });
    }

    [McpServerTool(Name = "winforms_delete", Destructive = true)]
    [Description("Deletes components with their children (one undo step; winforms_invoke_command Undo restores them).")]
    public async Task<string> Delete([Description("The components to delete.")] string[] componentIds, [Description(DocumentHelp)] int? documentId = null)
    {
        int doc = designer.Resolve(documentId);
        await designer.RequestAsync(RpcMethods.ComponentDelete, new ComponentsRef(doc, componentIds), doc, default).ConfigureAwait(false);
        return Json(new { deleted = componentIds });
    }

    [McpServerTool(Name = "winforms_set_event", Destructive = false)]
    [Description("Wires a handler to a component's event (one undo step). A new method is created in the form's code file as an empty stub; write its body there afterwards. Returns the method and where it is.")]
    public async Task<string> SetEvent(
        [Description("The component's name.")] string componentId,
        [Description("The event (Click, TextChanged...); empty for the component's default event.")] string? eventName = null,
        [Description("The method; empty for the default name (okButton_Click).")] string? handler = null,
        [Description(DocumentHelp)] int? documentId = null)
    {
        int doc = designer.Resolve(documentId);
        EventSetResult? result = await designer.RequestAsync<EventSetParams, EventSetResult>(RpcMethods.EventSet, new EventSetParams(doc, componentId, eventName ?? "", handler ?? ""), doc, default).ConfigureAwait(false);
        return Json(new { handler = result?.Handler, path = result?.Path, line = result?.Line });
    }

    [McpServerTool(Name = "winforms_invoke_command", Destructive = false)]
    [Description("Runs a designer command on components (selected first): alignment (Align Lefts...), same size, spacing, centering, Bring to Front, Send to Back, Lock Controls, Undo, Redo. Call with an unknown command to get the list.")]
    public async Task<string> InvokeCommand(
        [Description("The command's id or label (\"format.alignLeft\", \"Align Lefts\", \"Undo\").")] string command,
        [Description("The components it acts on, the first one the reference (alignment); empty to keep the current selection.")] string[]? componentIds = null,
        [Description(DocumentHelp)] int? documentId = null)
    {
        int doc = designer.Resolve(documentId);
        CommandListResult? list = await designer.RequestAsync<DocumentRef, CommandListResult>(RpcMethods.CommandList, new DocumentRef(doc), doc, default).ConfigureAwait(false);
        CommandInfo[] commands = [.. list?.Commands ?? []];
        CommandInfo info = commands.FirstOrDefault(c => string.Equals(c.Id, command, StringComparison.OrdinalIgnoreCase))
            ?? commands.FirstOrDefault(c => string.Equals(c.Label.Replace("&", "", StringComparison.Ordinal), command, StringComparison.OrdinalIgnoreCase))
            ?? throw new McpDesignerException($"No command {command}. The commands: {string.Join(", ", commands.Select(c => $"{c.Id} ({c.Label})"))}.");
        if (componentIds is { Length: > 0 })
        {
            await designer.RequestAsync(RpcMethods.SelectionSet, new SelectionSetParams(doc, componentIds, componentIds[0]), doc, default).ConfigureAwait(false);
        }

        await designer.RequestAsync(RpcMethods.CommandInvoke, new CommandInvokeParams(doc, info.Id), doc, default).ConfigureAwait(false);
        return Json(new { invoked = info.Id });
    }

    [McpServerTool(Name = "winforms_save", Destructive = false, Idempotent = true)]
    [Description("Saves the form's files (designer file, code file, .resx).")]
    public async Task<string> Save([Description(DocumentHelp)] int? documentId = null)
    {
        int doc = designer.Resolve(documentId);
        await designer.RequestAsync(RpcMethods.DocumentSave, new DocumentRef(doc), doc, default).ConfigureAwait(false);
        return Json(new { saved = designer.Document(doc)?.File?.DesignerPath });
    }

    private static string Json(object value) => JsonSerializer.Serialize(value, s_json);
}
