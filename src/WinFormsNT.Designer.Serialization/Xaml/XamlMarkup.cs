// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Text;

namespace WinFormsNT.Designer.Serialization.Xaml;

/// <summary>A markup extension: <c>{Binding Name, Source={x:Reference customers}, FormatString='N2'}</c>.</summary>
internal sealed record XamlMarkup(string Name, IReadOnlyList<object> Positional, IReadOnlyList<(string Key, object Value)> Named)
{
    /// <summary>Whether a value is a markup extension: it starts with a brace, and not with the escape <c>{}</c>.</summary>
    public static bool IsMarkup(string text) => text.StartsWith('{') && !text.StartsWith("{}", StringComparison.Ordinal);

    public static string Unescape(string text) => text.StartsWith("{}", StringComparison.Ordinal) ? text[2..] : text;

    /// <summary>A literal text, which may start with a brace.</summary>
    public static string EscapeLiteral(string text) => text.StartsWith('{') ? "{}" + text : text;

    /// <summary>An argument's text, quoted when it has a character that ends it.</summary>
    public static string Quote(string text)
        => text.Length > 0 && !text.AsSpan().ContainsAny("{},='\\") && text.Trim().Length == text.Length ? text
            : $"'{text.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("'", "\\'", StringComparison.Ordinal)}'";

    /// <exception cref="FormatException">The text is no markup extension.</exception>
    public static XamlMarkup Parse(string text)
    {
        int position = 0;
        XamlMarkup markup = ParseExtension(text, ref position);
        Spaces(text, ref position);
        return position == text.Length ? markup : throw new FormatException($"Unexpected text after the closing brace in \"{text}\".");
    }

    private static XamlMarkup ParseExtension(string text, ref int position)
    {
        position++;
        Spaces(text, ref position);
        int start = position;
        while (position < text.Length && text[position] is not ('}' or ',') && !char.IsWhiteSpace(text[position]))
        {
            position++;
        }

        string name = text[start..position];
        List<object> positional = [];
        List<(string, object)> named = [];
        Spaces(text, ref position);
        while (position < text.Length && text[position] != '}')
        {
            object value = ParseValue(text, ref position, out bool quoted);
            Spaces(text, ref position);
            if (!quoted && value is string key && position < text.Length && text[position] == '=')
            {
                position++;
                Spaces(text, ref position);
                named.Add((key, ParseValue(text, ref position, out _)));
                Spaces(text, ref position);
            }
            else
            {
                positional.Add(value);
            }

            if (position < text.Length && text[position] == ',')
            {
                position++;
                Spaces(text, ref position);
            }
            else if (position < text.Length && text[position] != '}')
            {
                throw new FormatException($"A comma is missing in \"{text}\".");
            }
        }

        if (name.Length == 0 || position >= text.Length)
        {
            throw new FormatException($"\"{text}\" is not a markup extension.");
        }

        position++;
        return new XamlMarkup(name, positional, named);
    }

    private static object ParseValue(string text, ref int position, out bool quoted)
    {
        quoted = false;
        if (position < text.Length && text[position] == '{')
        {
            return ParseExtension(text, ref position);
        }

        StringBuilder value = new();
        if (position < text.Length && text[position] == '\'')
        {
            quoted = true;
            for (position++; position < text.Length && text[position] != '\''; position++)
            {
                if (text[position] == '\\' && position + 1 < text.Length && text[position + 1] is '\'' or '\\')
                {
                    position++;
                }

                value.Append(text[position]);
            }

            if (position++ >= text.Length)
            {
                throw new FormatException($"The closing quote is missing in \"{text}\".");
            }

            return value.ToString();
        }

        while (position < text.Length && text[position] is not (',' or '}' or '='))
        {
            value.Append(text[position++]);
        }

        return value.ToString().TrimEnd();
    }

    private static void Spaces(string text, ref int position)
    {
        while (position < text.Length && char.IsWhiteSpace(text[position]))
        {
            position++;
        }
    }
}
