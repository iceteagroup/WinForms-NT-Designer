// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Collections;
using System.ComponentModel;
using System.ComponentModel.Design;
using System.ComponentModel.Design.Serialization;
using System.Windows.Forms;
using WinFormsNT.Designer.Serialization;

namespace WinFormsNT.Designer.Server.Documents;

/// <summary>
///  The design's <see cref="INameCreationService"/>: the names the designer host gives the components a designer creates
///  (<c>tabPage</c> followed by the first number no component or field uses, as Visual Studio names them), and whether a
///  name is a valid, unused field name. The toolbox and paste name what they add the same way. UI thread.
/// </summary>
internal sealed class DesignNames(LoadedDesign design) : INameCreationService
{
    public string CreateName(IContainer? container, Type dataType)
    {
        ArgumentNullException.ThrowIfNull(dataType);
        string baseName = char.ToLowerInvariant(dataType.Name[0]) + dataType.Name[1..];
        for (int n = 1; ; n++)
        {
            string name = baseName + n;
            if (IsFree(name) && (container is null || container == design.Container || container.Components[name] is null))
            {
                return name;
            }
        }
    }

    /// <summary>A C# identifier that no component, field or the components container has.</summary>
    public bool IsValidName(string name)
        => !string.IsNullOrEmpty(name) && Microsoft.CodeAnalysis.CSharp.SyntaxFacts.IsValidIdentifier(name) && IsFree(name);

    public void ValidateName(string name)
    {
        if (!IsValidName(name))
        {
            throw new ArgumentException($"{name} is not a valid, unused name.", nameof(name));
        }
    }

    private bool IsFree(string name) => design.Find(name) is null && name != "components" && !design.Code.Declares(name);
}

/// <summary>
///  The design's <see cref="IReferenceService"/>: the components of the design by name, and the component an object
///  belongs to (a part such as <c>splitContainer1.Panel1</c> belongs to its control, a control the code creates without
///  a field to the closest designed control around it). UI thread.
/// </summary>
internal sealed class DesignReferences(LoadedDesign design) : IReferenceService
{
    public IComponent? GetComponent(object reference)
    {
        ArgumentNullException.ThrowIfNull(reference);
        for (Control? control = reference as Control; control is not null; control = control.Parent)
        {
            if (control.Site?.Container == design.Container || control == design.Root)
            {
                return control;
            }
        }

        return reference is IComponent component && (component.Site?.Container == design.Container || component == design.Root) ? component : null;
    }

    public string? GetName(object reference) => reference is IComponent component ? DesignGeometry.Name(design, component) : null;

    public object? GetReference(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        return name == design.Code.ClassName ? design.Root : design.Find(name);
    }

    public object[] GetReferences() => [.. design.Container.Components.Cast<object>()];

    public object[] GetReferences(Type baseType)
    {
        ArgumentNullException.ThrowIfNull(baseType);
        return [.. design.Container.Components.Cast<object>().Where(baseType.IsInstanceOfType)];
    }
}

/// <summary>
///  The design's <see cref="IExtenderProviderService"/> and <see cref="IExtenderListService"/>: the extender providers
///  that <see cref="TypeDescriptor"/> asks for the properties of a designed component. They are the design's components
///  that are providers (a ToolTip, an ErrorProvider: what TypeDescriptor finds without the service) and those a designer
///  adds. A provider a designer adds is not a component of the form: its properties are design-time state that
///  designer code reads and sets through <see cref="TypeDescriptor"/>; the property grid lists and writes the properties
///  of the providers that are components (the code has a field to call them on). UI thread.
/// </summary>
internal sealed class DesignExtenders(LoadedDesign design) : IExtenderProviderService, IExtenderListService
{
    private readonly List<IExtenderProvider> _added = [];

    /// <summary>The providers designers added.</summary>
    public IReadOnlyList<IExtenderProvider> Added => _added;

    public void AddExtenderProvider(IExtenderProvider provider)
    {
        ArgumentNullException.ThrowIfNull(provider);
        if (_added.Contains(provider))
        {
            throw new ArgumentException("The extender provider is already added.", nameof(provider));
        }

        _added.Add(provider);
        Refresh();
    }

    public void RemoveExtenderProvider(IExtenderProvider provider)
    {
        ArgumentNullException.ThrowIfNull(provider);
        if (_added.Remove(provider))
        {
            Refresh();
        }
    }

    public IExtenderProvider[] GetExtenderProviders()
        => [.. design.Container.Components.OfType<IExtenderProvider>(), .. _added];

    // TypeDescriptor caches a component's extenders: the designed components are described again.
    private void Refresh()
    {
        foreach (IComponent component in design.Container.Components)
        {
            TypeDescriptor.Refresh(component);
        }
    }
}
