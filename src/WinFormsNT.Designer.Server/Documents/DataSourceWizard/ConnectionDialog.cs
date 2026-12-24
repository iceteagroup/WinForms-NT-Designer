// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Drawing;
using System.Windows.Forms;
using WinFormsNT.Designer.DataSources;

namespace WinFormsNT.Designer.Server.Documents;

/// <summary>
///  "New Connection": the kind of database, then its file or its server, sign-in and database. OK connects first: a
///  connection that does not work is said and the dialog stays.
/// </summary>
internal sealed class ConnectionDialog : Form
{
    private const string OwnAccount = "My account of this computer";
    private const string Password = "User name and password";

    private readonly DatabaseClient _client;
    private readonly string _projectDirectory;
    private readonly bool _dark;
    private readonly ComboBox _kind;
    private readonly Panel _filePanel;
    private readonly Panel _serverPanel;
    private readonly TextBox _file;
    private readonly TextBox _server;
    private readonly ComboBox _signIn;
    private readonly TextBox _user;
    private readonly TextBox _password;
    private readonly CheckBox _trust;
    private readonly ComboBox _database;
    private readonly Button _list;
    private readonly Button _test;
    private readonly Button _ok;
    private readonly ProgressBar _progress;
    private readonly Label _status;
    private readonly CancellationTokenSource _closing = new();
    private bool _busy;

    public ConnectionDialog(DatabaseClient client, string projectDirectory, bool dark)
    {
        _client = client;
        _projectDirectory = projectDirectory;
        _dark = dark;
        Text = "New Connection";
        FormBorderStyle = FormBorderStyle.Sizable;
        SizeGripStyle = SizeGripStyle.Hide;
        MinimizeBox = false;
        MaximizeBox = false;
        ShowIcon = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(480, 376);
        MinimumSize = Size;

        const AnchorStyles Wide = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
        const int Left = 130;
        const int Width = 338;
        static Label Caption(string text, int y) => new() { Text = text, Bounds = new Rectangle(12, y, 114, 23), TextAlign = ContentAlignment.MiddleLeft };
        _kind = new ComboBox { Name = "kind", Bounds = new Rectangle(Left, 12, Width, 23), Anchor = Wide, DropDownStyle = ComboBoxStyle.DropDownList };
        _kind.Items.AddRange([.. DatabaseKind.All]);

        _filePanel = new Panel { Name = "filePanel", Bounds = new Rectangle(0, 44, 480, 200), Anchor = Wide };
        _file = new TextBox { Name = "file", Bounds = new Rectangle(Left, 0, Width - 88, 23), Anchor = Wide };
        Button browse = new() { Name = "browse", Text = "B&rowse...", Bounds = new Rectangle(Left + Width - 80, -2, 80, 27), Anchor = AnchorStyles.Top | AnchorStyles.Right };
        Label fileNote = new()
        {
            Bounds = new Rectangle(Left, 34, Width, 60), Anchor = Wide, ForeColor = SystemColors.GrayText,
            Text = "A file outside the project is copied into it, and each build copies it beside the app.",
        };
        _filePanel.Controls.AddRange([Caption("Database &file:", 0), _file, browse, fileNote]);

        _serverPanel = new Panel { Name = "serverPanel", Bounds = new Rectangle(0, 44, 480, 200), Anchor = Wide };
        _server = new TextBox { Name = "server", Bounds = new Rectangle(Left, 0, Width, 23), Anchor = Wide };
        _signIn = new ComboBox { Name = "signIn", Bounds = new Rectangle(Left, 32, Width, 23), Anchor = Wide, DropDownStyle = ComboBoxStyle.DropDownList };
        _user = new TextBox { Name = "user", Bounds = new Rectangle(Left, 64, Width, 23), Anchor = Wide };
        _password = new TextBox { Name = "password", Bounds = new Rectangle(Left, 96, Width, 23), Anchor = Wide, UseSystemPasswordChar = true };
        _trust = new CheckBox { Name = "trust", Text = "&Trust the server's own certificate (development)", Bounds = new Rectangle(Left, 126, Width, 22), Anchor = Wide };
        _database = new ComboBox { Name = "database", Bounds = new Rectangle(Left, 158, Width - 88, 23), Anchor = Wide, MaxDropDownItems = 14 };
        _list = new Button { Name = "list", Text = "&List", Bounds = new Rectangle(Left + Width - 80, 156, 80, 27), Anchor = AnchorStyles.Top | AnchorStyles.Right };
        _serverPanel.Controls.AddRange([
            Caption("&Server:", 0), _server, Caption("S&ign in with:", 32), _signIn, Caption("&User name:", 64), _user,
            Caption("&Password:", 96), _password, _trust, Caption("&Database:", 158), _database, _list]);

        _progress = new ProgressBar { Name = "progress", Bounds = new Rectangle(12, 256, 456, 4), Anchor = Wide, Style = ProgressBarStyle.Marquee, MarqueeAnimationSpeed = 30, Visible = false };
        _status = new Label { Name = "status", Bounds = new Rectangle(12, 266, 456, 58), Anchor = Wide | AnchorStyles.Bottom };
        _test = new Button { Name = "test", Text = "T&est Connection", Bounds = new Rectangle(12, 336, 130, 28), Anchor = AnchorStyles.Bottom | AnchorStyles.Left };
        _ok = new Button { Name = "ok", Text = "OK", Bounds = new Rectangle(302, 336, 80, 28), Anchor = AnchorStyles.Bottom | AnchorStyles.Right };
        Button cancel = new() { Name = "cancel", Text = "Cancel", DialogResult = DialogResult.Cancel, Bounds = new Rectangle(388, 336, 80, 28), Anchor = AnchorStyles.Bottom | AnchorStyles.Right };
        Controls.AddRange([Caption("Database &type:", 12), _kind, _filePanel, _serverPanel, _progress, _status, _test, _ok, cancel]);
        AcceptButton = _ok;
        CancelButton = cancel;

        _kind.SelectedIndexChanged += (_, _) => ShowKind();
        _signIn.SelectedIndexChanged += (_, _) => ShowSignIn();
        browse.Click += (_, _) => Browse();
        _list.Click += async (_, _) => await ListAsync(Entered);
        _test.Click += async (_, _) => await TestAsync(Entered);
        _ok.Click += async (_, _) =>
        {
            // What was tried, whatever is typed meanwhile.
            DatabaseConnection entered = Entered;
            if (!RequireDatabase() || !await TestAsync(entered))
            {
                return;
            }

            Connection = entered;
            DialogResult = DialogResult.OK;
        };
        // A database file beside the project's sources is the likely one.
        _file.Text = Directory.EnumerateFiles(projectDirectory).FirstOrDefault(IsDatabase) ?? "";
        _kind.SelectedItem = _file.Text.Length > 0 ? DatabaseKind.Sqlite : DatabaseKind.SqlServer;
    }

    /// <summary>The connection, once OK has tried it.</summary>
    public DatabaseConnection? Connection { get; private set; }

    private static bool IsDatabase(string file) => Path.GetExtension(file).ToLowerInvariant() is ".db" or ".sqlite" or ".sqlite3" or ".db3";

    private DatabaseKind Kind => (DatabaseKind)_kind.SelectedItem!;

    private DatabaseConnection Entered => new()
    {
        Kind = Kind,
        File = _file.Text.Trim() is { Length: > 0 } file ? Path.GetFullPath(file, _projectDirectory) : null,
        Server = _server.Text.Trim(),
        Database = _database.Text.Trim(),
        IntegratedSecurity = Kind.HasIntegratedSecurity && Equals(_signIn.SelectedItem, OwnAccount),
        User = _user.Text.Trim(),
        Password = _password.Text,
        TrustServerCertificate = _trust.Visible && _trust.Checked,
    };

    private void ShowKind()
    {
        _filePanel.Visible = Kind.IsFile;
        _serverPanel.Visible = !Kind.IsFile;
        _server.Text = Kind.DefaultServer;
        _signIn.Items.Clear();
        if (Kind.HasIntegratedSecurity)
        {
            _signIn.Items.Add(OwnAccount);
        }

        _signIn.Items.Add(Password);
        // The account of this computer means something to a server of a Windows network.
        _signIn.SelectedIndex = OperatingSystem.IsWindows() ? 0 : _signIn.Items.Count - 1;
        _trust.Visible = Kind == DatabaseKind.SqlServer;
        _database.Items.Clear();
        _database.Text = "";
        Say("");
    }

    private void ShowSignIn()
    {
        bool password = Equals(_signIn.SelectedItem, Password);
        _user.Enabled = password;
        _password.Enabled = password;
    }

    private void Browse()
    {
        using OpenFileDialog dialog = new()
        {
            Title = "Database File",
            Filter = "SQLite databases (*.db;*.sqlite;*.sqlite3;*.db3)|*.db;*.sqlite;*.sqlite3;*.db3|All files (*.*)|*.*",
            InitialDirectory = _projectDirectory,
        };
        if (dialog.ShowDialog(this) == DialogResult.OK)
        {
            _file.Text = dialog.FileName;
        }
    }

    private bool RequireDatabase()
    {
        if (!Kind.IsFile && _database.Text.Trim().Length == 0)
        {
            Say("Choose the database. List shows the ones of the server.", problem: true);
            return false;
        }

        return true;
    }

    private Task<bool> TestAsync(DatabaseConnection entered) => RunAsync(entered, "Connecting...", async token =>
    {
        string version = await _client.TestAsync(entered, token);
        Say(version.Length > 0 ? $"Connected. {entered.Kind.Name} {version}." : "Connected.");
    });

    private Task<bool> ListAsync(DatabaseConnection entered) => RunAsync(entered, "Reading the databases...", async token =>
    {
        IReadOnlyList<string> databases = await _client.DatabasesAsync(entered, token);
        if (Kind != entered.Kind)
        {
            return;
        }

        string text = _database.Text;
        _database.Items.Clear();
        _database.Items.AddRange([.. databases]);
        _database.Text = text.Length > 0 ? text : databases.FirstOrDefault() ?? "";
        Say(databases.Count == 1 ? "The server has 1 database you can open." : $"The server has {databases.Count} databases you can open.");
    });

    /// <summary>
    ///  Runs one request at a time; false when it failed (the reason is shown) or the dialog has closed. The controls
    ///  stay enabled meanwhile: disabling the focused one would move the focus to Cancel.
    /// </summary>
    private async Task<bool> RunAsync(DatabaseConnection entered, string message, Func<CancellationToken, Task> work)
    {
        if (_busy)
        {
            return false;
        }

        if (entered.Problem() is { } problem)
        {
            Say(problem, problem: true);
            return false;
        }

        _busy = _progress.Visible = true;
        Say(message);
        _client.Preparing = () => BeginInvoke(() => Say($"Downloading the {entered.Kind.Name} driver. This happens once and can take a minute..."));
        try
        {
            await work(_closing.Token);
            return !IsDisposed;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
        catch (DataSourceException ex)
        {
            Say(ex.Message, problem: true);
            return false;
        }
        finally
        {
            _client.Preparing = null;
            if (!IsDisposed)
            {
                _busy = _progress.Visible = false;
            }
        }
    }

    private void Say(string message, bool problem = false)
    {
        if (!IsDisposed)
        {
            _status.Text = message;
            _status.ForeColor = problem ? WizardColors.Problem(_dark) : SystemColors.ControlText;
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _closing.Cancel();
        }

        base.Dispose(disposing);
    }
}

internal static class WizardColors
{
    /// <summary>The blue of the designer's themes (their Accent), for what is drawn on a list.</summary>
    public static Color Accent(Color background) => background.GetBrightness() < 0.5f ? Color.FromArgb(0x4D, 0xAA, 0xFC) : Color.FromArgb(0x00, 0x5F, 0xB8);

    /// <summary>A red that can be read on a light and on a dark dialog.</summary>
    public static Color Problem(bool dark) => dark ? Color.FromArgb(0xF4, 0x87, 0x71) : Color.FromArgb(0xB0, 0x1E, 0x1E);
}
