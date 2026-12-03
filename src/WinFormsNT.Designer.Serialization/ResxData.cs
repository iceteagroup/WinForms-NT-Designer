// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Security;
using System.Text.RegularExpressions;

namespace WinFormsNT.Designer.Serialization;

/// <summary>
///  The values of a Localizable form, kept in its .resx (Phase 7): <c>&lt;data name="button1.Text"&gt;</c>, read
///  by <c>resources.ApplyResources(this.button1, "button1")</c>. Edits are minimal: an existing element keeps its
///  attributes and only its value changes; a new one goes after the component's other values (before <c>&lt;/root&gt;</c>
///  when it has none); a removed one goes with its line.
/// </summary>
public static partial class ResxData
{
    // An element may carry a comment after its value (Visual Studio's resource editor writes them): it is kept.
    [GeneratedRegex("""[ \t]*<data name="(?<name>[^"]*)"(?<attributes>[^>]*)>\s*<value>(?<value>[^<]*)</value>(?<comment>\s*<comment>[^<]*</comment>)?\s*</data>\r?\n?""")]
    private static partial Regex Element();

    [GeneratedRegex("<!--.*?-->", RegexOptions.Singleline)]
    private static partial Regex XmlComment();

    /// <summary>
    ///  The matches that are not inside an XML comment: a commented-out element is no element (the sample in the
    ///  header Visual Studio writes, a copy someone kept), and is never read, edited or removed.
    /// </summary>
    private static List<Match> Outside(MatchCollection matches, string resx)
    {
        if (!resx.Contains("<!--", StringComparison.Ordinal))
        {
            return [.. matches.Cast<Match>()];
        }

        List<(int Start, int End)> comments = [.. XmlComment().Matches(resx).Select(c => (c.Index, c.Index + c.Length))];
        return [.. matches.Where(m => !comments.Exists(c => m.Index >= c.Start && m.Index < c.End))];
    }

    private static List<Match> Elements(string resx) => Outside(Element().Matches(resx), resx);

    private static List<Match> AnyElements(string resx) => Outside(AnyElement().Matches(resx), resx);

    /// <summary>The start of any data element, whatever is inside it.</summary>
    [GeneratedRegex("<data\\s+name=\"(?<name>[^\"]*)\"")]
    private static partial Regex AnyElement();

    /// <summary>
    ///  The names of every data element of a .resx, read as XML: also the ones whose form the designer does not
    ///  edit (a CDATA section, an empty <c>&lt;value /&gt;</c>, markup inside the value). In the file's order.
    /// </summary>
    public static IReadOnlyList<string> AllNames(string? resx)
    {
        if (resx is null)
        {
            return [];
        }

        try
        {
            return [.. System.Xml.Linq.XDocument.Parse(resx).Root?.Elements("data").Select(e => (string?)e.Attribute("name")).OfType<string>() ?? []];
        }
        catch (System.Xml.XmlException)
        {
            // Not well formed: the names as the text has them.
            return [.. AnyElements(resx).Select(m => Unescape(m.Groups["name"].Value))];
        }
    }

    /// <summary>The data elements the file has and the designer cannot edit (see <see cref="AllNames"/>).</summary>
    public static IReadOnlyList<string> UneditableNames(string? resx) => [.. AllNames(resx).Except(Names(resx), StringComparer.Ordinal)];

    /// <summary>The text of the value <paramref name="name"/> (unescaped), or null when the .resx has none.</summary>
    public static string? GetValue(string? resx, string name)
        => resx is null ? null : Find(resx, name) is { } m ? Unescape(m.Groups["value"].Value) : null;

    /// <summary>
    ///  The .resx with the value <paramref name="name"/> set to <paramref name="value"/> (its invariant text), of
    ///  <paramref name="typeName"/> (an assembly-qualified short name; null for a string); a null value removes it.
    /// </summary>
    public static string SetValue(string resx, string name, string? typeName, string? value)
    {
        string newLine = resx.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        Match? existing = Find(resx, name);
        if (existing is null && AnyElements(resx).Any(m => Unescape(m.Groups["name"].Value) == name))
        {
            // The file has the element in a form that is not edited here: never a second element of the name, and
            // never a removal that leaves it.
            throw new InvalidOperationException($"The .resx value {name} is written in a form the designer does not edit (a CDATA section, an empty value element or markup inside the value): change it in the file.");
        }

        if (value is null)
        {
            return existing is null ? resx : resx[..existing.Index] + resx[(existing.Index + existing.Length)..];
        }

        if (existing is not null)
        {
            Group old = existing.Groups["value"];
            return resx[..old.Index] + SecurityElement.Escape(value) + resx[(old.Index + old.Length)..];
        }

        string attributes = typeName is null ? " xml:space=\"preserve\"" : $" type=\"{SecurityElement.Escape(typeName)}\"";
        string element = $"  <data name=\"{SecurityElement.Escape(name)}\"{attributes}>{newLine}    <value>{SecurityElement.Escape(value)}</value>{newLine}  </data>{newLine}";
        string prefix = name[..(name.LastIndexOf('.') + 1)];
        Match? sibling = Elements(resx).LastOrDefault(m => Unescape(m.Groups["name"].Value).StartsWith(prefix, StringComparison.Ordinal));
        int at = sibling is not null ? sibling.Index + sibling.Length : resx.LastIndexOf("</root>", StringComparison.Ordinal);
        if (at < 0)
        {
            throw new InvalidOperationException("The .resx has no </root>.");
        }

        return resx[..at] + element + resx[at..];
    }

    /// <summary>
    ///  The .resx with the image <paramref name="name"/> set to <paramref name="bytes"/> (the file's bytes: PNG, JPEG...),
    ///  as Visual Studio stores a bitmap: base64 in lines of 80, typed <c>System.Drawing.Bitmap</c> (an icon:
    ///  <c>System.Drawing.Icon</c>); null bytes remove it. An existing element of that name is replaced whole.
    /// </summary>
    /// <summary>Whether image bytes are a vector image: SVG (or SVGZ), WMF (placeable or not) or EMF, by their content.</summary>
    public static bool IsVectorImage(ReadOnlySpan<byte> bytes) => IsSvg(bytes) || IsMetafile(bytes);

    /// <summary>The type of a resource class's property for an image: Image for a vector image, Bitmap otherwise.</summary>
    public static string ImagePropertyType(ReadOnlySpan<byte> bytes) => IsVectorImage(bytes) ? "System.Drawing.Image" : "System.Drawing.Bitmap";

    private static bool IsMetafile(ReadOnlySpan<byte> b)
        => (b.Length >= 4 && b[0] == 0xD7 && b[1] == 0xCD && b[2] == 0xC6 && b[3] == 0x9A)                       // placeable WMF
        || (b.Length >= 4 && (b[0] == 1 || b[0] == 2) && b[1] == 0 && b[2] == 9 && b[3] == 0)                     // WMF
        || (b.Length >= 44 && b[0] == 1 && b[1] == 0 && b[2] == 0 && b[3] == 0 && b[40] == 0x20 && b[41] == 0x45 && b[42] == 0x4D && b[43] == 0x46); // EMF (" EMF")

    private static bool IsSvg(ReadOnlySpan<byte> b)
    {
        if (b.Length >= 2 && b[0] == 0x1F && b[1] == 0x8B)
        {
            return true; // gzip: SVGZ (the only compressed image the converter reads)
        }

        string head = System.Text.Encoding.UTF8.GetString(b[..Math.Min(b.Length, 1024)]);
        return head.TrimStart('\uFEFF', ' ', '\t', '\r', '\n').StartsWith('<') && head.Contains("<svg", StringComparison.OrdinalIgnoreCase);
    }

    public static string SetImage(string resx, string name, byte[]? bytes, bool icon = false)
    {
        string newLine = resx.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        string removed = SetValue(resx, name, null, null);
        if (bytes is null)
        {
            return removed;
        }

        string base64 = Convert.ToBase64String(bytes);
        string lines = string.Join(newLine, Enumerable.Range(0, (base64.Length + 79) / 80).Select(i => "        " + base64.Substring(i * 80, Math.Min(80, base64.Length - (i * 80)))));
        string type = icon ? "System.Drawing.Icon, System.Drawing" : "System.Drawing.Bitmap, System.Drawing";
        string element = $"  <data name=\"{SecurityElement.Escape(name)}\" type=\"{type}\" mimetype=\"application/x-microsoft.net.object.bytearray.base64\">{newLine}    <value>{newLine}{lines}{newLine}</value>{newLine}  </data>{newLine}";
        string prefix = name[..(name.LastIndexOf('.') + 1)];
        Match? sibling = prefix.Length == 0 ? null : Elements(removed).LastOrDefault(m => Unescape(m.Groups["name"].Value).StartsWith(prefix, StringComparison.Ordinal));
        int at = sibling is not null ? sibling.Index + sibling.Length : removed.LastIndexOf("</root>", StringComparison.Ordinal);
        if (at < 0)
        {
            throw new InvalidOperationException("The .resx has no </root>.");
        }

        return removed[..at] + element + removed[at..];
    }

    /// <summary>
    ///  The data element <paramref name="name"/> as the file has it: what follows the name in its tag (type, mimetype,
    ///  xml:space) and its value, still escaped; null when the .resx has none. For copying a value to another .resx
    ///  (<see cref="SetRaw"/>) without reading it.
    /// </summary>
    public static (string Attributes, string Value)? GetRaw(string? resx, string name)
        => resx is not null && Find(resx, name) is { } m ? (m.Groups["attributes"].Value, m.Groups["value"].Value) : null;

    /// <summary>
    ///  The .resx with the data element <paramref name="name"/> written from what <see cref="GetRaw"/> gave for an
    ///  element of another name or another file; an element of that name is replaced whole.
    /// </summary>
    public static string SetRaw(string resx, string name, string attributes, string value)
    {
        string newLine = resx.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        string removed = SetValue(resx, name, null, null);
        string element = $"  <data name=\"{SecurityElement.Escape(name)}\"{attributes}>{newLine}    <value>{value}</value>{newLine}  </data>{newLine}";
        string prefix = name[..(name.LastIndexOf('.') + 1)];
        Match? sibling = prefix.Length == 0 ? null : Elements(removed).LastOrDefault(m => Unescape(m.Groups["name"].Value).StartsWith(prefix, StringComparison.Ordinal));
        int at = sibling is not null ? sibling.Index + sibling.Length : removed.LastIndexOf("</root>", StringComparison.Ordinal);
        if (at < 0)
        {
            throw new InvalidOperationException("The .resx has no </root>.");
        }

        return removed[..at] + element + removed[at..];
    }

    /// <summary>The start of any data or metadata element, whatever is inside it.</summary>
    [GeneratedRegex("<(?:data|metadata)\\s+name=\"(?<name>[^\"]*)\"")]
    private static partial Regex AnyNamed();

    /// <summary>
    ///  The name a component's entry has after its rename, as the file writes it (still escaped), or null when the
    ///  entry is not the component's: <c>old.Text</c> and <c>&gt;&gt;old.Name</c> are, for each of
    ///  <paramref name="oldKeys"/>.
    /// </summary>
    private static string? Renamed(string raw, IEnumerable<string> oldKeys, string newName)
    {
        string marker = raw.StartsWith("&gt;&gt;", StringComparison.Ordinal) ? "&gt;&gt;" : raw.StartsWith(">>", StringComparison.Ordinal) ? ">>" : "";
        string rest = raw[marker.Length..];
        foreach (string key in oldKeys)
        {
            if (rest.StartsWith(key + ".", StringComparison.Ordinal))
            {
                return marker + newName + rest[key.Length..];
            }
        }

        return null;
    }

    /// <summary>
    ///  The .resx after a component's rename: its entries are renamed, data and metadata alike
    ///  (<c>old.Text</c> to <c>new.Text</c>, <c>&gt;&gt;old.Name</c> to <c>&gt;&gt;new.Name</c>, <c>old.Locked</c>),
    ///  and the entries that hold its name as their value follow (its own <c>&gt;&gt;new.Name</c>, its children's
    ///  <c>&gt;&gt;child.Parent</c>). <paramref name="oldKeys"/> are the names its entries are under: its name, and
    ///  the key of its <c>ApplyResources</c> call when that differs. Everything else stays byte for byte; the same
    ///  text comes back when the file says nothing of the component.
    /// </summary>
    /// <exception cref="InvalidOperationException">An entry that holds the name is written in a form the designer does not edit.</exception>
    public static string RenameComponent(string resx, IReadOnlyCollection<string> oldKeys, string oldName, string newName)
    {
        string result = resx;
        foreach (Match match in Outside(AnyNamed().Matches(resx), resx).AsEnumerable().Reverse())
        {
            Group name = match.Groups["name"];
            if (Renamed(name.Value, oldKeys, newName) is { } renamed)
            {
                result = result[..name.Index] + renamed + result[(name.Index + name.Length)..];
            }
        }

        foreach (string name in AllNames(result))
        {
            if (name.StartsWith(">>", StringComparison.Ordinal) && (name == $">>{newName}.Name" || name.EndsWith(".Parent", StringComparison.Ordinal))
                && Find(result, name) is { } element && Unescape(element.Groups["value"].Value) is { } value
                && (value == oldName || value.StartsWith(oldName + ".", StringComparison.Ordinal)))
            {
                // A part's parent (>>button1.Parent is splitContainer1.Panel1) follows too.
                result = SetValue(result, name, null, newName + value[oldName.Length..]);
            }
        }

        return result;
    }

    /// <summary>
    ///  Why a component's entries cannot be renamed in this .resx (the rest of a sentence that begins with the file's
    ///  name), or null when they can, or when the file has none: an entry of the component is written in a form the
    ///  designer does not edit, or the file already has entries under the new name (they would become the renamed
    ///  component's).
    /// </summary>
    public static string? RenameProblem(string? resx, IReadOnlyCollection<string> oldKeys, string newName)
    {
        if (resx is null)
        {
            return null;
        }

        List<string> raw = [.. Outside(AnyNamed().Matches(resx), resx).Select(m => m.Groups["name"].Value)];
        if (!raw.Exists(n => Renamed(n, oldKeys, newName) is not null))
        {
            return null;
        }

        if (raw.Exists(n => Renamed(n, [newName], newName) is not null))
        {
            return $"already has entries named {newName}";
        }

        HashSet<string> editable = [.. Names(resx)];
        HashSet<string> data = [.. AllNames(resx)];
        return raw.Where(n => Renamed(n, oldKeys, newName) is not null).Select(Unescape).FirstOrDefault(n => data.Contains(n) && !editable.Contains(n)) is { } name
            ? $"holds {name} in a form the designer does not edit (a CDATA section, an empty value element or markup inside the value)"
            : null;
    }

    /// <summary>The bytes of a base64 value (an image), or null when the .resx has none.</summary>
    public static byte[]? GetBytes(string? resx, string name)
        => resx is not null && Find(resx, name) is { } m && m.Groups["attributes"].Value.Contains("bytearray.base64", StringComparison.Ordinal)
            ? Convert.FromBase64String(string.Concat(m.Groups["value"].Value.Where(c => !char.IsWhiteSpace(c))))
            : null;

    /// <summary>The names of every value of a .resx, in the file's order.</summary>
    public static IReadOnlyList<string> Names(string? resx) => resx is null ? [] : [.. Elements(resx).Select(m => Unescape(m.Groups["name"].Value))];

    /// <summary>The names of the images in a .resx (bitmaps and icons), in the file's order.</summary>
    public static IReadOnlyList<string> ImageNames(string? resx)
        => resx is null ? [] : [.. Elements(resx).Where(m => m.Groups["attributes"].Value.Contains("System.Drawing.Bitmap", StringComparison.Ordinal) || m.Groups["attributes"].Value.Contains("System.Drawing.Icon", StringComparison.Ordinal)).Select(m => Unescape(m.Groups["name"].Value))];

    /// <summary>The short assembly-qualified name the .resx gives a value's type (<c>System.Drawing.Point, System.Drawing</c>).</summary>
    public static string TypeName(Type type)
    {
        string assembly = type.Assembly == typeof(object).Assembly ? "mscorlib"
            : type.Namespace == "System.Drawing" ? "System.Drawing"
            : type.Assembly.GetName().Name!;
        return $"{type.FullName}, {assembly}";
    }

    private static Match? Find(string resx, string name)
        => Elements(resx).FirstOrDefault(m => Unescape(m.Groups["name"].Value) == name);

    private static string Unescape(string text)
        => text.Replace("&quot;", "\"", StringComparison.Ordinal).Replace("&apos;", "'", StringComparison.Ordinal).Replace("&lt;", "<", StringComparison.Ordinal).Replace("&gt;", ">", StringComparison.Ordinal).Replace("&amp;", "&", StringComparison.Ordinal);
}
