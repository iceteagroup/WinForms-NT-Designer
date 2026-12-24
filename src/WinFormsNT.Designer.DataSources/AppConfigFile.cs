// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Xml;
using System.Xml.Linq;

namespace WinFormsNT.Designer.DataSources;

/// <summary>Changes to the project's App.config: what it has already stays as it is written.</summary>
internal static class AppConfigFile
{
    /// <summary>The path of the project's App.config, in its own spelling, or null.</summary>
    public static string? PathIn(TargetProject project)
        => Directory.EnumerateFiles(project.Directory).FirstOrDefault(f => string.Equals(Path.GetFileName(f), "App.config", StringComparison.OrdinalIgnoreCase));

    /// <summary>
    ///  App.config with an entry in a section. An entry is found by its first attribute: one there is already takes the
    ///  new one's attributes.
    /// </summary>
    public static PlannedFile With(TargetProject project, string section, XElement add)
    {
        string path = PathIn(project) ?? Path.Combine(project.Directory, "App.config");
        PlannedFile file = PlannedFile.Read(path);
        if (string.IsNullOrWhiteSpace(file.Before))
        {
            return file with { After = $"<?xml version=\"1.0\" encoding=\"utf-8\"?>\n<configuration>\n  <{section}>\n    {add}\n  </{section}>\n</configuration>\n" };
        }

        XDocument document;
        try
        {
            document = XDocument.Parse(file.Before, LoadOptions.PreserveWhitespace);
        }
        catch (XmlException ex)
        {
            throw new DataSourceException($"App.config cannot be read: {ex.Message}", ex);
        }

        if (document.Root!.Element(section) is not { } entries)
        {
            return file with { After = TargetProject.InsertAtEnd(file.Before, $"  <{section}>\n    {add}\n  </{section}>\n", path) };
        }

        XAttribute key = add.FirstAttribute!;
        if (entries.Elements("add").FirstOrDefault(e => (string?)e.Attribute(key.Name) == key.Value) is { } existing)
        {
            foreach (XAttribute attribute in add.Attributes())
            {
                existing.SetAttributeValue(attribute.Name, attribute.Value);
            }
        }
        else if (entries.Nodes().Any())
        {
            entries.Add(new XText("  "), add, new XText("\n  "));
        }
        else
        {
            entries.Add(new XText("\n    "), add, new XText("\n  "));
        }

        string declaration = document.Declaration is { } d ? d + "\n" : "";
        string newLine = file.Before.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        string after = declaration + document.ToString(SaveOptions.DisableFormatting).TrimStart();
        return file with { After = after.ReplaceLineEndings(newLine) + (file.Before.EndsWith('\n') && !after.EndsWith('\n') ? newLine : "") };
    }
}
