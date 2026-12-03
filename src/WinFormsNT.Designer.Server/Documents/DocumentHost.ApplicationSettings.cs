// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.ComponentModel;
using System.Reflection;
using System.Text.Json;
using System.Windows.Forms;
using WinFormsNT.Designer.Protocol.JsonRpc;
using WinFormsNT.Designer.Server.Rpc;
using WinFormsNT.Designer.Protocol.Messages;
using WinFormsNT.Designer.Serialization;

namespace WinFormsNT.Designer.Server.Documents;

/// <summary>
///  The grid's (ApplicationSettings), as is usual: a component's properties bound to the settings of the
///  project's Settings.settings (its generated class, an ApplicationSettingsBase with a static Default). A bound
///  property is written as Visual Studio writes it: a binding to <c>global::App.Properties.Settings.Default</c> with
///  <c>OnPropertyChanged</c>, and the property set from the setting.
/// </summary>
public sealed partial class DocumentHost
{
    /// <summary>The (ApplicationSettings) row.</summary>
    internal const string SettingsRow = "(ApplicationSettings)";

    /// <summary>The path prefix of its rows: <c>(ApplicationSettings).Text</c> is the setting Text is bound to.</summary>
    internal const string SettingsPrefix = SettingsRow + ".";

    /// <summary>The row whose "…" opens the Application Settings dialog (every bindable property).</summary>
    internal const string PropertyBindingRow = "(PropertyBinding)";

    /// <summary>The value of a row whose property is bound to no setting.</summary>
    internal const string NoSetting = "(none)";

    /// <summary>A row's last choice: a new setting (the page opens the Application Settings dialog for it).</summary>
    internal const string NewSettingValue = "(New...)";

    private const string SettingsBaseName = "System.Configuration.ApplicationSettingsBase";

    /// <summary>A setting of the project: its name and type.</summary>
    internal sealed record ProjectSetting(string Name, Type Type);

    /// <summary>The project's settings class and its settings (null without one), as the project's last build has them.</summary>
    internal sealed record ProjectSettings(Type Type, IReadOnlyList<ProjectSetting> Settings)
    {
        /// <summary>The code of the settings' instance: <c>global::App.Properties.Settings.Default</c>.</summary>
        public string DefaultCode => $"global::{Type.FullName}.Default";
    }

    /// <summary>
    ///  The project's settings class: a class of its assemblies derived from ApplicationSettingsBase with a static
    ///  Default; the one in a namespace ending in "Properties" (Visual Studio's Settings.settings) first. UI thread.
    /// </summary>
    private ProjectSettings? Settings()
    {
        if (_project?.Current is not { } loaded)
        {
            return null;
        }

        IEnumerable<Type> types = loaded.ProjectAssemblies().SelectMany(a =>
        {
            try
            {
                return a.GetTypes();
            }
            catch (ReflectionTypeLoadException ex)
            {
                return ex.Types.OfType<Type>();
            }
        });
        Type? type = types
            .Where(t => t is { IsClass: true, IsAbstract: false } && DerivesFrom(t, SettingsBaseName) && t.GetProperty("Default", BindingFlags.Public | BindingFlags.Static) is not null)
            .OrderBy(t => t.Namespace?.EndsWith(".Properties", StringComparison.Ordinal) == true ? 0 : 1)
            .ThenBy(t => t.FullName, StringComparer.Ordinal)
            .FirstOrDefault();
        if (type is null)
        {
            return null;
        }

        List<ProjectSetting> settings = [.. type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.GetCustomAttributes(inherit: true).Any(a => a.GetType().FullName is "System.Configuration.UserScopedSettingAttribute" or "System.Configuration.ApplicationScopedSettingAttribute"))
            .Select(p => new ProjectSetting(p.Name, p.PropertyType))
            .OrderBy(s => s.Name, StringComparer.Ordinal)];
        return new ProjectSettings(type, settings);
    }

    private static bool DerivesFrom(Type type, string baseName)
    {
        for (Type? t = type.BaseType; t is not null; t = t.BaseType)
        {
            if (t.FullName == baseName)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>The setting a property is bound to (a binding to the settings' instance), or null.</summary>
    internal static string? BoundSetting(IBindableComponent component, string property)
        => component.DataBindings[property] is { DataSource: { } source } binding && DerivesFrom(source.GetType(), SettingsBaseName)
            ? binding.BindingMemberInfo.BindingField
            : null;

    /// <summary>
    ///  The properties (ApplicationSettings) lists, as is usual: those marked <c>[SettingsBindable(true)]</c> and any
    ///  bound to a setting in the code; by name.
    /// </summary>
    internal static IReadOnlyList<PropertyDescriptor> SettingsBindableProperties(IBindableComponent component)
        => [.. TypeDescriptor.GetProperties(component, [BrowsableAttribute.Yes]).Cast<PropertyDescriptor>()
            .Where(p => !p.IsReadOnly && (p.Attributes[typeof(SettingsBindableAttribute)] is SettingsBindableAttribute { Bindable: true } || BoundSetting(component, p.Name) is not null))
            .OrderBy(p => p.Name, StringComparer.Ordinal)];

    /// <summary>The properties the Application Settings dialog lists: every browsable property a setting can hold, by name.</summary>
    internal static IReadOnlyList<PropertyDescriptor> SettingsDialogProperties(IBindableComponent component)
        => [.. TypeDescriptor.GetProperties(component, [BrowsableAttribute.Yes]).Cast<PropertyDescriptor>()
            .Where(p => !p.IsReadOnly && p.Name != "Name" && SettingType(p.PropertyType))
            .OrderBy(p => p.Name, StringComparer.Ordinal)];

    /// <summary>Whether a setting can hold a value of this type (Settings.settings' types: a value its converter writes as text).</summary>
    private static bool SettingType(Type type)
        => type.IsPrimitive || type.IsEnum || type == typeof(string) || type == typeof(decimal) || type == typeof(DateTime) || type == typeof(TimeSpan) || type == typeof(Guid)
            || type.Namespace == "System.Drawing" && type is { IsValueType: true } || type == typeof(System.Drawing.Font) || type == typeof(System.Drawing.Color);

    /// <summary>The settings a property can be bound to: those of its type.</summary>
    internal static IEnumerable<string> CompatibleSettings(ProjectSettings settings, Type type)
        => settings.Settings.Where(s => s.Type == type).Select(s => s.Name);

    /// <summary>The (ApplicationSettings) row of one bindable component.</summary>
    private static PropertyItem ApplicationSettingsItem(IBindableComponent component, ProjectSettings? settings)
    {
        List<PropertyItem> children =
        [
            new PropertyItem(SettingsPrefix + PropertyBindingRow, PropertyBindingRow, "", typeof(object).FullName!, "", IsReadOnly: true, IsDefault: true, PropertyEditorKind.Modal)
            {
                Description = "Binds the component's properties to settings of the application (Settings.settings).",
            },
        ];
        bool bound = false;
        foreach (PropertyDescriptor property in SettingsBindableProperties(component))
        {
            string? setting = BoundSetting(component, property.Name);
            bound |= setting is not null;
            // "(New...)" last, as is usual: the page opens the Application Settings dialog, which makes one.
            children.Add(new PropertyItem(SettingsPrefix + property.Name, property.DisplayName, "", typeof(string).FullName!, setting ?? NoSetting, IsReadOnly: false, IsDefault: setting is null, PropertyEditorKind.None)
            {
                Description = $"The application setting {property.Name} is bound to.",
                StandardValues = [NoSetting, .. settings is null ? [] : CompatibleSettings(settings, property.PropertyType), NewSettingValue],
            });
        }

        return new PropertyItem(SettingsRow, SettingsRow, "Data", typeof(object).FullName!, "", IsReadOnly: true, IsDefault: !bound, PropertyEditorKind.None)
        {
            Description = "Maps property settings to an application configuration file (the project's Settings.settings).",
            Children = children,
        };
    }

    /// <summary>
    ///  Writes a property bound to a setting, or unbound (<paramref name="setting"/> null), in one undo step. Bound: the
    ///  binding and the property set from the setting, as Visual Studio writes them. Unbound: the binding goes, and the
    ///  property keeps the value it shows, written as any value (its statement goes at the default).
    /// </summary>
    private static TextEdit? SettingsBindingChange(DesignerFile file, string componentId, string property, string? setting, ProjectSettings settings, string? valueCode)
        => file.Apply($"Bind {property} to a setting", editor => WriteSettingsBinding(editor, componentId, property, setting, settings.DefaultCode, valueCode));

    private static void WriteSettingsBinding(DesignerCodeEditor editor, string componentId, string property, string? setting, string defaultCode, string? valueCode)
    {
        if (setting is null)
        {
            editor.SetBinding(componentId, property, null);
            if (valueCode is null)
            {
                editor.ResetProperty(componentId, property);
            }
            else
            {
                editor.SetProperty(componentId, property, valueCode);
            }

            return;
        }

        editor.SetBinding(componentId, property, $"new System.Windows.Forms.Binding({CodeValueWriter.Write(property)}, {defaultCode}, {CodeValueWriter.Write(setting)}, true, System.Windows.Forms.DataSourceUpdateMode.OnPropertyChanged)");
        editor.SetProperty(componentId, property, $"{defaultCode}.{setting}");
    }

    /// <summary>The Application Settings dialog of a component: its properties a setting can hold, with their settings. UI thread.</summary>
    private ApplicationSettingsEditor SettingsEditor(IComponent component, string componentId)
    {
        IBindableComponent bindable = component as IBindableComponent ?? throw new RpcException(RpcErrorCodes.InvalidParams, $"{componentId} cannot be bound to application settings.");
        ProjectSettings? settings = Settings();
        List<SettingsBindingRow> rows = [];
        foreach (PropertyDescriptor property in SettingsDialogProperties(bindable))
        {
            object? value = property.GetValue(component);
            string? bound = BoundSetting(bindable, property.Name);
            string? unbound = null;
            if (bound is not null && property.ShouldSerializeValue(component))
            {
                try
                {
                    unbound = CodeValueWriter.Write(value);
                }
                catch (Exception ex) when (ex is NotSupportedException or InvalidOperationException or ArgumentException)
                {
                    unbound = null;
                }
            }

            rows.Add(new SettingsBindingRow(property.Name, property.PropertyType, bound, ProjectSettingsFiles.DefaultText(value), unbound));
        }

        return new ApplicationSettingsEditor(componentId, rows, settings is null ? [] : [.. settings.Settings.Select(s => (s.Name, s.Type))]);
    }

    /// <summary>
    ///  Writes what the Application Settings dialog changed, in one undo step: each property bound or unbound,
    ///  and the settings it created added to Settings.settings and to its class (both made when the project has none).
    ///  A new setting is in the class's text at once and in the compiled class after the next build: until then the
    ///  property shows no value, and its statements are kept.
    /// </summary>
    private TextEdit? SettingsBindingsChange(DesignerFile file, string componentId, SettingsBindings changes)
    {
        if (changes.Changes.Count == 0)
        {
            return null;
        }

        string projectDirectory = ProjectResources.ProjectDirectory(file.DesignerPath) ?? Path.GetDirectoryName(file.DesignerPath)!;
        string className = Settings()?.Type.FullName ?? ProjectSettingsFiles.NewClassName(projectDirectory);
        string defaultCode = $"global::{className}.Default";
        string newLine = file.Editor.Text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        List<(string Path, Func<string?, string?> Change)> project = [];
        if (changes.NewSettings.Count > 0)
        {
            project.Add((ProjectSettingsFiles.SettingsPath(projectDirectory), text => changes.NewSettings.Aggregate(text, (xml, s) => ProjectSettingsFiles.AddSetting(xml, className, s, newLine))));
            project.Add((ProjectSettingsFiles.ClassPath(projectDirectory), text => changes.NewSettings.Aggregate(text, (code, s) => ProjectSettingsFiles.AddProperty(code, className, s, newLine))));
        }

        return file.Apply("Edit application settings", editor =>
        {
            foreach ((string property, string? setting, string? unbound) in changes.Changes)
            {
                WriteSettingsBinding(editor, componentId, property, setting, defaultCode, unbound);
            }
        }, projectChanges: project);
    }

    /// <summary>A row of (ApplicationSettings) set in the grid: the setting chosen, or "(none)".</summary>
    private async ValueTask<object?> SetSettingAsync(PropertySetParams p, CancellationToken cancellationToken)
    {
        if (p.ComponentIds.Count != 1)
        {
            throw new RpcException(RpcErrorCodes.InvalidParams, "Application settings are bound for one component at a time.");
        }

        string property = p.Name[SettingsPrefix.Length..];
        string? chosen = p.Value.ValueKind == JsonValueKind.String ? p.Value.GetString() : null;
        if (chosen == NewSettingValue)
        {
            throw new RpcException(RpcErrorCodes.InvalidParams, "A new setting is made in the Application Settings dialog ((PropertyBinding)).");
        }

        string? setting = chosen is null or "" or NoSetting ? null : chosen;
        (_, DesignerFile file) = Editable(p.DocumentId);
        (ProjectSettings settings, string? valueCode) = await _ui.InvokeAsync(() =>
        {
            ProjectSettings found = Settings() ?? throw new RpcException(RpcErrorCodes.InvalidParams, "The project has no application settings (Settings.settings).");
            IComponent component = Component(file.Design!, p.ComponentIds[0]);
            PropertyDescriptor descriptor = TypeDescriptor.GetProperties(component)[property] ?? throw new RpcException(RpcErrorCodes.InvalidParams, $"{p.ComponentIds[0]} has no property {property}.");
            if (setting is not null && !CompatibleSettings(found, descriptor.PropertyType).Contains(setting))
            {
                throw new RpcException(RpcErrorCodes.InvalidParams, $"The project has no setting {setting} of the type of {property} ({descriptor.PropertyType.Name}).");
            }

            // Unbound, the property keeps the value it shows (the setting's): written as a value, or reset at the default.
            object? value = descriptor.GetValue(component);
            string? code = setting is null && descriptor.ShouldSerializeValue(component) ? CodeValueWriter.Write(value) : null;
            return (found, code);
        }).ConfigureAwait(false);
        return await EditAsync(p.DocumentId, f => SettingsBindingChange(f, p.ComponentIds[0], property, setting, settings, valueCode), cancellationToken).ConfigureAwait(false);
    }
}
