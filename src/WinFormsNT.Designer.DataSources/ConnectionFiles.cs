// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Text;
using System.Xml.Linq;

namespace WinFormsNT.Designer.DataSources;

/// <summary>
///  Where the app finds its connection string: App.config, without the password, which is in the project's user secrets.
///  The class written beside the data source's reads both, and lets environment variables replace either on another machine.
/// </summary>
internal sealed class ConnectionFiles
{
    private readonly TargetProject _project;
    private readonly DatabaseConnection _connection;
    private readonly string _name;

    /// <param name="name">The connection string's name (Northwind).</param>
    public ConnectionFiles(TargetProject project, DatabaseConnection connection, string name)
    {
        _project = project;
        _connection = connection;
        _name = name;
        if (connection.Kind.IsFile)
        {
            string file = Path.GetFullPath(connection.File!);
            string inside = Path.GetRelativePath(project.Directory, file);
            if (Path.IsPathRooted(inside) || inside.StartsWith("..", StringComparison.Ordinal))
            {
                inside = Path.GetFileName(file);
                Copy = (file, Path.Combine(project.Directory, inside));
            }

            CopiedToOutput = inside.Replace('\\', '/');
        }
    }

    public string ClassName => _name + "Connection";

    /// <summary>The database file to copy into the project, when it is not in it.</summary>
    public (string From, string To)? Copy { get; }

    /// <summary>The database file in the project, which its build copies beside the app.</summary>
    public string? CopiedToOutput { get; }

    public PlannedSecret? Secret => _connection.HasPassword ? new PlannedSecret(_project.UserSecretsId, $"{_name}:Password", _connection.Password) : null;

    /// <summary>The packages the class needs.</summary>
    public IEnumerable<(string Package, string Version)> Packages()
    {
        string version = $"{_project.DotnetMajor}.0.0";
        yield return ("System.Configuration.ConfigurationManager", version);
        if (_connection.HasPassword)
        {
            yield return ("Microsoft.Extensions.Configuration.UserSecrets", version);
        }
    }

    /// <summary>App.config with the connection string (replaced when it has one of that name).</summary>
    public PlannedFile AppConfig()
    {
        // The project's own spelling of the name, where it has the file.
        string path = Directory.EnumerateFiles(_project.Directory).FirstOrDefault(f => string.Equals(Path.GetFileName(f), "App.config", StringComparison.OrdinalIgnoreCase))
            ?? Path.Combine(_project.Directory, "App.config");
        PlannedFile file = PlannedFile.Read(path);
        string value = _connection.ForProject(CopiedToOutput is null ? null : $"|DataDirectory|{CopiedToOutput}");
        XElement add = new("add", new XAttribute("name", _name), new XAttribute("connectionString", value), new XAttribute("providerName", _connection.Kind.DriverPackage));
        if (string.IsNullOrWhiteSpace(file.Before))
        {
            return file with { After = $"<?xml version=\"1.0\" encoding=\"utf-8\"?>\n<configuration>\n  <connectionStrings>\n    {add}\n  </connectionStrings>\n</configuration>\n" };
        }

        XDocument document;
        try
        {
            document = XDocument.Parse(file.Before, LoadOptions.PreserveWhitespace);
        }
        catch (System.Xml.XmlException ex)
        {
            throw new DataSourceException($"App.config cannot be read: {ex.Message}", ex);
        }

        XElement? strings = document.Root!.Element("connectionStrings");
        if (strings is null)
        {
            string text = file.Before;
            string section = $"  <connectionStrings>\n    {add}\n  </connectionStrings>\n";
            return file with { After = TargetProject.InsertAtEnd(text, section, path) };
        }

        if (strings.Elements("add").FirstOrDefault(e => (string?)e.Attribute("name") == _name) is { } existing)
        {
            existing.SetAttributeValue("connectionString", value);
            existing.SetAttributeValue("providerName", _connection.Kind.DriverPackage);
        }
        else
        {
            strings.Add(new XText("  "), add, new XText("\n  "));
        }

        string declaration = document.Declaration is { } d ? d + "\n" : "";
        string newLine = file.Before.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        string after = declaration + document.ToString(SaveOptions.DisableFormatting).TrimStart();
        return file with { After = after.ReplaceLineEndings(newLine) + (file.Before.EndsWith('\n') && !after.EndsWith('\n') ? newLine : "") };
    }

    /// <summary>The class that gives the app its connection string.</summary>
    public string Class(string @namespace)
    {
        bool password = _connection.HasPassword;
        string n = _project.Nullable ? "?" : "";
        StringBuilder code = new();
        code.AppendLine("using System;");
        if (password)
        {
            code.AppendLine("using System.Data.Common;");
            code.AppendLine("using Microsoft.Extensions.Configuration;");
        }

        code.AppendLine();
        code.AppendLine($"namespace {@namespace};");
        code.AppendLine();
        code.AppendLine("/// <summary>");
        code.AppendLine($"/// The connection string \"{_name}\" of App.config. The environment variable ConnectionStrings__{_name} replaces it,");
        code.AppendLine("/// for example on a server.");
        code.AppendLine("/// </summary>");
        code.AppendLine($"internal static class {ClassName}");
        code.AppendLine("{");
        code.AppendLine("    public static string ConnectionString { get; } = Read();");
        code.AppendLine();
        code.AppendLine("    private static string Read()");
        code.AppendLine("    {");
        if (_connection.Kind.IsFile)
        {
            code.AppendLine("        // |DataDirectory| in the connection string: the app's folder, wherever it is started from.");
            code.AppendLine("        if (AppDomain.CurrentDomain.GetData(\"DataDirectory\") is null)");
            code.AppendLine("        {");
            code.AppendLine("            AppDomain.CurrentDomain.SetData(\"DataDirectory\", AppContext.BaseDirectory);");
            code.AppendLine("        }");
            code.AppendLine();
        }

        code.AppendLine($"        string{n} text = Environment.GetEnvironmentVariable(\"ConnectionStrings__{_name}\");");
        code.AppendLine("        if (!string.IsNullOrEmpty(text))");
        code.AppendLine("        {");
        code.AppendLine("            return text;");
        code.AppendLine("        }");
        code.AppendLine();
        code.AppendLine($"        text = System.Configuration.ConfigurationManager.ConnectionStrings[\"{_name}\"]?.ConnectionString");
        code.AppendLine($"            ?? throw new InvalidOperationException(\"App.config has no connection string named {_name}.\");");
        if (password)
        {
            code.AppendLine();
            code.AppendLine("        // The password is not in the project: it is in the user secrets of whoever develops it");
            code.AppendLine($"        // (dotnet user-secrets set \"{_name}:Password\" ...), or in the environment variable {_name}__Password.");
            code.AppendLine($"        string{n} password = Environment.GetEnvironmentVariable(\"{_name}__Password\")");
            code.AppendLine($"            ?? new ConfigurationBuilder().AddUserSecrets(typeof({ClassName}).Assembly, optional: true).Build()[\"{_name}:Password\"];");
            code.AppendLine("        return password is null ? text : new DbConnectionStringBuilder { ConnectionString = text, [\"Password\"] = password }.ConnectionString;");
        }
        else
        {
            code.AppendLine("        return text;");
        }

        code.AppendLine("    }");
        code.AppendLine("}");
        return code.ToString().ReplaceLineEndings("\n");
    }
}
