// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Text;

namespace WinFormsNT.Designer.Serialization.Xaml;

/// <summary>A value of the design, as XAML can say it.</summary>
internal abstract record XamlValue;

/// <summary>The text the property's type converter reads, in the invariant culture: <c>75, 23</c>.</summary>
internal sealed record XamlLiteral(string Text) : XamlValue;

/// <summary><c>{x:Null}</c>.</summary>
internal sealed record XamlNull : XamlValue;

/// <summary>A component, or a property of one: <c>{x:Reference splitContainer1.Panel1}</c>; the root by its class name.</summary>
internal sealed record XamlReference(string Path) : XamlValue;

/// <summary>A static member: <c>{x:Static p:Resources.logo}</c>.</summary>
internal sealed record XamlStatic(XamlTypeName Type, string Member) : XamlValue;

/// <summary><c>{x:Type local:Customer}</c>.</summary>
internal sealed record XamlTypeOf(XamlTypeName Type) : XamlValue;

/// <summary>An entry of the form's .resx: <c>{Resource button1.Image}</c>.</summary>
internal sealed record XamlResource(string Name) : XamlValue;

/// <summary>A value whose type the place does not give: <c>&lt;x:Int32&gt;5&lt;/x:Int32&gt;</c>.</summary>
internal sealed record XamlPrimitive(string Type, string Text) : XamlValue;

/// <summary>An array: a property element with its items.</summary>
internal sealed record XamlArray(XamlTypeName ItemType, IReadOnlyList<XamlValue> Items) : XamlValue;

/// <summary>An object that is no component, written where it is used: a tree node, a cell style.</summary>
internal sealed record XamlInline(XamlNode Node) : XamlValue;

/// <summary>A component as the item of a collection: its element stands there.</summary>
internal sealed record XamlComponentItem(string Name) : XamlValue;

/// <summary>
///  A type by its CLR name: namespace, name (nested types with dots) and assembly, null for winforms-nt's own and the
///  project's.
/// </summary>
internal sealed record XamlTypeName(string? Namespace, string Name, string? Assembly)
{
    public string FullName => string.IsNullOrEmpty(Namespace) ? Name : $"{Namespace}.{Name}";
}

/// <summary>A data binding of a control's property.</summary>
internal sealed record XamlBinding(XamlValue Source, string Member, bool FormattingEnabled, string? UpdateMode, XamlValue? NullValue, string FormatString, string? ControlUpdateMode = null);

/// <summary>A component or an inline object of the design. The keys of the dictionaries are member paths (<c>Text</c>, <c>Panel1.BackColor</c>).</summary>
internal sealed class XamlNode(string? name, XamlTypeName typeName, Type? type)
{
    public string? Name { get; } = name;

    public XamlTypeName TypeName { get; } = typeName;

    /// <summary>The type, or null when the project's build does not have it (yet).</summary>
    public Type? Type { get; } = type;

    /// <summary>Whether a base class created the component.</summary>
    public bool Inherited { get; init; }

    public bool IsComponent { get; init; }

    public SortedDictionary<string, XamlValue> Values { get; } = new(StringComparer.Ordinal);

    /// <summary>The extended properties: <c>toolTip1.ToolTip</c>, and the containers' by their class, <c>System.Windows.Forms.TableLayoutPanel.Column</c>.</summary>
    public SortedDictionary<string, XamlExtender> Extenders { get; } = new(StringComparer.Ordinal);

    public SortedDictionary<string, string> Events { get; } = new(StringComparer.Ordinal);

    public SortedDictionary<string, XamlBinding> Bindings { get; } = new(StringComparer.Ordinal);

    public SortedDictionary<string, List<XamlValue>> Items { get; } = new(StringComparer.Ordinal);

    /// <summary>The place in the parent's children, when the design sets it (<c>Controls.SetChildIndex</c>).</summary>
    public int? ChildIndex { get; set; }

    /// <summary>The collection <see cref="ChildIndex"/> counts in: the parent's name and the path (<c>panel1</c>, <c>Controls</c>).</summary>
    public (string Parent, string Path)? ChildIndexIn { get; set; }

    /// <summary>The line of the element in the XAML, or 0.</summary>
    public int Line { get; init; }

    /// <summary>The lines of the members in the XAML, by key.</summary>
    public Dictionary<string, int> Lines { get; } = new(StringComparer.Ordinal);

    public bool IsEmpty => Values.Count + Extenders.Count + Events.Count + Bindings.Count + Items.Count == 0 && ChildIndex is null;
}

/// <summary>An extended property: the component that provides it, or null for a container of the class <see cref="Class"/>.</summary>
internal sealed record XamlExtender(string? Provider, XamlTypeName? Class, string Property, XamlValue Value)
{
    public string Key => $"{Provider ?? Class!.FullName}.{Property}";
}

/// <summary>What InitializeComponent does, or the XAML says, without the way either writes it: two designs with the same <see cref="Dump()"/> are the same.</summary>
internal sealed class XamlModel(string className)
{
    /// <summary>The name of the root's node.</summary>
    public const string Root = "this";

    public string ClassName { get; } = className;

    /// <summary>The components by name, in the order they are created; the root is <see cref="Root"/>.</summary>
    public Dictionary<string, XamlNode> Nodes { get; } = new(StringComparer.Ordinal);

    private readonly List<string> _order = [];

    public IReadOnlyList<string> Order => _order;

    public bool Localizable { get; set; }

    public XamlNode Add(XamlNode node, string? name = null)
    {
        name ??= node.Name!;
        Nodes.Add(name, node);
        _order.Add(name);
        return node;
    }

    /// <summary>The components no collection holds: the ones of <c>&lt;Form.Components&gt;</c>.</summary>
    public IReadOnlyList<string> Tray()
    {
        HashSet<string> placed = new(Nodes.Values.SelectMany(AllItems).OfType<XamlComponentItem>().Select(c => c.Name), StringComparer.Ordinal);
        return [.. _order.Where(n => n != Root && !Nodes[n].Inherited && !placed.Contains(n))];
    }

    private static IEnumerable<XamlValue> AllItems(XamlNode node) => node.Items.Values.SelectMany(i => i);

    /// <summary>The whole design as text: equal for equal designs.</summary>
    public string Dump()
    {
        StringBuilder text = new();
        text.Append("localizable ").Append(Localizable).Append('\n');
        text.Append("tray ").AppendJoin(' ', Tray().Order(StringComparer.Ordinal)).Append('\n');
        foreach (string name in _order.Order(StringComparer.Ordinal))
        {
            // An inherited component nothing is changed of says nothing.
            if (Nodes[name] is { } node && (!node.Inherited || !node.IsEmpty))
            {
                text.Append(name).Append(": ").Append(Dump(node)).Append('\n');
            }
        }

        return text.ToString();
    }

    public static string Dump(XamlNode node)
    {
        StringBuilder text = new();
        text.Append(node.Inherited ? "inherited" : node.TypeName.FullName);
        if (!node.IsComponent && node.Name is not null)
        {
            text.Append(" as ").Append(node.Name);
        }

        foreach ((string key, XamlValue value) in node.Values)
        {
            text.Append("\n  ").Append(key).Append(" = ").Append(Dump(value));
        }

        foreach ((string key, XamlExtender extender) in node.Extenders)
        {
            text.Append("\n  @").Append(key).Append(" = ").Append(Dump(extender.Value));
        }

        foreach ((string key, XamlBinding binding) in node.Bindings)
        {
            text.Append("\n  ").Append(key).Append(" <- ").Append(Dump(binding));
        }

        foreach ((string key, string handler) in node.Events)
        {
            text.Append("\n  ").Append(key).Append(" += ").Append(handler);
        }

        foreach ((string key, List<XamlValue> items) in node.Items.Where(i => i.Value.Count > 0))
        {
            text.Append("\n  ").Append(key).Append(": ").AppendJoin(", ", items.Select(Dump));
        }

        if (node.ChildIndex is { } index)
        {
            text.Append("\n  index ").Append(index).Append(" in ").Append(node.ChildIndexIn);
        }

        return text.ToString();
    }

    public static string Dump(XamlValue value) => value switch
    {
        XamlInline inline => $"({Dump(inline.Node)})",
        XamlArray array => $"{array.ItemType.FullName}[{string.Join(", ", array.Items.Select(Dump))}]",
        XamlLiteral literal => $"'{literal.Text}'",
        _ => value.ToString(),
    };

    public static string Dump(XamlBinding binding)
        => $"{Dump(binding.Source)}|{binding.Member}|{binding.FormattingEnabled}|{binding.UpdateMode}|{(binding.NullValue is null ? "" : Dump(binding.NullValue))}|{binding.FormatString}|{binding.ControlUpdateMode}";
}
