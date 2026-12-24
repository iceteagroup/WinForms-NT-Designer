// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Drawing;
using System.Windows.Forms;
using WinFormsNT.Designer.DataSources;

namespace WinFormsNT.Designer.Server.Documents;

/// <summary>The database connection: one the project has, or a new one made in the connection dialog.</summary>
internal sealed class ConnectionPage : WizardPage
{
    private readonly DatabaseSource _source;
    private readonly ComboBox _connections;
    private readonly Button _add;
    private readonly Label _details;
    private TablesPage? _tables;

    public ConnectionPage(DataSourceWizardDialog wizard, DatabaseSource source)
        : base(wizard, "Connect to the database", "Choose a connection of this project, or make a new one.")
    {
        _source = source;
        _connections = new ComboBox { Name = "connections", Bounds = new Rectangle(0, 24, PageSize.Width - 150, 23), Anchor = Wide, DropDownStyle = ComboBoxStyle.DropDownList };
        _add = new Button { Name = "newConnection", Text = "New &Connection...", Bounds = new Rectangle(PageSize.Width - 140, 22, 140, 27), Anchor = AnchorStyles.Top | AnchorStyles.Right };
        _details = new Label { Name = "details", Bounds = new Rectangle(0, 64, PageSize.Width, 160), Anchor = Wide };
        Controls.AddRange([Caption("Connection:", 0, 0, 300), _connections, _add, _details]);
        foreach (NamedConnection connection in ProjectConnections.Read(wizard.Context.Project))
        {
            _connections.Items.Add(connection);
        }

        _connections.SelectedIndexChanged += (_, _) => ShowDetails();
        _add.Click += (_, _) => NewConnection();
        if (_connections.Items.Count > 0)
        {
            _connections.SelectedIndex = 0;
        }

        ShowDetails();
    }

    public override Task EnterAsync(CancellationToken cancellationToken)
    {
        if (_connections.Items.Count == 0)
        {
            _add.Focus();
        }

        return Task.CompletedTask;
    }

    private NamedConnection? Selected => _connections.SelectedItem as NamedConnection;

    public override bool IsComplete => Selected is { } selected && selected.Connection.Problem() is null;

    /// <summary>The tables of the selected connection; the same page while the connection is the same.</summary>
    public override WizardPage? Next
    {
        get
        {
            if (Selected is not { } selected)
            {
                return null;
            }

            if (_tables is null || _tables.IsDisposed || _tables.Connection != selected)
            {
                _tables?.Dispose();
                _tables = new TablesPage(Wizard, _source, selected);
            }

            return _tables;
        }
    }

    private void NewConnection()
    {
        using ConnectionDialog dialog = new(Wizard.Context.Client, Wizard.Context.Project.Directory, Wizard.Context.Dark);
        if (dialog.ShowDialog(Wizard) != DialogResult.OK || dialog.Connection is not { } connection)
        {
            return;
        }

        // A name the list does not have: two databases of one name are two connections.
        HashSet<string> names = [.. _connections.Items.Cast<NamedConnection>().Select(c => c.Name)];
        string name = connection.SuggestedName;
        for (int n = 1; names.Contains(name); n++)
        {
            name = connection.SuggestedName + n;
        }

        NamedConnection added = new(name, connection);
        _connections.Items.Add(added);
        _connections.SelectedItem = added;
        Wizard.FocusNext();
    }

    private void ShowDetails()
    {
        if (Selected is not { Connection: { } connection })
        {
            _details.Text = "The project has no connection yet.";
        }
        else
        {
            string text = connection.Problem() is { } problem ? problem + " Make a new connection for it."
                : connection.Kind.IsFile ? $"Database file:\n{connection.File}"
                : $"Connection string:\n{connection.ForProject()}";
            if (connection.HasPassword)
            {
                text += "\n\nThe password is not written into the project. It goes to your .NET user secrets, outside the project's folder. "
                    + "Anyone else who runs the app from source sets their own.";
            }

            _details.Text = text;
        }

        Wizard.UpdateButtons();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _tables?.Dispose();
        }

        base.Dispose(disposing);
    }
}
