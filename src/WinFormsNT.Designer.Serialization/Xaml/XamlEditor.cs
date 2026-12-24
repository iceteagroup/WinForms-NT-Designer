// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Globalization;
using System.Text;
using System.Windows.Forms;
using System.Xml.Linq;

namespace WinFormsNT.Designer.Serialization.Xaml;

/// <summary>
///  Writes what changed between two designs into the text of a XAML file. Only the changed attributes and elements are
///  touched; the comments, the order and the layout of the rest stay.
/// </summary>
internal sealed class XamlEditor
{
    private const int LineLength = 120;

    /// <summary>The place of the components no collection holds (<c>&lt;Form.Components&gt;</c>).</summary>
    private const string TrayPath = "";

    private readonly XamlTypes _types;
    private readonly Func<string, bool> _declared;
    private readonly XamlModel _before;
    private readonly XamlModel _after;
    private readonly Dictionary<string, string> _renamed = new(StringComparer.Ordinal);
    private readonly List<(int Start, int End, string Text)> _edits = [];
    private readonly List<(string Prefix, string Namespace)> _declare = [];
    private readonly HashSet<string> _touched = new(StringComparer.Ordinal);
    private XamlReader _file;

    private XamlEditor(string text, XamlTypes types, Func<string, bool> declared, XamlModel before, XamlModel after)
    {
        _types = types;
        _declared = declared;
        _before = before;
        _after = after;
        _file = Read(text);
    }

    private XamlTextDocument Document => _file.Document;

    private XamlReader Read(string text) => XamlReader.Read(XamlTextDocument.Parse(text), _types, _declared);

    /// <param name="text">The file.</param>
    /// <param name="types">The types of the project.</param>
    /// <param name="declared">Whether the class declares a field of the name, before the change or after it.</param>
    /// <param name="before">The design the file says.</param>
    /// <param name="after">The design it is to say.</param>
    /// <exception cref="NotSupportedException">XAML cannot say the change.</exception>
    public static string Write(string text, XamlTypes types, Func<string, bool> declared, XamlModel before, XamlModel after)
    {
        string wanted = after.Dump();
        if (before.Dump() == wanted && before.Order.SequenceEqual(after.Order))
        {
            return text;
        }

        XamlEditor editor = new(text, types, declared, before, after);
        XamlModel old = editor._file.Model;
        editor.WriteAll();
        editor.Verify(old);
        return editor.Document.Text;
    }

    /// <summary>Whether the file now says the design; what it already said otherwise before the change is not asked.</summary>
    private void Verify(XamlModel old)
    {
        foreach (string name in _after.Order)
        {
            XamlNode wanted = _after.Nodes[name];
            string text = XamlModel.Dump(wanted);
            string former = OldName(name);
            if (_file.Model.Nodes.TryGetValue(name, out XamlNode? written) ? XamlModel.Dump(written) == text : wanted.Inherited && wanted.IsEmpty)
            {
                continue;
            }

            if (!(_before.Nodes.TryGetValue(former, out XamlNode? before) && old.Nodes.TryGetValue(former, out XamlNode? read) && XamlModel.Dump(before) != XamlModel.Dump(read)))
            {
                throw new NotSupportedException($"The XAML cannot say this change of {(name == XamlModel.Root ? _after.ClassName : name)}. {_file.Problems.FirstOrDefault()?.Message}".TrimEnd());
            }
        }

        if (_file.Model.Order.FirstOrDefault(n => !_after.Nodes.ContainsKey(n) && !_file.Model.Nodes[n].IsEmpty && old.Nodes.ContainsKey(OldName(n)) && _before.Nodes.ContainsKey(OldName(n))) is { } left)
        {
            throw new NotSupportedException($"{left} could not be removed from the XAML.");
        }
    }

    private string OldName(string name) => _renamed.FirstOrDefault(r => r.Value == name).Key ?? name;

    private string NewName(string name) => _renamed.GetValueOrDefault(name, name);

    private XamlNode? Before(string name) => _before.Nodes.GetValueOrDefault(OldName(name));

    private XamlElementSpan Element(string name) => _file.Elements.GetValueOrDefault(name) ?? throw new NotSupportedException($"{name} is not in the XAML.");

    private XamlNode FileNode(string name) => _file.Model.Nodes[name];

    private void WriteAll()
    {
        NameElements();
        FindRenamed();
        RemoveMembers();
        Rename();
        Place();
        Remove();
        Order();
        Lists();
        AddMembers();
        Clean();
    }

    private void Edit(int start, int end, string text) => _edits.Add((start, end, text));

    /// <summary>Applies the edits collected and reads the file again.</summary>
    private void Commit()
    {
        if (_declare.Count > 0)
        {
            XamlAttributeSpan? last = Document.Root.Attributes.LastOrDefault(a => a.X.IsNamespaceDeclaration);
            int at = last?.End ?? Document.Root.AttributesEnd;
            string separator = last is not null && Document.Text.LastIndexOf('\n', last.Start) > Document.Root.Start ? Document.NewLine + Document.IndentOf(last.Start) : " ";
            Edit(at, at, string.Concat(_declare.Select(d => $"{separator}xmlns:{d.Prefix}=\"{XamlTextDocument.Escape(d.Namespace)}\"")));
            _declare.Clear();
        }

        if (_edits.Count == 0)
        {
            return;
        }

        StringBuilder text = new();
        int position = 0;
        foreach ((int start, int end, string written) in _edits.OrderBy(e => e.Start).ThenBy(e => e.End))
        {
            if (start < position)
            {
                throw new NotSupportedException("The change touches the same part of the XAML twice.");
            }

            text.Append(Document.Text, position, start - position).Append(written);
            position = end;
        }

        text.Append(Document.Text, position, Document.Text.Length - position);
        _edits.Clear();
        _file = Read(text.ToString());
    }

    // The names.

    /// <summary>Gives the components without a name the one the designer uses, so that it stays theirs.</summary>
    private void NameElements()
    {
        foreach ((XamlElementSpan element, string name) in _file.Unnamed)
        {
            int at = element.Start + 1 + element.Name.Length;
            Edit(at, at, $" {X("Name")}=\"{name}\"");
        }

        Commit();
    }

    /// <summary>A component that left and one that came at its place, of the same type, are one that has a new name.</summary>
    private void FindRenamed()
    {
        Dictionary<string, (string Parent, string Path, int Index)> old = Places(_before), now = Places(_after);
        List<string> gone = [.. _before.Order.Where(n => !_after.Nodes.ContainsKey(n) && !_before.Nodes[n].Inherited)];
        foreach (string name in _after.Order.Where(n => !_before.Nodes.ContainsKey(n) && !_after.Nodes[n].Inherited))
        {
            if (gone.FirstOrDefault(g => _before.Nodes[g].TypeName == _after.Nodes[name].TypeName && old.TryGetValue(g, out var a) && now.TryGetValue(name, out var b)
                && NewName(a.Parent) == b.Parent && a.Path == b.Path && a.Index == b.Index && ItemCount(_before, a) == ItemCount(_after, b)) is { } former)
            {
                gone.Remove(former);
                _renamed[former] = name;
            }
        }

        static int ItemCount(XamlModel model, (string Parent, string Path, int Index) place) => place.Path == TrayPath ? model.Tray().Count : model.Nodes[place.Parent].Items[place.Path].Count;
    }

    private void Rename()
    {
        foreach ((string old, string name) in _renamed)
        {
            XamlAttributeSpan attribute = Element(old).Attributes.First(a => a.X.Name == XNamespace.Get(XamlTypes.XNamespace) + "Name");
            Edit(attribute.ValueStart, attribute.ValueEnd, name);
        }

        Commit();
    }

    // The members that go or change.

    private void RemoveMembers()
    {
        if (_before.Localizable != _after.Localizable)
        {
            if (Document.Root.Attributes.FirstOrDefault(a => a.X.Name == XNamespace.Get(XamlTypes.XNamespace) + "Localizable") is { } localizable)
            {
                Edit(localizable.ValueStart, localizable.ValueEnd, _after.Localizable ? "True" : "False");
            }
            else
            {
                AddAttributes(Document.Root, [(X("Localizable"), "True")]);
                Commit();
            }
        }

        foreach (string former in _before.Order)
        {
            if (!_after.Nodes.TryGetValue(NewName(former), out XamlNode? after) || !_file.Model.Nodes.TryGetValue(former, out XamlNode? node))
            {
                continue;
            }

            Dictionary<string, string> old = Members(_before.Nodes[former]), now = Members(after);
            foreach ((string key, string dump) in old)
            {
                string? value = now.GetValueOrDefault(key);
                if (value == dump || !_file.Members.TryGetValue((node, key), out object? span))
                {
                    if (value != dump)
                    {
                        throw new NotSupportedException($"{former} has {key.TrimStart('=', '+', '@')} in the XAML in a way the designer does not change.");
                    }

                    continue;
                }

                if (span is XamlAttributeSpan attribute && value is not null && AttributeOf(after, key) is { } text)
                {
                    Edit(attribute.ValueStart, attribute.ValueEnd, XamlTextDocument.Escape(text));
                }
                else if (span is XamlAttributeSpan removed)
                {
                    int start = removed.Start;
                    while (char.IsWhiteSpace(Document.Text[start - 1]))
                    {
                        start--;
                    }

                    Edit(start, removed.End, "");
                }
                else
                {
                    Delete((XamlElementSpan)span);
                }
            }
        }

        Commit();
    }

    /// <summary>What a node says but its items, by the keys <see cref="XamlReader.Members"/> has.</summary>
    private static Dictionary<string, string> Members(XamlNode node)
    {
        Dictionary<string, string> members = new(StringComparer.Ordinal);
        foreach ((string path, XamlValue value) in node.Values)
        {
            members[XamlReader.ValueKey(path)] = XamlModel.Dump(value);
        }

        foreach ((string path, XamlBinding binding) in node.Bindings)
        {
            members[XamlReader.ValueKey(path)] = "{Binding} " + XamlModel.Dump(binding);
        }

        foreach ((string key, XamlExtender extender) in node.Extenders)
        {
            members[XamlReader.ExtenderKey(key)] = XamlModel.Dump(extender.Value);
        }

        foreach ((string path, string handler) in node.Events)
        {
            members[XamlReader.EventKey(path)] = handler;
        }

        if (node.ChildIndex is { } index)
        {
            members["ChildIndex"] = index.ToString(CultureInfo.InvariantCulture);
        }

        return members;
    }

    // The places of the components.

    private static Dictionary<string, (string Parent, string Path, int Index)> Places(XamlModel model)
    {
        Dictionary<string, (string, string, int)> places = new(StringComparer.Ordinal);
        foreach ((string parent, XamlNode node) in model.Nodes)
        {
            foreach ((string path, List<XamlValue> items) in node.Items)
            {
                for (int i = 0; i < items.Count; i++)
                {
                    if (items[i] is XamlComponentItem { Name: var name })
                    {
                        places[name] = (parent, path, i);
                    }
                }
            }
        }

        IReadOnlyList<string> tray = model.Tray();
        for (int i = 0; i < tray.Count; i++)
        {
            places[tray[i]] = (XamlModel.Root, TrayPath, i);
        }

        return places;
    }

    /// <summary>The components an element holds, after the element itself: a container is written before what stands in it.</summary>
    private IEnumerable<string> Walk(string name) => _after.Nodes[name].Items.Values.SelectMany(i => i).OfType<XamlComponentItem>().SelectMany(c => Walk(c.Name).Prepend(c.Name));

    private void Place()
    {
        Dictionary<string, (string Parent, string Path, int Index)> old = Places(_before), now = Places(_after);
        HashSet<string> done = new(StringComparer.Ordinal);
        foreach (string name in _after.Tray().SelectMany(t => Walk(t).Prepend(t)).Concat(Walk(XamlModel.Root)).Concat(_after.Order.Where(n => _after.Nodes[n].Inherited).SelectMany(Walk)))
        {
            if (!done.Add(name))
            {
                continue;
            }

            (string Parent, string Path, int Index) place = now[name];
            bool exists = _file.Elements.ContainsKey(name);
            if (exists && (Before(name) is null || old.TryGetValue(OldName(name), out (string Parent, string Path, int Index) former) && NewName(former.Parent) == place.Parent && former.Path == place.Path))
            {
                // Where it was, or written with the new container it stands in.
                continue;
            }

            if (exists && !_after.Nodes[name].Inherited && Before(name) is { } was && was.TypeName != _after.Nodes[name].TypeName)
            {
                throw new NotSupportedException($"{name} is now a {_after.Nodes[name].TypeName.Name}.");
            }

            IReadOnlyList<string> siblings = place.Path == TrayPath ? _after.Tray() : [.. _after.Nodes[place.Parent].Items[place.Path].Select(i => (i as XamlComponentItem)?.Name ?? "")];
            Put(name, place.Parent, place.Path, siblings, place.Index);
        }

        // What the design changes of a component of the base class: an element where the component is not moved.
        foreach (string name in _after.Order.Where(n => _after.Nodes[n] is { Inherited: true, IsEmpty: false } && !now.ContainsKey(n)))
        {
            InheritedElement(name);
        }
    }

    private void InheritedElement(string name)
    {
        XamlNode node = _after.Nodes.GetValueOrDefault(name) ?? throw new NotSupportedException($"{name} is not in the design.");
        if (node.ChildIndexIn is { } index)
        {
            if (!_file.Elements.TryGetValue(name, out XamlElementSpan? element) || FileNode(name).ChildIndexIn is { } current && current != index || FileNode(name).ChildIndexIn is null && ContainerOf(element!) != index)
            {
                Put(name, index.Parent, index.Path, [name], 0);
            }
        }
        else if (!_file.Elements.ContainsKey(name))
        {
            bool isControl = node.Type is not null && typeof(Control).IsAssignableFrom(node.Type) && typeof(Control).IsAssignableFrom(_types.RootType);
            Put(name, XamlModel.Root, isControl ? "Controls" : TrayPath, [name], 0);
        }
    }

    /// <summary>The collection an element stands in.</summary>
    private (string Parent, string Path)? ContainerOf(XamlElementSpan element)
        => _file.Collections.Where(c => ReferenceEquals(c.Value.Container, element.Parent)).Select(c => ((string, string)?)(c.Key.Node.Name ?? XamlModel.Root, c.Key.Path)).FirstOrDefault();

    /// <summary>Writes a component's element, or moves the one it has, to its place among the siblings.</summary>
    private void Put(string name, string parent, string path, IReadOnlyList<string> siblings, int index)
    {
        if (!_file.Elements.ContainsKey(parent))
        {
            // Written with the new components it holds.
            InheritedElement(parent);
            if (_file.Elements.ContainsKey(name))
            {
                return;
            }
        }

        XamlElementSpan container = path == TrayPath ? Tray() : Container(parent, path);
        bool InPlace(string sibling) => sibling.Length > 0 && sibling != name && _file.Elements.TryGetValue(sibling, out XamlElementSpan? element) && ReferenceEquals(element.Parent, container);
        XamlElementSpan? after = siblings.Take(index).LastOrDefault(InPlace) is { } previous ? Element(previous) : null;
        XamlElementSpan? before = after is null && siblings.Skip(index + 1).FirstOrDefault(InPlace) is { } next ? Element(next) : null;
        string text, indent;
        if (_file.Elements.TryGetValue(name, out XamlElementSpan? element))
        {
            text = Document.Text[element.Start..element.End];
            indent = Document.IndentOf(element.Start);
            Delete(element);
        }
        else
        {
            text = Render(_after.Nodes[name]);
            indent = "";
        }

        Insert(container, after, before, text, indent);
        Commit();
    }

    /// <summary>The <c>&lt;Form.Components&gt;</c> element, made when missing.</summary>
    private XamlElementSpan Tray()
    {
        if (_file.Components is null)
        {
            Insert(Document.Root, null, Document.Root.Children.FirstOrDefault(), $"<{Document.Root.Name}.Components>\n</{Document.Root.Name}.Components>", "");
            Commit();
        }

        return _file.Components!;
    }

    /// <summary>The element whose children are the items of a collection: the component's own for its child controls, else a property element, made when missing.</summary>
    private XamlElementSpan Container(string name, string path)
        => path == "Controls" ? Element(name)
            : path.EndsWith(".Controls", StringComparison.Ordinal) ? PropertyElement(name, path[..^".Controls".Length])
            : _file.Collections.TryGetValue((FileNode(name), path), out (XamlElementSpan Container, List<XamlElementSpan> Items) collection) ? collection.Container
            : PropertyElement(name, path);

    private XamlElementSpan PropertyElement(string name, string path)
    {
        if (Find() is { } existing)
        {
            return existing;
        }

        int dot = path.LastIndexOf('.');
        XamlElementSpan parent = dot < 0 ? Element(name) : PropertyElement(name, path[..dot]);
        string tag = $"{OwnerTag(FileNode(name), path, parent)}.{path[(dot + 1)..]}";
        InsertProperty(parent, $"<{tag}>\n</{tag}>");
        Commit();
        return Find() ?? throw new NotSupportedException($"The XAML of {name} cannot hold {path}.");

        XamlElementSpan? Find() => _file.Contents.GetValueOrDefault((FileNode(name), path)) ?? _file.Collections.GetValueOrDefault((FileNode(name), path)).Container;
    }

    /// <summary>The class a property element names: the element's own, or for a part's member the part's class.</summary>
    private string OwnerTag(XamlNode node, string path, XamlElementSpan? parent)
    {
        string[] parts = path.Split('.');
        if (parts.Length == 1)
        {
            return parent?.Name ?? Tag(node.TypeName);
        }

        Type? type = node.Type;
        foreach (string part in parts[..^1])
        {
            type = XamlTypes.Property(type, part, includeProtected: true)?.PropertyType;
        }

        return Tag(_types.NameOf(type ?? throw new NotSupportedException($"{node.TypeName.Name} has no property {path}.")));
    }

    private static bool IsProperty(XamlElementSpan element) => element.X.Name.LocalName.Contains('.', StringComparison.Ordinal);

    /// <summary>Property elements stand before the child controls.</summary>
    private void InsertProperty(XamlElementSpan parent, string text)
        => Insert(parent, parent.Children.LastOrDefault(IsProperty), parent.Children.FirstOrDefault(c => !IsProperty(c)), text, "");

    private void Remove()
    {
        while (true)
        {
            // The outermost ones; what stood in them and stays has moved out.
            List<XamlElementSpan> gone = [.. _before.Order.Where(n => !_after.Nodes.ContainsKey(NewName(n)) || (_before.Nodes[n].Inherited && !_before.Nodes[n].IsEmpty && _after.Nodes[NewName(n)].IsEmpty && IsBare(n)))
                .Select(n => _file.Elements.GetValueOrDefault(n)).OfType<XamlElementSpan>()];
            gone.RemoveAll(e => Ancestors(e).Any(gone.Contains));
            if (gone.Count == 0)
            {
                return;
            }

            gone.ForEach(Delete);
            Commit();
        }

        bool IsBare(string name) => _file.Elements.TryGetValue(name, out XamlElementSpan? element) && element.Children.Count == 0 && element.Attributes.Count == 1;

        static IEnumerable<XamlElementSpan> Ancestors(XamlElementSpan element)
        {
            for (XamlElementSpan? parent = element.Parent; parent is not null; parent = parent.Parent)
            {
                yield return parent;
            }
        }
    }

    private void Order()
    {
        foreach ((string name, XamlNode node) in _after.Nodes)
        {
            foreach ((string path, List<XamlValue> items) in node.Items)
            {
                List<string> wanted = [.. items.OfType<XamlComponentItem>().Select(i => i.Name)];
                if (wanted.Count < 2 || !_file.Model.Nodes.TryGetValue(name, out XamlNode? file) || !_file.Collections.TryGetValue((file, path), out (XamlElementSpan Container, List<XamlElementSpan> Items) collection))
                {
                    continue;
                }

                List<string> current = [.. file.Items[path].OfType<XamlComponentItem>().Select(i => i.Name)];
                List<string> old = [.. Before(name)?.Items.GetValueOrDefault(path)?.OfType<XamlComponentItem>().Select(i => NewName(i.Name)) ?? []];
                if (current.SequenceEqual(wanted) || old.SequenceEqual(wanted) || current.Count != file.Items[path].Count || !current.ToHashSet(StringComparer.Ordinal).SetEquals(wanted))
                {
                    continue;
                }

                // The elements fill the same places in another order: what stands between them stays.
                for (int i = 0; i < wanted.Count; i++)
                {
                    XamlElementSpan slot = collection.Items[i], element = collection.Items[current.IndexOf(wanted[i])];
                    if (!ReferenceEquals(slot, element))
                    {
                        Edit(slot.Start, slot.End, Reindent(Document.Text[element.Start..element.End], Document.IndentOf(element.Start), Document.IndentOf(slot.Start)));
                    }
                }

                Commit();
            }
        }
    }

    /// <summary>The collections of values: the strings of a list, the nodes of a tree, the styles of a table.</summary>
    private void Lists()
    {
        foreach ((string name, XamlNode node) in _after.Nodes)
        {
            XamlNode? former = Before(name);
            if (former is null)
            {
                continue;
            }

            foreach (string path in node.Items.Keys.Union(former.Items.Keys).Order(StringComparer.Ordinal))
            {
                List<XamlValue> old = former.Items.GetValueOrDefault(path) ?? [], now = node.Items.GetValueOrDefault(path) ?? [];
                if (old.Concat(now).Any(i => i is XamlComponentItem))
                {
                    if (!old.Concat(now).All(i => i is XamlComponentItem) && !old.Where(IsValue).Select(XamlModel.Dump).SequenceEqual(now.Where(IsValue).Select(XamlModel.Dump)))
                    {
                        throw new NotSupportedException($"{name}.{path} holds components and values.");
                    }

                    continue;
                }

                List<string> oldDumps = [.. old.Select(XamlModel.Dump)], nowDumps = [.. now.Select(XamlModel.Dump)];
                if (oldDumps.SequenceEqual(nowDumps))
                {
                    continue;
                }

                List<XamlElementSpan> spans = _file.Collections.GetValueOrDefault((FileNode(name), path)).Items ?? [];
                if (spans.Count != old.Count)
                {
                    throw new NotSupportedException($"{name}.{path} has items in the XAML the designer does not read.");
                }

                int start = 0, end = 0;
                while (start < old.Count && start < now.Count && oldDumps[start] == nowDumps[start])
                {
                    start++;
                }

                while (end < old.Count - start && end < now.Count - start && oldDumps[^(end + 1)] == nowDumps[^(end + 1)])
                {
                    end++;
                }

                spans[start..^end].ForEach(Delete);
                Commit();
                if (now.Count - end > start)
                {
                    XamlElementSpan container = Container(name, path);
                    spans = _file.Collections.GetValueOrDefault((FileNode(name), path)).Items ?? [];
                    Insert(container, start > 0 ? spans[start - 1] : null, start == 0 ? spans.FirstOrDefault() : null, string.Join('\n', now[start..^end].Select(RenderValue)), "");
                    Commit();
                }
            }
        }

        static bool IsValue(XamlValue value) => value is not XamlComponentItem;
    }

    private void AddMembers()
    {
        List<(string Name, string Key)> elements = [];
        foreach ((string name, XamlNode node) in _after.Nodes)
        {
            Dictionary<string, string> now = Members(node);
            if (now.Count == 0)
            {
                continue;
            }

            Dictionary<string, string> old = Before(name) is { } former ? Members(former) : [];
            XamlNode file = FileNode(name);
            List<(string, string)> attributes = [];
            foreach (string key in now.Keys.Where(k => !_file.Members.ContainsKey((file, k)) && (!old.TryGetValue(k, out string? dump) || dump != now[k])))
            {
                if (AttributeOf(node, key) is { } value && !(key[0] == '+' && key.Contains('.', StringComparison.Ordinal)))
                {
                    attributes.Add((AttributeName(node, key), value));
                }
                else
                {
                    elements.Add((name, key));
                }
            }

            if (attributes.Count > 0)
            {
                AddAttributes(Element(name), attributes);
            }
        }

        Commit();
        foreach ((string name, string key) in elements)
        {
            XamlNode node = _after.Nodes[name];
            string path = key[1..];
            int dot = path.LastIndexOf('.');
            if (key[0] == '+')
            {
                // The event of a part (Panel1.Click): on the part's element.
                AddAttributes(PropertyElement(name, path[..dot]), [(path[(dot + 1)..], node.Events[path])]);
            }
            else if (key[0] == '@')
            {
                InsertProperty(Element(name), Wrapped(AttributeName(node, key), RenderValue(node.Extenders[path].Value)));
            }
            else
            {
                XamlElementSpan parent = dot < 0 ? Element(name) : PropertyElement(name, path[..dot]);
                InsertProperty(parent, Wrapped($"{OwnerTag(node, path, dot < 0 ? parent : null)}.{path[(dot + 1)..]}", Content(node.Values[path])));
            }

            Commit();
        }
    }

    /// <summary>The elements the changes left empty: a property element goes, another one closes itself.</summary>
    private void Clean()
    {
        while (_touched.Count > 0)
        {
            HashSet<string> paths = [.. _touched];
            _touched.Clear();
            foreach (XamlElementSpan element in All(Document.Root))
            {
                if (element.SelfClosing || !paths.Contains(PathOf(element)) || element.Children.Count > 0 || !string.IsNullOrWhiteSpace(Document.Text[element.TagEnd..element.ContentEnd]))
                {
                    continue;
                }

                if (IsProperty(element) && element.Attributes.Count == 0)
                {
                    Delete(element);
                }
                else if (!ReferenceEquals(element, Document.Root))
                {
                    Edit(element.AttributesEnd, element.End, " />");
                }
            }

            Commit();
        }

        static IEnumerable<XamlElementSpan> All(XamlElementSpan element) => element.Children.SelectMany(All).Prepend(element);
    }

    /// <summary>What finds an element again after other edits: its names from the nearest component down.</summary>
    private string PathOf(XamlElementSpan element)
        => element.X.Attribute(XNamespace.Get(XamlTypes.XNamespace) + "Name") is { } name ? name.Value : element.Parent is { } parent ? $"{PathOf(parent)}/{element.Name}" : "/";

    // The text.

    private void Delete(XamlElementSpan element)
    {
        string text = Document.Text;
        int start = element.Start, end = element.End;
        while (start > 0 && text[start - 1] is ' ' or '\t')
        {
            start--;
        }

        int rest = end;
        while (rest < text.Length && text[rest] is ' ' or '\t' or '\r')
        {
            rest++;
        }

        // The whole line, when nothing else is on it.
        (start, end) = (start == 0 || text[start - 1] == '\n') && rest < text.Length && text[rest] == '\n' ? (start, rest + 1) : (element.Start, element.End);
        Edit(start, end, "");
        if (element.Parent is { } parent)
        {
            _touched.Add(PathOf(parent));
        }
    }

    private string Reindent(string text, string from, string to)
        => from == to ? text : string.Join('\n', text.Split('\n').Select((line, i) => i == 0 ? line : line.StartsWith(from, StringComparison.Ordinal) && line.Trim().Length > 0 ? to + line[from.Length..] : line));

    /// <summary>Writes an element in a container: after one of its children, before one, or alone at the end.</summary>
    /// <param name="container">The element.</param>
    /// <param name="after">The child before the new one, or null.</param>
    /// <param name="before">The child after the new one, or null.</param>
    /// <param name="text">The element's text, its first line without indentation.</param>
    /// <param name="from">The indentation the text's other lines start with.</param>
    private void Insert(XamlElementSpan container, XamlElementSpan? after, XamlElementSpan? before, string text, string from)
    {
        string all = Document.Text, newLine = Document.NewLine;
        after ??= before is null ? container.Children.LastOrDefault() : null;
        string outer = Document.IndentOf(container.Start);
        string indent = (after ?? before) is { } sibling && Document.IndentOf(sibling.Start) is { Length: > 0 } same ? same : outer + Document.IndentUnit;
        text = from.Length == 0 ? text.ReplaceLineEndings(newLine + indent) : Reindent(text, from, indent);
        if (after is not null)
        {
            // After what the line still has: a comment on the element.
            int lineEnd = all.IndexOf('\n', after.End) is var found and >= 0 ? found : all.Length;
            string rest = all[after.End..lineEnd].Trim();
            int at = rest.StartsWith("<!--", StringComparison.Ordinal) && rest.IndexOf("-->", StringComparison.Ordinal) == rest.Length - 3 ? all.LastIndexOf("-->", lineEnd, StringComparison.Ordinal) + 3 : after.End;
            Edit(at, at, newLine + indent + text);
        }
        else if (before is not null)
        {
            // Before the comments right above the element.
            int at = before.Start;
            while (all[..at].TrimEnd() is var head && head.EndsWith("-->", StringComparison.Ordinal) && all[head.Length..at].Count(c => c == '\n') == 1
                && head.LastIndexOf("<!--", StringComparison.Ordinal) is var comment and >= 0 && comment >= container.TagEnd && Document.IndentOf(comment).Length == comment - (all.LastIndexOf('\n', comment) + 1))
            {
                at = comment;
            }

            Edit(at, at, text + newLine + indent);
        }
        else if (container.SelfClosing)
        {
            Edit(container.AttributesEnd, container.End, $">{newLine}{indent}{text}{newLine}{outer}</{container.Name}>");
        }
        else
        {
            string content = all[container.TagEnd..container.ContentEnd];
            int at = container.TagEnd + content.TrimEnd().Length;
            Edit(at, container.ContentEnd, $"{newLine}{indent}{text}{newLine}{outer}");
        }
    }

    private void AddAttributes(XamlElementSpan element, IReadOnlyList<(string Name, string Value)> attributes)
    {
        string all = Document.Text;
        XamlAttributeSpan? last = element.Attributes.LastOrDefault();
        int line = all.LastIndexOf('\n', element.AttributesEnd - 1) + 1;
        string align = last is not null && line > element.Start ? Document.IndentOf(element.AttributesEnd) : new string(' ', Document.IndentOf(element.Start).Length + element.Name.Length + 2);
        int length = element.AttributesEnd - line;
        bool wrap = last?.X.IsNamespaceDeclaration == true;
        StringBuilder text = new();
        foreach ((string name, string value) in attributes)
        {
            string attribute = $"{name}=\"{XamlTextDocument.Escape(value)}\"";
            if (wrap || length + 1 + attribute.Length > LineLength)
            {
                text.Append(Document.NewLine).Append(align);
                length = align.Length;
                wrap = false;
            }
            else
            {
                text.Append(' ');
                length++;
            }

            text.Append(attribute);
            length += attribute.Length;
        }

        Edit(element.AttributesEnd, element.AttributesEnd, text.ToString());
    }

    /// <summary>The attribute's text for a member, or null when only an element says the value.</summary>
    private string? AttributeOf(XamlNode node, string key)
    {
        if (key == "ChildIndex")
        {
            return node.ChildIndex!.Value.ToString(CultureInfo.InvariantCulture);
        }

        string path = key[1..];
        return key[0] switch
        {
            '+' => node.Events[path],
            '@' => Attribute(node.Extenders[path].Value),
            _ => node.Bindings.TryGetValue(path, out XamlBinding? binding) ? Binding(binding) : Attribute(node.Values[path]),
        };
    }

    private string AttributeName(XamlNode node, string key)
        => key == "ChildIndex" ? X("ChildIndex")
            : key[0] == '@' && node.Extenders[key[1..]] is var extender ? $"{extender.Provider ?? Tag(extender.Class!)}.{extender.Property}"
            : key[1..];

    private string? Attribute(XamlValue value) => value switch
    {
        XamlLiteral literal => XamlMarkup.EscapeLiteral(literal.Text),
        XamlNull => $"{{{X("Null")}}}",
        XamlReference reference => $"{{{X("Reference")} {reference.Path}}}",
        XamlStatic member => $"{{{X("Static")} {Tag(member.Type)}.{member.Member}}}",
        XamlTypeOf type => $"{{{X("Type")} {Tag(type.Type)}}}",
        XamlResource resource => $"{{Resource {XamlMarkup.Quote(resource.Name)}}}",
        _ => null,
    };

    private string Binding(XamlBinding binding)
    {
        StringBuilder text = new("{Binding ");
        if (binding.Member.Length > 0)
        {
            text.Append(XamlMarkup.Quote(binding.Member)).Append(", ");
        }

        text.Append("Source=").Append(Attribute(binding.Source));
        if (binding.FormattingEnabled)
        {
            text.Append(", FormattingEnabled=True");
        }

        if (binding.UpdateMode is not null)
        {
            text.Append(", DataSourceUpdateMode=").Append(binding.UpdateMode);
        }

        if (binding.NullValue is not null)
        {
            text.Append(", NullValue=").Append(binding.NullValue is XamlLiteral literal ? XamlMarkup.Quote(literal.Text) : Attribute(binding.NullValue) ?? throw new NotSupportedException("The binding's null value has no text."));
        }

        if (binding.FormatString.Length > 0)
        {
            text.Append(", FormatString=").Append(XamlMarkup.Quote(binding.FormatString));
        }

        return text.Append('}').ToString();
    }

    private string X(string name) => $"{Document.Root.X.GetPrefixOfNamespace(XamlTypes.XNamespace) ?? Declare("x", XamlTypes.XNamespace)}:{name}";

    /// <summary>A type as an element names it, with the prefix of its namespace, which the root declares when it does not yet.</summary>
    private string Tag(XamlTypeName type)
    {
        XElement root = Document.Root.X;
        if (XamlTypes.IsDefault(type))
        {
            return root.GetDefaultNamespace() == XamlTypes.DefaultNamespace ? type.Name : $"{root.GetPrefixOfNamespace(XamlTypes.DefaultNamespace) ?? Declare("w", XamlTypes.DefaultNamespace)}:{type.Name}";
        }

        string wanted = $"clr-namespace:{type.Namespace}{(type.Assembly is null ? "" : $";assembly={type.Assembly}")}";
        foreach (XAttribute declaration in root.Attributes().Where(a => a.IsNamespaceDeclaration && a.Name != "xmlns"))
        {
            if (Same(declaration.Value, wanted))
            {
                return $"{declaration.Name.LocalName}:{type.Name}";
            }
        }

        string stem = type.Assembly is null ? "local" : new string([.. (type.Namespace ?? "").Split('.')[^1].ToLowerInvariant().Where(char.IsAsciiLetter)]);
        return $"{Declare(stem.Length == 0 ? "ns" : stem, wanted)}:{type.Name}";

        static bool Same(string a, string b) => a.Replace(" ", "", StringComparison.Ordinal) == b;
    }

    private string Declare(string stem, string ns)
    {
        if (_declare.FirstOrDefault(d => d.Namespace == ns).Prefix is { } declared)
        {
            return declared;
        }

        string prefix = Enumerable.Range(1, int.MaxValue).Select(n => n == 1 ? stem : stem + n).First(p => Document.Root.X.GetNamespaceOfPrefix(p) is null && !_declare.Any(d => d.Prefix == p));
        _declare.Add((prefix, ns));
        return prefix;
    }

    // New elements.

    /// <summary>A node as an element, with the new components it holds; the ones the file has already are moved into it afterwards.</summary>
    private string Render(XamlNode node)
    {
        string tag = Tag(node.TypeName);
        List<(string, string)> attributes = [];
        if (node.Name is not null)
        {
            attributes.Add((X("Name"), node.Name));
        }

        if (node.ChildIndex is not null)
        {
            attributes.Add((X("ChildIndex"), AttributeOf(node, "ChildIndex")!));
        }

        List<string> children = [];
        foreach (string key in Members(node).Keys.Where(k => k != "ChildIndex"))
        {
            if (AttributeOf(node, key) is { } value && !(key[0] == '+' && key.Contains('.', StringComparison.Ordinal)))
            {
                attributes.Add((AttributeName(node, key), value));
            }
            else if (!key.Contains('.', StringComparison.Ordinal))
            {
                children.Add(Wrapped($"{tag}.{key[1..]}", Content(node.Values[key[1..]])));
            }
            else if (key[0] == '@')
            {
                children.Add(Wrapped(AttributeName(node, key), RenderValue(node.Extenders[key[1..]].Value)));
            }
        }

        // The members of the parts that no attribute of the component can say.
        foreach (string part in node.Events.Keys.Concat(node.Values.Keys.Where(k => AttributeOf(node, XamlReader.ValueKey(k)) is null)).Concat(ValueLists(node).Select(l => l.Path)).Where(p => p.Contains('.', StringComparison.Ordinal)).Select(p => p[..p.LastIndexOf('.')]).Distinct().ToList())
        {
            string owner = $"{OwnerTag(node, part, null)}.{part}";
            if (part.Contains('.', StringComparison.Ordinal))
            {
                throw new NotSupportedException($"XAML has no short way to say the members of {part}.");
            }

            string events = string.Concat(node.Events.Where(e => e.Key.StartsWith(part + ".", StringComparison.Ordinal)).Select(e => $" {e.Key[(part.Length + 1)..]}=\"{e.Value}\""));
            List<string> inner = [.. node.Values.Where(v => v.Key.StartsWith(part + ".", StringComparison.Ordinal) && Attribute(v.Value) is null).Select(v => Wrapped($"{OwnerTag(node, v.Key, null)}.{v.Key[(part.Length + 1)..]}", Content(v.Value)))];
            inner.AddRange(ValueLists(node).Where(l => l.Path.StartsWith(part + ".", StringComparison.Ordinal)).Select(l => l.Path == part + ".Controls" ? string.Join('\n', l.Items.Select(RenderValue)) : Wrapped($"{OwnerTag(node, l.Path, null)}.{l.Path[(part.Length + 1)..]}", string.Join('\n', l.Items.Select(RenderValue)))));
            children.Add(Wrapped(owner, string.Join('\n', inner), events));
        }

        children.AddRange(ValueLists(node).Where(l => !l.Path.Contains('.', StringComparison.Ordinal)).Select(l => Wrapped($"{tag}.{l.Path}", string.Join('\n', l.Items.Select(RenderValue)))));
        StringBuilder text = new($"<{tag}");
        int length = text.Length;
        foreach ((string name, string value) in attributes)
        {
            string attribute = $"{name}=\"{XamlTextDocument.Escape(value)}\"";
            if (length + 1 + attribute.Length > LineLength - 12)
            {
                text.Append('\n').Append(' ', tag.Length + 2);
                length = tag.Length + 2;
            }
            else
            {
                text.Append(' ');
                length++;
            }

            text.Append(attribute);
            length += attribute.Length;
        }

        if (node.Items.TryGetValue("Controls", out List<XamlValue>? controls))
        {
            children.AddRange(controls.OfType<XamlComponentItem>().Where(IsNew).Select(c => Render(_after.Nodes[c.Name])));
        }

        return children.Count == 0 ? text.Append(" />").ToString() : text.Append(">\n").Append(Indented(string.Join('\n', children))).Append($"\n</{tag}>").ToString();
    }

    private bool IsNew(XamlComponentItem item) => !_file.Elements.ContainsKey(item.Name);

    /// <summary>The collections written as property elements, with their values and their new components.</summary>
    private IEnumerable<(string Path, List<XamlValue> Items)> ValueLists(XamlNode node)
        => node.Items.Where(i => i.Key != "Controls").Select(i => (i.Key, i.Value.Where(v => v is not XamlComponentItem item || IsNew(item)).ToList())).Where(l => l.Item2.Count > 0);

    private string Indented(string text) => Document.IndentUnit + text.Replace("\n", "\n" + Document.IndentUnit, StringComparison.Ordinal);

    private string Wrapped(string tag, string content, string attributes = "")
        => content.Length == 0 ? $"<{tag}{attributes} />" : $"<{tag}{attributes}>\n{Indented(content)}\n</{tag}>";

    private string Content(XamlValue value) => value is XamlArray array ? string.Join('\n', array.Items.Select(RenderValue)) : RenderValue(value);

    private string RenderValue(XamlValue value)
    {
        string Text(string tag, string text) => $"<{tag}{(text.Trim() != text ? " xml:space=\"preserve\"" : "")}>{XamlTextDocument.Escape(text)}</{tag}>";
        return value switch
        {
            XamlInline inline => Render(inline.Node),
            XamlComponentItem component => Render(_after.Nodes[component.Name]),
            XamlPrimitive primitive => Text(X(primitive.Type), primitive.Text),
            XamlLiteral literal => Text(X("String"), literal.Text),
            XamlNull => $"<{X("Null")} />",
            XamlReference reference => Text(X("Reference"), reference.Path),
            XamlStatic member => Text(X("Static"), $"{Tag(member.Type)}.{member.Member}"),
            XamlTypeOf type => Text(X("Type"), Tag(type.Type)),
            XamlResource resource => Text("Resource", resource.Name),
            _ => throw new NotSupportedException($"XAML has no element for a {value.GetType().Name}."),
        };
    }
}
