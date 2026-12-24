// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Text;

namespace WinFormsNT.Designer.DataSources;

/// <summary>Generated code, a line or a block of lines at a time, with \n line endings.</summary>
internal sealed class CodeText
{
    private readonly StringBuilder _text = new();

    public void Line(string line = "") => _text.Append(line).Append('\n');

    /// <summary>A raw string literal's lines and the end of its last one.</summary>
    public void Lines(string lines) => Line(lines.ReplaceLineEndings("\n"));

    /// <summary>More text at the end of the last line.</summary>
    public void Append(string text) => _text.Insert(_text.Length - 1, text);

    public override string ToString() => _text.ToString();
}
