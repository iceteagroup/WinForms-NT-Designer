// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Drawing;
using System.Windows.Forms;

namespace WinFormsNT.Designer.Server.Documents;

/// <summary>The classes of the project (its last build), by namespace, and the tables of its typed DataSets, with a search box.</summary>
internal sealed class ProjectClassPage : WizardPage
{
    private readonly TextBox _filter;
    private readonly TreeView _classes;

    public ProjectClassPage(DataSourceWizardDialog wizard)
        : base(wizard, "Choose a class", "The classes of the project's last build. Build the project to see one you have just written.")
    {
        _filter = new TextBox { Name = "filter", Bounds = new Rectangle(0, 0, PageSize.Width, 23), Anchor = Wide, PlaceholderText = "Search" };
        _classes = new TreeView { Name = "classes", Bounds = new Rectangle(0, 31, PageSize.Width, PageSize.Height - 31), Anchor = Fill, HideSelection = false };
        _filter.TextChanged += (_, _) => List();
        _classes.AfterSelect += (_, _) => Wizard.UpdateButtons();
        _classes.NodeMouseDoubleClick += (_, e) =>
        {
            if (e.Node?.Tag is not null)
            {
                (Wizard.AcceptButton as Button)?.PerformClick();
            }
        };
        Controls.AddRange([_filter, _classes]);
        List();
    }

    private void List()
    {
        _classes.BeginUpdate();
        _classes.Nodes.Clear();
        foreach (IGrouping<string, Type> group in Wizard.Context.ProjectTypes
            .Where(t => t.Name.Contains(_filter.Text.Trim(), StringComparison.OrdinalIgnoreCase)).GroupBy(t => t.Namespace ?? "(global)"))
        {
            TreeNode parent = _classes.Nodes.Add(group.Key, group.Key);
            foreach (Type type in group)
            {
                parent.Nodes.Add(new TreeNode(type.Name) { Name = type.FullName, Tag = type });
            }
        }

        foreach (TypedDataSetType dataSet in Wizard.Context.DataSets)
        {
            TreeNode? parent = null;
            foreach (DataSourceChoice.TypedTable table in dataSet.Choices.Where(t => t.Table.Contains(_filter.Text.Trim(), StringComparison.OrdinalIgnoreCase)))
            {
                parent ??= _classes.Nodes.Add(dataSet.Type.FullName, dataSet.Type.FullName);
                parent.Nodes.Add(new TreeNode(table.Table) { Name = $"{dataSet.Type.FullName}.{table.Table}", Tag = table });
            }
        }

        _classes.ExpandAll();
        _classes.EndUpdate();
        Wizard.UpdateButtons();
    }

    public override bool IsLast => true;

    public override bool IsComplete => _classes.SelectedNode?.Tag is not null;

    public override object? Result => _classes.SelectedNode?.Tag is Type type ? new DataSourceChoice.ProjectType(type) : _classes.SelectedNode?.Tag;
}
