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
///  <c>9F</c> floats, <c>((byte)(0))</c> casts, flags as <c>((T)((T.A | T.B)))</c>, colors with byte casts, fonts by
///  their requested family. Other values go through their type converter's <see cref="InstanceDescriptor"/>
///  (constructor, static member or static method). Written for this project.
/// </summary>
public static class CodeValueWriter
{
    /// <summary>The C# expression for <paramref name="value"/>.</summary>
    /// <exception cref="NotSupportedException">The value has no code representation (no instance descriptor).</exception>
    public static string Write(object? value)
    {
        StringBuilder text = new();
        Append(text, value);
        return text.ToString();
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
            case decimal m:
                int[] bits = decimal.GetBits(m);
                text.Append("new decimal(new int[] {").Append(string.Join(", ", bits.Select(b => b.ToString(CultureInfo.InvariantCulture)))).Append("})");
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
            case Font font:
                AppendFont(text, font);
                break;
            case Color color:
                AppendColor(text, color);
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

    private static ulong Bits(object value) => Type.GetTypeCode(Enum.GetUnderlyingType(value.GetType())) is TypeCode.UInt64 or TypeCode.UInt32 or TypeCode.UInt16 or TypeCode.Byte
        ? System.Convert.ToUInt64(value, CultureInfo.InvariantCulture)
        : unchecked((ulong)System.Convert.ToInt64(value, CultureInfo.InvariantCulture));

    /// <summary>A defined value as T.Name; a flag combination as Visual Studio casts it: ((T)(((T.A | T.B) | T.C))).</summary>
    private static void AppendEnum(StringBuilder text, Enum value)
    {
        Type type = value.GetType();
        string typeName = TypeName(type);
        if (Enum.IsDefined(type, value))
        {
            text.Append(typeName).Append('.').Append(Enum.GetName(type, value));
            return;
        }

        // Greedy: the largest defined value contained in what is left, until nothing is (Keys mixes composite values,
        // S = 0x53, with modifier bits). Parts are written single bits first, then by value: Control | O, Top | Left.
        ulong bits = Bits(value);
        List<(ulong Flag, string Name)> chosen = [];
        foreach (object defined in Enum.GetValues(type).Cast<object>().OrderByDescending(Bits))
        {
            ulong flag = Bits(defined);
            if (flag != 0 && (bits & flag) == flag)
            {
                chosen.Add((flag, $"{typeName}.{Enum.GetName(type, defined)}"));
                bits &= ~flag;
            }
        }

        List<string> parts = [.. chosen.OrderBy(c => System.Numerics.BitOperations.PopCount(c.Flag)).ThenBy(c => c.Flag).Select(c => c.Name)];
        if (bits != 0 || parts.Count < 2)
        {
            text.Append("((").Append(typeName).Append(")(").Append(System.Convert.ToInt64(value, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture)).Append("))");
            return;
        }

        string combined = parts[0];
        for (int i = 1; i < parts.Count; i++)
        {
            combined = $"({combined} | {parts[i]})";
        }

        text.Append("((").Append(typeName).Append(")(").Append(combined).Append("))");
    }

    /// <summary>
    ///  new System.Drawing.Font("Segoe UI", 9F[, style, unit[, ((byte)(charset))]]): the family as requested (the
    ///  machine may substitute another), style and unit when not the defaults, the charset when not DEFAULT_CHARSET (1).
    /// </summary>
    private static void AppendFont(StringBuilder text, Font font)
    {
        const byte DefaultCharSet = 1;
        text.Append("new System.Drawing.Font(").Append(SymbolDisplay.FormatLiteral(DesignFonts.RequestedFamily(font), quote: true)).Append(", ");
        Append(text, font.Size);
        bool charset = font.GdiCharSet != DefaultCharSet || font.GdiVerticalFont;
        if (charset || font.Style != FontStyle.Regular || font.Unit != GraphicsUnit.Point)
        {
            text.Append(", ");
            AppendEnum(text, font.Style);
            text.Append(", ");
            AppendEnum(text, font.Unit);
        }

        if (charset)
        {
            text.Append(", ");
            Append(text, font.GdiCharSet);
        }

        if (font.GdiVerticalFont)
        {
            text.Append(", true");
        }

        text.Append(')');
    }

    /// <summary>Known and system colors by name; others as Color.FromArgb with ((int)(((byte)(n)))) arguments.</summary>
    private static void AppendColor(StringBuilder text, Color color)
    {
        if (color.IsEmpty)
        {
            text.Append("System.Drawing.Color.Empty");
        }
        else if (color.IsSystemColor)
        {
            text.Append("System.Drawing.SystemColors.").Append(color.Name);
        }
        else if (color.IsKnownColor)
        {
            text.Append("System.Drawing.Color.").Append(color.Name);
        }
        else
        {
            static string Channel(int c) => $"((int)(((byte)({c.ToString(CultureInfo.InvariantCulture)}))))";
            text.Append("System.Drawing.Color.FromArgb(");
            if (color.A != 255)
            {
                text.Append(Channel(color.A)).Append(", ");
            }

            text.Append(Channel(color.R)).Append(", ").Append(Channel(color.G)).Append(", ").Append(Channel(color.B)).Append(')');
        }
    }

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
                AppendArguments(text, arguments);
                break;
            case PropertyInfo or FieldInfo:
                text.Append(TypeName(descriptor.MemberInfo.DeclaringType!)).Append('.').Append(descriptor.MemberInfo.Name);
                break;
            case MethodInfo { IsStatic: true } method:
                text.Append(TypeName(method.DeclaringType!)).Append('.').Append(method.Name);
                AppendArguments(text, arguments);
                break;
            default:
                throw new NotSupportedException($"Unsupported instance descriptor for {value.GetType().Name}.");
        }
    }

    private static void AppendArguments(StringBuilder text, object?[] arguments)
    {
        text.Append('(');
        for (int i = 0; i < arguments.Length; i++)
        {
            text.Append(i == 0 ? "" : ", ");
            Append(text, arguments[i]);
        }

        text.Append(')');
    }
}
