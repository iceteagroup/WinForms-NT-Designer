// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Globalization;
using System.Text;
using System.Xml.Linq;

namespace WinFormsNT.Designer.Serialization;

/// <summary>A new application setting: its name, value type, default value as text, and scope.</summary>
public sealed record NewSetting(string Name, string TypeName, string DefaultText, bool UserScope);

/// <summary>
///  The project's application settings files, as Visual Studio's settings designer keeps them:
///  <c>Properties/Settings.settings</c> (the settings, XML) and <c>Properties/Settings.Designer.cs</c> (the class the
///  settings generator writes from it). A new setting is added to both; a project without them gets both, the class in
///  <c>&lt;RootNamespace&gt;.Properties</c>.
/// </summary>
public static class ProjectSettingsFiles
{
    private static readonly XNamespace s_ns = "http://schemas.microsoft.com/VisualStudio/2004/01/settings";

    public static string SettingsPath(string projectDirectory) => Path.Combine(projectDirectory, "Properties", "Settings.settings");

    public static string ClassPath(string projectDirectory) => Path.Combine(projectDirectory, "Properties", "Settings.Designer.cs");

    /// <summary>The settings class of a project without one: <c>&lt;RootNamespace&gt;.Properties.Settings</c>.</summary>
    public static string NewClassName(string projectDirectory) => ProjectResources.RootNamespace(projectDirectory) + ".Properties.Settings";

    /// <summary>The names a setting of the project has (empty without the file).</summary>
    public static IReadOnlyList<string> SettingNames(string? settingsXml)
    {
        if (string.IsNullOrWhiteSpace(settingsXml))
        {
            return [];
        }

        try
        {
            return [.. XDocument.Parse(settingsXml).Descendants(s_ns + "Setting").Select(s => (string?)s.Attribute("Name")).OfType<string>()];
        }
        catch (System.Xml.XmlException)
        {
            return [];
        }
    }

    /// <summary>Settings.settings with the setting added (a new file when there is none).</summary>
    public static string AddSetting(string? settingsXml, string className, NewSetting setting, string newLine)
    {
        XDocument document;
        if (string.IsNullOrWhiteSpace(settingsXml))
        {
            int dot = className.LastIndexOf('.');
            // The namespace declared first, as Visual Studio writes the file.
            document = new XDocument(new XElement(s_ns + "SettingsFile",
                new XAttribute("xmlns", s_ns.NamespaceName),
                new XAttribute("CurrentProfile", "(Default)"),
                new XAttribute("GeneratedClassNamespace", dot < 0 ? "" : className[..dot]),
                new XAttribute("GeneratedClassName", dot < 0 ? className : className[(dot + 1)..]),
                new XElement(s_ns + "Profiles"),
                new XElement(s_ns + "Settings")));
        }
        else
        {
            document = XDocument.Parse(settingsXml, LoadOptions.PreserveWhitespace);
        }

        XElement root = document.Root!;
        XElement settings = root.Element(s_ns + "Settings") ?? new XElement(s_ns + "Settings");
        if (settings.Parent is null)
        {
            root.Add(settings);
        }

        settings.Add(new XElement(s_ns + "Setting",
            new XAttribute("Name", setting.Name),
            new XAttribute("Type", setting.TypeName),
            new XAttribute("Scope", setting.UserScope ? "User" : "Application"),
            new XElement(s_ns + "Value", new XAttribute("Profile", "(Default)"), setting.DefaultText)));

        // Written as Visual Studio writes it: its declaration, two spaces of indent.
        XDocument tidy = XDocument.Parse(document.ToString(SaveOptions.None));
        StringBuilder text = new();
        text.Append("<?xml version='1.0' encoding='utf-8'?>").Append(newLine);
        text.Append(tidy.Root!.ToString().ReplaceLineEndings(newLine));
        text.Append(newLine);
        return text.ToString();
    }

    /// <summary>The settings class with the setting's property added (a new class when there is none).</summary>
    public static string AddProperty(string? classText, string className, NewSetting setting, string newLine)
    {
        string text = string.IsNullOrWhiteSpace(classText) ? NewClass(className, newLine) : classText;
        string property = Property(setting, newLine);
        // Before the class's closing brace: the last "}" but one (the namespace's is last).
        int namespaceEnd = text.LastIndexOf('}');
        int classEnd = namespaceEnd > 0 ? text.LastIndexOf('}', namespaceEnd - 1) : -1;
        if (classEnd < 0)
        {
            throw new InvalidOperationException("The settings class has no closing brace.");
        }

        int lineStart = text.LastIndexOf('\n', classEnd) + 1;
        return text[..lineStart] + property + text[lineStart..];
    }

    private static string Property(NewSetting setting, string newLine)
    {
        string type = CSharpType(setting.TypeName);
        string scope = setting.UserScope ? "UserScopedSettingAttribute" : "ApplicationScopedSettingAttribute";
        List<string> lines =
        [
            "        ",
            $"        [global::System.Configuration.{scope}()]",
            "        [global::System.Diagnostics.DebuggerNonUserCodeAttribute()]",
            $"        [global::System.Configuration.DefaultSettingValueAttribute({CodeValueWriter.Write(setting.DefaultText)})]",
            $"        public {type} {setting.Name} {{",
            "            get {",
            $"                return (({type})(this[{CodeValueWriter.Write(setting.Name)}]));",
            "            }",
        ];
        if (setting.UserScope)
        {
            lines.AddRange(["            set {", $"                this[{CodeValueWriter.Write(setting.Name)}] = value;", "            }"]);
        }

        lines.Add("        }");
        return string.Join(newLine, lines) + newLine;
    }

    /// <summary>The C# name the settings generator writes for a type: a keyword, or the type with <c>global::</c>.</summary>
    private static string CSharpType(string typeName) => typeName switch
    {
        "System.String" => "string",
        "System.Int32" => "int",
        "System.Int64" => "long",
        "System.Int16" => "short",
        "System.Byte" => "byte",
        "System.Boolean" => "bool",
        "System.Double" => "double",
        "System.Single" => "float",
        "System.Decimal" => "decimal",
        "System.Char" => "char",
        _ => "global::" + typeName,
    };

    private static string NewClass(string className, string newLine)
    {
        int dot = className.LastIndexOf('.');
        (string ns, string name) = dot < 0 ? ("", className) : (className[..dot], className[(dot + 1)..]);
        string[] lines =
        [
            "//------------------------------------------------------------------------------",
            "// <auto-generated>",
            "//     This code was generated by a tool.",
            "//",
            "//     Changes to this file may cause incorrect behavior and will be lost if",
            "//     the code is regenerated.",
            "// </auto-generated>",
            "//------------------------------------------------------------------------------",
            "",
            $"namespace {ns} {{",
            "    ",
            "    ",
            "    [global::System.Runtime.CompilerServices.CompilerGeneratedAttribute()]",
            "    [global::System.CodeDom.Compiler.GeneratedCodeAttribute(\"Microsoft.VisualStudio.Editors.SettingsDesigner.SettingsSingleFileGenerator\", \"17.10.0.0\")]",
            $"    internal sealed partial class {name} : global::System.Configuration.ApplicationSettingsBase {{",
            "        ",
            $"        private static {name} defaultInstance = (({name})(global::System.Configuration.ApplicationSettingsBase.Synchronized(new {name}())));",
            "        ",
            $"        public static {name} Default {{",
            "            get {",
            "                return defaultInstance;",
            "            }",
            "        }",
            "    }",
            "}",
            "",
        ];
        return string.Join(newLine, lines);
    }

    /// <summary>A value as the settings file holds it: its converter's invariant text.</summary>
    public static string DefaultText(object? value)
        => value is null ? "" : System.ComponentModel.TypeDescriptor.GetConverter(value).ConvertToInvariantString(value) ?? Convert.ToString(value, CultureInfo.InvariantCulture) ?? "";
}
