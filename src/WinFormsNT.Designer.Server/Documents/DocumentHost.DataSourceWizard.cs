// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.ComponentModel;
using System.Globalization;
using System.Reflection;
using System.Text.RegularExpressions;
using WinFormsNT.Designer.DataSources;
using WinFormsNT.Designer.Protocol.JsonRpc;
using WinFormsNT.Designer.Protocol.Messages;
using WinFormsNT.Designer.Serialization;
using WinFormsNT.Designer.Server.Rpc;

namespace WinFormsNT.Designer.Server.Documents;

/// <summary>
///  "Add New Data Source..." of the DataSource list: the wizard, and what it made. The files of a new source are written
///  to disk and the project is built (its classes exist only then); the binding, the BindingSource and the loading code
///  are one undo step of the form. Undoing that leaves the generated files, as Visual Studio does.
/// </summary>
public sealed partial class DocumentHost
{
    /// <summary>The editor name that opens the wizard for a component's DataSource.</summary>
    internal const string DataSourceWizardRow = "(AddDataSource)";

    private DataToolHost? _dataTools;

    /// <summary>The wizard for a component. UI thread.</summary>
    private DataSourceWizardEditor DataSourceWizard(DesignerFile file, LoadedDesign design, string componentId)
    {
        ProjectHost project = _project ?? throw new RpcException(RpcErrorCodes.InvalidParams, "A data source is added to a project, and no project is open.");
        ProjectSystem.ProjectOutputs outputs = project.Current?.Outputs ?? throw new RpcException(RpcErrorCodes.InvalidParams, "The project has no build the designer could load. Build it, then add the data source.");
        string directory = Path.GetDirectoryName(project.ProjectPath)!;
        Match version = Regex.Match(outputs.TargetFramework ?? "", @"^net(\d+)\.");
        int major = version.Success ? int.Parse(version.Groups[1].Value, CultureInfo.InvariantCulture) : Environment.Version.Major;
        TargetProject target = new(project.ProjectPath, outputs.RootNamespace ?? ProjectResources.RootNamespace(directory), major, string.Equals(outputs.Nullable, "enable", StringComparison.OrdinalIgnoreCase));
        _dataTools ??= new DataToolHost(Path.Combine(Path.GetDirectoryName(ProjectHost.ShadowBase())!, "data-tools"));
        return new DataSourceWizardEditor(new DataSourceWizardContext(componentId, ProjectDataSourceTypes(), ProjectDataSets(), target, new DatabaseClient(_dataTools, major, directory), new RestSource(_dataTools, major, directory), CanLoad(file), _session.Client!.Theme == ThemeKind.Dark));
    }

    /// <summary>Whether loading code can be added to the form: a C# code file, and a Load event.</summary>
    private static bool CanLoad(DesignerFile file)
        => file.CodeText is not null && !file.DesignerPath.EndsWith(".vb", StringComparison.OrdinalIgnoreCase) && file.Design is { } design && TypeDescriptor.GetEvents(design.Root)["Load"] is not null;

    /// <summary>Opens the wizard after the DataSource list has closed.</summary>
    private async Task OpenDataSourceWizardAsync(int documentId, string componentId)
    {
        try
        {
            (DesignDocument document, DesignerFile file) = Editable(documentId);
            await OpenTypeEditorAsync(document, file, componentId, DataSourceWizardRow, inOwner: true).ConfigureAwait(false);
        }
        catch (RpcException ex)
        {
            await ReportAsync(documentId, [new Diagnostic(DiagnosticSeverity.Warning, DesignUi.Code, ex.Message) { ComponentId = componentId }]).ConfigureAwait(false);
        }
    }

    /// <summary>Writes a new source's files, builds the project, and binds the component to the list chosen.</summary>
    private async Task AddDataSourceAsync(int documentId, string componentId, PropertyDescriptor property, NewDataSource added)
    {
        string name = added.Plan.Name;
        try
        {
            added.Plan.Write();
        }
        catch (DataSourceException ex)
        {
            await Report(DiagnosticSeverity.Error, ex.Message).ConfigureAwait(false);
            return;
        }

        try
        {
            ProjectBuildResult build = await _project!.BuildAsync(CancellationToken.None).ConfigureAwait(false);
            if (!build.Succeeded)
            {
                string reason = build.Diagnostics.FirstOrDefault(d => d.Severity == DiagnosticSeverity.Error)?.Message ?? "";
                await Report(DiagnosticSeverity.Error, $"The files of {name} were added, but the project does not build: {reason} Fix it, then choose {added.Source.Name} in the DataSource list.").ConfigureAwait(false);
                return;
            }

            bool found = false;
            await EditAsync(documentId, file =>
            {
                DataSourceChoice? choice = _ui.InvokeAsync<DataSourceChoice?>(() => added.Source.Table is { } table
                    ? ProjectDataSets().FirstOrDefault(d => d.Type.FullName == added.Source.TypeName)?.Choices.FirstOrDefault(t => t.Table == table)
                    : ProjectDataSourceTypes().FirstOrDefault(t => t.FullName == added.Source.TypeName) is { } type ? new DataSourceChoice.ProjectType(type) : null).GetAwaiter().GetResult();
                found = choice is not null;
                return choice is null || file.Design?.Find(componentId) is null ? null
                    : DataSourceChange(file, componentId, property, choice, added.Load ? added.Source.Loading : null, added.Load);
            }, CancellationToken.None).ConfigureAwait(false);
            if (!found)
            {
                await Report(DiagnosticSeverity.Warning, $"The files of {name} were added, but {added.Source.TypeName} was not found in the project's build.").ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is RpcException or DataSourceException or TimeoutException or InvalidOperationException)
        {
            await Report(DiagnosticSeverity.Error, $"The files of {name} were added, but {componentId} could not be bound: {ex.Message}").ConfigureAwait(false);
        }

        Task Report(DiagnosticSeverity severity, string message) => ReportAsync(documentId, [new Diagnostic(severity, DesignUi.Code, message) { ComponentId = componentId }]);
    }

    /// <summary>The form's Load handler for the loading code: the one it has, or a new one with the event to wire.</summary>
    private (string Name, string? DelegateType, Func<string, string> AddStub) LoadHandler(DesignerFile file)
        => _ui.InvokeAsync<(string, string?, Func<string, string>)>(() =>
        {
            LoadedDesign design = file.Design!;
            if (Handler(design, design.Root, "Load") is { } wired)
            {
                return (wired, null, text => text);
            }

            EventDescriptor load = TypeDescriptor.GetEvents(design.Root)["Load"] ?? throw new DataSourceException("The designed class has no Load event.");
            string code = file.CodeText ?? throw new DataSourceException("The form has no code file.");
            HashSet<string> methods = [.. file.Methods(code).Select(m => m.Name)];
            string name = design.Code.ClassName + "_Load";
            for (int n = 1; methods.Contains(name); n++)
            {
                name = $"{design.Code.ClassName}_Load{n}";
            }

            (string, string)[] parameters = [.. Parameters(load.EventType).Select(p => (TypeIn(file, code, p.ParameterType, design), p.Name ?? "arg"))];
            return (name, CSharpName(load.EventType), text => file.AddMethod(text, name, parameters).Text);
        }).GetAwaiter().GetResult();

    /// <summary>
    ///  Whether a member is a value a grid shows in a column: not a list of other items, nor another item (an entity's
    ///  related entities).
    /// </summary>
    private static bool IsColumnValue(Type type)
        => type == typeof(string) || type == typeof(object) || type == typeof(byte[]) || typeof(System.Drawing.Image).IsAssignableFrom(type) || type.IsValueType
            || (!typeof(System.Collections.IEnumerable).IsAssignableFrom(type) && TypeDescriptor.GetConverter(type).CanConvertFrom(typeof(string)));
}
