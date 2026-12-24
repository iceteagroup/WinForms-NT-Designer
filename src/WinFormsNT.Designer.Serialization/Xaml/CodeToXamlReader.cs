// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.ComponentModel;
using System.Globalization;
using System.Reflection;
using System.Windows.Forms;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace WinFormsNT.Designer.Serialization.Xaml;

/// <summary>A statement XAML has no way to say, and why; or one of a local nothing uses.</summary>
internal sealed record XamlLeftOver(DesignerStatement Statement, string Reason, bool IsUnusedLocal = false);

/// <summary>
///  Reads the statements of InitializeComponent as a design XAML can say (<see cref="XamlModel"/>). A statement it
///  cannot say, with the locals it uses, is left over: it stays code.
/// </summary>
internal sealed class CodeToXamlReader
{
    private readonly DesignerCode _code;
    private readonly XamlTypes _types;
    private readonly Func<DesignerStatement, bool> _own;
    private readonly ExpressionEvaluator _evaluator;

    /// <summary>Names that stay code, with every statement that uses them: found as the statements are read.</summary>
    private readonly HashSet<string> _codeOnly = new(StringComparer.Ordinal);

    private XamlModel _model;
    private Dictionary<string, Local> _locals = [];

    private sealed class Local(XamlNode node, DesignerStatement statement)
    {
        public XamlNode Node { get; } = node;

        public List<DesignerStatement> Statements { get; } = [statement];

        /// <summary>Whether a collection of a component holds it: other places then refer to it by its name.</summary>
        public bool IsItem { get; init; }

        public bool Used { get; set; }
    }

    private CodeToXamlReader(DesignerCode code, XamlTypes types, Func<DesignerStatement, bool> own)
    {
        _code = code;
        _types = types;
        _own = own;
        _evaluator = new ExpressionEvaluator(new Scope(types.Resolver));
        _model = new XamlModel(code.ClassName);
    }

    /// <param name="code">The designer file; its inherited names known.</param>
    /// <param name="types">The types of the project.</param>
    /// <param name="own">The statements that stay code whatever they say (the user's own after the Load call).</param>
    public static (XamlModel Model, IReadOnlyList<XamlLeftOver> LeftOver) Read(DesignerCode code, XamlTypes types, Func<DesignerStatement, bool> own)
    {
        CodeToXamlReader reader = new(code, types, own);
        while (true)
        {
            int before = reader._codeOnly.Count;
            List<XamlLeftOver> leftOver = reader.ReadAll();
            if (reader._codeOnly.Count == before)
            {
                return (reader._model, leftOver);
            }
        }
    }

    /// <summary>What a constructor call makes, as an object of the XAML.</summary>
    public static XamlNode Describe(ObjectCreationExpressionSyntax creation, XamlTypes types)
        => new CodeToXamlReader(s_empty, types, _ => false).Inline(creation, types.Resolver.Resolve(creation.Type.ToString())!, null);

    private static readonly DesignerCode s_empty = DesignerCode.Parse("class Empty { void InitializeComponent() { } }");

    private List<XamlLeftOver> ReadAll()
    {
        _model = new XamlModel(_code.ClassName);
        _locals = [];
        _model.Add(new XamlNode(null, _types.NameOf(_types.RootType), _types.RootType) { IsComponent = true }, XamlModel.Root);
        List<XamlLeftOver> leftOver = [];
        List<DesignerStatement> statements = [.. _code.Statements.Where(s => s.Element is null)];
        HashSet<string> items = ItemLocals(statements);

        // The components first: a statement may use one a later statement creates.
        foreach (DesignerStatement statement in statements.Where(s => s.Kind is StatementKind.Create or StatementKind.Local && !_own(s)))
        {
            Try(statement, () => ReadCreation(statement, items));
        }

        foreach (DesignerStatement statement in statements.Where(s => s.Kind is not (StatementKind.Create or StatementKind.Local) && !_own(s)))
        {
            Try(statement, () => ReadStatement(statement));
        }

        // A local nothing in the XAML uses.
        foreach ((string name, Local local) in _locals.Where(l => !l.Value.Used))
        {
            leftOver.AddRange(local.Statements.Select(s => new XamlLeftOver(s, $"The local {name} is not used by a value.", IsUnusedLocal: true)));
        }

        // What stays code can only use fields: a local it names stays code too.
        HashSet<string> kept = new(_locals.Where(l => l.Value.Used).Select(l => l.Key).Concat(_model.Order.Where(_code.IsLocal)), StringComparer.Ordinal);
        foreach (DesignerStatement statement in leftOver.Select(l => l.Statement).Concat(statements.Where(_own)))
        {
            _codeOnly.UnionWith(statement.Node.DescendantNodes().OfType<IdentifierNameSyntax>().Where(DesignerCode.IsReference).Select(i => i.Identifier.Text).Where(kept.Contains));
        }

        return [.. leftOver.OrderBy(l => l.Statement.Index)];

        void Try(DesignerStatement statement, Action read)
        {
            try
            {
                if (statement.Node.DescendantNodes().OfType<IdentifierNameSyntax>().Any(i => _codeOnly.Contains(i.Identifier.Text) && DesignerCode.IsReference(i))
                    || statement.Component is { } component && _codeOnly.Contains(component))
                {
                    throw new NotSupportedException("It uses what stays code.");
                }

                read();
            }
            catch (Exception e) when (e is NotSupportedException or EvaluationException or TargetInvocationException or ArgumentException or InvalidOperationException or FormatException or InvalidCastException)
            {
                leftOver.Add(new XamlLeftOver(statement, (e as TargetInvocationException)?.InnerException?.Message ?? e.Message));
                if (statement.Kind is StatementKind.Create or StatementKind.Local && statement.Component is { } created && created is not ("components" or "resources"))
                {
                    _codeOnly.Add(created);
                }
                else if (statement.Component is { } local && _locals.ContainsKey(local))
                {
                    // A value that XAML would say in part only.
                    _codeOnly.Add(local);
                }
            }
        }
    }

    /// <summary>The locals a component's collection is given: <c>listViewGroup1</c> of <c>this.listView1.Groups.AddRange(...)</c>.</summary>
    private HashSet<string> ItemLocals(IEnumerable<DesignerStatement> statements)
        => [.. statements.Where(s => s.Kind == StatementKind.Call && s.Member is { } m && (m.EndsWith(".AddRange", StringComparison.Ordinal) || m.EndsWith(".Add", StringComparison.Ordinal)) && s.Component is { } c && !_code.IsLocal(c))
            .SelectMany(s => ItemsOf(Arguments(s))).Select(e => Strip(e)).OfType<IdentifierNameSyntax>().Select(i => i.Identifier.Text)];

    private static IReadOnlyList<ExpressionSyntax> Arguments(DesignerStatement statement)
        => [.. ((InvocationExpressionSyntax)((ExpressionStatementSyntax)statement.Node).Expression).ArgumentList.Arguments.Select(a => a.Expression)];

    /// <summary>The items of the array an AddRange is given; the argument of an Add.</summary>
    private static IReadOnlyList<ExpressionSyntax> ItemsOf(IReadOnlyList<ExpressionSyntax> arguments) => arguments is [var single]
        ? Strip(single) switch
        {
            ArrayCreationExpressionSyntax { Initializer: { } initializer } => [.. initializer.Expressions],
            ImplicitArrayCreationExpressionSyntax array => [.. array.Initializer.Expressions],
            CollectionExpressionSyntax collection when collection.Elements.All(e => e is ExpressionElementSyntax) => [.. collection.Elements.Cast<ExpressionElementSyntax>().Select(e => e.Expression)],
            _ => [single],
        }
        : arguments;

    private static ExpressionSyntax Strip(ExpressionSyntax expression)
    {
        while (true)
        {
            switch (expression)
            {
                case ParenthesizedExpressionSyntax p:
                    expression = p.Expression;
                    break;
                case CastExpressionSyntax c when Strip(c.Expression) is not (LiteralExpressionSyntax or PrefixUnaryExpressionSyntax or BinaryExpressionSyntax):
                    expression = c.Expression;
                    break;
                default:
                    return expression;
            }
        }
    }

    private void ReadCreation(DesignerStatement statement, HashSet<string> items)
    {
        string name = statement.Component!;
        if (name == "components" && statement.Kind == StatementKind.Create)
        {
            return;
        }

        ObjectCreationExpressionSyntax creation = _code.ExplicitCreation(statement) ?? throw new NotSupportedException("It is not a creation.");
        (XamlTypeName typeName, Type? type) = _types.NameOf(creation.Type.ToString());
        if (type is not null && typeof(ComponentResourceManager).IsAssignableFrom(type) && statement.Kind == StatementKind.Local)
        {
            return;
        }

        if (statement.Kind == StatementKind.Create || (type is not null && typeof(IComponent).IsAssignableFrom(type)))
        {
            bool container = creation.ArgumentList?.Arguments is [{ Expression: var argument }] && Strip(argument).ToString() is "this.components" or "components";
            if (creation.Initializer is not null || (creation.ArgumentList?.Arguments.Count > 0 && !container))
            {
                throw new NotSupportedException($"{name} is created with arguments.");
            }

            if (type is not null && (!typeof(IComponent).IsAssignableFrom(type) || type.IsAbstract || (container ? type.GetConstructor([typeof(IContainer)]) : type.GetConstructor(Type.EmptyTypes)) is null))
            {
                throw new NotSupportedException($"XAML cannot create a {type.Name}.");
            }

            _model.Add(new XamlNode(name, typeName, type) { IsComponent = true });
            return;
        }

        bool isItem = items.Contains(name);
        XamlNode node = Inline(creation, type ?? throw new NotSupportedException($"The type {creation.Type} is not known."), isItem ? name : null);
        _locals[name] = new Local(node, statement) { IsItem = isItem };
    }

    /// <summary>The component <paramref name="name"/> (a field, a local or the base class's), or null.</summary>
    private XamlNode? Component(string name)
    {
        if (_model.Nodes.TryGetValue(name, out XamlNode? node))
        {
            return node;
        }

        return !_code.Declares(name) && _types.InheritedComponent(name) is { } inherited
            ? _model.Add(new XamlNode(name, _types.NameOf(inherited), inherited) { IsComponent = true, Inherited = true })
            : null;
    }

    private void ReadStatement(DesignerStatement statement)
    {
        if (statement.Component == "resources" && statement.Member == "ApplyResources")
        {
            ReadApplyResources(statement);
            return;
        }

        if (statement is not { Component: { } component, Member: { } member })
        {
            throw new NotSupportedException("XAML has no way to say it.");
        }

        // Without the base class's names, this.okButton.Text reads as the root's member okButton.Text.
        if (component == "this" && member.IndexOf('.', StringComparison.Ordinal) is var dot and > 0 && XamlTypes.Property(_types.RootType, member[..dot], true) is null && Component(member[..dot]) is not null)
        {
            (component, member) = (member[..dot], member[(dot + 1)..]);
        }

        string last = member[(member.LastIndexOf('.') + 1)..];
        if (statement.Kind == StatementKind.Call && last is "SuspendLayout" or "ResumeLayout" or "PerformLayout" or "BeginInit" or "EndInit" && Component(component) is not null)
        {
            return;
        }

        XamlNode? node = Component(component);
        if (node is null)
        {
            Local local = _locals.GetValueOrDefault(component) ?? throw new NotSupportedException($"{component} is not a component.");
            node = local.Node;
            local.Statements.Add(statement);
        }

        switch (statement.Kind)
        {
            case StatementKind.Assign:
                Assign(node, component, member, statement.Value!);
                break;
            case StatementKind.AttachEvent:
                Attach(node, member, statement.Value!);
                break;
            case StatementKind.Call when ((InvocationExpressionSyntax)((ExpressionStatementSyntax)statement.Node).Expression).ArgumentList.Arguments.All(a => a.NameColon is null && a.RefKindKeyword.IsKind(SyntaxKind.None)):
                Call(node, component, member, Arguments(statement));
                break;
            default:
                throw new NotSupportedException("XAML has no way to say it.");
        }
    }

    private void ReadApplyResources(DesignerStatement statement)
    {
        if (Arguments(statement) is not [var target, LiteralExpressionSyntax { Token.Value: string key }])
        {
            throw new NotSupportedException("XAML has no way to say it.");
        }

        string name = Strip(target) is ThisExpressionSyntax ? XamlModel.Root : ComponentPath(target) is [var single] ? single : throw new NotSupportedException("XAML applies resources to components.");
        if (key != (name == XamlModel.Root ? "$this" : name) || (name != XamlModel.Root && Component(name) is null))
        {
            throw new NotSupportedException($"XAML applies the resources of a component by its name, not by {key}.");
        }

        _model.Localizable |= name == XamlModel.Root;
        if (!_model.Localizable && !_code.Statements.Any(s => s.Component == "resources" && s.Member == "ApplyResources" && s.Node.ToString().Contains("\"$this\"", StringComparison.Ordinal)))
        {
            throw new NotSupportedException("The form itself applies no resources.");
        }
    }

    /// <summary>The object a member path starts at: the type of <c>Panel1</c> of <c>Panel1.BackColor</c>.</summary>
    private static Type? OwnerOf(XamlNode node, string path, out string member, bool writesValue = false)
    {
        string[] parts = path.Split('.');
        member = parts[^1];
        Type? type = node.Type ?? (node.IsComponent ? typeof(Control) : null);
        foreach (string part in parts[..^1])
        {
            PropertyInfo property = XamlTypes.Property(type, part) ?? throw new NotSupportedException($"{type?.Name} has no property {part}.");
            type = property.PropertyType;
            if (writesValue && (type.IsValueType || type == typeof(string)))
            {
                throw new NotSupportedException($"{part} is a value: its members cannot be set.");
            }
        }

        return type;
    }

    private void Assign(XamlNode node, string component, string path, ExpressionSyntax value)
    {
        Type? owner = OwnerOf(node, path, out string member, writesValue: true);
        bool isRoot = component == XamlModel.Root;
        PropertyInfo property = XamlTypes.Property(owner, member, isRoot) ?? throw new NotSupportedException($"{owner?.Name} has no property {member}.");
        if (!XamlTypes.CanWrite(property, isRoot))
        {
            throw new NotSupportedException($"{owner?.Name}.{member} is read-only.");
        }

        // The loader names the components itself.
        if (path == "Name" && node.IsComponent && value is LiteralExpressionSyntax { Token.Value: string name } && name == (isRoot ? _code.ClassName : component) && !node.Inherited)
        {
            node.Values.Remove(path);
            return;
        }

        // An attribute says one thing: a value set beside the binding stays code, after it.
        if (node.Bindings.ContainsKey(path))
        {
            throw new NotSupportedException($"{path} is bound: XAML does not also set it.");
        }

        node.Values[path] = Value(value, property.PropertyType, property);
    }

    private static void Attach(XamlNode node, string path, ExpressionSyntax value)
    {
        Type? owner = OwnerOf(node, path, out string member);
        if (XamlTypes.Event(owner, member) is null || !node.IsComponent)
        {
            throw new NotSupportedException($"{owner?.Name} has no event {member}.");
        }

        ExpressionSyntax handler = value is ObjectCreationExpressionSyntax { ArgumentList.Arguments: [var argument] } ? argument.Expression : value;
        string method = Strip(handler) switch
        {
            MemberAccessExpressionSyntax { Expression: ThisExpressionSyntax } access => access.Name.Identifier.ValueText,
            IdentifierNameSyntax identifier => identifier.Identifier.ValueText,
            _ => throw new NotSupportedException("The handler is not a method of the class."),
        };
        if (!node.Events.TryAdd(path, method))
        {
            throw new NotSupportedException($"{path} has another handler.");
        }
    }

    private void Call(XamlNode node, string component, string member, IReadOnlyList<ExpressionSyntax> arguments)
    {
        int dot = member.LastIndexOf('.');
        string method = member[(dot + 1)..];
        if (dot > 0)
        {
            string path = member[..dot];
            Type? owner = OwnerOf(node, path, out string last);
            PropertyInfo collection = XamlTypes.Property(owner, last, component == XamlModel.Root) ?? throw new NotSupportedException($"{owner?.Name} has no property {last}.");
            if (typeof(ControlBindingsCollection).IsAssignableFrom(collection.PropertyType))
            {
                if (path != "DataBindings" || method != "Add" || arguments is not [var binding])
                {
                    throw new NotSupportedException("XAML has no way to say this binding.");
                }

                Bind(node, component, binding);
                return;
            }

            if (typeof(Control.ControlCollection).IsAssignableFrom(collection.PropertyType))
            {
                CallControls(node, component, path, method, arguments);
                return;
            }

            if (method is "Add" or "AddRange" && XamlTypes.IsCollection(collection.PropertyType) && arguments.Count == 1)
            {
                List<XamlValue> items = Collection(node, path);
                Type itemType = XamlTypes.ItemType(collection.PropertyType);
                IReadOnlyList<ExpressionSyntax> given = method == "Add" ? arguments : ItemsOf(arguments);
                if (method == "AddRange" && given is [var one] && ReferenceEquals(one, arguments[0]))
                {
                    throw new NotSupportedException("The items are not listed.");
                }

                items.AddRange([.. given.Select(e => Item(e, itemType))]);
                return;
            }
        }
        else if (method.StartsWith("Set", StringComparison.Ordinal) && arguments is [var target, var value] && node.Type is not null
            && (Strip(target) is ThisExpressionSyntax ? [XamlModel.Root] : ComponentPath(target)) is [var name] && Component(name) is { } extended
            && XamlTypes.ExtenderSetter(node.Type, method[3..], extended.Type) is { } setter)
        {
            // this.toolTip1.SetToolTip(this.button1, "..."), this.table1.SetColumnSpan(this.button1, 2).
            XamlValue set = Value(value, setter.GetParameters()[1].ParameterType, null);
            XamlExtender extender = Contains(component, name) && node.Type is { } containerType && typeof(Control).IsAssignableFrom(containerType)
                ? new XamlExtender(null, _types.NameOf(setter.DeclaringType!), method[3..], set)
                : new XamlExtender(component == XamlModel.Root ? throw new NotSupportedException("The form provides no property.") : component, null, method[3..], set);
            extended.Extenders[extender.Key] = extender;
            return;
        }

        throw new NotSupportedException("XAML has no way to say it.");
    }

    private bool Contains(string parent, string child)
        => _model.Nodes.TryGetValue(parent, out XamlNode? node) && node.Items.TryGetValue("Controls", out List<XamlValue>? items) && items.Contains(new XamlComponentItem(child))
            || _code.Statements.Any(s => s.Kind == StatementKind.Call && s.Component == parent && s.Member is "Controls.Add" or "Controls.AddRange" && !_own(s)
                && Arguments(s) is [var first, ..] && s.Component == parent && (ComponentPathOrNull(first) is [var name] && name == child || ItemsOf(Arguments(s)).Any(i => ComponentPathOrNull(i) is [var item] && item == child)));

    private void CallControls(XamlNode node, string component, string path, string method, IReadOnlyList<ExpressionSyntax> arguments)
    {
        // XAML moves a component of the base class only into a container the form creates.
        XamlNode Placed(XamlNode child) => child.Inherited && (node.Inherited || component == XamlModel.Root) ? throw new NotSupportedException($"{child.Name} is the base class's: XAML does not move it here.") : child;
        XamlNode Child(ExpressionSyntax expression) => ComponentPath(expression) is [var name] && Component(name) is { } child ? child : throw new NotSupportedException("It is not a component of the form.");
        switch (method)
        {
            case "SetChildIndex" when arguments is [var moved, var index]:
                XamlNode control = Child(moved);
                control.ChildIndex = Evaluate(index) as int? ?? throw new NotSupportedException("The index is not a number.");
                control.ChildIndexIn = (component, path);
                return;

            case "Add" when arguments is [var added]:
                Collection(node, path).Add(new XamlComponentItem(Placed(Child(added)).Name!));
                return;

            case "Add" when arguments is [var cell, var column, var row] && node.Type is not null && typeof(TableLayoutPanel).IsAssignableFrom(node.Type) && path == "Controls":
                XamlNode inCell = Placed(Child(cell));
                Collection(node, path).Add(new XamlComponentItem(inCell.Name!));
                foreach ((string property, ExpressionSyntax value) in new[] { ("Column", column), ("Row", row) })
                {
                    XamlExtender extender = new(null, _types.NameOf(typeof(TableLayoutPanel)), property, Value(value, typeof(int), null));
                    inCell.Extenders[extender.Key] = extender;
                }

                return;

            case "AddRange" when arguments.Count == 1:
                IReadOnlyList<ExpressionSyntax> items = ItemsOf(arguments);
                List<XamlValue> controls = [.. items.Select(i => new XamlComponentItem(Placed(Child(i)).Name!))];
                Collection(node, path).AddRange(controls);
                return;

            default:
                throw new NotSupportedException("XAML has no way to say it.");
        }
    }

    private static List<XamlValue> Collection(XamlNode node, string path)
        => node.Items.TryGetValue(path, out List<XamlValue>? items) ? items : node.Items[path] = [];

    private void Bind(XamlNode node, string component, ExpressionSyntax expression)
    {
        if (Strip(expression) is not ObjectCreationExpressionSyntax { Initializer: null, ArgumentList.Arguments: { Count: >= 3 and <= 7 } arguments } || arguments.Any(a => a.NameColon is not null)
            || Evaluate(arguments[0].Expression) is not string property || Evaluate(arguments[2].Expression) is not string member
            || XamlTypes.Property(node.Type ?? typeof(Control), property, component == XamlModel.Root) is not { } bound)
        {
            throw new NotSupportedException("XAML has no way to say this binding.");
        }

        XamlValue source = Value(arguments[1].Expression, typeof(object), null);
        if (source is not (XamlReference or XamlStatic or XamlResource))
        {
            throw new NotSupportedException("The source of the binding is not a component.");
        }

        ExpressionSyntax? At(int index) => arguments.Count > index ? arguments[index].Expression : null;
        XamlValue? nullValue = At(5) is { } n ? Value(n, bound.PropertyType, bound) : null;
        if (nullValue is not (null or XamlNull or XamlLiteral))
        {
            throw new NotSupportedException("XAML has no way to say the binding's null value.");
        }

        if (!TryBind())
        {
            throw new NotSupportedException($"{property} has another binding or a value.");
        }

        bool TryBind()
        {
            XamlBinding binding = new(source, member, At(3) is { } formatting && Evaluate(formatting) is true, At(4) is { } mode && Evaluate(mode) is DataSourceUpdateMode m and not DataSourceUpdateMode.OnValidation ? m.ToString() : null,
                nullValue is XamlNull ? null : nullValue, At(6) is { } format ? Evaluate(format) as string ?? "" : "");

            // An attribute says one thing: a value beside the binding stays code.
            return !node.Values.ContainsKey(property) && node.Bindings.TryAdd(property, binding);
        }
    }

    private XamlValue Item(ExpressionSyntax expression, Type itemType)
    {
        ExpressionSyntax item = Strip(expression);
        if (ComponentPathOrNull(item) is [var name] && Component(name) is not null)
        {
            return new XamlComponentItem(name);
        }

        XamlValue value = Value(expression, typeof(object), null, itemType);
        return value switch
        {
            XamlLiteral literal => new XamlPrimitive("String", literal.Text),
            _ => value,
        };
    }

    private object? Evaluate(ExpressionSyntax expression) => _evaluator.Evaluate(expression);

    /// <summary><c>this.splitContainer1.Panel1</c> as its parts without <c>this</c>, when it starts at a component; else null.</summary>
    private string[]? ComponentPathOrNull(ExpressionSyntax expression)
    {
        try
        {
            List<string> parts = ExpressionEvaluator.SplitName(Strip(expression));
            if (parts[0] == "this")
            {
                parts.RemoveAt(0);
            }

            return parts.Count > 0 && Component(parts[0]) is not null ? [.. parts] : null;
        }
        catch (EvaluationException)
        {
            return null;
        }
    }

    private string[] ComponentPath(ExpressionSyntax expression) => ComponentPathOrNull(expression) ?? throw new NotSupportedException($"{expression} is not a component.");

    /// <summary>An expression as a value of a property of type <paramref name="type"/>.</summary>
    private XamlValue Value(ExpressionSyntax expression, Type type, PropertyInfo? property, Type? itemType = null)
    {
        ExpressionSyntax value = Strip(expression);
        switch (value)
        {
            case LiteralExpressionSyntax literal when literal.IsKind(SyntaxKind.NullLiteralExpression):
                return new XamlNull();
            case ThisExpressionSyntax:
                return new XamlReference(_code.ClassName);
            case TypeOfExpressionSyntax typeOf:
                return new XamlTypeOf(_types.NameOf(typeOf.Type.ToString()).Name);
            case InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax { Expression: IdentifierNameSyntax { Identifier.Text: "resources" }, Name.Identifier.Text: "GetObject" or "GetString" }, ArgumentList.Arguments: [{ Expression: LiteralExpressionSyntax { Token.Value: string entry } }] }:
                return new XamlResource(entry);
            case IdentifierNameSyntax identifier when _locals.TryGetValue(identifier.Identifier.Text, out Local? local):
                local.Used = true;
                return local.IsItem && itemType is null ? new XamlReference(identifier.Identifier.Text) : new XamlInline(local.Node);
            case ArrayCreationExpressionSyntax or ImplicitArrayCreationExpressionSyntax or CollectionExpressionSyntax when type.IsArray && type.GetElementType() is { } element:
                return new XamlArray(_types.NameOf(element), [.. ItemsOf([value]).Select(e => Value(e, typeof(object), null, element) is XamlLiteral text && element == typeof(string) ? new XamlPrimitive("String", text.Text) : Value(e, typeof(object), null, element))]);
            case BaseObjectCreationExpressionSyntax creation when CreationType(creation, itemType ?? type) is { } created && NeedsParts(creation):
                return new XamlInline(Inline(SyntaxFactory.ObjectCreationExpression(SyntaxFactory.ParseTypeName(created.FullName!.Replace('+', '.')), creation.ArgumentList, creation.Initializer), created, null));
        }

        if (value is MemberAccessExpressionSyntax or IdentifierNameSyntax)
        {
            if (ComponentPathOrNull(value) is { } path)
            {
                return new XamlReference(string.Join('.', path));
            }

            if (Static(value) is { } member)
            {
                return member;
            }
        }

        object? evaluated = ExpressionEvaluator.IsTargetTyped(expression) ? _evaluator.Evaluate(expression, itemType ?? type) : Evaluate(expression);
        return FromObject(evaluated, type, property);
    }

    private Type? CreationType(BaseObjectCreationExpressionSyntax creation, Type target) => creation is ObjectCreationExpressionSyntax { Type: var type } ? _types.Resolver.Resolve(type.ToString()) : target;

    /// <summary>Whether a creation's arguments name locals, components or resources, which no evaluation gives.</summary>
    private bool NeedsParts(BaseObjectCreationExpressionSyntax creation) => creation.Initializer is not null || creation.ArgumentList?.Arguments.Any(a => IsPart(a.Expression)) == true;

    private bool IsPart(ExpressionSyntax expression) => expression.DescendantNodesAndSelf().Any(n => n is ThisExpressionSyntax || n is IdentifierNameSyntax { Identifier.Text: var name } i && DesignerCode.IsReference(i) && (name == "resources" || _locals.ContainsKey(name) || _model.Nodes.ContainsKey(name)));

    /// <summary>
    ///  A static member of the project's own types (<c>App.Properties.Resources.logo</c>), whose value the application
    ///  reads when it runs; the framework's (<c>Color.Red</c>, <c>Cursors.Hand</c>) are values.
    /// </summary>
    private XamlStatic? Static(ExpressionSyntax expression)
    {
        List<string> parts;
        try
        {
            parts = ExpressionEvaluator.SplitName(expression);
        }
        catch (EvaluationException)
        {
            return null;
        }

        if (parts.Count < 2 || parts[0] == "this")
        {
            return null;
        }

        string owner = string.Join('.', parts.Take(parts.Count - 1));
        (XamlTypeName name, Type? type) = _types.NameOf(owner);
        if (type is null)
        {
            // Not built yet: only a resource class is worth believing in.
            return parts[^2] == "Resources" ? new XamlStatic(name, parts[^1]) : null;
        }

        return type.IsEnum || type.Assembly == typeof(Control).Assembly || type.Assembly == typeof(System.Drawing.Color).Assembly || type.Assembly == typeof(System.Drawing.Font).Assembly || type.Assembly == typeof(object).Assembly
            ? null
            : new XamlStatic(name, parts[^1]);
    }

    private XamlValue FromObject(object? value, Type type, PropertyInfo? property)
    {
        if (value is null)
        {
            return new XamlNull();
        }

        if (type == typeof(object))
        {
            if (value is string text)
            {
                return new XamlLiteral(XamlTypes.ToText(text, typeof(string)));
            }

            if (XamlTypes.Primitives.ContainsKey(value.GetType().Name) && XamlTypes.Primitives[value.GetType().Name] == value.GetType())
            {
                return new XamlPrimitive(value.GetType().Name, XamlTypes.ToText(value, value.GetType()));
            }
        }
        else
        {
            try
            {
                return new XamlLiteral(XamlTypes.ToText(value, type, property));
            }
            catch (NotSupportedException) when (IsPlainObject(value.GetType()))
            {
            }
        }

        return new XamlInline(FromObject(value, null));
    }

    /// <summary>Whether elements can make the object: a public constructor without arguments, no component, no image.</summary>
    private static bool IsPlainObject(Type type) => type is { IsAbstract: false, IsVisible: true } && !typeof(IComponent).IsAssignableFrom(type) && !typeof(System.Drawing.Image).IsAssignableFrom(type)
        && !type.IsPrimitive && !type.IsEnum && type != typeof(string) && !type.IsArray && (type.IsValueType || type.GetConstructor(Type.EmptyTypes) is not null);

    /// <summary>An object by what it differs in from a new one of its type.</summary>
    private XamlNode FromObject(object value, string? name)
    {
        Type type = value.GetType();
        if (!IsPlainObject(type))
        {
            throw new NotSupportedException($"XAML cannot create a {type.Name}.");
        }

        XamlNode node = new(name, _types.NameOf(type), type);
        object other = Activator.CreateInstance(type)!;
        foreach (PropertyDescriptor descriptor in TypeDescriptor.GetProperties(type))
        {
            // An item's text is its first sub item's, which the property says too.
            if (descriptor.SerializationVisibility == DesignerSerializationVisibility.Hidden && !(value is ListViewItem && descriptor.Name == nameof(ListViewItem.Text)) || XamlTypes.Property(type, descriptor.Name) is not { } property)
            {
                continue;
            }

            object? own = descriptor.GetValue(value);
            if (XamlTypes.CanWrite(property, false))
            {
                if (descriptor.SerializationVisibility != DesignerSerializationVisibility.Content && !Equals(own, descriptor.GetValue(other)))
                {
                    node.Values[descriptor.Name] = FromObject(own, property.PropertyType, property);
                }
            }
            else if (descriptor.SerializationVisibility == DesignerSerializationVisibility.Content && own is System.Collections.IEnumerable list && XamlTypes.IsCollection(property.PropertyType))
            {
                // A list view item's first sub item is the item's own text.
                List<XamlValue> items = [.. list.Cast<object?>().Skip(value is ListViewItem && descriptor.Name == nameof(ListViewItem.SubItems) ? 1 : 0).Select(i => FromObject(i, typeof(object), null)).Select(i => i is XamlLiteral text ? new XamlPrimitive("String", text.Text) : i)];
                if (items.Count > 0)
                {
                    node.Items[descriptor.Name] = items;
                }
            }
        }

        return node;
    }

    /// <summary>
    ///  An inline object from its creation: what its constructor gives it, and of the arguments that name locals, components
    ///  or resources, the properties they are for: <c>new TreeNode("Orders", new TreeNode[] { treeNode1 })</c>.
    /// </summary>
    private XamlNode Inline(ObjectCreationExpressionSyntax creation, Type type, string? name)
    {
        List<ExpressionSyntax> arguments = [.. creation.ArgumentList?.Arguments.Select(a => a.NameColon is null ? a.Expression : throw new NotSupportedException("Named arguments are not read.")) ?? []];
        List<(string Property, ExpressionSyntax Value, bool Items)> parts = [];
        ObjectCreationExpressionSyntax plain = creation;
        if (NeedsParts(creation))
        {
            List<ArgumentSyntax> rest = [];
            foreach (ExpressionSyntax argument in arguments)
            {
                if (!IsPart(argument))
                {
                    rest.Add(SyntaxFactory.Argument(argument));
                    continue;
                }

                ExpressionSyntax value = Strip(argument);
                IReadOnlyList<ExpressionSyntax> items = ItemsOf([value]);
                if (!ReferenceEquals(items.FirstOrDefault(), value) && ElementType(value) is { } element)
                {
                    PropertyInfo list = type.GetProperties().FirstOrDefault(p => XamlTypes.IsCollection(p.PropertyType) && !XamlTypes.CanWrite(p, false) && XamlTypes.ItemType(p.PropertyType) == element)
                        ?? throw new NotSupportedException($"{type.Name} has no list of {element.Name}.");
                    parts.Add((list.Name, value, true));
                }
                else if (value is IdentifierNameSyntax { Identifier.Text: var local } && _locals.TryGetValue(local, out Local? used)
                    && type.GetProperties().SingleOrDefault(p => p.PropertyType == used.Node.Type && XamlTypes.CanWrite(p, false)) is { } single)
                {
                    parts.Add((single.Name, value, false));
                }
                else
                {
                    throw new NotSupportedException($"{argument} is not a value.");
                }
            }

            plain = creation.WithArgumentList(SyntaxFactory.ArgumentList(SyntaxFactory.SeparatedList(rest))).WithInitializer(null);
        }

        XamlNode node = FromObject(Evaluate(plain)!, name);
        foreach ((string property, ExpressionSyntax value, bool items) in parts)
        {
            if (items)
            {
                Collection(node, property).AddRange([.. ItemsOf([value]).Select(e => Item(e, ElementType(value)!))]);
            }
            else
            {
                node.Values[property] = Value(value, type.GetProperty(property)!.PropertyType, null);
            }
        }

        foreach (ExpressionSyntax set in creation.Initializer?.Expressions ?? default)
        {
            if (set is not AssignmentExpressionSyntax { Left: IdentifierNameSyntax { Identifier.Text: var property }, Right: var value } || value is InitializerExpressionSyntax)
            {
                throw new NotSupportedException("The initializer is not a list of properties.");
            }

            Assign(node, "", property, value);
        }

        return node;
    }

    private Type? ElementType(ExpressionSyntax array) => array is ArrayCreationExpressionSyntax { Type.ElementType: var element } ? _types.Resolver.Resolve(element.ToString()) : null;

    private sealed class Scope(TypeResolver types) : IEvaluationScope
    {
        public TypeResolver Types => types;

        public object Root { get; } = new();

        public bool TryGetVariable(string name, out object? value)
        {
            value = null;
            return false;
        }
    }
}
