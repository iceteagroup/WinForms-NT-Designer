// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

namespace WinFormsNT.Designer.Serialization.Tests;

/// <summary>
///  The project's application settings files: a setting added to Settings.settings and its class as Visual
///  Studio's settings designer writes them, and both files made for a project without them.
/// </summary>
public sealed class ProjectSettingsFilesTests
{
    [Fact]
    public void AProjectWithoutSettings_GetsBothFiles_WithTheSetting()
    {
        NewSetting setting = new("Greeting", "System.String", "Hello \"you\"", UserScope: true);
        string xml = ProjectSettingsFiles.AddSetting(null, "App.Properties.Settings", setting, "\r\n");
        Assert.StartsWith("<?xml version='1.0' encoding='utf-8'?>\r\n<SettingsFile xmlns=\"http://schemas.microsoft.com/VisualStudio/2004/01/settings\" CurrentProfile=\"(Default)\" GeneratedClassNamespace=\"App.Properties\" GeneratedClassName=\"Settings\">", xml, StringComparison.Ordinal);
        Assert.Contains("<Setting Name=\"Greeting\" Type=\"System.String\" Scope=\"User\">", xml, StringComparison.Ordinal);
        Assert.Contains("<Value Profile=\"(Default)\">Hello \"you\"</Value>", xml, StringComparison.Ordinal);
        Assert.Equal(["Greeting"], ProjectSettingsFiles.SettingNames(xml));

        string code = ProjectSettingsFiles.AddProperty(null, "App.Properties.Settings", setting, "\r\n");
        Assert.Contains("namespace App.Properties {", code, StringComparison.Ordinal);
        Assert.Contains("internal sealed partial class Settings : global::System.Configuration.ApplicationSettingsBase {", code, StringComparison.Ordinal);
        Assert.Contains("public static Settings Default {", code, StringComparison.Ordinal);
        Assert.Contains("[global::System.Configuration.UserScopedSettingAttribute()]", code, StringComparison.Ordinal);
        Assert.Contains("[global::System.Configuration.DefaultSettingValueAttribute(\"Hello \\\"you\\\"\")]", code, StringComparison.Ordinal);
        Assert.Contains("public string Greeting {", code, StringComparison.Ordinal);
        Assert.Contains("this[\"Greeting\"] = value;", code, StringComparison.Ordinal);
        Assert.DoesNotContain("\n\n\n", code.Replace("\r", "", StringComparison.Ordinal), StringComparison.Ordinal);
    }

    [Fact]
    public void AnApplicationScopedSetting_HasNoSetter_AndASecondSettingKeepsTheFirst()
    {
        string xml = ProjectSettingsFiles.AddSetting(null, "App.Properties.Settings", new NewSetting("First", "System.Int32", "3", UserScope: true), "\n");
        xml = ProjectSettingsFiles.AddSetting(xml, "App.Properties.Settings", new NewSetting("Server", "System.String", "localhost", UserScope: false), "\n");
        Assert.Equal(["First", "Server"], ProjectSettingsFiles.SettingNames(xml));
        Assert.Contains("<Setting Name=\"Server\" Type=\"System.String\" Scope=\"Application\">", xml, StringComparison.Ordinal);

        string code = ProjectSettingsFiles.AddProperty(null, "App.Properties.Settings", new NewSetting("First", "System.Int32", "3", UserScope: true), "\n");
        code = ProjectSettingsFiles.AddProperty(code, "App.Properties.Settings", new NewSetting("Server", "System.String", "localhost", UserScope: false), "\n");
        Assert.Contains("public int First {", code, StringComparison.Ordinal);
        int server = code.IndexOf("public string Server {", StringComparison.Ordinal);
        Assert.True(server > code.IndexOf("public int First {", StringComparison.Ordinal));
        Assert.Contains("[global::System.Configuration.ApplicationScopedSettingAttribute()]", code, StringComparison.Ordinal);
        Assert.DoesNotContain("this[\"Server\"] = value;", code, StringComparison.Ordinal);
        // Inside the class: the class and the namespace still close after the last property.
        Assert.EndsWith("        }\n    }\n}\n", code, StringComparison.Ordinal);
    }
}
