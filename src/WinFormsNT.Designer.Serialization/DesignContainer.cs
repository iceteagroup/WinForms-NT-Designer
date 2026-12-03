// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.ComponentModel;
using System.ComponentModel.Design;

namespace WinFormsNT.Designer.Serialization;

/// <summary>
///  The design-time container: every component of a document is sited here with its name and
///  <see cref="ISite.DesignMode"/> true. Written for this project on the framework's <see cref="Container"/>;
///  Phase 5 grows it into the designer host.
/// </summary>
public sealed class DesignContainer : Container
{
    private readonly ServiceContainer _services = new();

    public DesignContainer()
    {
        _services.AddService(typeof(IContainer), this);
    }

    public IServiceContainer Services => _services;

    /// <summary>The component named <paramref name="name"/>, or null.</summary>
    public IComponent? Find(string name) => Components[name];

    /// <summary>Gives a sited component a new name.</summary>
    public void Rename(IComponent component, string name)
    {
        if (component.Site is DesignSite site && site.Container == this)
        {
            site.Name = name;
        }
    }

    protected override ISite CreateSite(IComponent component, string? name) => new DesignSite(this, component, name);

    protected override object? GetService(Type service) => _services.GetService(service) ?? base.GetService(service);

    private sealed class DesignSite(DesignContainer container, IComponent component, string? name) : ISite
    {
        public IComponent Component { get; } = component;

        public IContainer Container => container;

        public bool DesignMode => true;

        public string? Name { get; set; } = name;

        public object? GetService(Type serviceType) => serviceType == typeof(ISite) ? this : container.GetService(serviceType);
    }
}
