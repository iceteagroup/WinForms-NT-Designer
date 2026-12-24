// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace WinFormsNT.Designer.DataSources;

/// <summary>
///  The user's project as the wizard needs it, and the text changes to its project file. A project file is changed as
///  text: what the user wrote stays byte for byte, the new elements go in before its end.
/// </summary>
public sealed class TargetProject
{
    private readonly XElement? _root;
    private readonly string? _packagesProps;

    public TargetProject(string projectPath, string rootNamespace, int dotnetMajor, bool nullable)
    {
        ProjectPath = projectPath;
        Directory = Path.GetDirectoryName(projectPath)!;
        RootNamespace = rootNamespace;
        DotnetMajor = dotnetMajor;
        Nullable = nullable;
        try
        {
            _root = XDocument.Load(projectPath).Root;
        }
        catch (Exception ex) when (ex is XmlException or IOException or UnauthorizedAccessException)
        {
            _root = null;
        }

        _packagesProps = CentralPackages();
    }

    public string ProjectPath { get; }

    public string Directory { get; }

    public string RootNamespace { get; }

    /// <summary>The .NET version the project targets (10 for net10.0).</summary>
    public int DotnetMajor { get; }

    /// <summary>Whether the project uses nullable reference types.</summary>
    public bool Nullable { get; }

    public bool IsVisualBasic => ProjectPath.EndsWith(".vbproj", StringComparison.OrdinalIgnoreCase);

    /// <summary>A property the project file itself sets without a condition, or null.</summary>
    public string? Property(string name)
        => _root?.Elements().Where(e => e.Name.LocalName == "PropertyGroup" && e.Attribute("Condition") is null)
            .Elements().FirstOrDefault(e => e.Name.LocalName == name && e.Attribute("Condition") is null)?.Value.Trim();

    /// <summary>The user secrets of the project, or a new id for them.</summary>
    public string UserSecretsId => _secretsId ??= Property("UserSecretsId") is { Length: > 0 } id && !id.Contains('$') ? id : $"{Path.GetFileNameWithoutExtension(ProjectPath)}-{Guid.NewGuid():N}";

    private string? _secretsId;

    private bool HasItem(string element, string include)
        => _root?.Descendants().Any(e => e.Name.LocalName == element
            && string.Equals((string?)e.Attribute("Include") ?? (string?)e.Attribute("Update"), include, StringComparison.OrdinalIgnoreCase)) == true;

    /// <summary>The nearest Directory.Packages.props when the project takes its package versions from it, or null.</summary>
    private string? CentralPackages()
    {
        if (string.Equals(Property("ManagePackageVersionsCentrally"), "false", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        for (DirectoryInfo? folder = new(Directory); folder is not null; folder = folder.Parent)
        {
            string path = Path.Combine(folder.FullName, "Directory.Packages.props");
            if (File.Exists(path))
            {
                return Regex.IsMatch(File.ReadAllText(path), @"<ManagePackageVersionsCentrally>\s*true\s*<", RegexOptions.IgnoreCase) ? path : null;
            }
        }

        return null;
    }

    /// <summary>
    ///  The project with packages, a file copied to the output and user secrets added; what it has already stays. Its
    ///  package versions go to Directory.Packages.props when the project takes them from there.
    /// </summary>
    public IReadOnlyList<PlannedFile> Add(IReadOnlyList<(string Package, string Version)> packages, string? copyToOutput, bool userSecrets)
    {
        List<PlannedFile> files = [];
        PlannedFile project = PlannedFile.Read(ProjectPath);
        List<string> groups = [];
        (string Package, string Version)[] missing = [.. packages.Where(p => !HasItem("PackageReference", p.Package))];
        if (userSecrets && Property("UserSecretsId") is null)
        {
            groups.Add($"  <PropertyGroup>\n    <UserSecretsId>{UserSecretsId}</UserSecretsId>\n  </PropertyGroup>\n");
        }

        if (missing.Length > 0)
        {
            groups.Add("  <ItemGroup>\n" + string.Concat(missing.Select(p => _packagesProps is null
                ? $"    <PackageReference Include=\"{p.Package}\" Version=\"{p.Version}\" />\n"
                : $"    <PackageReference Include=\"{p.Package}\" />\n")) + "  </ItemGroup>\n");
        }

        if (copyToOutput is not null && !HasItem("None", copyToOutput) && !HasItem("Content", copyToOutput))
        {
            groups.Add($"  <ItemGroup>\n    <None Update=\"{Escape(copyToOutput)}\" CopyToOutputDirectory=\"PreserveNewest\" />\n  </ItemGroup>\n");
        }

        if (groups.Count > 0)
        {
            files.Add(project with { After = InsertAtEnd(project.Before!, string.Concat(groups), ProjectPath) });
        }

        if (_packagesProps is not null && missing.Length > 0)
        {
            PlannedFile props = PlannedFile.Read(_packagesProps);
            XElement? central = XDocument.Parse(props.Before!).Root;
            (string Package, string Version)[] versions = [.. missing.Where(p => central?.Descendants().Any(e => e.Name.LocalName == "PackageVersion"
                && string.Equals((string?)e.Attribute("Include"), p.Package, StringComparison.OrdinalIgnoreCase)) != true)];
            if (versions.Length > 0)
            {
                files.Add(props with
                {
                    After = InsertAtEnd(props.Before!, "  <ItemGroup>\n" + string.Concat(versions.Select(p => $"    <PackageVersion Include=\"{p.Package}\" Version=\"{p.Version}\" />\n")) + "  </ItemGroup>\n", _packagesProps),
                });
            }
        }

        return files;
    }

    private static string Escape(string text) => new XAttribute("a", text).ToString()[3..^1];

    /// <summary>Puts elements before the root element's end tag, with the file's line endings.</summary>
    internal static string InsertAtEnd(string xml, string elements, string path)
    {
        int end = xml.LastIndexOf("</", StringComparison.Ordinal);
        if (end < 0)
        {
            throw new DataSourceException($"{Path.GetFileName(path)} could not be changed: it has no end tag.");
        }

        string newLine = xml.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        int line = xml.LastIndexOf('\n', end) + 1;
        bool ownLine = string.IsNullOrWhiteSpace(xml[line..end]);
        int position = ownLine ? line : end;
        return xml[..position] + (ownLine ? "" : newLine) + elements.ReplaceLineEndings(newLine) + xml[position..];
    }
}
