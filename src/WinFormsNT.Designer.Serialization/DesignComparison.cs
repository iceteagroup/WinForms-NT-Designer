// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.ComponentModel;
using System.Windows.Forms;

namespace WinFormsNT.Designer.Serialization;

/// <summary>
///  Whether two loads of one form give the same form: what the "Rewrite in Modern C#" commands check before they keep
///  the code they wrote, whose statements are the old ones, one for one, written another way.
/// </summary>
public static class DesignComparison
{
    /// <summary>
    ///  The ways <paramref name="after"/> differs from <paramref name="before"/>, each with the line of the new code it
    ///  is on when there is one; empty when the two are the same form. Compared: the statements (one for one, by kind
    ///  and by what they set), the value each assignment gives, the components and their types, each control's parent
    ///  and place in it, the event handlers and the problems the load reported.
    /// </summary>
    public static IReadOnlyList<string> Differences(LoadedDesign before, LoadedDesign after)
    {
        List<string> differences = [];
        IReadOnlyList<DesignerStatement> old = before.Code.Statements, rewritten = after.Code.Statements;
        if (old.Count != rewritten.Count)
        {
            differences.Add($"InitializeComponent has {rewritten.Count} statements instead of {old.Count}.");
            return differences;
        }

        for (int i = 0; i < old.Count; i++)
        {
            DesignerStatement a = old[i], b = rewritten[i];
            if (a.Kind != b.Kind || a.Component != b.Component || a.Member != b.Member)
            {
                differences.Add($"Line {Line(after, b)} is read as another statement: {b.Node.ToString().Trim()}");
                continue;
            }

            bool hasA = before.AssignedValues.TryGetValue(a.Index, out object? valueA);
            bool hasB = after.AssignedValues.TryGetValue(b.Index, out object? valueB);
            if (hasA != hasB || (hasA && !SameValue(valueA, valueB)))
            {
                differences.Add($"Line {Line(after, b)} gives another value: {b.Node.ToString().Trim()}");
            }
        }

        differences.AddRange(ComponentDifferences(before, after));
        if (!before.Events.SequenceEqual(after.Events))
        {
            differences.Add("The event handlers are not the same.");
        }

        AddDiagnostics(before, after, differences);
        return differences;
    }

    /// <summary>
    ///  The ways <paramref name="after"/> differs from <paramref name="before"/> as forms, whatever statements make them:
    ///  the components, their types, places and property values, the event handlers and the problems reported. What
    ///  converting a design to XAML or to code is checked with.
    /// </summary>
    public static IReadOnlyList<string> FormDifferences(LoadedDesign before, LoadedDesign after)
    {
        List<string> differences = [.. ComponentDifferences(before, after)];
        Dictionary<string, IComponent> old = Components(before);
        foreach ((string name, IComponent component) in Components(after))
        {
            if (!old.TryGetValue(name, out IComponent? other) || other.GetType() != component.GetType())
            {
                continue;
            }

            PropertyDescriptorCollection properties = TypeDescriptor.GetProperties(other);
            foreach (PropertyDescriptor property in TypeDescriptor.GetProperties(component))
            {
                if (property.SerializationVisibility != DesignerSerializationVisibility.Hidden && properties[property.Name] is { } former && !Same(former, other, property, component))
                {
                    differences.Add($"{name}.{property.Name} has another value.");
                }
            }
        }

        foreach ((string Component, string Property) key in before.Shadowed.Keys.Union(after.Shadowed.Keys))
        {
            before.Shadowed.TryGetValue(key, out object? a);
            after.Shadowed.TryGetValue(key, out object? b);
            if (!SameValue(a, b))
            {
                differences.Add($"{key.Component}.{key.Property} has another value.");
            }
        }

        if (!before.Events.Select(e => e.ToString()).Order(StringComparer.Ordinal).SequenceEqual(after.Events.Select(e => e.ToString()).Order(StringComparer.Ordinal)))
        {
            differences.Add("The event handlers are not the same.");
        }

        AddDiagnostics(before, after, differences);
        return differences;
    }

    private static bool Same(PropertyDescriptor former, IComponent before, PropertyDescriptor property, IComponent after)
    {
        object? a, b;
        try
        {
            // A default may be another one each time (the date of today).
            if (!former.ShouldSerializeValue(before) && !property.ShouldSerializeValue(after))
            {
                return true;
            }

            (a, b) = (former.GetValue(before), property.GetValue(after));
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            // A getter that fails on a component not shown.
            return true;
        }

        if (property.SerializationVisibility != DesignerSerializationVisibility.Content)
        {
            return SameValue(a, b);
        }

        // A collection by its items.
        return a is not System.Collections.ICollection listA || b is not System.Collections.ICollection listB
            || property.PropertyType == typeof(Control.ControlCollection) || listA.Count == listB.Count && listA.Cast<object?>().Zip(listB.Cast<object?>()).All(i => SameValue(i.First, i.Second));
    }

    private static List<string> ComponentDifferences(LoadedDesign before, LoadedDesign after)
    {
        List<string> differences = [];
        Dictionary<string, IComponent> componentsA = Components(before), componentsB = Components(after);
        foreach ((string name, IComponent component) in componentsA)
        {
            if (!componentsB.TryGetValue(name, out IComponent? other))
            {
                differences.Add($"The component {name} is missing.");
            }
            else if (other.GetType() != component.GetType())
            {
                differences.Add($"{name} is a {other.GetType().Name} instead of a {component.GetType().Name}.");
            }
            else if (component is Control control && other is Control otherControl
                && (control.Parent?.Site?.Name != otherControl.Parent?.Site?.Name || control.Parent?.Controls.GetChildIndex(control) != otherControl.Parent?.Controls.GetChildIndex(otherControl)))
            {
                differences.Add($"{name} has another parent or another place in it.");
            }
        }

        differences.AddRange(componentsB.Keys.Where(n => !componentsA.ContainsKey(n)).Select(n => $"There is a new component {n}."));
        return differences;
    }

    private static void AddDiagnostics(LoadedDesign before, LoadedDesign after, List<string> differences)
    {
        if (!before.Diagnostics.Select(d => d.Code).Order(StringComparer.Ordinal).SequenceEqual(after.Diagnostics.Select(d => d.Code).Order(StringComparer.Ordinal)))
        {
            differences.AddRange(after.Diagnostics.Where(d => !before.Diagnostics.Any(o => o.Code == d.Code)).Select(d => d.Message));
            if (differences.Count == 0)
            {
                differences.Add("The load reports other problems.");
            }
        }
    }

    private static int Line(LoadedDesign design, DesignerStatement statement) => design.Code.Tree.GetLineSpan(statement.Node.Span).StartLinePosition.Line + 1;

    private static Dictionary<string, IComponent> Components(LoadedDesign design)
    {
        Dictionary<string, IComponent> components = new(StringComparer.Ordinal);
        foreach (IComponent component in design.Container.Components)
        {
            if (component.Site?.Name is { } name)
            {
                components[name] = component;
            }
        }

        return components;
    }

    /// <summary>
    ///  Whether two values are the same: equal, the same component (by name), written as the same code, or, for a value
    ///  that has no code (an image read from the resources, a new object each load), of the same type.
    /// </summary>
    private static bool SameValue(object? a, object? b)
    {
        if (Equals(a, b))
        {
            return true;
        }

        if (a is null || b is null || a.GetType() != b.GetType())
        {
            return false;
        }

        if (a is IComponent componentA && b is IComponent componentB)
        {
            return componentA.Site?.Name == componentB.Site?.Name;
        }

        // The character set of a font has no effect.
        if (a is System.Drawing.Font fontA && b is System.Drawing.Font fontB)
        {
            return DesignFonts.RequestedFamily(fontA) == DesignFonts.RequestedFamily(fontB) && fontA.Size == fontB.Size && fontA.Unit == fontB.Unit && fontA.Style == fontB.Style;
        }

        try
        {
            return CodeValueWriter.Write(a) == CodeValueWriter.Write(b);
        }
        catch (Exception e) when (e is NotSupportedException or InvalidOperationException or ArgumentException)
        {
            return true;
        }
    }
}
