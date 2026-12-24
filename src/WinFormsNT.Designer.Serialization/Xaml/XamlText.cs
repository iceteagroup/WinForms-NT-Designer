// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace WinFormsNT.Designer.Serialization.Xaml;

/// <summary>An attribute of a XAML file and where it is written: <c>Text="OK"</c> from Start to End, the value between ValueStart and ValueEnd.</summary>
internal sealed record XamlAttributeSpan(string Name, int Start, int ValueStart, int ValueEnd, int End, XAttribute X);

/// <summary>An element of a XAML file and where it is written, with the element <see cref="XDocument"/> read for its meaning.</summary>
internal sealed class XamlElementSpan(string name, int start, XElement x, XamlElementSpan? parent)
{
    public string Name { get; } = name;

    public XElement X { get; } = x;

    public XamlElementSpan? Parent { get; } = parent;

    public int Start { get; } = start;

    /// <summary>After the last attribute (or the name): where a new attribute is written.</summary>
    public int AttributesEnd { get; set; }

    /// <summary>After the start tag's <c>&gt;</c>.</summary>
    public int TagEnd { get; set; }

    public bool SelfClosing { get; set; }

    /// <summary>Where the end tag starts (for <c>&lt;x/&gt;</c>, <see cref="TagEnd"/>).</summary>
    public int ContentEnd { get; set; }

    public int End { get; set; }

    public List<XamlAttributeSpan> Attributes { get; } = [];

    public List<XamlElementSpan> Children { get; } = [];

    public int Line => ((IXmlLineInfo)X).LineNumber;
}

/// <summary>
///  A XAML file read with the position of every element and attribute, so that a change touches only what it changes:
///  the comments, the order and the layout of the rest stay as they are written.
/// </summary>
internal sealed class XamlTextDocument
{
    private XamlTextDocument(string text, XamlElementSpan root)
    {
        Text = text;
        Root = root;
        NewLine = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        IndentUnit = root.Children.Count > 0 && IndentOf(root.Children[0].Start) is { Length: > 0 } indent ? indent : "  ";
    }

    public string Text { get; }

    public XamlElementSpan Root { get; }

    public string NewLine { get; }

    /// <summary>One level of indentation, as the file writes it.</summary>
    public string IndentUnit { get; }

    /// <summary>The white space before <paramref name="position"/> when only white space precedes it on its line, else an empty text.</summary>
    public string IndentOf(int position)
    {
        int line = position == 0 ? 0 : Text.LastIndexOf('\n', position - 1) + 1;
        string before = Text[line..position];
        return string.IsNullOrWhiteSpace(before) ? before : before[..(before.Length - before.TrimStart().Length)];
    }

    /// <exception cref="XmlException">The text is not well-formed XML.</exception>
    public static XamlTextDocument Parse(string text)
    {
        using XmlReader reader = XmlReader.Create(new StringReader(text), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
        XElement rootElement = XDocument.Load(reader, LoadOptions.SetLineInfo | LoadOptions.PreserveWhitespace).Root!;
        using IEnumerator<XElement> elements = rootElement.DescendantsAndSelf().GetEnumerator();
        XamlElementSpan? root = null, current = null;
        int position = 0;
        while (position < text.Length && (position = text.IndexOf('<', position)) >= 0)
        {
            if (Skip("<!--", "-->") || Skip("<![CDATA[", "]]>") || Skip("<?", "?>"))
            {
                continue;
            }

            if (text[position + 1] == '/')
            {
                current!.ContentEnd = position;
                position = text.IndexOf('>', position) + 1;
                current.End = position;
                current = current.Parent;
                continue;
            }

            // The well-formed text has the elements in the order the reader gives them.
            elements.MoveNext();
            int start = position++;
            string name = Name();
            XamlElementSpan element = new(name, start, elements.Current, current);
            root ??= element;
            current?.Children.Add(element);
            element.AttributesEnd = position;
            using IEnumerator<XAttribute> attributes = elements.Current.Attributes().GetEnumerator();
            while (true)
            {
                while (char.IsWhiteSpace(text[position]))
                {
                    position++;
                }

                if (text[position] is '>' or '/')
                {
                    break;
                }

                attributes.MoveNext();
                int attributeStart = position;
                string attribute = Name();
                position = text.IndexOf('=', position) + 1;
                while (char.IsWhiteSpace(text[position]))
                {
                    position++;
                }

                char quote = text[position];
                int valueStart = position + 1;
                int valueEnd = text.IndexOf(quote, valueStart);
                position = valueEnd + 1;
                element.Attributes.Add(new XamlAttributeSpan(attribute, attributeStart, valueStart, valueEnd, position, attributes.Current));
                element.AttributesEnd = position;
            }

            element.SelfClosing = text[position] == '/';
            position = text.IndexOf('>', position) + 1;
            element.TagEnd = position;
            if (element.SelfClosing)
            {
                element.ContentEnd = element.End = position;
            }
            else
            {
                current = element;
            }
        }

        return new XamlTextDocument(text, root!);

        bool Skip(string open, string close)
        {
            if (string.CompareOrdinal(text, position, open, 0, open.Length) != 0)
            {
                return false;
            }

            position = text.IndexOf(close, position + open.Length, StringComparison.Ordinal) + close.Length;
            return true;
        }

        string Name()
        {
            int from = position;
            while (!char.IsWhiteSpace(text[position]) && text[position] is not ('=' or '>' or '/'))
            {
                position++;
            }

            return text[from..position];
        }
    }

    /// <summary>A value as an attribute writes it between double quotes.</summary>
    public static string Escape(string value)
    {
        StringBuilder text = new(value.Length);
        foreach (char c in value)
        {
            text.Append(c switch
            {
                '&' => "&amp;",
                '<' => "&lt;",
                '>' => "&gt;",
                '"' => "&quot;",
                '\t' => "&#x9;",
                '\n' => "&#xA;",
                '\r' => "&#xD;",
                _ => c.ToString(),
            });
        }

        return text.ToString();
    }

    /// <summary>Whether XML can hold every character of <paramref name="value"/>.</summary>
    public static bool CanHold(string value)
    {
        try
        {
            XmlConvert.VerifyXmlChars(value);
            return true;
        }
        catch (XmlException)
        {
            return false;
        }
    }
}
