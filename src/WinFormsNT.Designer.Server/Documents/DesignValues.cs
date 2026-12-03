// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.ComponentModel;
using WinFormsNT.Design.Designers;
using WinFormsNT.Designer.Serialization;

namespace WinFormsNT.Designer.Server.Documents;

/// <summary>
///  The design's <see cref="IDesignValues"/>: what a built-in designer reads
///  a value with that the design keeps without applying it (<c>Visible</c>, <c>Enabled</c>). It answers the
///  value the code sets, the value the property has by itself when the code sets none, and the component's own value
///  for every other property. Nothing is set through it: a designer sets a property through its descriptor, as every
///  other, and the host writes it. It also says what the built-in designers need to offer only what can be written
///: whether a language other than the default is shown, and what of a component the base class gives.
///  UI thread.
/// </summary>
/// <param name="design">The design.</param>
/// <param name="structureFixed">Whether the design's file is shown in a language other than the default now.</param>
internal sealed class DesignValues(LoadedDesign design, Func<bool> structureFixed) : IDesignValues
{
    public bool StructureFixed => structureFixed();

    public InheritanceLevel InheritanceOf(IComponent component)
        => component == design.Root ? InheritanceLevel.NotInherited : design.InheritanceOf(component);

    public IReadOnlyList<object?>? BaseItems(IComponent component, string property) => design.BaseItems(component, property);

    public object? GetValue(IComponent component, string property)
    {
        ArgumentNullException.ThrowIfNull(component);
        if (TypeDescriptor.GetProperties(component)[property] is not { } descriptor)
        {
            return null;
        }

        string? name = DesignGeometry.Name(design, component);
        if (name is null || !DesignerLoader.IsShadowed(component == design.Root, property))
        {
            return descriptor.GetValue(component);
        }

        return design.Shadowed.TryGetValue((name, property), out object? kept) ? kept : design.UnsetShadowedValue(component, descriptor);
    }
}
