// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.ComponentModel;
using System.Drawing.Design;
using System.Windows.Forms;
using System.Windows.Forms.Design;
using WinFormsNT.Designer.DataSources;

namespace WinFormsNT.Designer.Server.Documents;

/// <summary>What the wizard made: the files to write, the list to bind to, and whether the form loads it.</summary>
internal sealed record NewDataSource(DataSourcePlan Plan, BindableSource Source, bool Load);

/// <summary>What the wizard works on.</summary>
/// <param name="Client">Asks databases.</param>
/// <param name="Services">Reads REST services.</param>
/// <param name="CanLoad">Whether the form has a code file and a Load event for the loading code.</param>
/// <param name="Dark">Whether the designer is dark: colors of the wizard's own follow it.</param>
internal sealed record DataSourceWizardContext(string ComponentName, IReadOnlyList<Type> ProjectTypes, IReadOnlyList<TypedDataSetType> DataSets, TargetProject Project, DatabaseClient Client, RestSource Services, bool CanLoad, bool Dark);

/// <summary>
///  "Add New Data Source..." of a DataSource list: the wizard. It returns a <see cref="DataSourceChoice"/> for a class
///  the project has, or a <see cref="NewDataSource"/>.
/// </summary>
internal sealed class DataSourceWizardEditor(DataSourceWizardContext wizard) : UITypeEditor
{
    public override UITypeEditorEditStyle GetEditStyle(ITypeDescriptorContext? context) => UITypeEditorEditStyle.Modal;

    public override object? EditValue(ITypeDescriptorContext? context, IServiceProvider provider, object? value)
    {
        using DataSourceWizardDialog dialog = new(wizard);
        DialogResult result = provider.GetService(typeof(IWindowsFormsEditorService)) is IWindowsFormsEditorService service ? service.ShowDialog(dialog) : dialog.ShowDialog();
        return result == DialogResult.OK ? dialog.Result : null;
    }
}
