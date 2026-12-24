// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.ComponentModel;
using System.ComponentModel.Design.Serialization;
using System.Drawing;
using System.Globalization;
using System.Reflection;
using System.Text;
using Microsoft.CodeAnalysis.CSharp;

namespace WinFormsNT.Designer.Serialization;

/// <summary>
///  Writes a value as a C# expression in the usual generated style: fully qualified type names,
///  <c>9F</c> floats, <c>((byte)(0))</c> casts, flags as <c>((T)((T.A | T.B)))</c>. Only what C# has a literal or an
///  operator for is written here (strings, numbers, booleans, types, arrays, the names of an enumeration); every other
///  value, fonts and colors included, is what its type converter's <see cref="InstanceDescriptor"/> says (constructor,
///  static member or static method). Written for this project.
/// </summary>
public static class CodeValueWriter
{
    static CodeValueWriter() => ShortDecimalConverter.Install();

    /// <summary>The C# expression for <paramref name="value"/>.</summary>
    /// <exception cref="NotSupportedException">The value has no code representation (no instance descriptor).</exception>
    public static string Write(object? value)
    {
        StringBuilder text = new();
        Append(text, value);
        return text.ToString();
    }

    /// <summary>
    ///  Whether two fonts are the same but for the character set, which has no effect in winforms-nt and which no text of
    ///  a font says: their converter gives both one text (family, size, unit, style and the text settings that are set).
    /// </summary>
    internal static bool SameFont(System.Drawing.Font a, System.Drawing.Font b)
    {
        System.ComponentModel.TypeConverter converter = System.ComponentModel.TypeDescriptor.GetConverter(typeof(System.Drawing.Font));
        return converter.ConvertToInvariantString(a) == converter.ConvertToInvariantString(b);
    }

    /// <summary>A type name as designer code writes it: fully qualified, nested types with dots, keywords for primitives.</summary>
    public static string TypeName(Type type) => type switch
    {
        _ when type == typeof(string) => "string",
        _ when type == typeof(object) => "object",
        _ when type == typeof(int) => "int",
        _ when type == typeof(bool) => "bool",
        _ when type == typeof(byte) => "byte",
        _ when type == typeof(char) => "char",
        _ when type == typeof(short) => "short",
        _ when type == typeof(long) => "long",
        _ when type == typeof(float) => "float",
        _ when type == typeof(double) => "double",
        _ when type == typeof(decimal) => "decimal",
        { IsArray: true } => TypeName(type.GetElementType()!) + "[]",
        _ => type.FullName!.Replace('+', '.'),
    };

    private static void Append(StringBuilder text, object? value)
    {
        switch (value)
        {
            case null:
                text.Append("null");
                break;
            case string s:
                text.Append(SymbolDisplay.FormatLiteral(s, quote: true));
                break;
            case char c:
                text.Append(SymbolDisplay.FormatLiteral(c, quote: true));
                break;
            case bool b:
                text.Append(b ? "true" : "false");
                break;
            case int i:
                text.Append(i.ToString(CultureInfo.InvariantCulture));
                break;
            case float f:
                text.Append(f.ToString("R", CultureInfo.InvariantCulture)).Append('F');
                break;
            case double d:
                text.Append(d.ToString("R", CultureInfo.InvariantCulture)).Append('D');
                break;
            case byte or sbyte or short or ushort or uint or long or ulong:
                text.Append("((").Append(TypeName(value.GetType())).Append(")(").Append(System.Convert.ToString(value, CultureInfo.InvariantCulture)).Append("))");
                break;
            case Enum e:
                AppendEnum(text, e);
                break;
            case Type t:
                text.Append("typeof(").Append(TypeName(t)).Append(')');
                break;
            case Array array:
                text.Append("new ").Append(TypeName(array.GetType().GetElementType()!)).Append("[] {");
                for (int i = 0; i < array.Length; i++)
                {
                    text.Append(i == 0 ? "" : ", ");
                    Append(text, array.GetValue(i));
                }

                text.Append('}');
                break;
            default:
                AppendDescribed(text, value);
                break;
        }
    }

    /// <summary>
    ///  An enumeration value by the parts its converter gives (<c>Enum[]</c>): one as T.Name, more as Visual Studio
    ///  casts them: ((T)(((T.A | T.B) | T.C))).
    /// </summary>
    private static void AppendEnum(StringBuilder text, Enum value)
    {
        Type type = value.GetType();
        string typeName = TypeName(type);
        Enum[] parts = [value];
        if (!Enum.IsDefined(type, value) && TypeDescriptor.GetConverter(type) is { } converter && converter.CanConvertTo(typeof(Enum[])))
        {
            parts = (Enum[]?)converter.ConvertTo(value, typeof(Enum[])) ?? parts;
        }

        if (parts.Length == 0 || parts.Any(p => !Enum.IsDefined(type, p)))
        {
            text.Append("((").Append(typeName).Append(")(").Append(System.Convert.ToInt64(value, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture)).Append("))");
            return;
        }

        string combined = $"{typeName}.{Enum.GetName(type, parts[0])}";
        if (parts.Length == 1)
        {
            text.Append(combined);
            return;
        }

        foreach (Enum part in parts.Skip(1))
        {
            combined = $"({combined} | {typeName}.{Enum.GetName(type, part)})";
        }

        text.Append("((").Append(typeName).Append(")(").Append(combined).Append("))");
    }

    /// <summary>A value as its converter describes it: a constructor or static method call, or a static member.</summary>
    private static void AppendDescribed(StringBuilder text, object value)
    {
        TypeConverter converter = TypeDescriptor.GetConverter(value);
        if (!converter.CanConvertTo(typeof(InstanceDescriptor)) || converter.ConvertTo(value, typeof(InstanceDescriptor)) is not InstanceDescriptor descriptor)
        {
            throw new NotSupportedException($"A {value.GetType().Name} has no code representation.");
        }

        object?[] arguments = [.. descriptor.Arguments.Cast<object?>()];
        switch (descriptor.MemberInfo)
        {
            case ConstructorInfo constructor:
                text.Append("new ").Append(TypeName(constructor.DeclaringType!));
                AppendArguments(text, constructor.GetParameters(), arguments);
                break;
            case PropertyInfo or FieldInfo:
                text.Append(TypeName(descriptor.MemberInfo.DeclaringType!)).Append('.').Append(descriptor.MemberInfo.Name);
                break;
            case MethodInfo { IsStatic: true } method:
                text.Append(TypeName(method.DeclaringType!)).Append('.').Append(method.Name);
                AppendArguments(text, method.GetParameters(), arguments);
                break;
            default:
                throw new NotSupportedException($"Unsupported instance descriptor for {value.GetType().Name}.");
        }
    }

    /// <summary>The arguments; a number of another type than its parameter is cast to that, as in Visual Studio: ((int)(((byte)(240)))).</summary>
    private static void AppendArguments(StringBuilder text, ParameterInfo[] parameters, object?[] arguments)
    {
        text.Append('(');
        for (int i = 0; i < arguments.Length; i++)
        {
            text.Append(i == 0 ? "" : ", ");
            Type parameter = parameters[i].ParameterType;
            if (arguments[i] is { } argument && argument.GetType().IsPrimitive && parameter.IsPrimitive && argument.GetType() != parameter)
            {
                text.Append("((").Append(TypeName(parameter)).Append(")(");
                Append(text, argument);
                text.Append("))");
            }
            else
            {
                Append(text, arguments[i]);
            }
        }

        text.Append(')');
    }
}
