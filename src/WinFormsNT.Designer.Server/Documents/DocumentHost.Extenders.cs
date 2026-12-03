// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.ComponentModel;
using System.Globalization;
using System.Reflection;
using System.Text.Json;
using WinFormsNT.Designer.Protocol.JsonRpc;
using WinFormsNT.Designer.Protocol.Messages;
using WinFormsNT.Designer.Serialization;
using WinFormsNT.Designer.Server.Rpc;

namespace WinFormsNT.Designer.Server.Documents;

/// <summary>
///  Extender properties (Phase 8.2): a component of the design that is an <see cref="IExtenderProvider"/> and
///  declares <see cref="ProvidePropertyAttribute"/>s (a ToolTip's ToolTip, an ErrorProvider's Error) adds a property to
///  each component it can extend. The grid shows it as "ToolTip on toolTip1" (<see cref="PropertyItem.ProvidedBy"/>),
///  named <c>ToolTip@toolTip1</c>; it is read and set with the provider's <c>GetToolTip</c> and <c>SetToolTip</c>, and
///  written as <c>this.toolTip1.SetToolTip(this.button1, "text");</c>.
/// </summary>
public sealed partial class DocumentHost
{
    private const char ExtenderSeparator = '@';

    /// <summary>An extender property of a component: its provider, the property's name, and the provider's Get and Set methods.</summary>
    private sealed record Extender(IComponent Provider, string ProviderName, string Name, MethodInfo Getter, MethodInfo Setter)
    {
        public string Id => $"{Name}{ExtenderSeparator}{ProviderName}";
    }

    /// <summary>
    ///  The extender properties the design's providers give <paramref name="component"/>. A provider the base class keeps
    ///  in a private field gives none: the designed class's code cannot name it (<c>this.toolTip1.SetToolTip</c>).
    /// </summary>
    private static List<Extender> Extenders(LoadedDesign design, IComponent component)
    {
        List<Extender> extenders = [];
        foreach (IComponent provider in design.Container.Components)
        {
            if (provider == component || provider is not IExtenderProvider extender || DesignGeometry.Name(design, provider) is not { } providerName
                || DesignGeometry.IsReadOnlyInherited(design, provider))
            {
                continue;
            }

            bool canExtend;
            try
            {
                canExtend = extender.CanExtend(component);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                canExtend = false;
            }

            if (!canExtend)
            {
                continue;
            }

            foreach (ProvidePropertyAttribute attribute in TypeDescriptor.GetAttributes(provider).OfType<ProvidePropertyAttribute>())
            {
                Type receiver = Type.GetType(attribute.ReceiverTypeName) ?? AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType(attribute.ReceiverTypeName.Split(',')[0])).FirstOrDefault(t => t is not null) ?? typeof(object);
                if (!receiver.IsInstanceOfType(component))
                {
                    continue;
                }

                Type type = provider.GetType();
                if (type.GetMethod("Get" + attribute.PropertyName, [receiver]) is { } getter
                    && type.GetMethod("Set" + attribute.PropertyName, [receiver, getter.ReturnType]) is { } setter
                    && getter.GetCustomAttribute<BrowsableAttribute>() is not { Browsable: false })
                {
                    extenders.Add(new Extender(provider, providerName, attribute.PropertyName, getter, setter));
                }
            }
        }

        return extenders;
    }

    /// <summary>The grid's items of a component's extender properties.</summary>
    private static IEnumerable<PropertyItem> ExtenderItems(LoadedDesign design, IComponent component)
    {
        foreach (Extender extender in Extenders(design, component))
        {
            object? value;
            try
            {
                value = extender.Getter.Invoke(extender.Provider, [component]);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                continue;
            }

            Type type = extender.Getter.ReturnType;
            TypeConverter converter = TypeDescriptor.GetConverter(type);

            // Its type's values and editor, as a property grid offers them: a tool tip's multi-line text, an
            // error icon's alignment, ShowHelp's True and False.
            ExtenderDescriptor descriptor = new(extender);
            bool isFlags = type.IsEnum && type.IsDefined(typeof(FlagsAttribute), inherit: false);
            string[]? standard = null;
            try
            {
                if (isFlags)
                {
                    standard = [.. Enum.GetValues(type).Cast<object>().Where(v => IsSingleFlag(System.Convert.ToUInt64(v, CultureInfo.InvariantCulture))).Select(v => v.ToString()!).Distinct()];
                }
                else if (converter.GetStandardValuesSupported(Context(design, component, descriptor)) && converter.GetStandardValues(Context(design, component, descriptor)) is { } values)
                {
                    standard = [.. values.Cast<object?>().Select(v => converter.ConvertToInvariantString(v) ?? "")];
                }
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                standard = null;
            }

            PropertyEditorKind editor;
            try
            {
                editor = EditorKind(design, component, descriptor);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                editor = PropertyEditorKind.None;
            }

            yield return new PropertyItem(extender.Id, $"{extender.Name} on {extender.ProviderName}", extender.Getter.GetCustomAttribute<CategoryAttribute>()?.Category ?? "Misc",
                type.FullName ?? type.Name, converter.ConvertToInvariantString(value) ?? "", IsReadOnly: false, IsDefault: IsExtenderDefault(design, extender, component, value), editor)
            {
                Description = extender.Getter.GetCustomAttribute<DescriptionAttribute>()?.Description,
                Value = value is bool or string or int or double ? JsonSerializer.SerializeToElement(value) : null,
                ProvidedBy = extender.ProviderName,
                StandardValues = standard,
                IsFlags = isFlags,
            };
        }
    }

    /// <summary>
    ///  An extender property as a property of the component it extends: its provider's Get and Set, with their
    ///  attributes (the editor <c>GetToolTip</c> names, its category, its default), so its editor is found and given its
    ///  value as a property's.
    /// </summary>
    private sealed class ExtenderDescriptor(Extender extender)
        : PropertyDescriptor(extender.Name, [.. extender.Getter.GetCustomAttributes<Attribute>(inherit: true)])
    {
        public Extender Extender => extender;

        public override Type ComponentType => extender.Getter.GetParameters()[0].ParameterType;

        public override bool IsReadOnly => false;

        public override Type PropertyType => extender.Getter.ReturnType;

        public override bool CanResetValue(object component) => false;

        public override object? GetValue(object? component) => extender.Getter.Invoke(extender.Provider, [component]);

        public override void ResetValue(object component)
        {
        }

        public override void SetValue(object? component, object? value) => extender.Setter.Invoke(extender.Provider, [component, value]);

        public override bool ShouldSerializeValue(object component) => !IsExtenderDefault(extender, GetValue(component));
    }

    /// <summary>The extender property <paramref name="id"/> (<c>ToolTip@toolTip1</c>) of a component, as a property; null when it has none.</summary>
    private static PropertyDescriptor? ExtenderProperty(LoadedDesign design, IComponent component, string id)
        => Extenders(design, component).FirstOrDefault(e => e.Id == id) is { } extender ? new ExtenderDescriptor(extender) : null;

    /// <summary>Whether an extender property's value is its default: its <c>[DefaultValue]</c>, or null or empty without one.</summary>
    private static bool IsExtenderDefault(Extender extender, object? value)
        => extender.Getter.GetCustomAttribute<DefaultValueAttribute>() is { } defaultValue ? Equals(defaultValue.Value, value) : value is null or "";

    /// <summary>
    ///  Whether an extender property has the value no statement needs: the base's value when the base class sets it on an
    ///  inherited component (as a property's base value), else its default.
    /// </summary>
    private static bool IsExtenderDefault(LoadedDesign design, Extender extender, IComponent component, object? value)
        => TryGetBaseExtenderValue(design, extender, component, out object? baseValue) ? Equals(baseValue, value) : IsExtenderDefault(extender, value);

    /// <summary>The base class's value of an extender property on an inherited component; false when the base gives none.</summary>
    private static bool TryGetBaseExtenderValue(LoadedDesign design, Extender extender, IComponent component, out object? value)
    {
        value = null;
        return design.InheritanceOf(component) != InheritanceLevel.NotInherited && component.Site?.Name is { } name
            && design.TryGetBaseExtenderValue(extender.ProviderName, extender.Name, name, out value);
    }

    /// <summary>
    ///  Sets (or with a null <paramref name="value"/>, resets) an extender property of components, as one transaction.
    ///  A value back at its default removes the call. On an inherited component the base class's value stands for the
    ///  default: clearing a tool tip the base sets writes the call with the empty value, and Reset goes back to
    ///  the base's.
    /// </summary>
    private TextEdit? ExtenderChange(DesignerFile file, IReadOnlyList<string> componentIds, string id, JsonElement? value)
    {
        List<(string Provider, string Property, string Component, string? Code, object? Value)> changes = _ui.InvokeAsync(() =>
        {
            LoadedDesign design = file.Design!;
            List<(string, string, string, string?, object?)> list = [];
            foreach (string componentId in componentIds)
            {
                IComponent component = Component(design, componentId);
                Extender extender = Extenders(design, component).FirstOrDefault(e => e.Id == id)
                    ?? throw new RpcException(RpcErrorCodes.InvalidParams, $"{componentId} has no property {id}.");
                Type type = extender.Getter.ReturnType;
                object? newValue = value is { } v ? ReadExtender(v, type)
                    : TryGetBaseExtenderValue(design, extender, component, out object? baseValue) ? baseValue
                    : extender.Getter.GetCustomAttribute<DefaultValueAttribute>()?.Value;
                try
                {
                    extender.Setter.Invoke(extender.Provider, [component, newValue]);
                }
                catch (TargetInvocationException ex) when (ex.InnerException is { } inner)
                {
                    throw new RpcException(RpcErrorCodes.InvalidParams, inner.Message);
                }

                list.Add((extender.ProviderName, extender.Name, componentId, IsExtenderDefault(design, extender, component, newValue) ? null : CodeValueWriter.Write(newValue), newValue));
            }

            return list;
        }).GetAwaiter().GetResult();

        // A call that reads its text from the .resx (resources.GetString("button1.ToolTip"), a Localizable form) keeps
        // doing so: the text is written there, in the shown language's file.
        List<DesignerFile.LocalizedValue> localized = [];
        return file.Apply($"Set {id.Split(ExtenderSeparator)[0]}", editor =>
        {
            foreach ((string provider, string property, string component, string? code, object? newValue) in changes)
            {
                if (newValue is string or null && editor.ExtenderResourceName(provider, property, component) is { } name)
                {
                    localized.Add(new DesignerFile.LocalizedValue(name, null, (string?)newValue ?? "", IsDefault: code is null, Reset: value is null));
                    continue;
                }

                editor.SetExtender(provider, property, component, code);
            }
        }, localizedChange: localized);
    }

    private static object? ReadExtender(JsonElement value, Type type)
    {
        if (value.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        if (value.ValueKind != JsonValueKind.String)
        {
            return value.Deserialize(type);
        }

        try
        {
            return type == typeof(string) ? value.GetString() : TypeDescriptor.GetConverter(type).ConvertFromString(null, CultureInfo.InvariantCulture, value.GetString()!);
        }
        catch (Exception ex) when (ex is FormatException or NotSupportedException or ArgumentException)
        {
            throw new RpcException(RpcErrorCodes.InvalidParams, ex.Message);
        }
    }
}
