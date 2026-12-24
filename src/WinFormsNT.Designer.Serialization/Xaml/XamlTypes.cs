// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.ComponentModel;
using System.Drawing;
using System.Globalization;
using System.Reflection;
using System.Windows.Forms;

namespace WinFormsNT.Designer.Serialization.Xaml;

/// <summary>
///  What a XAML design needs to know of the types it names: the types of the project's build and of winforms-nt, their
///  members, the components of the base class, and how a value is written as text and read back. The same rules as
///  winforms-nt's XamlLoader, which reads the file when the application runs.
/// </summary>
internal sealed class XamlTypes(TypeResolver resolver, Assembly? project, Type rootType, string className)
{
    /// <summary>The namespace of the elements without a prefix (System.Windows.Forms.XamlLoader.XmlNamespace).</summary>
    public const string DefaultNamespace = "http://schemas.winforms-nt.org/xaml";

    /// <summary>The namespace of <c>x:Name</c>, <c>x:Reference</c>...</summary>
    public const string XNamespace = "http://schemas.microsoft.com/winfx/2006/xaml";

    private const BindingFlags Declared = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

    private static readonly Assembly s_forms = typeof(Control).Assembly;

    /// <summary>The types <c>x:String</c>, <c>x:Int32</c>... name.</summary>
    public static readonly IReadOnlyDictionary<string, Type> Primitives = new[]
    {
        typeof(object), typeof(string), typeof(bool), typeof(char), typeof(byte), typeof(short), typeof(int), typeof(long),
        typeof(float), typeof(double), typeof(decimal), typeof(DateTime), typeof(TimeSpan), typeof(Guid),
    }.ToDictionary(t => t.Name, StringComparer.Ordinal);

    public TypeResolver Resolver => resolver;

    /// <summary>The type the root is an instance of while it is designed: the class's base type.</summary>
    public Type RootType => rootType;

    public string ClassName => className;

    public Type? Resolve(XamlTypeName name) => resolver.Resolve(name.FullName);

    /// <summary>A type as XAML names it.</summary>
    public XamlTypeName NameOf(Type type)
    {
        string? ns = type.Namespace;
        string name = (ns is null ? type.FullName! : type.FullName![(ns.Length + 1)..]).Replace('+', '.');
        string assembly = type.Assembly.GetName().Name!;
        return new XamlTypeName(ns, name, type.Assembly == project ? null : assembly == "System.Private.CoreLib" ? "System.Runtime" : assembly);
    }

    /// <summary>A type as C# code names it: resolved, or as far as the name itself says when the build does not have it.</summary>
    public (XamlTypeName Name, Type? Type) NameOf(string written)
    {
        if (resolver.Resolve(written) is { } type)
        {
            return type.IsGenericType || type.IsArray ? throw new NotSupportedException($"XAML cannot name the type {written}.") : (NameOf(type), type);
        }

        string name = written.Replace("global::", "", StringComparison.Ordinal);
        int dot = name.LastIndexOf('.');
        return name.AsSpan().IndexOfAnyExcept(s_nameChars) >= 0
            ? throw new NotSupportedException($"XAML cannot name the type {written}.")
            : (new XamlTypeName(dot < 0 ? null : name[..dot], name[(dot + 1)..], null), null);
    }

    private static readonly System.Buffers.SearchValues<char> s_nameChars = System.Buffers.SearchValues.Create("ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789_.");

    /// <summary>Whether elements name the type without a prefix.</summary>
    public static bool IsDefault(XamlTypeName name) => name.Namespace == "System.Windows.Forms" && name.Assembly == s_forms.GetName().Name;

    /// <summary>The public property (of the root also a protected one), or null.</summary>
    public static PropertyInfo? Property(Type? type, string name, bool includeProtected = false)
    {
        PropertyInfo? property = null;
        for (Type? t = type; t is not null; t = t.BaseType)
        {
            PropertyInfo? candidate = t.GetProperties(Declared).FirstOrDefault(p => p.Name == name && p.GetIndexParameters().Length == 0
                && (p.GetGetMethod(true) ?? p.GetSetMethod(true)) is { } m && (m.IsPublic || (includeProtected && (m.IsFamily || m.IsFamilyOrAssembly))));
            if (candidate is null)
            {
                continue;
            }

            // An override may have the getter alone: the setter is the base's.
            property ??= candidate;
            MethodInfo? getter = candidate.GetGetMethod(true);
            if (candidate.CanWrite || getter is null || getter.GetBaseDefinition() == getter)
            {
                return candidate.CanWrite && candidate.PropertyType == property.PropertyType ? candidate : property;
            }
        }

        return property;
    }

    public static bool CanWrite(PropertyInfo property, bool includeProtected)
        => property.GetSetMethod(true) is { } setter && (setter.IsPublic || (includeProtected && (setter.IsFamily || setter.IsFamilyOrAssembly)));

    public static EventInfo? Event(Type? type, string name)
    {
        for (Type? t = type; t is not null; t = t.BaseType)
        {
            if (t.GetEvent(name, Declared) is { } found && found.GetAddMethod(true)?.IsPublic == true)
            {
                return found;
            }
        }

        return null;
    }

    /// <summary>The <c>SetToolTip(Control, string)</c> of a provider, for a component of type <paramref name="target"/>.</summary>
    public static MethodInfo? ExtenderSetter(Type? provider, string property, Type? target)
        => provider?.GetMethods(BindingFlags.Instance | BindingFlags.Public)
            .Where(m => m.Name == "Set" + property && m.GetParameters() is [var receiver, _] && receiver.ParameterType.IsAssignableFrom(target ?? typeof(Control)))
            .OrderBy(m => m.GetParameters()[0].ParameterType == typeof(object) ? 1 : 0)
            .FirstOrDefault();

    /// <summary>
    ///  The type of the base class's component <paramref name="name"/>: of its field, or of the property a VB WithEvents
    ///  field is used through. Null when no base class has it.
    /// </summary>
    public Type? InheritedComponent(string name)
    {
        for (Type? t = rootType; t is not null && t.Assembly != s_forms; t = t.BaseType)
        {
            if (t.GetField(name, Declared) is { } field && (field.FieldType.IsInterface || typeof(IComponent).IsAssignableFrom(field.FieldType)))
            {
                return field.FieldType;
            }

            if (t.GetField("_" + name, Declared) is { } backing && DesignerLoader.WithEventsProperty(backing) is { } property && property.Name == name)
            {
                return property.PropertyType;
            }
        }

        return null;
    }

    /// <summary>Whether a property holds items an element of the XAML adds to: a list, or a class with an Add method.</summary>
    public static bool IsCollection(Type type)
        => typeof(System.Collections.IList).IsAssignableFrom(type)
            || (typeof(System.Collections.IEnumerable).IsAssignableFrom(type) && type != typeof(string) && !typeof(Control).IsAssignableFrom(type)
                && type.GetMethods().Any(m => m.Name == "Add" && m.GetParameters().Length == 1));

    /// <summary>The type of a collection's items, as AddRange or Add take it.</summary>
    public static Type ItemType(Type collection)
        => collection.GetMethods().Where(m => m.Name == "AddRange" && m.GetParameters() is [{ ParameterType.IsArray: true }]).Select(m => m.GetParameters()[0].ParameterType.GetElementType()!).OrderBy(t => t == typeof(string) ? 1 : 0).FirstOrDefault()
            ?? collection.GetMethods().Where(m => m.Name == "Add" && m.GetParameters().Length == 1).Select(m => m.GetParameters()[0].ParameterType).OrderBy(t => t == typeof(string) || t == typeof(object) ? 1 : 0).FirstOrDefault()
            ?? typeof(object);

    private static TypeConverter Converter(PropertyInfo? property, Type type)
    {
        TypeConverter? converter = property?.ReflectedType is { } owner ? TypeDescriptor.GetProperties(owner)[property.Name]?.Converter : null;
        return converter is not null && converter.CanConvertFrom(typeof(string)) ? converter : TypeDescriptor.GetConverter(type);
    }

    /// <summary>The value the text of an attribute means for a property of type <paramref name="type"/>.</summary>
    /// <exception cref="FormatException">The text is no value of the type.</exception>
    public static object? FromText(string text, Type type, PropertyInfo? property = null)
    {
        if (type == typeof(string) || type == typeof(object))
        {
            return text;
        }

        Type valueType = Nullable.GetUnderlyingType(type) ?? type;
        if (text.Length == 0 && valueType != type)
        {
            return null;
        }

        try
        {
            if (valueType.IsEnum)
            {
                return Enum.Parse(valueType, text);
            }

            TypeConverter converter = Converter(property, valueType);
            if (converter.CanConvertFrom(typeof(string)) && converter.ConvertFrom(null, CultureInfo.InvariantCulture, text) is var value && (value is null || type.IsInstanceOfType(value)))
            {
                return value;
            }
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            throw new FormatException($"\"{text}\" is not a valid {type.Name}. {e.Message}", e);
        }

        throw new FormatException($"\"{text}\" cannot be converted to a {type.Name}.");
    }

    /// <summary>A value as the text of an attribute, which reads back as the same value.</summary>
    /// <exception cref="NotSupportedException">No text says the value.</exception>
    public static string ToText(object value, Type type, PropertyInfo? property = null)
    {
        if (type == typeof(string) && value is string s)
        {
            return XamlTextDocument.CanHold(s) ? s : throw new NotSupportedException("The text has characters XML cannot hold.");
        }

        Type valueType = Nullable.GetUnderlyingType(type) ?? type;
        if (!type.IsInstanceOfType(value) && (!ExpressionEvaluator.TryConvert(value, type, out object? converted, out _) || (value = converted!) is null))
        {
            throw new NotSupportedException($"A {value?.GetType().Name} is not a {type.Name}.");
        }

        string? text;
        if (valueType.IsEnum)
        {
            text = value.ToString();
        }
        else if (value is Font font)
        {
            // The character set has no text (and no effect in winforms-nt).
            text = string.Create(CultureInfo.InvariantCulture, $"{DesignFonts.RequestedFamily(font)}, {font.Size}{s_units.GetValueOrDefault(font.Unit) ?? throw new NotSupportedException($"No text says a font in {font.Unit}.")}")
                + (font.Style == FontStyle.Regular ? "" : $", style={font.Style}");
        }
        else
        {
            TypeConverter converter = Converter(property, valueType);
            if (!converter.CanConvertTo(typeof(string)) || !converter.CanConvertFrom(typeof(string)))
            {
                throw new NotSupportedException($"A {value.GetType().Name} has no text.");
            }

            text = converter.ConvertTo(null, CultureInfo.InvariantCulture, value, typeof(string)) as string;
        }

        try
        {
            if (text is not null && XamlTextDocument.CanHold(text) && FromText(text, type, property) is { } back && (Equals(back, value) || Same(back, value)))
            {
                return text;
            }
        }
        catch (FormatException)
        {
        }

        throw new NotSupportedException($"No text says the value of the {value.GetType().Name}.");
    }

    private static readonly Dictionary<GraphicsUnit, string> s_units = new()
    {
        [GraphicsUnit.Point] = "pt", [GraphicsUnit.Pixel] = "px", [GraphicsUnit.Inch] = "in", [GraphicsUnit.Millimeter] = "mm",
        [GraphicsUnit.Document] = "doc", [GraphicsUnit.World] = "world",
    };

    /// <summary>Whether two values are written as the same code.</summary>
    private static bool Same(object a, object b)
    {
        if (a.GetType() != b.GetType())
        {
            return false;
        }

        if (a is Font x && b is Font y)
        {
            return DesignFonts.RequestedFamily(x) == DesignFonts.RequestedFamily(y) && x.Size == y.Size && x.Unit == y.Unit && x.Style == y.Style;
        }

        try
        {
            return CodeValueWriter.Write(a) == CodeValueWriter.Write(b);
        }
        catch (Exception e) when (e is NotSupportedException or InvalidOperationException or ArgumentException)
        {
            return false;
        }
    }
}
