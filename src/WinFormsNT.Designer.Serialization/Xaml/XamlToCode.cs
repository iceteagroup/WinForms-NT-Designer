// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.ComponentModel;
using System.Reflection;
using System.Windows.Forms;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace WinFormsNT.Designer.Serialization.Xaml;

/// <summary>
///  Writes a design (<see cref="XamlModel"/>) as the statements of InitializeComponent, in Visual Studio's style: what
///  the designer loads and edits while the file is XAML, and what converting it to code leaves.
/// </summary>
internal sealed class XamlToCode
{
    private const string Indent = "            ";

    private readonly XamlModel _model;
    private readonly XamlTypes _types;
    private readonly Func<string, bool> _declared;
    private readonly HashSet<string> _names;
    private readonly HashSet<string> _locals;
    private readonly Dictionary<string, (string Parent, string Path)> _parents = new(StringComparer.Ordinal);
    private readonly List<CodeLine> _localLines = [];
    private readonly List<XamlProblem> _problems = [];
    private bool _usesResources;

    /// <summary>A statement (or a comment line), without indentation, and the line of the XAML it says, or 0.</summary>
    internal sealed record CodeLine(string Text, int Line);

    private XamlToCode(XamlModel model, XamlTypes types, Func<string, bool> declared)
    {
        _model = model;
        _types = types;
        _declared = declared;
        _names = new HashSet<string>(model.Order, StringComparer.Ordinal) { "components", "resources" };
        _locals = [.. model.Order.Where(n => n != XamlModel.Root && !model.Nodes[n].Inherited && !declared(n))];
        foreach (XamlNode node in model.Nodes.Values)
        {
            NamedObjects(node);
            foreach ((string path, List<XamlValue> items) in node.Items)
            {
                foreach (XamlComponentItem item in items.OfType<XamlComponentItem>())
                {
                    _parents[item.Name] = (node.Name ?? XamlModel.Root, path);
                }
            }
        }

        void NamedObjects(XamlNode node)
        {
            foreach (XamlInline inline in node.Values.Values.Concat(node.Items.Values.SelectMany(i => i)).OfType<XamlInline>())
            {
                if (inline.Node.Name is { } name)
                {
                    _names.Add(name);
                    _locals.Add(name);
                }

                NamedObjects(inline.Node);
            }
        }
    }

    /// <param name="model">The design.</param>
    /// <param name="types">The types of the project.</param>
    /// <param name="declared">Whether the class declares a field of the name (a component without one is a local).</param>
    /// <returns>The statements and section headers in order, and what has no code.</returns>
    public static (IReadOnlyList<CodeLine> Lines, IReadOnlyList<XamlProblem> Problems) Write(XamlModel model, XamlTypes types, Func<string, bool> declared)
    {
        XamlToCode writer = new(model, types, declared);
        return (writer.WriteAll(), writer._problems);
    }

    private List<CodeLine> WriteAll()
    {
        List<CodeLine> creations = [new("this.components = new System.ComponentModel.Container();", 0)], componentLocals = [];
        List<CodeLine> sections = [], begin = [], suspend = [], end = [], resume = [];
        foreach (string name in _model.Order.Where(n => n != XamlModel.Root))
        {
            XamlNode node = _model.Nodes[name];
            bool isLocal = _locals.Contains(name);
            if (!node.Inherited)
            {
                string type = node.TypeName.FullName;
                string arguments = node.Type?.GetConstructor([typeof(IContainer)]) is not null ? "this.components" : "";
                (isLocal ? componentLocals : creations).Add(new($"{(isLocal ? $"{type} {name}" : $"this.{name}")} = new {type}({arguments});", node.Line));
                if (node.Type is not null && typeof(ISupportInitialize).IsAssignableFrom(node.Type))
                {
                    begin.Add(new($"((System.ComponentModel.ISupportInitialize)({Ref(name)})).BeginInit();", node.Line));
                    end.Add(new($"((System.ComponentModel.ISupportInitialize)({Ref(name)})).EndInit();", node.Line));
                }
            }

            foreach (string holder in node.Items.Where(i => i.Value.Count > 0 && (i.Key == "Controls" || i.Key.EndsWith(".Controls", StringComparison.Ordinal))).Select(i => i.Key[..^"Controls".Length])
                .Concat(node.Type is not null && typeof(ToolStrip).IsAssignableFrom(node.Type) && node.Items.ContainsKey("Items") ? [""] : []))
            {
                string target = $"{Ref(name)}.{holder}";
                suspend.Add(new(target + "SuspendLayout();", node.Line));
                resume.Add(new(target + "ResumeLayout(false);", node.Line));
                if (holder.Length == 0 && NeedsLayout(node))
                {
                    resume.Add(new(target + "PerformLayout();", node.Line));
                }
            }

            Section(sections, name, name, node);
        }

        Section(sections, XamlModel.Root, _model.ClassName, _model.Nodes[XamlModel.Root]);
        List<CodeLine> lines = [];
        if (_usesResources)
        {
            lines.Add(new($"System.ComponentModel.ComponentResourceManager resources = new System.ComponentModel.ComponentResourceManager(typeof({_model.ClassName}));", 0));
        }

        return
        [
            creations[0], .. lines, .. creations.Skip(1), .. componentLocals, .. _localLines, .. begin, .. suspend, new("this.SuspendLayout();", 0),
            .. sections, .. end, .. resume, new("this.ResumeLayout(false);", 0),
            new("this.PerformLayout();", 0),
        ];
    }

    /// <summary>Whether XamlLoader lays the control out once its children are there: a strip, or a parent of a control that sizes itself.</summary>
    private bool NeedsLayout(XamlNode node)
        => node.Type is not null && typeof(ToolStrip).IsAssignableFrom(node.Type) && !typeof(ToolStripDropDown).IsAssignableFrom(node.Type)
            || node.Items.GetValueOrDefault("Controls")?.OfType<XamlComponentItem>().Any(c => _model.Nodes[c.Name] is var child && (child.Values.GetValueOrDefault("AutoSize") is XamlLiteral { Text: var set } ? set == "True"
                : child.Type is not null && typeof(ToolStrip).IsAssignableFrom(child.Type))) == true
            || node.Inherited;

    private string Ref(string name) => name == XamlModel.Root || name == _model.ClassName ? "this" : _locals.Contains(name) ? name : $"this.{name}";

    private void Section(List<CodeLine> lines, string name, string header, XamlNode node)
    {
        if (node.Inherited && node.IsEmpty && !_model.Nodes.Values.Any(n => n.ChildIndexIn?.Parent == name))
        {
            return;
        }

        List<(string Key, int Order, List<CodeLine> Lines)> members = [];
        void Member(string key, int order, string lineKey, Action<List<CodeLine>, int> write)
        {
            List<CodeLine> written = [];
            int line = node.Lines.GetValueOrDefault(lineKey, node.Line);
            try
            {
                write(written, line);
                members.Add((key, order, written));
            }
            catch (Exception e) when (e is NotSupportedException or FormatException or ArgumentException or InvalidOperationException or TargetInvocationException)
            {
                _problems.Add(new XamlProblem(line, 1, (e as TargetInvocationException)?.InnerException?.Message ?? e.Message));
            }
        }

        string target = Ref(name);
        if (_model.Localizable)
        {
            _usesResources = true;
            members.Add(("", 0, [new($"resources.ApplyResources({target}, \"{(name == XamlModel.Root ? "$this" : name)}\");", node.Line)]));
        }

        if (!node.Inherited && !node.Values.ContainsKey("Name") && (node.Type is null || XamlTypes.Property(node.Type, "Name") is { } property && property.PropertyType == typeof(string) && XamlTypes.CanWrite(property, false)))
        {
            members.Add(("Name", 0, [new($"{target}.Name = \"{header}\";", node.Line)]));
        }

        foreach ((string path, XamlValue value) in node.Values)
        {
            Member(path, 0, path, (to, line) =>
            {
                PropertyInfo assigned = PropertyOf(node, path);
                string code = Value(value, assigned.PropertyType, assigned, to, line);
                to.Add(new($"{target}.{path} = {code};", line));
            });
        }

        foreach ((string path, XamlBinding binding) in node.Bindings)
        {
            Member("DataBindings", 0, path, (to, line) => to.Add(new($"{target}.DataBindings.Add({Binding(path, binding, PropertyOf(node, path))});", line)));
        }

        foreach ((string path, List<XamlValue> items) in node.Items)
        {
            Member(path, 0, path, (to, line) => Items(target, path, items, PropertyOf(node, path).PropertyType, to, line));
        }

        foreach ((string moved, XamlNode child) in _model.Nodes.Where(n => n.Value.ChildIndexIn?.Parent == name).OrderBy(n => n.Value.ChildIndex).Select(n => (n.Key, n.Value)))
        {
            string path = child.ChildIndexIn!.Value.Path;
            members.Add((path, 1, [new($"{target}.{path}.SetChildIndex({Ref(moved)}, {child.ChildIndex!.Value.ToString(System.Globalization.CultureInfo.InvariantCulture)});", child.Line)]));
        }

        List<CodeLine> section = [.. members.OrderBy(m => m.Key, StringComparer.OrdinalIgnoreCase).ThenBy(m => m.Order).SelectMany(m => m.Lines)];
        members.Clear();
        foreach ((string key, XamlExtender extender) in node.Extenders)
        {
            if (!InCell(name, node, extender))
            {
                Member(key, 0, XamlReader.ExtenderKey(key), (to, line) =>
                {
                    string provider = extender.Provider ?? (_parents.TryGetValue(name, out (string Parent, string Path) parent) ? parent.Parent : throw new NotSupportedException($"{key} is for the controls of a {extender.Class!.Name}."));
                    Type? type = provider == XamlModel.Root ? _types.RootType : _model.Nodes.GetValueOrDefault(provider)?.Type ?? _types.InheritedComponent(provider);
                    MethodInfo setter = XamlTypes.ExtenderSetter(type, extender.Property, node.Type) ?? throw new NotSupportedException($"{provider} does not provide the property {extender.Property}.");
                    string code = Value(extender.Value, setter.GetParameters()[1].ParameterType, null, to, line);
                    to.Add(new($"{Ref(provider)}.Set{extender.Property}({target}, {code});", line));
                });
            }
        }

        foreach ((string path, string handler) in node.Events)
        {
            Member(path, 0, path, (to, line) =>
            {
                Type? owner = OwnerOf(node, path);
                string last = path[(path.LastIndexOf('.') + 1)..];
                Type? type = XamlTypes.Event(owner, last)?.EventHandlerType;
                string method = $"this.{(SyntaxFacts.GetKeywordKind(handler) == SyntaxKind.None ? handler : "@" + handler)}";
                to.Add(new($"{target}.{path} += {(type is null ? method : $"new {TypeName(type)}({method})")};", line));
            });
        }

        section.AddRange(members.SelectMany(m => m.Lines));
        if (section.Count > 0)
        {
            lines.AddRange([new("// ", 0), new($"// {header}", 0), new("// ", 0), .. section]);
        }
    }

    /// <summary>A delegate's type as C# names it, with its type arguments.</summary>
    private static string TypeName(Type type)
    {
        if (!type.IsGenericType)
        {
            return CodeValueWriter.TypeName(type);
        }

        string name = type.GetGenericTypeDefinition().FullName!.Replace('+', '.');
        return $"{name[..name.IndexOf('`', StringComparison.Ordinal)]}<{string.Join(", ", type.GetGenericArguments().Select(TypeName))}>";
    }

    private Type? OwnerOf(XamlNode node, string path)
    {
        Type? type = node.Type ?? (node.IsComponent ? typeof(Control) : null);
        foreach (string part in path.Split('.')[..^1])
        {
            type = XamlTypes.Property(type, part, ReferenceEquals(node, _model.Nodes[XamlModel.Root]))?.PropertyType;
        }

        return type;
    }

    private PropertyInfo PropertyOf(XamlNode node, string path)
        => XamlTypes.Property(OwnerOf(node, path), path[(path.LastIndexOf('.') + 1)..], ReferenceEquals(node, _model.Nodes[XamlModel.Root])) ?? throw new NotSupportedException($"{node.TypeName.Name} has no property {path}.");

    /// <summary>Whether the extender is a part of <c>this.table1.Controls.Add(this.button1, 0, 1)</c>: a cell with both numbers, in the table itself.</summary>
    private bool InCell(string name, XamlNode node, XamlExtender extender)
        => extender is { Provider: null, Property: "Column" or "Row" } && Cell(name, node) is not null;

    private (string Column, string Row)? Cell(string name, XamlNode node)
    {
        const string Table = "System.Windows.Forms.TableLayoutPanel.";
        return _parents.TryGetValue(name, out (string Parent, string Path) parent) && parent.Path == "Controls" && _model.Nodes[parent.Parent].Type is { } type && typeof(TableLayoutPanel).IsAssignableFrom(type)
            && node.Extenders.GetValueOrDefault(Table + "Column")?.Value is XamlLiteral column && node.Extenders.GetValueOrDefault(Table + "Row")?.Value is XamlLiteral row
            ? (column.Text, row.Text)
            : null;
    }

    private void Items(string target, string path, List<XamlValue> items, Type collection, List<CodeLine> to, int line)
    {
        Type itemType = XamlTypes.ItemType(collection);
        bool controls = typeof(Control.ControlCollection).IsAssignableFrom(collection);
        if (!controls && !typeof(TableLayoutStyleCollection).IsAssignableFrom(collection) && collection.GetMethod("AddRange", [itemType.MakeArrayType()]) is not null)
        {
            List<string> codes = [.. items.Select(i => Value(i, itemType, null, to, line, isItem: true))];
            if (codes.Count > 0)
            {
                to.Add(new($"{target}.{path}.AddRange({Array(CodeValueWriter.TypeName(itemType), codes)});", line));
            }

            return;
        }

        foreach (XamlValue item in items)
        {
            string code = Value(item, itemType, null, to, line, isItem: true);
            if (controls && item is XamlComponentItem { Name: var name } && Cell(name, _model.Nodes[name]) is { } cell)
            {
                code += $", {cell.Column}, {cell.Row}";
            }

            to.Add(new($"{target}.{path}.Add({code});", item is XamlComponentItem component ? _model.Nodes[component.Name].Line : line));
        }
    }

    private static string Array(string type, IEnumerable<string> items) => $"new {type}[] {{\n{string.Join(",\n", items.Select(i => Indent + i))}}}";

    private string Binding(string property, XamlBinding binding, PropertyInfo bound)
    {
        List<CodeLine> none = [];
        string code = $"\"{property}\", {Value(binding.Source, typeof(object), null, none, 0)}, {CodeValueWriter.Write(binding.Member)}, {(binding.FormattingEnabled ? "true" : "false")}";
        if (binding.UpdateMode is not null || binding.NullValue is not null || binding.FormatString.Length > 0)
        {
            code += $", System.Windows.Forms.DataSourceUpdateMode.{binding.UpdateMode ?? nameof(DataSourceUpdateMode.OnValidation)}";
        }

        if (binding.NullValue is not null || binding.FormatString.Length > 0)
        {
            code += $", {(binding.NullValue is null ? "null" : Value(binding.NullValue, bound.PropertyType, bound, none, 0))}";
        }

        return $"new System.Windows.Forms.Binding({code}{(binding.FormatString.Length > 0 ? $", {CodeValueWriter.Write(binding.FormatString)}" : "")})";
    }

    /// <summary>A value as an expression; the statements an object needs before it go to <paramref name="before"/>.</summary>
    private string Value(XamlValue value, Type type, PropertyInfo? property, List<CodeLine> before, int line, bool isItem = false)
    {
        switch (value)
        {
            case XamlLiteral literal:
                return type == typeof(object) ? CodeValueWriter.Write(literal.Text) : CodeValueWriter.Write(XamlTypes.FromText(literal.Text, type, property));
            case XamlNull:
                return "null";
            case XamlPrimitive primitive:
                return CodeValueWriter.Write(XamlTypes.FromText(primitive.Text, XamlTypes.Primitives[primitive.Type]));
            case XamlComponentItem item:
                return Ref(item.Name);
            case XamlReference reference:
                int dot = reference.Path.IndexOf('.', StringComparison.Ordinal);
                return dot < 0 ? Ref(reference.Path) : Ref(reference.Path[..dot]) + reference.Path[dot..];
            case XamlStatic member:
                return $"{(member.Type.Namespace is null ? "global::" : "")}{member.Type.FullName}.{member.Member}";
            case XamlTypeOf typeOf:
                return $"typeof({typeOf.Type.FullName})";
            case XamlResource resource:
                _usesResources = true;
                return type == typeof(string)
                    ? $"resources.GetString({CodeValueWriter.Write(resource.Name)})"
                    : type == typeof(object) ? $"resources.GetObject({CodeValueWriter.Write(resource.Name)})" : $"(({TypeName(type)})(resources.GetObject({CodeValueWriter.Write(resource.Name)})))";
            case XamlArray array:
                Type itemType = _types.Resolve(array.ItemType) ?? throw new NotSupportedException($"{array.ItemType.FullName} was not found in the project's build.");
                return $"new {CodeValueWriter.TypeName(itemType)}[] {{{string.Join(", ", array.Items.Select(i => Value(i, itemType, null, before, line)))}}}";
            case XamlInline inline:
                return Object(inline.Node, before, isItem);
            default:
                throw new NotSupportedException($"There is no code for a {value.GetType().Name}.");
        }
    }

    /// <summary>An object: its constructor call when that says it all, else a local with its properties set before it is used.</summary>
    private string Object(XamlNode node, List<CodeLine> before, bool isItem)
    {
        Type type = node.Type ?? throw new NotSupportedException($"{node.TypeName.FullName} was not found in the project's build.");
        int line = node.Line;
        if (node.Name is null && type != typeof(TreeNode))
        {
            if (Constructor(node) is { } code)
            {
                return code;
            }

            // An item of a list view in a group: the group is the constructor's last argument.
            if (isItem && type == typeof(ListViewItem) && node.Values.GetValueOrDefault("Group") is XamlReference { Path: var group } && _locals.Contains(group) && Constructor(Without(node, "Group")) is { } item)
            {
                return $"{item[..^1]}{(item[^2] == '(' ? "" : ", ")}{group})";
            }
        }

        string typeName = node.TypeName.FullName;
        string name = node.Name ?? "";
        string creation = $"new {typeName}()";
        List<CodeLine> own = [];
        HashSet<string> done = new(StringComparer.Ordinal);
        if (type == typeof(TreeNode) && node.Values.GetValueOrDefault("Text") is null or XamlLiteral)
        {
            // Visual Studio writes a node's children in its constructor call.
            done.UnionWith(["Text", "Nodes"]);
            List<string> children = [.. node.Items.GetValueOrDefault("Nodes")?.Select(n => Value(n, type, null, own, line, isItem: true)) ?? []];
            string text = CodeValueWriter.Write((node.Values.GetValueOrDefault("Text") as XamlLiteral)?.Text ?? "");
            creation = $"new {typeName}({text}{(children.Count == 0 ? "" : ", " + Array(typeName, children))})";
        }

        if (name.Length == 0)
        {
            string stem = char.ToLowerInvariant(node.TypeName.Name[0]) + node.TypeName.Name[1..].Replace(".", "", StringComparison.Ordinal);
            name = Enumerable.Range(1, int.MaxValue).Select(n => stem + n).First(n => !_declared(n) && _types.InheritedComponent(n) is null && _names.Add(n));
            _locals.Add(name);
        }

        foreach ((string path, XamlValue value) in node.Values.Where(v => !done.Contains(v.Key)))
        {
            PropertyInfo property = PropertyOf(node, path);
            string code = Value(value, property.PropertyType, property, own, line);
            own.Add(new($"{name}.{path} = {code};", node.Lines.GetValueOrDefault(path, line)));
        }

        foreach ((string path, List<XamlValue> items) in node.Items.Where(i => !done.Contains(i.Key)))
        {
            Items(name, path, items, PropertyOf(node, path).PropertyType, own, line);
        }

        _localLines.Add(new($"{typeName} {name} = {creation};", line));
        before.AddRange(own);
        return name;
    }

    private static XamlNode Without(XamlNode node, string property)
    {
        XamlNode copy = new(node.Name, node.TypeName, node.Type) { Line = node.Line };
        foreach ((string key, XamlValue value) in node.Values.Where(v => v.Key != property))
        {
            copy.Values[key] = value;
        }

        foreach ((string key, List<XamlValue> items) in node.Items)
        {
            copy.Items[key] = items;
        }

        return copy;
    }

    /// <summary>The object's constructor call, when it says everything the XAML does (the same object reads back), or null.</summary>
    private string? Constructor(XamlNode node)
    {
        try
        {
            string code = CodeValueWriter.Write(Build(node));
            return SyntaxFactory.ParseExpression(code) is ObjectCreationExpressionSyntax creation
                && XamlModel.Dump(new XamlInline(CodeToXamlReader.Describe(creation, _types))) == XamlModel.Dump(new XamlInline(node)) ? code : null;
        }
        catch (Exception e) when (e is NotSupportedException or FormatException or ArgumentException or InvalidOperationException or TargetInvocationException or MissingMethodException or EvaluationException)
        {
            return null;
        }
    }

    private static object Build(XamlNode node)
    {
        object built = Activator.CreateInstance(node.Type!)!;
        foreach ((string path, XamlValue value) in node.Values)
        {
            if (path.Contains('.', StringComparison.Ordinal) || XamlTypes.Property(node.Type, path) is not { } property)
            {
                throw new NotSupportedException(path);
            }

            property.SetValue(built, Part(value, property.PropertyType, property));
        }

        foreach ((string path, List<XamlValue> items) in node.Items)
        {
            object list = XamlTypes.Property(node.Type, path)?.GetValue(built) ?? throw new NotSupportedException(path);
            Type itemType = XamlTypes.ItemType(list.GetType());
            foreach (object? item in items.Select(i => Part(i, itemType, null)))
            {
                MethodInfo add = list.GetType().GetMethods().FirstOrDefault(m => m.Name == "Add" && m.GetParameters() is [var parameter] && item is not null && parameter.ParameterType.IsInstanceOfType(item)) ?? throw new NotSupportedException(path);
                add.Invoke(list, [item]);
            }
        }

        return built;
    }

    private static object? Part(XamlValue value, Type type, PropertyInfo? property) => value switch
    {
        XamlLiteral literal => XamlTypes.FromText(literal.Text, type, property),
        XamlNull => null,
        XamlPrimitive primitive => XamlTypes.FromText(primitive.Text, XamlTypes.Primitives[primitive.Type]),
        XamlInline { Node: { Name: null, Type: not null } node } => Build(node),
        _ => throw new NotSupportedException(value.GetType().Name),
    };
}
