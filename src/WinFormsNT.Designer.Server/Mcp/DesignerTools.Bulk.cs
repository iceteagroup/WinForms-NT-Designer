// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using WinFormsNT.Designer.Protocol.JsonRpc;
using System.ComponentModel;
using System.Drawing;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows.Forms;
using ModelContextProtocol.Server;
using WinFormsNT.Designer.Protocol.Messages;
using WinFormsNT.Designer.Serialization;
using WinFormsNT.Designer.Server.Documents;

namespace WinFormsNT.Designer.Server.Mcp;

/// <summary>
///  The bulk write and the feedback: <c>apply</c> builds a whole layout in one call and one undo step, and
///  <c>check</c> (also part of every <c>apply</c> result) says what the designer and a layout lint find wrong.
/// </summary>
public sealed partial class DesignerTools
{
    private const string ApplyHelp =
        "Applies a list of operations to a form as ONE undo step, in order, all or nothing: the main way to build or change a layout, and the way to change what a form's .Designer.cs (InitializeComponent) holds, instead of editing that file. "
        + "Each operation is an object with \"op\": "
        + "add {type, parent?, x?, y?, width?, height?, ref?, values?} (values are set on the new control, \"Name\" renames it), "
        + "set {element, values} (null resets a property), "
        + "move {elements, parent, index?}, resize {element, width?, height?}, delete {elements}, "
        + "set_event {element, event?, handler?}, command {command, elements?, value?} (alignment, z-order, smart-tag actions; not undo or redo), "
        + "set_tab_order {elements} (the tab order: each control's TabIndex becomes its place among the listed controls of the same parent, from 0). "
        + "An add with \"ref\": \"ok\" lets later operations name the new control \"$ok\" (in element, elements and parent, and in values for a property that names another component, such as AcceptButton). "
        + "When one operation is refused nothing is changed, and the error names it. "
        + "Returns each operation's result and the problems winforms_check finds afterwards.";

    [McpServerTool(Name = "winforms_apply", Title = "Apply edits in one step", Destructive = true, OpenWorld = false)]
    [Description(ApplyHelp)]
    public async Task<string> Apply(
        [Description("The operations, in order, e.g. [{\"op\":\"add\",\"type\":\"Panel\",\"ref\":\"bar\",\"values\":{\"Dock\":\"Bottom\",\"Height\":\"40\"}}, {\"op\":\"add\",\"type\":\"Button\",\"parent\":\"$bar\",\"x\":8,\"y\":8,\"values\":{\"Name\":\"okButton\",\"Text\":\"OK\"}}].")] JsonElement[] operations,
        [Description(DocumentHelp)] int? document = null)
    {
        int doc = designer.Resolve(document);
        if (operations.Length == 0)
        {
            throw new McpDesignerException("No operations.");
        }

        Dictionary<string, string> refs = new(StringComparer.Ordinal);
        JsonArray results = [];
        await designer.BatchAsync(doc, $"Apply {operations.Length} edit(s)", async () =>
        {
            for (int i = 0; i < operations.Length; i++)
            {
                JsonElement op = operations[i];
                string kind = op.ValueKind == JsonValueKind.Object && op.TryGetProperty("op", out JsonElement o) && o.ValueKind == JsonValueKind.String ? o.GetString()! : "";
                try
                {
                    results.Add(await ApplyOneAsync(doc, kind, op, refs).ConfigureAwait(false));
                }
                catch (McpDesignerException ex)
                {
                    throw new McpDesignerException($"Operation {i + 1} ({(kind.Length > 0 ? kind : "no op")}): {ex.Message.Replace(" Nothing was changed.", "", StringComparison.Ordinal)} Nothing was changed.");
                }
            }

            return 0;
        }).ConfigureAwait(false);

        JsonObject result = new()
        {
            ["results"] = results,
            ["refs"] = refs.Count > 0 ? new JsonObject([.. refs.Select(r => new KeyValuePair<string, JsonNode?>(r.Key, r.Value))]) : null,
            ["problems"] = JsonSerializer.SerializeToNode(await ProblemsAsync(doc).ConfigureAwait(false), s_json),
            ["at"] = JsonSerializer.SerializeToNode(Where(doc), s_json),
        };
        return result.ToJsonString(s_json);
    }

    private async Task<JsonNode?> ApplyOneAsync(int doc, string kind, JsonElement op, Dictionary<string, string> refs)
    {
        string Ref(string name) => name.StartsWith('$') ? refs.TryGetValue(name[1..], out string? real) ? real : throw new McpDesignerException($"No earlier add has ref \"{name[1..]}\".") : name;
        string? Str(string name) => op.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        int? Int(string name) => op.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.Number ? v.GetInt32() : null;
        string Need(string name) => Str(name) ?? throw new McpDesignerException($"\"{name}\" is missing.");
        string[] Elements()
        {
            if (op.TryGetProperty("elements", out JsonElement v) && v.ValueKind == JsonValueKind.Array)
            {
                return [.. v.EnumerateArray().Select(e => Ref(e.GetString() ?? ""))];
            }

            return Str("element") is { } one ? [Ref(one)] : throw new McpDesignerException("\"elements\" is missing.");
        }

        Dictionary<string, string?>? Values()
        {
            if (!op.TryGetProperty("values", out JsonElement v) || v.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            Dictionary<string, string?> values = [];
            foreach (JsonProperty p in v.EnumerateObject())
            {
                values[p.Name] = p.Value.ValueKind switch
                {
                    JsonValueKind.Null => null,
                    JsonValueKind.String => p.Value.GetString(),
                    _ => p.Value.GetRawText(),
                };
            }

            return values;
        }

        // "$ref" as the value of a property that names another component (AcceptButton, ContextMenuStrip); any other
        // property keeps the text as it is ("$5" is a caption).
        async Task<Dictionary<string, string?>> ValuesOf(string element, Dictionary<string, string?> values)
        {
            string[] names = [.. values.Where(v => v.Value?.StartsWith('$') == true).Select(v => v.Key)];
            if (names.Length > 0)
            {
                foreach (string name in await designer.ReadAsync(doc, (_, design) => names.Where(n => DocumentHost.IsReference(design, element, n)).ToArray()).ConfigureAwait(false))
                {
                    values[name] = Ref(values[name]!);
                }
            }

            return values;
        }

        switch (kind)
        {
            case "add":
            {
                string? parent = Str("parent") is { } p ? Ref(p) : null;
                JsonNode added = JsonNode.Parse(await AddComponent(Need("type"), parent, Int("x"), Int("y"), Int("width"), Int("height"), doc).ConfigureAwait(false))!;
                string element = added["element"]!.GetValue<string>();
                if (Values() is { Count: > 0 } values)
                {
                    JsonNode set = JsonNode.Parse(await SetProperties(element, await ValuesOf(element, values).ConfigureAwait(false), doc).ConfigureAwait(false))!;
                    element = set["element"]!.GetValue<string>();
                    added["element"] = element;
                    added["values"] = set["values"]?.DeepClone();
                }

                if (Str("ref") is { Length: > 0 } name)
                {
                    refs[name] = element;
                }

                added.AsObject().Remove("at");
                added["op"] = "add";
                return added;
            }

            case "set":
            {
                string element = Ref(Need("element"));
                JsonNode set = JsonNode.Parse(await SetProperties(element, await ValuesOf(element, Values() ?? throw new McpDesignerException("\"values\" is missing.")).ConfigureAwait(false), doc).ConfigureAwait(false))!;
                string renamed = set["element"]!.GetValue<string>();
                foreach (string key in refs.Where(r => r.Value == element).Select(r => r.Key).ToList())
                {
                    refs[key] = renamed;
                }

                return Strip(set, "set");
            }

            case "move":
                return Strip(JsonNode.Parse(await Move(Elements(), Ref(Need("parent")), Int("index") ?? 0, doc).ConfigureAwait(false))!, "move");

            case "resize":
                return Strip(JsonNode.Parse(await Resize(Ref(Need("element")), Int("width"), Int("height"), doc).ConfigureAwait(false))!, "resize");

            case "delete":
            {
                string[] elements = Elements();
                foreach (string key in refs.Where(r => elements.Contains(r.Value)).Select(r => r.Key).ToList())
                {
                    refs.Remove(key);
                }

                return Strip(JsonNode.Parse(await Delete(elements, doc).ConfigureAwait(false))!, "delete");
            }

            case "set_event":
                return Strip(JsonNode.Parse(await SetEvent(Ref(Need("element")), Str("event"), Str("handler"), doc).ConfigureAwait(false))!, "set_event");

            case "command":
            {
                string command = Need("command");
                if (command.Equals("undo", StringComparison.OrdinalIgnoreCase) || command.Equals("redo", StringComparison.OrdinalIgnoreCase))
                {
                    throw new McpDesignerException("undo and redo cannot be part of an apply; call winforms_invoke_command after it.");
                }

                string[]? elements = op.TryGetProperty("elements", out _) || op.TryGetProperty("element", out _) ? Elements() : null;
                return Strip(JsonNode.Parse(await InvokeCommand(command, elements, Str("value"), doc).ConfigureAwait(false))!, "command");
            }

            case "set_tab_order":
            {
                string[] elements = Elements();
                if (elements.Distinct(StringComparer.Ordinal).Count() != elements.Length)
                {
                    throw new McpDesignerException("A control is listed twice.");
                }

                Dictionary<string, string> parents = await designer.ReadAsync(doc, (_, design) => elements.ToDictionary(
                    e => e,
                    e => design.Find(e) is Control { Parent: { } parent } control && control != design.Root
                        ? DesignGeometry.Name(design, parent) ?? ""
                        : throw new McpDesignerException(design.Find(e) is null ? $"No component named {e}." : $"{e} has no tab index (it is not a control on the form).")))
                    .ConfigureAwait(false);
                var order = new JsonArray();
                foreach (IGrouping<string, string> siblings in elements.GroupBy(e => parents[e]))
                {
                    int index = 0;
                    foreach (string element in siblings)
                    {
                        await SetProperties(element, new Dictionary<string, string?> { ["TabIndex"] = (index++).ToString(System.Globalization.CultureInfo.InvariantCulture) }, doc).ConfigureAwait(false);
                        order.Add(new JsonObject { ["element"] = element, ["parent"] = siblings.Key, ["tabIndex"] = index - 1 });
                    }
                }

                return new JsonObject { ["op"] = "set_tab_order", ["order"] = order };
            }

            default:
                throw new McpDesignerException("\"op\" must be add, set, move, resize, delete, set_event, command or set_tab_order.");
        }

        static JsonNode Strip(JsonNode node, string op)
        {
            node.AsObject().Remove("at");
            node["op"] = op;
            return node;
        }
    }

    [McpServerTool(Name = "winforms_set_preview", Title = "Set the preview", Destructive = false, Idempotent = true, OpenWorld = false)]
    [Description("How the forms are shown, without changing the source: the winforms-nt theme every designed form is drawn with (system, the default, or one of the built-in themes), and whether controls whose Visible is false are shown (as Visual Studio does) or hidden. With no arguments it only reads. Returns the settings and the choices.")]
    public async Task<string> SetPreview(
        [Description("The theme the forms are drawn with: system or a built-in theme's name (optional).")] string? theme = null,
        [Description("Show the controls whose Visible is false (optional).")] bool? showHidden = null,
        [Description(DocumentHelp)] int? document = null)
    {
        int doc = designer.Resolve(document);
        async Task<IReadOnlyList<CommandState>> StatesAsync()
            => (await designer.RequestAsync<DocumentRef, CommandStatusResult>(RpcMethods.CommandStatus, new DocumentRef(doc), doc, default).ConfigureAwait(false))?.States ?? [];
        IReadOnlyList<CommandState> states = await StatesAsync().ConfigureAwait(false);
        string[] themes = [.. states.Where(s => s.Id.StartsWith(DocumentHost.ThemeCommandPrefix, StringComparison.Ordinal)).Select(s => s.Id[DocumentHost.ThemeCommandPrefix.Length..])];
        if (theme is not null)
        {
            string? chosen = themes.FirstOrDefault(t => t.Equals(theme.Trim(), StringComparison.OrdinalIgnoreCase));
            if (chosen is null)
            {
                throw new McpDesignerException($"'{theme}' is not a theme: {string.Join(", ", themes)}.");
            }

            await designer.RequestAsync(RpcMethods.CommandInvoke, new CommandInvokeParams(doc, DocumentHost.ThemeCommandPrefix + chosen), doc, default).ConfigureAwait(false);
        }

        if (showHidden is { } show && states.FirstOrDefault(s => s.Id == DocumentHost.ShowHiddenCommand) is { } hidden && hidden.Checked != show)
        {
            await designer.RequestAsync(RpcMethods.CommandInvoke, new CommandInvokeParams(doc, DocumentHost.ShowHiddenCommand), doc, default).ConfigureAwait(false);
        }

        states = await StatesAsync().ConfigureAwait(false);
        return Json(new
        {
            theme = states.Where(s => s.Checked && s.Id.StartsWith(DocumentHost.ThemeCommandPrefix, StringComparison.Ordinal)).Select(s => s.Id[DocumentHost.ThemeCommandPrefix.Length..]).FirstOrDefault() ?? "system",
            showHidden = states.FirstOrDefault(s => s.Id == DocumentHost.ShowHiddenCommand)?.Checked ?? true,
            themes,
            at = Where(doc),
        });
    }

    [McpServerTool(Name = "winforms_check", Title = "Check the form", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("What is wrong with a form, as the designer sees it: load and designer errors (unknown types or properties, a failing designer), and a layout lint: controls of zero size, outside or clipped by their parent, overlapping siblings, text that does not fit, duplicate tab indexes; for a form in XAML also handlers its class does not have. Each problem has a severity, a code, a message and, for the lint, the element. winforms_apply and winforms_write_source return the same list.")]
    public async Task<string> Check([Description(DocumentHelp)] int? document = null)
    {
        int doc = designer.Resolve(document);
        return Json(new { problems = await ProblemsAsync(doc).ConfigureAwait(false), at = Where(doc) });
    }

    /// <summary>A problem <c>check</c> reports.</summary>
    internal sealed record Problem(string Severity, string Code, string Message, string? Element = null, string? Path = null, int? Line = null);

    internal Task<List<Problem>> ProblemsAsync(int doc) => designer.ReadAsync(doc, (document, design) =>
    {
        List<Problem> problems = [.. document.LoadDiagnostics.Concat(document.DesignerFaults).Select(d =>
            new Problem(d.Severity.ToString().ToLowerInvariant(), d.Code, d.Message, Path: d.Path, Line: d.Line))];
        if (document.File is { IsXaml: true } file)
        {
            if (file.ShowsEarlierXaml)
            {
                problems.Add(new("error", "not-loaded", "The designer shows the last XAML that loaded: the current text does not load (see the errors above).", Path: file.XamlPath));
            }

            problems.AddRange(MissingHandlers(file, design));
        }

        if (design.Root is Control root)
        {
            Lint(design, root, problems);
        }

        return problems;
    });

    /// <summary>The handlers the XAML names and the class does not have: the compiler does not see them, the form fails to open.</summary>
    private static IEnumerable<Problem> MissingHandlers(DesignerFile file, LoadedDesign design)
    {
        HashSet<string> methods = new(file.Methods(file.CodeText ?? "").Select(m => m.Name), StringComparer.FromComparison(file.Names()));
        for (Type? type = design.RootType; type is not null; type = type.BaseType)
        {
            methods.UnionWith(type.GetMethods(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly).Where(m => !m.IsPrivate).Select(m => m.Name));
        }

        EventBinding[] missing = [.. design.Events.Where(e => !methods.Contains(e.Handler))];
        if (missing.Length > 0)
        {
            // The class's other files, read only when the form's own does not have them all.
            methods.UnionWith(file.ClassParts().SelectMany(p => file.Methods(p.Text)).Select(m => m.Name));
        }

        return missing.Where(e => !methods.Contains(e.Handler))
            .Select(e => new Problem("error", "handler-missing", $"{e.Component}.{e.Event} names the handler {e.Handler}, which {design.Code.ClassName} does not have: the form fails to open until it is written.", e.Component));
    }

    private static void Lint(LoadedDesign design, Control parent, List<Problem> problems)
    {
        List<(Control Control, string Name)> children = [];
        foreach (Control child in parent.Controls)
        {
            if (DesignGeometry.Name(design, child) is { } name && child.Site is not null)
            {
                children.Add((child, name));
            }
            else if (child.Controls.Count > 0)
            {
                // A part of its parent (a SplitContainer's panel): its controls are checked against it.
                Lint(design, child, problems);
            }
        }

        Rectangle client = parent.ClientRectangle;
        foreach ((Control control, string name) in children)
        {
            bool visible = McpDesigner.Value(control, "Visible") is not false;
            if (control.Width <= 0 || control.Height <= 0)
            {
                problems.Add(new("warning", "zero-size", $"{name} is {control.Width} x {control.Height} pixels: it cannot be seen.", name));
            }
            else if (visible && control.Dock == DockStyle.None && parent is not TabControl)
            {
                if (!client.IntersectsWith(control.Bounds))
                {
                    problems.Add(new("warning", "outside-parent", $"{name} at {control.Left}, {control.Top} is outside its parent's client area ({client.Width} x {client.Height}): it cannot be seen.", name));
                }
                else if (!client.Contains(control.Bounds))
                {
                    problems.Add(new("warning", "clipped-by-parent", $"{name} ({control.Left}, {control.Top}, {control.Width} x {control.Height}) runs past its parent's client area ({client.Width} x {client.Height}) and is cut off.", name));
                }
            }

            if (visible && !string.IsNullOrEmpty(control.Text) && control is Label or ButtonBase && !control.AutoSize && control.Dock == DockStyle.None)
            {
                Size preferred = control.GetPreferredSize(Size.Empty);
                if (preferred.Width > control.Width + 1 || preferred.Height > control.Height + 1)
                {
                    problems.Add(new("info", "text-clipped", $"{name}'s text \"{control.Text}\" needs {preferred.Width} x {preferred.Height} pixels but it is {control.Width} x {control.Height}.", name));
                }
            }

            if (DesignGeometry.IsContainer(design, control))
            {
                Lint(design, control, problems);
            }
        }

        // Overlapping siblings (laid out by hand; docked controls share their edges on purpose).
        (Control Control, string Name)[] placed = [.. children.Where(c => c.Control.Dock == DockStyle.None && McpDesigner.Value(c.Control, "Visible") is not false && c.Control.Width > 0 && c.Control.Height > 0)];
        for (int i = 0; i < placed.Length; i++)
        {
            for (int j = i + 1; j < placed.Length; j++)
            {
                Rectangle overlap = Rectangle.Intersect(placed[i].Control.Bounds, placed[j].Control.Bounds);
                if (overlap.Width > 0 && overlap.Height > 0 && parent is not TabControl)
                {
                    problems.Add(new("warning", "overlap", $"{placed[i].Name} and {placed[j].Name} overlap by {overlap.Width} x {overlap.Height} pixels.", placed[i].Name));
                }
            }
        }

        foreach (IGrouping<int, (Control Control, string Name)> same in children.Where(c => c.Control.TabStop && c.Control.CanSelect).GroupBy(c => c.Control.TabIndex).Where(g => g.Count() > 1))
        {
            problems.Add(new("info", "tab-index-duplicate", $"{string.Join(", ", same.Select(c => c.Name))} share TabIndex {same.Key}: the tab order between them follows the z-order.", same.First().Name));
        }
    }
}
