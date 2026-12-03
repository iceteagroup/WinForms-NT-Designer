// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Security;
using System.Text.RegularExpressions;

namespace WinFormsNT.Designer.Serialization;

/// <summary>
///  Design-time values Visual Studio keeps in a form's .resx as <c>&lt;metadata&gt;</c> rather than in code (Phase 7.3):
///  <c>button1.Locked</c>, <c>$this.Locked</c>. Edits are minimal: the element is inserted before <c>&lt;/root&gt;</c>,
///  removed with its line, or a new .resx is written when the form has none.
/// </summary>
public static partial class ResxMetadata
{
    private const string BooleanType = "System.Boolean, mscorlib, Version=4.0.0.0, Culture=neutral, PublicKeyToken=b77a5c561934e089";

    [GeneratedRegex("""[ \t]*<metadata name="(?<name>[^"]*)"[^>]*>\s*<value>(?<value>[^<]*)</value>\s*</metadata>\r?\n?""")]
    private static partial Regex Element();

    /// <summary>The boolean metadata <paramref name="name"/> of the .resx text, or null when it is absent (or not a boolean).</summary>
    public static bool? GetBoolean(string? resx, string name)
    {
        if (resx is null)
        {
            return null;
        }

        Match? match = Element().Matches(resx).FirstOrDefault(m => Unescape(m.Groups["name"].Value) == name);
        return match is not null && bool.TryParse(match.Groups["value"].Value.Trim(), out bool value) ? value : null;
    }

    /// <summary>
    ///  The .resx text with the boolean metadata <paramref name="name"/> set (null removes it). A .resx is created when
    ///  <paramref name="resx"/> is null and a value is set.
    /// </summary>
    public static string? SetBoolean(string? resx, string name, bool? value)
        => Set(resx, name, BooleanType, value is null ? null : value.Value ? "True" : "False");

    private const string StringType = "System.String, mscorlib, Version=4.0.0.0, Culture=neutral, PublicKeyToken=b77a5c561934e089";

    /// <summary>The string metadata <paramref name="name"/> of the .resx text, or null when it is absent.</summary>
    public static string? GetString(string? resx, string name)
    {
        if (resx is null)
        {
            return null;
        }

        Match? match = Element().Matches(resx).FirstOrDefault(m => Unescape(m.Groups["name"].Value) == name);
        return match is null ? null : Unescape(match.Groups["value"].Value);
    }

    /// <summary>The .resx text with the string metadata <paramref name="name"/> set (null removes it).</summary>
    public static string? SetString(string? resx, string name, string? value) => Set(resx, name, StringType, value);

    private static string? Set(string? resx, string name, string type, string? value)
    {
        string newLine = resx?.Contains("\r\n", StringComparison.Ordinal) == true ? "\r\n" : "\n";
        string element = value is null ? "" : $"  <metadata name=\"{SecurityElement.Escape(name)}\" type=\"{type}\">{newLine}    <value>{SecurityElement.Escape(value)}</value>{newLine}  </metadata>{newLine}";
        if (resx is null)
        {
            return value is null ? null : NewResx(newLine).Replace("</root>", element + "</root>", StringComparison.Ordinal);
        }

        Match? existing = Element().Matches(resx).FirstOrDefault(m => Unescape(m.Groups["name"].Value) == name);
        if (existing is not null)
        {
            return resx[..existing.Index] + element + resx[(existing.Index + existing.Length)..];
        }

        if (value is null)
        {
            return resx;
        }

        int end = resx.LastIndexOf("</root>", StringComparison.Ordinal);
        if (end < 0)
        {
            throw new InvalidOperationException("The .resx has no </root>.");
        }

        return resx[..end] + element + resx[end..];
    }

    private static string Unescape(string text)
        => text.Replace("&quot;", "\"", StringComparison.Ordinal).Replace("&lt;", "<", StringComparison.Ordinal).Replace("&gt;", ">", StringComparison.Ordinal).Replace("&amp;", "&", StringComparison.Ordinal);

    /// <summary>An empty .resx with the headers ResX readers and MSBuild expect.</summary>
    /// <summary>A new, empty .resx (Visual Studio's headers).</summary>
    public static string NewResx(string newLine) => string.Join(newLine,
        "<?xml version=\"1.0\" encoding=\"utf-8\"?>",
        "<root>",
        "  <resheader name=\"resmimetype\">",
        "    <value>text/microsoft-resx</value>",
        "  </resheader>",
        "  <resheader name=\"version\">",
        "    <value>2.0</value>",
        "  </resheader>",
        "  <resheader name=\"reader\">",
        "    <value>System.Resources.ResXResourceReader, System.Windows.Forms, Version=4.0.0.0, Culture=neutral, PublicKeyToken=b77a5c561934e089</value>",
        "  </resheader>",
        "  <resheader name=\"writer\">",
        "    <value>System.Resources.ResXResourceWriter, System.Windows.Forms, Version=4.0.0.0, Culture=neutral, PublicKeyToken=b77a5c561934e089</value>",
        "  </resheader>",
        "</root>",
        "");
}
