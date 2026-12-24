// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Drawing;
using System.Windows.Forms;
using WinFormsNT.Designer.DataSources;

namespace WinFormsNT.Designer.Server.Documents;

/// <summary>
///  The last page of a source with generated code: its name and folder, what to bind, and every file it writes with its
///  text. The files are generated again a moment after a name changes; Finish waits for them.
/// </summary>
internal sealed class FinishPage : WizardPage
{
    private readonly SourcePlanner _planner;
    private readonly TextBox _name;
    private readonly TextBox _folder;
    private readonly ComboBox _source;
    private readonly CheckBox _load;
    private readonly ListView _files;
    private readonly TextBox _preview;
    private readonly Label _message;
    private readonly System.Windows.Forms.Timer _changed;
    private readonly Font _codeFont;
    private CancellationTokenSource? _planning;
    private CancellationToken _entered;
    private DataSourcePlan? _plan;

    public FinishPage(DataSourceWizardDialog wizard, string name, SourcePlanner planner)
        : base(wizard, "Finish", "These files are added or changed. Nothing is written until you press Finish.")
    {
        _planner = planner;
        _name = new TextBox { Name = "name", Bounds = new Rectangle(0, 22, 200, 23), Text = name };
        _folder = new TextBox { Name = "folder", Bounds = new Rectangle(212, 22, 200, 23), Text = "Data" };
        _source = new ComboBox { Name = "source", Bounds = new Rectangle(424, 22, PageSize.Width - 424, 23), Anchor = Wide, DropDownStyle = ComboBoxStyle.DropDownList };
        _load = new CheckBox
        {
            Name = "load", Text = "&Load the data when the form opens", Bounds = new Rectangle(424, 52, PageSize.Width - 424, 22), Anchor = Wide,
            Checked = wizard.Context.CanLoad, Enabled = wizard.Context.CanLoad,
        };
        _files = new ListView { Name = "files", Bounds = new Rectangle(0, 82, 260, PageSize.Height - 110), Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left, View = View.Details, FullRowSelect = true, HideSelection = false, MultiSelect = false, HeaderStyle = ColumnHeaderStyle.Nonclickable };
        _files.Columns.Add("File", 178);
        _files.Columns.Add("Change", 60);
        _codeFont = new Font(FontFamily.GenericMonospace, 8.25f);
        _preview = new TextBox { Name = "preview", Bounds = new Rectangle(268, 82, PageSize.Width - 268, PageSize.Height - 110), Anchor = Fill, Multiline = true, ReadOnly = true, WordWrap = false, ScrollBars = ScrollBars.Both, Font = _codeFont };
        _message = new Label { Name = "message", Bounds = new Rectangle(0, PageSize.Height - 22, PageSize.Width, 20), Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right, AutoEllipsis = true };
        Controls.AddRange([
            Caption("&Name:", 0, 0, 200), _name, Caption("Fol&der in the project:", 212, 0, 200), _folder,
            Caption($"&Bind {wizard.Context.ComponentName} to:", 424, 0, PageSize.Width - 424), _source, _load, _files, _preview, _message]);
        _changed = new System.Windows.Forms.Timer { Interval = 400 };
        _changed.Tick += async (_, _) => await PlanAsync();
        _name.TextChanged += (_, _) => Changed();
        _folder.TextChanged += (_, _) => Changed();
        _files.SelectedIndexChanged += (_, _) => ShowFile();
    }

    public override bool IsLast => true;

    public override bool IsComplete => _plan is { Sources.Count: > 0 } && _source.SelectedItem is not null;

    public override object? Result => new NewDataSource(_plan!, _plan!.Sources[_source.SelectedIndex], _load.Checked);

    public override async Task EnterAsync(CancellationToken cancellationToken)
    {
        // What the pages before chose may be others than the last time.
        _entered = cancellationToken;
        _plan = null;
        await PlanAsync();
    }

    private SourceOptions Options => new(_name.Text.Trim(), _folder.Text.Trim().Trim('/', '\\'));

    private void Changed()
    {
        _planning?.Cancel();
        _plan = null;
        _changed.Stop();
        _changed.Start();
        Wizard.UpdateButtons();
    }

    private async Task PlanAsync()
    {
        _changed.Stop();
        _planning?.Cancel();
        CancellationTokenSource planning = _planning = CancellationTokenSource.CreateLinkedTokenSource(_entered);
        SourceOptions options = Options;
        if (options.Problem() is { } problem)
        {
            Say(problem, problem: true);
            return;
        }

        using IDisposable busy = Wizard.Busy("Generating the classes...");
        try
        {
            DataSourcePlan plan = await _planner(options, planning.Token);
            if (planning.IsCancellationRequested || IsDisposed)
            {
                return;
            }

            _plan = plan;
            ShowPlan();
        }
        catch (OperationCanceledException)
        {
            // The names changed again, or the page was left.
        }
        catch (Exception ex) when (ex is DataSourceException or IOException or UnauthorizedAccessException)
        {
            Say(ex.Message, problem: true);
        }
    }

    private void ShowPlan()
    {
        object? selected = _source.SelectedItem;
        _source.Items.Clear();
        _source.Items.AddRange([.. _plan!.Sources.Select(s => s.Name)]);
        if (_source.Items.Count > 0)
        {
            _source.SelectedItem = selected;
            if (_source.SelectedIndex < 0)
            {
                // customersGrid and customerComboBox are most likely for Customer.
                string component = Wizard.Context.ComponentName;
                _source.SelectedIndex = _plan.Sources.Select((x, i) => (Named: component.StartsWith(x.Name[..Math.Max(1, x.Name.Length - 1)], StringComparison.OrdinalIgnoreCase), x.Name.Length, Index: i))
                    .Where(x => x.Named).OrderByDescending(x => x.Length).Select(x => x.Index).FirstOrDefault();
            }
        }

        string? file = _files.SelectedItems.Count > 0 ? _files.SelectedItems[0].Text : null;
        _files.BeginUpdate();
        _files.Items.Clear();
        string directory = Wizard.Context.Project.Directory;
        foreach (PlannedFile planned in _plan.Files.Where(f => f.IsChanged))
        {
            _files.Items.Add(new ListViewItem([Path.GetRelativePath(directory, planned.Path), planned.IsNew ? "Add" : "Edit"]) { Tag = planned });
        }

        if (_plan.Copy is { } copy)
        {
            _files.Items.Add(new ListViewItem([Path.GetRelativePath(directory, copy.To), "Copy"]));
        }

        _files.EndUpdate();
        if (_files.Items.Count > 0)
        {
            (_files.Items.Cast<ListViewItem>().FirstOrDefault(i => i.Text == file) ?? _files.Items[0]).Selected = true;
        }

        Say(_plan.Sources.Count == 0 ? "None of the chosen tables becomes a class of its own: they only link others."
            : _plan.Warnings.Count > 0 ? (_plan.Warnings.Count > 1 ? $"{_plan.Warnings.Count} notes on the database. " : "") + string.Join(" ", _plan.Warnings)
            : _plan.Secret is not null ? "The password goes to your .NET user secrets, not into these files."
            : "", problem: _plan.Sources.Count == 0 || _plan.Warnings.Count > 0);
        Wizard.UpdateButtons();
    }

    private void ShowFile()
        => _preview.Text = _files.SelectedItems.Count == 0 ? ""
            : _files.SelectedItems[0].Tag is PlannedFile file ? file.After.ReplaceLineEndings("\r\n")
            : $"A copy of {_plan!.Copy!.Value.From}";

    private void Say(string message, bool problem = false)
    {
        _message.Text = message;
        _message.ForeColor = problem ? WizardColors.Problem(Wizard.Context.Dark) : SystemColors.GrayText;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _planning?.Cancel();
            _changed.Dispose();
            _codeFont.Dispose();
        }

        base.Dispose(disposing);
    }
}
