// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Drawing;
using System.Windows.Forms;
using WinFormsNT.Designer.DataSources;

namespace WinFormsNT.Designer.Server.Documents;

/// <summary>The tables and views of the database, to check the ones wanted.</summary>
internal sealed class TablesPage : WizardPage
{
    private readonly DatabaseSource _source;
    private readonly TextBox _filter;
    private readonly TreeView _tree;
    private readonly Label _count;
    private readonly HashSet<DatabaseTable> _checked = [];
    private IReadOnlyList<DatabaseTable>? _tables;
    private string? _defaultSchema;
    private bool _listing;
    private FinishPage? _finish;

    public TablesPage(DataSourceWizardDialog wizard, DatabaseSource source, NamedConnection connection)
        : base(wizard, "Choose the tables", source.TablesNote)
    {
        _source = source;
        Connection = connection;
        _filter = new TextBox { Name = "filter", Bounds = new Rectangle(0, 0, PageSize.Width, 23), Anchor = Wide, PlaceholderText = "Search" };
        _tree = new TreeView { Name = "tables", Bounds = new Rectangle(0, 31, PageSize.Width, PageSize.Height - 59), Anchor = Fill, CheckBoxes = true, HideSelection = false };
        _count = new Label { Name = "count", Bounds = new Rectangle(0, PageSize.Height - 22, PageSize.Width, 20), Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right };
        _filter.TextChanged += (_, _) => List();
        _tree.AfterCheck += (_, e) => Checked(e.Node!);
        Controls.AddRange([_filter, _tree, _count]);
    }

    public NamedConnection Connection { get; }

    /// <summary>The tables chosen, in the list's order.</summary>
    public IReadOnlyList<DatabaseTable> Chosen => [.. (_tables ?? []).Where(_checked.Contains)];

    public override bool IsComplete => _checked.Count > 0;

    public override WizardPage? Next => _finish is null || _finish.IsDisposed ? _finish = new FinishPage(Wizard, Connection.Name, (options, token) => _source.Planner(Wizard.Context, Connection.Connection, Chosen)(options, token)) : _finish;

    public override async Task EnterAsync(CancellationToken cancellationToken)
    {
        if (_tables is not null)
        {
            return;
        }

        DatabaseClient client = Wizard.Context.Client;
        using IDisposable busy = Wizard.Busy("Reading the tables...");
        client.Preparing = () => Wizard.SayPreparing($"the {Connection.Connection.Kind.Name} driver");
        try
        {
            _tables = await client.TablesAsync(Connection.Connection, cancellationToken);
            // The schema most tables are in goes without saying.
            _defaultSchema = _tables.GroupBy(t => t.Schema).MaxBy(g => g.Count())?.Key;
            _count.ForeColor = SystemColors.ControlText;
            List();
        }
        catch (DataSourceException ex)
        {
            _count.ForeColor = WizardColors.Problem(Wizard.Context.Dark);
            _count.Text = ex.Message;
        }
        finally
        {
            client.Preparing = null;
        }
    }

    private void List()
    {
        if (_tables is null)
        {
            return;
        }

        _listing = true;
        _tree.BeginUpdate();
        _tree.Nodes.Clear();
        foreach (IGrouping<bool, DatabaseTable> group in _tables.Where(t => t.Name.Contains(_filter.Text.Trim(), StringComparison.OrdinalIgnoreCase)).GroupBy(t => t.IsView))
        {
            TreeNode parent = _tree.Nodes.Add(group.Key ? "views" : "tables", group.Key ? "Views" : "Tables");
            foreach (DatabaseTable table in group)
            {
                string name = table.Schema is null || table.Schema == _defaultSchema ? table.Name : $"{table.Schema}.{table.Name}";
                parent.Nodes.Add(new TreeNode(name) { Name = name, Tag = table, Checked = _checked.Contains(table) });
            }

            parent.Checked = parent.Nodes.Cast<TreeNode>().All(n => n.Checked);
        }

        _tree.ExpandAll();
        if (_tree.Nodes.Count > 0)
        {
            _tree.TopNode = _tree.Nodes[0];
        }

        _tree.EndUpdate();
        _listing = false;
        ShowCount();
    }

    /// <summary>A table checked, or all the listed ones of a group.</summary>
    private void Checked(TreeNode node)
    {
        if (_listing)
        {
            return;
        }

        _listing = true;
        foreach (TreeNode table in node.Tag is DatabaseTable ? [node] : node.Nodes.Cast<TreeNode>())
        {
            table.Checked = node.Checked;
            _ = node.Checked ? _checked.Add((DatabaseTable)table.Tag!) : _checked.Remove((DatabaseTable)table.Tag!);
        }

        if (node.Parent is { } parent)
        {
            parent.Checked = parent.Nodes.Cast<TreeNode>().All(n => n.Checked);
        }

        _listing = false;
        ShowCount();
    }

    private void ShowCount()
    {
        _count.Text = _tables!.Count == 0 ? "The database has no tables." : $"{_checked.Count} of {_tables.Count} chosen";
        Wizard.UpdateButtons();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _finish?.Dispose();
        }

        base.Dispose(disposing);
    }
}
