// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.ComponentModel;
using System.ComponentModel.Design.Serialization;
using WinFormsNT.Designer.Protocol.JsonRpc;
using WinFormsNT.Designer.Protocol.Messages;
using WinFormsNT.Designer.Serialization;
using WinFormsNT.Designer.Server.Rpc;

namespace WinFormsNT.Designer.Server.Documents;

/// <summary>
///  The sub-properties of a property, as a property grid edits them: a part's (a split container's
///  <c>Panel1.BackColor</c>) is the part's own property, the part being a component of the design; a value changed in
///  place (a button's <c>FlatAppearance.BorderColor</c>) gets its own statement,
///  <c>this.button1.FlatAppearance.BorderColor = ...;</c>, as Visual Studio writes it; a value rebuilt with the change
///  (a font, a struct, a value its converter creates) is assigned whole, as before. Each has the editor of its type.
/// </summary>
public sealed partial class DocumentHost
{
    /// <summary>A sub-property's path is at most this many names long (a font's Bold in a split container's panel).</summary>
    private const int MaxPathDepth = 3;

    /// <summary>The path an open editor edits, when it is a sub-property's (<c>FlatAppearance.BorderColor</c>).</summary>
    private readonly Dictionary<int, string> _editorPaths = [];

    /// <summary>A step of a path: the property and the object that has it.</summary>
    private readonly record struct PathStep(PropertyDescriptor Property, object Owner);

    /// <summary>The steps of <paramref name="path"/> from the component's property down to the last name.</summary>
    private static List<PathStep> Steps(LoadedDesign design, IComponent component, string path)
    {
        List<PathStep> steps = [];
        object owner = component;
        PropertyDescriptor? parent = null;
        foreach (string part in path.Split('.'))
        {
            if (parent is not null)
            {
                owner = parent.GetValue(owner) ?? throw new RpcException(RpcErrorCodes.InvalidParams, $"{parent.Name} has no value.");
            }

            PropertyDescriptor property = (parent is null
                ? TypeDescriptor.GetProperties(component)[part]
                : parent.Converter.GetProperties(Context(design, component, parent), owner)?[part] ?? TypeDescriptor.GetProperties(owner)[part])
                ?? throw new RpcException(RpcErrorCodes.InvalidParams, $"{parent?.Name ?? DesignGeometry.Name(design, component)} has no property {part}.");
            steps.Add(new PathStep(property, owner));
            parent = property;
        }

        return steps;
    }

    /// <summary>
    ///  A path into a part of the component (a split container's <c>Panel1</c>, a tool strip container's panels) or into
    ///  another component of the design it refers to (a button's <c>ImageList</c>): that component, its name
    ///  (<c>splitContainer1.Panel1</c>, <c>imageList1</c>), and the rest of the path. A change there is that component's,
    ///  written as its own (<c>this.imageList1.TransparentColor</c>), as a property grid makes it.
    /// </summary>
    private static (IComponent Component, string Id, string Path) OfPart(LoadedDesign design, IComponent component, string id, string path)
    {
        while (path.IndexOf('.', StringComparison.Ordinal) is int dot and > 0)
        {
            string head = path[..dot];
            if (design.Find($"{id}.{head}") is { } part)
            {
                component = part;
                id = $"{id}.{head}";
            }
            else if (TypeDescriptor.GetProperties(component)[head]?.GetValue(component) is IComponent referenced && referenced != component
                && (referenced == design.Root ? design.Code.ClassName : referenced.Site?.Container == design.Container ? DesignGeometry.Name(design, referenced) : null) is { } name)
            {
                // The form itself too (an error provider's ContainerControl): its own property, as its own row sets it.
                component = referenced;
                id = name;
            }
            else
            {
                break;
            }

            path = path[(dot + 1)..];
        }

        return (component, id, path);
    }

    /// <summary>The components and the property a change of <paramref name="name"/> is made to, the parts taken as their own components.</summary>
    private static (IReadOnlyList<string> Ids, string Name) Routed(LoadedDesign design, IReadOnlyList<string> ids, string name)
    {
        if (!name.Contains('.', StringComparison.Ordinal))
        {
            return (ids, name);
        }

        string routed = name;
        List<string> targets = [];
        foreach (string id in ids)
        {
            (_, string target, routed) = OfPart(design, Component(design, id), id, name);
            targets.Add(target);
        }

        return (targets, routed);
    }

    /// <summary>
    ///  Where a value given to the last name of a path is written: a value rebuilt with it (a struct's copy, a font, a
    ///  value its converter creates) goes to its own property, up to a value changed in place (a button's
    ///  FlatAppearance), whose property gets the statement. The depth of that property in the path (0: the component's
    ///  own property) and its new value.
    /// </summary>
    private static (int Depth, object? Value) Assignment(LoadedDesign design, IComponent component, List<PathStep> steps, object? value)
    {
        int depth = steps.Count - 1;
        while (depth > 0 && IsRebuilt(design, component, steps[depth - 1].Property, steps[depth].Owner))
        {
            value = WithSubValue(design, component, steps[depth - 1].Property, steps[depth].Owner, steps[depth].Property, value);
            depth--;
        }

        return (depth, value);
    }

    /// <summary>Whether a change of one of a value's properties makes a new value (a struct, a font, one its converter creates) rather than changing it in place.</summary>
    private static bool IsRebuilt(LoadedDesign design, IComponent component, PropertyDescriptor property, object value)
        => value.GetType().IsValueType || value is System.Drawing.Font || property.Converter.GetCreateInstanceSupported(Context(design, component, property));

    /// <summary>
    ///  The statements of a sub-property of a value changed in place (<c>FlatAppearance.BorderColor</c>), one per
    ///  component: <c>Path</c> relative to <c>Id</c>, and the value's code (null: the statement goes). Null when the
    ///  change is the component's own property's (a part's, or a value rebuilt up to the component's property).
    /// </summary>
    private static List<(string Id, string Path, object? Value, bool Reset)>? NestedWrites(LoadedDesign design, IReadOnlyList<string> ids, string name, Func<LoadedDesign, IComponent, PropertyDescriptor, object?>? read)
    {
        List<(string Id, string Path, object? Value, bool Reset)> writes = [];
        foreach (string id in ids)
        {
            (IComponent component, string target, string path) = OfPart(design, Component(design, id), id, name);
            if (!path.Contains('.', StringComparison.Ordinal))
            {
                return null;
            }

            List<PathStep> steps = Steps(design, component, path);
            if (read is null)
            {
                // A reset: only a property changed in place has a statement of its own to remove.
                if (IsRebuilt(design, component, steps[^2].Property, steps[^1].Owner))
                {
                    return null;
                }

                writes.Add((target, path, null, true));
                continue;
            }

            (int depth, object? value) = Assignment(design, component, steps, read(design, component, steps[^1].Property));
            if (depth == 0)
            {
                return null;
            }

            PropertyDescriptor assigned = steps[depth].Property;
            if (assigned.IsReadOnly)
            {
                throw new RpcException(RpcErrorCodes.InvalidParams, $"{string.Join('.', steps.Take(depth + 1).Select(s => s.Property.Name))} is read-only.");
            }

            if (!IsWrittenAsLocal(value))
            {
                try
                {
                    _ = CodeValueWriter.Write(value);
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    throw new RpcException(RpcErrorCodes.InvalidParams, $"{name} cannot be written as code: {ex.Message}");
                }
            }

            writes.Add((target, string.Join('.', steps.Take(depth + 1).Select(s => s.Property.Name)), value, false));
        }

        return writes;
    }

    /// <summary>The statements of <see cref="NestedWrites"/>, one undo step.</summary>
    private static TextEdit? NestedChange(DesignerFile file, string label, List<(string Id, string Path, object? Value, bool Reset)> writes)
        => file.Apply(label, editor =>
        {
            foreach ((string id, string path, object? value, bool reset) in writes)
            {
                if (reset)
                {
                    editor.ResetProperty(id, path);
                }
                else
                {
                    WriteValue(editor, id, path, value);
                }
            }
        });

    /// <summary>
    ///  Writes <c>id.member = value;</c>: the value's code, or for a value whose code would not hold it (a cell style:
    ///  <c>new DataGridViewCellStyle()</c>), a local of InitializeComponent with its properties, as Visual Studio writes
    ///  it (<c>dataGridViewCellStyle1</c>).
    /// </summary>
    internal static void WriteValue(DesignerCodeEditor editor, string id, string member, object? value)
    {
        if (value is not null && IsWrittenAsLocal(value))
        {
            Type type = value.GetType();
            string typeName = CodeValueWriter.TypeName(type);
            editor.SetPropertyLocal(id, member, new LocalItem(null, typeName, $"new {typeName}()", SerializedProperties(value)), char.ToLowerInvariant(type.Name[0]) + type.Name[1..]);
            return;
        }

        editor.SetProperty(id, member, CodeValueWriter.Write(value));
    }

    /// <summary>Whether a value is written as a local with its properties: its code would not hold it, and it can be created bare.</summary>
    private static bool IsWrittenAsLocal(object? value)
        => value is not null && HasIncompleteCode(value) && value.GetType().GetConstructor(Type.EmptyTypes) is not null;

    /// <summary>
    ///  The editor of a sub-property in the grid (a property grid gives one to each): a part's property has the part's
    ///  own; another's, the editor of its value when that value is written as code whole (a color, a font, a date, a
    ///  cursor): not a resource, a collection, a designer's own editor, or a value whose code would not hold its
    ///  content (a cell style).
    /// </summary>
    private static PropertyEditorKind SubEditorKind(LoadedDesign design, IComponent[] components, string path)
    {
        try
        {
            IComponent first = components[0];
            (IComponent target, _, string rest) = DesignGeometry.Name(design, first) is { } id ? OfPart(design, first, id, path) : (first, "", path);
            if (!rest.Contains('.', StringComparison.Ordinal))
            {
                PropertyDescriptor? own = TypeDescriptor.GetProperties(target)[rest];
                return own is null || (components.Length > 1 && !EditsSeveral(design, target, own)) ? PropertyEditorKind.None : EditorKind(design, target, own);
            }

            List<PathStep> steps = Steps(design, target, rest);
            PropertyDescriptor leaf = steps[^1].Property;
            // The editor its type or the property names, not the designer's fallback for any object (an image's Tag has none in a property grid).
            if (leaf.IsReadOnly || !EditsSeveral(design, target, leaf) || EditorCatalog.Resolve(Context(design, target, leaf), leaf).Source is not (EditorSource.Type or EditorSource.Named)
                || leaf.GetValue(steps[^1].Owner) is { } value && HasIncompleteCode(value) && !IsWrittenAsLocal(value))
            {
                return PropertyEditorKind.None;
            }

            return EditorKind(design, target, leaf);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return PropertyEditorKind.None;
        }
    }

    /// <summary>Whether a value's code would not hold its content (<c>new DataGridViewCellStyle()</c>).</summary>
    private static bool HasIncompleteCode(object value)
    {
        try
        {
            TypeConverter converter = TypeDescriptor.GetConverter(value);
            return converter.CanConvertTo(typeof(InstanceDescriptor)) && converter.ConvertTo(value, typeof(InstanceDescriptor)) is InstanceDescriptor { IsComplete: false };
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return false;
        }
    }
}
