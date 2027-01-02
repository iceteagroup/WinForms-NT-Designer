// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.ComponentModel;
using System.Reflection;
using System.Windows.Forms;
using System.Xml;
using System.Xml.Linq;

namespace WinFormsNT.Designer.Serialization.Xaml;

/// <summary>Something of the XAML the designer does not show: it stays in the file as it is written.</summary>
public sealed record XamlProblem(int Line, int Column, string Message);

/// <summary>
///  Reads a XAML design as winforms-nt's XamlLoader does, and where each part of it is written. What cannot be read is
///  reported and left out of the model.
/// </summary>
internal sealed class XamlReader
{
    private static readonly XNamespace X = XamlTypes.XNamespace;
    private static readonly XNamespace Compatibility = "http://schemas.openxmlformats.org/markup-compatibility/2006";

    private readonly XamlTypes _types;
    private readonly Func<string, bool> _declared;
    private readonly HashSet<string> _ignorable = new(StringComparer.Ordinal);
    private readonly Dictionary<string, XamlElementSpan> _named = new(StringComparer.Ordinal);

    private XamlReader(XamlTextDocument document, XamlTypes types, Func<string, bool> declared)
    {
        Document = document;
        _types = types;
        _declared = declared;
        Model = new XamlModel(types.ClassName);
    }

    public XamlTextDocument Document { get; }

    /// <summary>Every <c>x:Name</c> of the document.</summary>
    public IReadOnlySet<string> Names => _named.Keys.ToHashSet(StringComparer.Ordinal);

    public XamlModel Model { get; }

    public List<XamlProblem> Problems { get; } = [];

    /// <summary>The element of each component.</summary>
    public Dictionary<string, XamlElementSpan> Elements { get; } = new(StringComparer.Ordinal);

    /// <summary>The components without an x:Name, by the name the designer gives them.</summary>
    public List<(XamlElementSpan Element, string Name)> Unnamed { get; } = [];

    /// <summary>Where a member is written: a <see cref="XamlAttributeSpan"/> or the <see cref="XamlElementSpan"/> of its property element.</summary>
    public Dictionary<(XamlNode Node, string Key), object> Members { get; } = [];

    /// <summary>The property element of an object the node holds (<c>Panel1</c>), by path.</summary>
    public Dictionary<(XamlNode Node, string Path), XamlElementSpan> Contents { get; } = [];

    /// <summary>The element whose children are a collection's items, and the items' elements, one for each item of the model.</summary>
    public Dictionary<(XamlNode Node, string Path), (XamlElementSpan Container, List<XamlElementSpan> Items)> Collections { get; } = [];

    /// <summary>The <c>&lt;Form.Components&gt;</c> element.</summary>
    public XamlElementSpan? Components { get; private set; }

    public static string ValueKey(string path) => "=" + path;

    public static string EventKey(string path) => "+" + path;

    public static string ExtenderKey(string key) => "@" + key;

    /// <param name="document">The file.</param>
    /// <param name="types">The types of the project.</param>
    /// <param name="declared">Whether the class declares a field of the name.</param>
    public static XamlReader Read(XamlTextDocument document, XamlTypes types, Func<string, bool> declared)
    {
        XamlReader reader = new(document, types, declared);
        reader.ReadRoot();
        return reader;
    }

    private void Problem(IXmlLineInfo at, string message) => Problems.Add(new XamlProblem(at.LineNumber, at.LinePosition, message));

    /// <summary>Reads a part; what it cannot read is reported at it.</summary>
    private void Try(IXmlLineInfo at, Action read)
    {
        try
        {
            read();
        }
        catch (Exception e) when (e is FormatException or NotSupportedException or TargetInvocationException or ArgumentException or InvalidOperationException)
        {
            Problem(at, (e as TargetInvocationException)?.InnerException?.Message ?? e.Message);
        }
    }

    private void ReadRoot()
    {
        XamlElementSpan root = Document.Root;
        foreach (string prefix in ((string?)root.X.Attribute(Compatibility + "Ignorable") ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (root.X.GetNamespaceOfPrefix(prefix) is { } ignored)
            {
                _ignorable.Add(ignored.NamespaceName);
            }
        }

        foreach (XamlElementSpan element in All(root))
        {
            if ((string?)element.X.Attribute(X + "Name") is { Length: > 0 } name && !_named.TryAdd(name, element))
            {
                Problem(element.X, $"The name {name} is used more than once.");
            }
        }

        if ((string?)root.X.Attribute(X + "Class") is { } written && written[(written.LastIndexOf('.') + 1)..] != _types.ClassName)
        {
            Problem(root.X, $"x:Class is {written}, not {_types.ClassName}.");
        }

        Model.Localizable = string.Equals((string?)root.X.Attribute(X + "Localizable"), "True", StringComparison.OrdinalIgnoreCase);
        XamlNode node = Model.Add(new XamlNode(null, _types.NameOf(_types.RootType), _types.RootType) { IsComponent = true, Line = root.Line }, XamlModel.Root);
        Elements[XamlModel.Root] = root;
        ReadMembers(root, node, "", _types.RootType, isNew: false);
    }

    private static IEnumerable<XamlElementSpan> All(XamlElementSpan element) => element.Children.SelectMany(All).Prepend(element);

    private bool IsIgnored(XName name) => _ignorable.Contains(name.NamespaceName);

    private static XamlTypeName TypeName(XNamespace ns, string name)
    {
        if (ns == X)
        {
            return XamlTypes.Primitives.ContainsKey(name) ? new XamlTypeName("System", name, "System.Runtime") : throw new NotSupportedException($"Unknown type x:{name}.");
        }

        if (ns == XamlTypes.DefaultNamespace)
        {
            return new XamlTypeName("System.Windows.Forms", name, "System.Windows.Forms");
        }

        const string Prefix = "clr-namespace:";
        string[] parts = ns.NamespaceName.Split(';');
        if (!parts[0].StartsWith(Prefix, StringComparison.Ordinal))
        {
            throw new NotSupportedException(ns.NamespaceName.Length == 0 ? $"The default XML namespace is missing: xmlns=\"{XamlTypes.DefaultNamespace}\"." : $"Unknown XML namespace \"{ns.NamespaceName}\".");
        }

        string? assembly = parts.Skip(1).Select(p => p.Trim()).Where(p => p.StartsWith("assembly=", StringComparison.Ordinal)).Select(p => p["assembly=".Length..].Trim()).FirstOrDefault();
        return new XamlTypeName(parts[0][Prefix.Length..].Trim() is { Length: > 0 } clr ? clr : null, name, assembly);
    }

    /// <summary>A type as the model names it, with the assembly it is found in.</summary>
    private (XamlTypeName Name, Type? Type) Find(XNamespace ns, string name)
    {
        XamlTypeName written = TypeName(ns, name);
        return _types.Resolve(written) is { } type ? (_types.NameOf(type), type) : (written, null);
    }

    private (XamlTypeName Name, Type? Type) Find(XElement element)
    {
        (XamlTypeName name, Type? type) = Find(element.Name.Namespace, element.Name.LocalName);
        return type is null && XamlTypes.IsDefault(name) ? throw new NotSupportedException($"Unknown element <{element.Name.LocalName}>.") : (name, type);
    }

    /// <param name="element">The element.</param>
    /// <param name="tray">Whether it stands in the Components element.</param>
    /// <returns>The object; a component is in the model already.</returns>
    private XamlNode ReadObject(XamlElementSpan element, bool tray = false)
    {
        (XamlTypeName typeName, Type? type) = Find(element.X);
        string? name = (string?)element.X.Attribute(X + "Name");
        bool component = type is null ? tray || name is not null && !_named.ContainsKey(name) || _declared(name ?? "") || element.X.Parent?.Name.LocalName.Contains('.', StringComparison.Ordinal) == false : typeof(IComponent).IsAssignableFrom(type);
        if (type is null)
        {
            Problem(element.X, $"{typeName.FullName} was not found in the project's build. Build the project to see it.");
        }

        bool inherited = false;
        if (component && name is not null && !_declared(name) && _types.InheritedComponent(name) is { } baseType)
        {
            inherited = true;
            if (type is not null && !baseType.IsAssignableFrom(type) && !type.IsAssignableFrom(baseType))
            {
                throw new NotSupportedException($"{name} is a {baseType.Name} of the base class and cannot become a {type.Name}.");
            }
        }

        if (component && name is null)
        {
            string stem = char.ToLowerInvariant(typeName.Name[0]) + typeName.Name[1..].Replace(".", "", StringComparison.Ordinal);
            name = Enumerable.Range(1, int.MaxValue).Select(n => stem + n).First(n => !_named.ContainsKey(n) && !Model.Nodes.ContainsKey(n) && !_declared(n) && _types.InheritedComponent(n) is null);
            Unnamed.Add((element, name));
        }

        XamlNode node = new(name, typeName, type) { IsComponent = component, Inherited = inherited, Line = element.Line };
        if (component)
        {
            if (!Model.Nodes.TryAdd(name!, node))
            {
                throw new NotSupportedException($"The name {name} is used more than once.");
            }

            Model.Nodes.Remove(name!);
            Model.Add(node);
            Elements[name!] = element;
        }

        ReadMembers(element, node, "", type ?? (component ? typeof(Control) : typeof(object)), isNew: !inherited);
        return node;
    }

    /// <summary>Reads the attributes and the child elements of an object, or of one it holds (<paramref name="prefix"/>: <c>Panel1.</c>).</summary>
    private void ReadMembers(XamlElementSpan element, XamlNode node, string prefix, Type type, bool isNew)
    {
        foreach (XamlAttributeSpan attribute in element.Attributes)
        {
            XName name = attribute.X.Name;
            if (attribute.X.IsNamespaceDeclaration || name.Namespace == XNamespace.Xml || name.Namespace == Compatibility || IsIgnored(name))
            {
                continue;
            }

            Try(attribute.X, () =>
            {
                if (name.Namespace == X)
                {
                    if (name.LocalName == "ChildIndex" && prefix.Length == 0 && node.IsComponent)
                    {
                        // Its collection is the one the element stands in (AddItems).
                        node.ChildIndex = int.Parse(attribute.X.Value, System.Globalization.CultureInfo.InvariantCulture);
                        Members[(node, "ChildIndex")] = attribute;
                    }
                    else if (name.LocalName is not ("Name" or "Class" or "Localizable"))
                    {
                        throw new NotSupportedException($"x:{name.LocalName} is not valid here.");
                    }

                    return;
                }

                ReadAttribute(attribute, node, prefix, type);
            });
        }

        List<XamlElementSpan> controls = [];
        foreach (XamlElementSpan child in element.Children.Where(c => !IsIgnored(c.X.Name)))
        {
            Try(child.X, () =>
            {
                if (!ReadPropertyElement(child, node, prefix, type, isNew))
                {
                    controls.Add(child);
                }
            });
        }

        if (typeof(Control).IsAssignableFrom(type))
        {
            ReadItems(element, controls, node, prefix + "Controls", isNew, isControls: true);
        }
        else
        {
            controls.ForEach(c => Problem(c.X, $"{type.Name} has no child controls."));
        }
    }

    private static string First(string path) => path.IndexOf('.', StringComparison.Ordinal) is var dot and > 0 ? path[..dot] : path;

    private bool IsRootMember(XamlNode node, string prefix) => prefix.Length == 0 && ReferenceEquals(node, Model.Nodes[XamlModel.Root]);

    private void ReadAttribute(XamlAttributeSpan attribute, XamlNode node, string prefix, Type type)
    {
        string name = attribute.X.Name.LocalName;
        string value = attribute.X.Value;
        if (name.Contains('.', StringComparison.Ordinal))
        {
            string first = First(name);
            if (_named.ContainsKey(first) || attribute.X.Name.Namespace != XNamespace.None || XamlTypes.Property(type, first, IsRootMember(node, prefix)) is null)
            {
                ReadExtender(attribute, attribute.X, node, name, (t, p) => Text(attribute.X, value, t, p));
                return;
            }

            // Panel1.BackColor="White": a member of the object a property holds.
            string[] parts = name.Split('.');
            foreach (string part in parts[..^1])
            {
                PropertyInfo content = XamlTypes.Property(type, part, IsRootMember(node, prefix)) ?? throw new NotSupportedException($"{type.Name} has no property {part}.");
                type = content.PropertyType.IsValueType || content.PropertyType == typeof(string) ? throw new NotSupportedException($"{part} is a value and its members cannot be set. Set {part}.") : content.PropertyType;
                prefix += part + ".";
            }

            name = parts[^1];
            if (XamlTypes.Event(type, name) is not null)
            {
                throw new NotSupportedException($"The event of a part is set on the part's own element: <{node.TypeName.Name}.{parts[0]} {name}=\"...\">.");
            }
        }

        string path = prefix + name;
        if (XamlTypes.Property(type, name, IsRootMember(node, prefix)) is { } property)
        {
            if (XamlMarkup.IsMarkup(value) && XamlMarkup.Parse(value) is { Name: "Binding" } binding)
            {
                node.Bindings[path] = Binding(attribute.X, binding, property);
            }
            else
            {
                Set(node, path, property, Text(attribute.X, value, property.PropertyType, property));
            }

            Members[(node, ValueKey(path))] = attribute;
            node.Lines[path] = ((IXmlLineInfo)attribute.X).LineNumber;
        }
        else if (XamlTypes.Event(type, name) is not null)
        {
            node.Events[path] = value.Trim();
            Members[(node, EventKey(path))] = attribute;
            node.Lines[path] = ((IXmlLineInfo)attribute.X).LineNumber;
        }
        else
        {
            throw new NotSupportedException($"{type.Name} has no property or event {name}.");
        }
    }

    private void Set(XamlNode node, string path, PropertyInfo property, XamlValue value)
    {
        if (!XamlTypes.CanWrite(property, IsRootMember(node, path.Contains('.', StringComparison.Ordinal) ? "." : "")))
        {
            throw new NotSupportedException($"{property.Name} is read-only.");
        }

        // The name the loader gives anyway.
        if (path == "Name" && node.IsComponent && value is XamlLiteral { Text: var name } && name == (node.Name ?? _types.ClassName) && !node.Inherited)
        {
            return;
        }

        node.Values[path] = value;
    }

    private void ReadExtender(object span, XObject source, XamlNode node, string name, Func<Type, PropertyInfo?, XamlValue> read)
    {
        int dot = name.LastIndexOf('.');
        string provider = name[..dot], property = name[(dot + 1)..];
        XElement element = source as XElement ?? source.Parent!;
        XNamespace written = source is XAttribute attribute ? attribute.Name.Namespace == XNamespace.None ? element.GetDefaultNamespace() : attribute.Name.Namespace : element.Name.Namespace;
        XamlNode? parent = ParentOf(node);
        XamlExtender extender;
        MethodInfo setter;
        if (_named.TryGetValue(provider, out XamlElementSpan? named) || _types.InheritedComponent(provider) is not null)
        {
            Type providerType = (named is null ? _types.InheritedComponent(provider) : Find(named.X).Type) ?? throw new NotSupportedException($"The type of {provider} is not in the project's build.");
            setter = XamlTypes.ExtenderSetter(providerType, property, node.Type) ?? throw new NotSupportedException($"{provider} does not provide the property {property}.");
            XamlValue value = read(setter.GetParameters()[1].ParameterType, null);
            extender = parent?.Name == provider && typeof(Control).IsAssignableFrom(providerType) ? new XamlExtender(null, _types.NameOf(setter.DeclaringType!), property, value) : new XamlExtender(provider, null, property, value);
        }
        else
        {
            Type container = Find(written, provider).Type ?? throw new NotSupportedException($"{provider} is not a property, a component or the class of a container.");
            if (parent?.Type is null || !container.IsAssignableFrom(parent.Type))
            {
                throw new NotSupportedException($"The element is not in a {container.Name}.");
            }

            setter = XamlTypes.ExtenderSetter(parent.Type, property, node.Type) ?? throw new NotSupportedException($"{container.Name} does not provide the property {property}.");
            extender = new XamlExtender(null, _types.NameOf(setter.DeclaringType!), property, read(setter.GetParameters()[1].ParameterType, null));
        }

        node.Extenders[extender.Key] = extender;
        Members[(node, ExtenderKey(extender.Key))] = span;
        node.Lines[ExtenderKey(extender.Key)] = ((IXmlLineInfo)source).LineNumber;
    }

    private readonly Stack<XamlNode> _parents = new();

    private XamlNode? ParentOf(XamlNode node) => _parents.FirstOrDefault(p => !ReferenceEquals(p, node));

    private bool ReadPropertyElement(XamlElementSpan element, XamlNode node, string prefix, Type type, bool isNew)
    {
        string name = element.X.Name.LocalName;
        int dot = name.LastIndexOf('.');
        if (dot < 1)
        {
            return false;
        }

        string owner = name[..dot], member = name[(dot + 1)..];
        Type? ownerType = _named.ContainsKey(owner) ? null : TypeOrNull(element.X, owner);
        if (ownerType is null || !ownerType.IsAssignableFrom(type))
        {
            if (ownerType?.GetNestedType(member) is not null)
            {
                return false;
            }

            ReadExtender(element, element.X, node, name, (t, p) => Value(element, t, p));
            return true;
        }

        bool isRoot = IsRootMember(node, prefix);
        if (isRoot && member == "Components")
        {
            Components = element;
            foreach (XamlElementSpan child in element.Children.Where(c => !IsIgnored(c.X.Name)))
            {
                Try(child.X, () => ReadObject(child, tray: true));
            }

            return true;
        }

        if (XamlTypes.Property(type, member, isRoot) is not { } property)
        {
            return ownerType.GetNestedType(member) is not null ? false : throw new NotSupportedException($"{type.Name} has no property {member}.");
        }

        string path = prefix + member;
        List<XamlElementSpan> children = [.. element.Children.Where(c => !IsIgnored(c.X.Name))];
        bool hasAttributes = element.Attributes.Any(a => !a.X.IsNamespaceDeclaration && a.X.Name.Namespace != XNamespace.Xml && a.X.Name != X + "Clear" && !IsIgnored(a.X.Name));
        bool canWrite = XamlTypes.CanWrite(property, isRoot);
        if (!property.PropertyType.IsArray && XamlTypes.IsCollection(property.PropertyType) && !hasAttributes
            && !(canWrite && children.Count == 1 && property.PropertyType.IsAssignableFrom(TypeOrNull(children[0].X, children[0].X.Name.LocalName) ?? typeof(void))))
        {
            if (element.X.Attribute(X + "Clear") is { } clear)
            {
                Problem(clear, "The items of the base class that x:Clear removes are shown.");
            }

            ReadItems(element, children, node, path, isNew, isControls: typeof(Control.ControlCollection).IsAssignableFrom(property.PropertyType));
            return true;
        }

        node.Lines[path] = element.Line;
        if (canWrite && !hasAttributes)
        {
            Set(node, path, property, Value(element, property.PropertyType, property));
            Members[(node, ValueKey(path))] = element;
            return true;
        }

        if (property.PropertyType.IsValueType || property.PropertyType == typeof(string))
        {
            throw new NotSupportedException($"{member} is read-only.");
        }

        Contents[(node, path)] = element;
        ReadMembers(element, node, path + ".", property.PropertyType, isNew);
        return true;
    }

    private Type? TypeOrNull(XElement element, string name)
    {
        try
        {
            return Find(element.Name.Namespace, name).Type;
        }
        catch (NotSupportedException)
        {
            return null;
        }
    }

    private void ReadItems(XamlElementSpan container, List<XamlElementSpan> elements, XamlNode node, string path, bool isNew, bool isControls)
    {
        List<XamlValue> items = [];
        List<XamlElementSpan> spans = [];
        Collections[(node, path)] = (container, spans);
        _parents.Push(node);
        try
        {
            foreach (XamlElementSpan element in elements)
            {
                Try(element.X, () =>
                {
                    XamlValue item = ValueElement(element, typeof(object));
                    if (item is XamlInline { Node: { IsComponent: true } component })
                    {
                        if (component.ChildIndex is not null)
                        {
                            component.ChildIndexIn = isControls ? (node.Name ?? XamlModel.Root, path) : throw new NotSupportedException("x:ChildIndex is for controls.");
                        }

                        if (component.Inherited && !isNew)
                        {
                            // It stays where the base class put it.
                            return;
                        }

                        item = new XamlComponentItem(component.Name!);
                    }

                    items.Add(item is XamlLiteral text ? new XamlPrimitive("String", text.Text) : item);
                    spans.Add(element);
                });
            }
        }
        finally
        {
            _parents.Pop();
        }

        if (items.Count > 0)
        {
            node.Items[path] = items;
            node.Lines.TryAdd(path, container.Line);
        }
    }

    private static string TextOf(XElement element)
    {
        string text = string.Concat(element.Nodes().OfType<XText>().Select(t => t.Value));
        return element.AncestorsAndSelf().Select(e => (string?)e.Attribute(XNamespace.Xml + "space")).FirstOrDefault(s => s is not null) == "preserve" ? text : text.Trim();
    }

    /// <summary>The content of a property element.</summary>
    private XamlValue Value(XamlElementSpan element, Type type, PropertyInfo? property)
    {
        List<XamlElementSpan> children = [.. element.Children.Where(c => !IsIgnored(c.X.Name))];
        if (children.Count == 0)
        {
            return Text(element.X, TextOf(element.X), type, property);
        }

        if (type.IsArray)
        {
            return new XamlArray(_types.NameOf(type.GetElementType()!), [.. children.Select(c => ValueElement(c, type.GetElementType()!)).Select(v => v is XamlLiteral text && type == typeof(string[]) ? new XamlPrimitive("String", text.Text) : v)]);
        }

        return children.Count == 1 ? ValueElement(children[0], type) : throw new NotSupportedException($"<{element.Name}> takes one element.");
    }

    /// <summary>An element as a value: an object, <c>&lt;x:Int32&gt;5&lt;/x:Int32&gt;</c>, or a markup extension.</summary>
    private XamlValue ValueElement(XamlElementSpan element, Type type)
    {
        XName name = element.X.Name;
        string text = TextOf(element.X);
        if (IsMarkupName(name.Namespace, name.LocalName) && name.LocalName != "Binding")
        {
            return Markup(element.X, new XamlMarkup(name.LocalName, text.Length > 0 ? [text] : [], []), name.Namespace, type);
        }

        if (name.Namespace == X && XamlTypes.Primitives.TryGetValue(name.LocalName, out Type? primitive))
        {
            return Text(element.X, text, primitive, null) is XamlLiteral literal
                ? primitive == typeof(string) && (type == typeof(string) || type == typeof(object)) ? literal : new XamlPrimitive(name.LocalName, literal.Text)
                : throw new NotSupportedException("The value is not a text.");
        }

        if (!element.X.HasElements && !element.X.HasAttributes && text.Length > 0 && Find(element.X).Type is { } converted)
        {
            // <Padding>3</Padding>: the text of the type's converter.
            return type == typeof(object) ? throw new NotSupportedException($"The designer does not read a {converted.Name} written as text here.") : Text(element.X, text, converted, null);
        }

        return new XamlInline(ReadObject(element));
    }

    private static bool IsMarkupName(XNamespace ns, string name)
        => ns == X ? name is "Reference" or "Static" or "Type" or "Null" : ns == XamlTypes.DefaultNamespace && name is "Resource" or "Binding";

    private XamlValue Text(XObject source, string text, Type type, PropertyInfo? property)
    {
        if (XamlMarkup.IsMarkup(text))
        {
            XamlMarkup markup = XamlMarkup.Parse(text);
            return Markup(source, markup, NamespaceOf(source, markup.Name, out string name), type, name);
        }

        text = XamlMarkup.Unescape(text);
        if (type.IsArray)
        {
            return ArrayOf(text, type.GetElementType()!);
        }

        if (type == typeof(object))
        {
            return new XamlLiteral(text);
        }

        return XamlTypes.FromText(text, type, property) is { } value ? new XamlLiteral(XamlTypes.ToText(value, type, property)) : new XamlNull();
    }

    /// <summary>An array as one text: items separated by commas, in single quotes when they contain one; <c>+</c> joins the flags of an enumeration.</summary>
    private XamlArray ArrayOf(string text, Type itemType)
    {
        List<XamlValue> items = [];
        for (int position = 0; position < text.Length; position++)
        {
            while (position < text.Length && char.IsWhiteSpace(text[position]))
            {
                position++;
            }

            string item;
            int end;
            if (position < text.Length && text[position] == '\'')
            {
                end = text.IndexOf('\'', position + 1);
                item = end < 0 ? throw new FormatException("The closing quote is missing.") : text[(position + 1)..end];
                end = text.IndexOf(',', end) is var comma and >= 0 ? comma : text.Length;
            }
            else
            {
                end = text.IndexOf(',', position) is var comma and >= 0 ? comma : text.Length;
                item = text[position..end].Trim();
            }

            position = end;
            object value = XamlTypes.FromText(itemType.IsEnum ? item.Replace('+', ',') : item, itemType) ?? throw new FormatException("An item is empty.");
            items.Add(XamlTypes.Primitives.ContainsKey(itemType.Name) ? new XamlPrimitive(itemType.Name, XamlTypes.ToText(value, itemType)) : throw new NotSupportedException($"The designer does not read an array of {itemType.Name} written as text."));
        }

        return new XamlArray(_types.NameOf(itemType), items);
    }

    private static XNamespace NamespaceOf(XObject source, string qualified, out string name)
    {
        XElement element = source as XElement ?? source.Parent!;
        int colon = qualified.IndexOf(':');
        name = qualified[(colon + 1)..];
        return colon < 0 ? element.GetDefaultNamespace() : element.GetNamespaceOfPrefix(qualified[..colon]) ?? throw new NotSupportedException($"The prefix {qualified[..colon]} is not declared.");
    }

    private XamlValue Markup(XObject source, XamlMarkup markup, XNamespace ns, Type type, string? name = null)
    {
        name ??= markup.Name;
        if (!IsMarkupName(ns, name) || name == "Binding")
        {
            throw new NotSupportedException($"Unknown markup extension {{{markup.Name}}}.");
        }

        if (name == "Null")
        {
            return new XamlNull();
        }

        if (markup is not { Positional: [string argument], Named.Count: 0 })
        {
            throw new NotSupportedException($"{{{markup.Name}}} needs one name.");
        }

        switch (name)
        {
            case "Resource":
                return new XamlResource(argument);

            case "Type":
                return new XamlTypeOf(Find(NamespaceOf(source, argument, out string typeName), typeName).Name);

            case "Static":
                int dot = argument.LastIndexOf('.');
                XNamespace owner = NamespaceOf(source, dot < 1 ? throw new NotSupportedException("{x:Static} needs a type and a member.") : argument[..dot], out string ownerName);
                (XamlTypeName declaring, Type? declaringType) = Find(owner, ownerName);
                if (declaringType is not null && XamlTypes.IsDefault(declaring) && declaringType.GetProperty(argument[(dot + 1)..], BindingFlags.Static | BindingFlags.Public)?.GetValue(null) is { } value && type.IsInstanceOfType(value))
                {
                    // A framework's value (SystemColors.Window, Cursors.Hand), which code reads as a value.
                    return new XamlLiteral(XamlTypes.ToText(value, type));
                }

                return new XamlStatic(declaring, argument[(dot + 1)..]);

            default:
                string first = First(argument);
                return first == _types.ClassName || _named.ContainsKey(first) || _types.InheritedComponent(first) is not null ? new XamlReference(argument) : throw new NotSupportedException($"There is no component named {first}.");
        }
    }

    private XamlBinding Binding(XAttribute source, XamlMarkup markup, PropertyInfo property)
    {
        XamlValue Argument(object value, Type type) => value is XamlMarkup nested
            ? Markup(source, nested, NamespaceOf(source, nested.Name, out string name), type, name)
            : XamlTypes.FromText((string)value, type) is { } read ? new XamlLiteral(XamlTypes.ToText(read, type)) : new XamlNull();

        string member = markup.Positional is [string path] ? path : markup.Positional.Count == 0 ? "" : throw new NotSupportedException("{Binding} takes one data member.");
        XamlValue? origin = null, nullValue = null;
        string? updateMode = null, controlUpdateMode = null;
        string format = "";
        bool formatting = false;
        foreach ((string key, object value) in markup.Named)
        {
            switch (key)
            {
                case "Path":
                    member = (string)value;
                    break;
                case "Source" when value is XamlMarkup:
                    origin = Argument(value, typeof(object));
                    break;
                case "FormattingEnabled":
                    formatting = bool.Parse((string)value);
                    break;
                case "DataSourceUpdateMode":
                    updateMode = Enum.Parse<DataSourceUpdateMode>((string)value) is var mode and not DataSourceUpdateMode.OnValidation ? mode.ToString() : null;
                    break;
                case "ControlUpdateMode":
                    controlUpdateMode = Enum.Parse<ControlUpdateMode>((string)value) is var control and not ControlUpdateMode.OnPropertyChanged ? control.ToString() : null;
                    break;
                case "FormatString":
                    format = (string)value;
                    break;
                case "NullValue":
                    nullValue = Argument(value, property.PropertyType) is var given and not XamlNull ? given : null;
                    break;
                default:
                    throw new NotSupportedException($"The designer does not read the argument {key} of {{Binding}}.");
            }
        }

        return new XamlBinding(origin ?? throw new NotSupportedException("{Binding} needs a Source: Source={x:Reference bindingSource1}."), member, formatting, updateMode, nullValue, format, controlUpdateMode is null ? null : throw new NotSupportedException("The designer does not read ControlUpdateMode."));
    }
}
