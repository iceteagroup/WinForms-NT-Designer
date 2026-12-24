// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Drawing;
using System.Windows.Forms;
using WinFormsNT.Designer.DataSources;

namespace WinFormsNT.Designer.Server.Documents;

/// <summary>A REST service: its address and sign-in, then what it offers, read from its description or an answer.</summary>
internal sealed class ServicePage : WizardPage
{
    private static readonly (ServiceSignIn SignIn, string Text)[] s_signIns = [(ServiceSignIn.None, "No sign-in"), (ServiceSignIn.BearerToken, "Bearer token"), (ServiceSignIn.ApiKey, "Key in a header")];

    private readonly TextBox _address;
    private readonly Button _read;
    private readonly ComboBox _signIn;
    private readonly Label _headerCaption;
    private readonly TextBox _header;
    private readonly Label _secretCaption;
    private readonly TextBox _secret;
    private readonly ListView _operations;
    private readonly TextBox _baseUrl;
    private readonly Label _message;
    private CancellationTokenSource? _reading;
    private ServiceAddress? _entered;
    private ServiceDescription? _service;
    private FinishPage? _finish;

    public ServicePage(DataSourceWizardDialog wizard)
        : base(wizard, "Connect to the service", "Enter the address of its OpenAPI (Swagger) description, or of a list it returns: then the classes are made from the answer.")
    {
        _address = new TextBox { Name = "address", Bounds = new Rectangle(0, 22, PageSize.Width - 180, 23), Anchor = Wide, PlaceholderText = "https://" };
        Button browse = new() { Name = "browse", Text = "B&rowse...", Bounds = new Rectangle(PageSize.Width - 172, 20, 82, 27), Anchor = AnchorStyles.Top | AnchorStyles.Right };
        _read = new Button { Name = "read", Text = "Rea&d", Bounds = new Rectangle(PageSize.Width - 84, 20, 84, 27), Anchor = AnchorStyles.Top | AnchorStyles.Right };
        _signIn = new ComboBox { Name = "signIn", Bounds = new Rectangle(0, 76, 160, 23), DropDownStyle = ComboBoxStyle.DropDownList };
        _signIn.Items.AddRange([.. s_signIns.Select(s => s.Text)]);
        _headerCaption = Caption("&Header:", 172, 54, 160);
        _header = new TextBox { Name = "header", Bounds = new Rectangle(172, 76, 160, 23), Text = "X-Api-Key" };
        _secretCaption = Caption("&Token:", 344, 54, 200);
        _secret = new TextBox { Name = "secret", Bounds = new Rectangle(344, 76, PageSize.Width - 344, 23), Anchor = Wide, UseSystemPasswordChar = true };
        _operations = new ListView { Name = "operations", Bounds = new Rectangle(0, 134, PageSize.Width, PageSize.Height - 214), Anchor = Fill, View = View.Details, FullRowSelect = true, HideSelection = false, MultiSelect = false, HeaderStyle = ColumnHeaderStyle.Nonclickable };
        _operations.Columns.Add("Address", 230);
        _operations.Columns.Add("Gives", 150);
        _operations.Columns.Add("Description", 290);
        _baseUrl = new TextBox { Name = "baseUrl", Bounds = new Rectangle(130, PageSize.Height - 50, PageSize.Width - 130, 23), Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right };
        Label baseCaption = Caption("&Service address:", 0, PageSize.Height - 49, 128);
        baseCaption.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;
        _message = new Label { Name = "message", Bounds = new Rectangle(0, PageSize.Height - 22, PageSize.Width, 20), Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right, AutoEllipsis = true };
        Controls.AddRange([
            Caption("&Address or file:", 0, 0, 300), _address, browse, _read, Caption("S&ign in with:", 0, 54, 160), _signIn, _headerCaption, _header, _secretCaption, _secret,
            Caption($"&Show in {wizard.Context.ComponentName}:", 0, 112, PageSize.Width), _operations, baseCaption, _baseUrl, _message]);

        browse.Click += (_, _) => Browse();
        _read.Click += async (_, _) => await ReadAsync();
        foreach (TextBox box in (TextBox[])[_address, _header, _secret])
        {
            box.TextChanged += (_, _) => Forget();
        }

        _signIn.SelectedIndexChanged += (_, _) => ShowSignIn();
        _signIn.SelectedIndex = 0;
        _operations.SelectedIndexChanged += (_, _) => Wizard.UpdateButtons();
        _operations.DoubleClick += (_, _) => (Wizard.AcceptButton as Button)?.PerformClick();
        _baseUrl.TextChanged += (_, _) => Wizard.UpdateButtons();
        ShowEmpty();
    }

    private ServiceAddress Entered => new()
    {
        Location = _address.Text.Trim(),
        SignIn = s_signIns[_signIn.SelectedIndex].SignIn,
        Header = _header.Text.Trim(),
        Secret = _secret.Text.Trim(),
    };

    private ServiceOperation? Selected => _operations.SelectedItems.Count > 0 ? _operations.SelectedItems[0].Tag as ServiceOperation : null;

    /// <summary>Enter reads, until there is something to go on with.</summary>
    public override Button? Accept => _service is null ? _read : null;

    public override bool IsComplete => _service is not null && Selected is not null && ServiceAddress.WebUrl(_baseUrl.Text) is not null;

    /// <summary>The last page, for what is chosen now.</summary>
    public override WizardPage? Next
        => _service is null ? null : _finish is null || _finish.IsDisposed ? _finish = new FinishPage(Wizard, _service.SuggestedName, PlanAsync) : _finish;

    private Task<DataSourcePlan> PlanAsync(SourceOptions options, CancellationToken cancellationToken)
        => Wizard.Context.Services.PlanAsync(Wizard.Context.Project, _service!, _entered!, _baseUrl.Text.Trim(), Selected!, options, cancellationToken);

    private void ShowSignIn()
    {
        ServiceSignIn signIn = s_signIns[_signIn.SelectedIndex].SignIn;
        _headerCaption.Visible = _header.Visible = signIn == ServiceSignIn.ApiKey;
        _secretCaption.Visible = _secret.Visible = signIn != ServiceSignIn.None;
        int left = signIn == ServiceSignIn.ApiKey ? 344 : 172;
        _secretCaption.Left = left;
        _secret.SetBounds(left, _secret.Top, Width - left, _secret.Height);
        _secretCaption.Text = signIn == ServiceSignIn.ApiKey ? "&Key:" : "&Token:";
        Forget();
    }

    private void ShowEmpty() => Say("Read shows the lists and objects the service gives.");

    /// <summary>What was read is of another address or sign-in.</summary>
    private void Forget()
    {
        _reading?.Cancel();
        if (_service is null)
        {
            return;
        }

        _service = null;
        _finish?.Dispose();
        _finish = null;
        _operations.Items.Clear();
        _baseUrl.Text = "";
        ShowEmpty();
        Wizard.UpdateButtons();
    }

    private void Browse()
    {
        using OpenFileDialog dialog = new()
        {
            Title = "OpenAPI Description",
            Filter = "Descriptions (*.json;*.yaml;*.yml)|*.json;*.yaml;*.yml|All files (*.*)|*.*",
            InitialDirectory = Wizard.Context.Project.Directory,
        };
        if (dialog.ShowDialog(Wizard) == DialogResult.OK)
        {
            _address.Text = dialog.FileName;
            _ = ReadAsync();
        }
    }

    private async Task ReadAsync()
    {
        ServiceAddress address = Entered;
        if (address.Problem() is { } problem)
        {
            Say(problem, problem: true);
            return;
        }

        Forget();
        CancellationTokenSource reading = _reading = new CancellationTokenSource();
        RestSource services = Wizard.Context.Services;
        using IDisposable busy = Wizard.Busy("Reading the service...");
        services.Preparing = () => Wizard.SayPreparing("the OpenAPI reader");
        Say("");
        try
        {
            ServiceDescription service = await services.ReadAsync(address, reading.Token);
            if (reading.IsCancellationRequested || IsDisposed)
            {
                return;
            }

            _entered = address;
            _service = service;
            ShowService(service);
        }
        catch (OperationCanceledException)
        {
            // Something else was typed, or the wizard has closed.
        }
        catch (DataSourceException ex)
        {
            if (!IsDisposed && !reading.IsCancellationRequested)
            {
                Say(ex.Message, problem: true);
            }
        }
        finally
        {
            services.Preparing = null;
        }
    }

    private void ShowService(ServiceDescription service)
    {
        _operations.BeginUpdate();
        foreach (ServiceOperation operation in service.Operations)
        {
            _operations.Items.Add(new ListViewItem([operation.Path, operation.IsList ? $"{operation.Item} list" : operation.Item, operation.Summary?.ReplaceLineEndings(" ") ?? ""]) { Tag = operation });
        }

        _operations.EndUpdate();
        _baseUrl.Text = service.BaseUrl;
        if (service.Operations.Count == 0)
        {
            Say("The service gives nothing a form can show without arguments.", problem: true);
        }
        else
        {
            // customersGrid shows the customers.
            int likely = NameMatch.Best(Wizard.Context.ComponentName, [.. service.Operations.Select(o => o.Item)]);
            _operations.Items[likely].Selected = true;
            _operations.EnsureVisible(likely);
            Say(service.BaseUrl.Length == 0 ? "The description does not say where the service is: enter its address."
                : service.FromSample ? "The classes are made from this answer. A description, where the service has one, says more."
                : service.WithArguments > 0 ? $"{service.WithArguments} more need arguments: the client has them, for your own code to call."
                : "");
        }

        Wizard.UpdateButtons();
        if (IsComplete)
        {
            Wizard.FocusNext();
        }
        else if (service.Operations.Count > 0)
        {
            _baseUrl.Focus();
        }
    }

    private void Say(string message, bool problem = false)
    {
        _message.Text = message;
        _message.ForeColor = problem ? WizardColors.Problem(Wizard.Context.Dark) : SystemColors.GrayText;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _reading?.Cancel();
            _finish?.Dispose();
        }

        base.Dispose(disposing);
    }
}

/// <summary>Which of some names a component is most likely for, by its own: customersGrid and customerComboBox for Customer.</summary>
internal static class NameMatch
{
    /// <summary>The index of the longest name the component's starts with (all but its last letter, for plurals); 0 when none does.</summary>
    public static int Best(string component, IReadOnlyList<string> names)
        => names.Select((name, i) => (Named: component.StartsWith(name[..Math.Max(1, name.Length - 1)], StringComparison.OrdinalIgnoreCase), name.Length, Index: i))
            .Where(x => x.Named).OrderByDescending(x => x.Length).Select(x => x.Index).FirstOrDefault();
}
