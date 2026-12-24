// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Drawing;
using System.Windows.Forms;
using WinFormsNT.Designer.DataSources;

namespace WinFormsNT.Designer.Server.Documents;

/// <summary>
///  The data source wizard: a page at a time under a title, with Back, Next (Finish on the last page) and Cancel. It
///  changes nothing itself: the designer writes its <see cref="Result"/> once it has closed.
/// </summary>
internal sealed class DataSourceWizardDialog : Form
{
    private readonly Label _title;
    private readonly Label _subtitle;
    private readonly Panel _content;
    private readonly ProgressBar _progress;
    private readonly Label _status;
    private readonly Button _back;
    private readonly Button _next;
    private readonly Stack<WizardPage> _visited = new();
    private readonly CancellationTokenSource _closing = new();
    private readonly Font _titleFont;
    private CancellationTokenSource? _entered;
    private WizardPage? _page;
    private int _busy;

    public DataSourceWizardDialog(DataSourceWizardContext context)
    {
        Context = context;
        Text = "Data Source Configuration Wizard";
        FormBorderStyle = FormBorderStyle.Sizable;
        MinimizeBox = false;
        MaximizeBox = false;
        ShowIcon = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(720, 520);
        MinimumSize = Size;

        const AnchorStyles Wide = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
        _titleFont = new Font(Font.FontFamily, 14f);
        _title = new Label { Name = "title", Bounds = new Rectangle(12, 12, 696, 30), Anchor = Wide, Font = _titleFont };
        _subtitle = new Label { Name = "subtitle", Bounds = new Rectangle(12, 42, 696, 34), Anchor = Wide, ForeColor = SystemColors.GrayText };
        _content = new Panel { Name = "content", Bounds = new Rectangle(new Point(12, 84), WizardPage.PageSize), Anchor = Wide | AnchorStyles.Bottom };
        _progress = new ProgressBar { Name = "progress", Bounds = new Rectangle(12, 488, 110, 6), Anchor = AnchorStyles.Bottom | AnchorStyles.Left, Style = ProgressBarStyle.Marquee, MarqueeAnimationSpeed = 30, Visible = false };
        _status = new Label { Name = "status", Bounds = new Rectangle(130, 480, 312, 23), Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right, TextAlign = ContentAlignment.MiddleLeft, ForeColor = SystemColors.GrayText, AutoEllipsis = true };
        _back = new Button { Name = "back", Text = "< &Back", Bounds = new Rectangle(450, 478, 80, 28), Anchor = AnchorStyles.Bottom | AnchorStyles.Right };
        _next = new Button { Name = "next", Text = "&Next >", Bounds = new Rectangle(536, 478, 80, 28), Anchor = AnchorStyles.Bottom | AnchorStyles.Right };
        Button cancel = new() { Name = "cancel", Text = "Cancel", DialogResult = DialogResult.Cancel, Bounds = new Rectangle(628, 478, 80, 28), Anchor = AnchorStyles.Bottom | AnchorStyles.Right };
        Controls.AddRange([_title, _subtitle, _content, _progress, _status, _back, _next, cancel]);
        AcceptButton = _next;
        CancelButton = cancel;
        _back.Click += (_, _) => GoBack();
        _next.Click += (_, _) => GoNext();
        Show(new SourceKindPage(this));
    }

    public DataSourceWizardContext Context { get; }

    /// <summary>A <see cref="DataSourceChoice"/> or a <see cref="NewDataSource"/>, once finished.</summary>
    public object? Result { get; private set; }

    /// <summary>The page shown (tests).</summary>
    internal WizardPage Page => _page!;

    private void GoNext()
    {
        if (_page is not { IsComplete: true })
        {
            return;
        }

        if (!_page.IsLast)
        {
            WizardPage next = _page.Next!;
            _visited.Push(_page);
            Show(next);
            return;
        }

        Result = _page.Result;
        DialogResult = DialogResult.OK;
    }

    private void GoBack()
    {
        if (_visited.TryPop(out WizardPage? previous))
        {
            Show(previous);
        }
    }

    private void Show(WizardPage page)
    {
        _entered?.Cancel();
        _entered?.Dispose();
        _entered = CancellationTokenSource.CreateLinkedTokenSource(_closing.Token);
        _page = page;
        SuspendLayout();
        _content.Controls.Clear();
        page.Dock = DockStyle.Fill;
        _content.Controls.Add(page);
        _title.Text = page.Title;
        _subtitle.Text = page.Subtitle;
        ResumeLayout();
        UpdateButtons();
        page.SelectNextControl(null, forward: true, tabStopOnly: true, nested: true, wrap: false);
        _ = EnterAsync(page, _entered.Token);
    }

    private async Task EnterAsync(WizardPage page, CancellationToken cancellationToken)
    {
        try
        {
            await page.EnterAsync(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            // Another page is shown, or the wizard has closed.
        }

        if (!IsDisposed)
        {
            UpdateButtons();
        }
    }

    /// <summary>A page's state changed: the buttons follow it.</summary>
    public void UpdateButtons()
    {
        if (_page is null)
        {
            return; // the first page is being made
        }

        _back.Enabled = _visited.Count > 0;
        _next.Text = _page.IsLast ? "&Finish" : "&Next >";
        _next.Enabled = _page.IsComplete;
        AcceptButton = _page.Accept ?? _next;
    }

    /// <summary>The page has what it needs: Enter goes on.</summary>
    public void FocusNext() => _next.Focus();

    /// <summary>Shows that something runs until the returned object is disposed.</summary>
    public IDisposable Busy(string message)
    {
        _busy++;
        _status.Text = message;
        _progress.Visible = true;
        return new Ending(() =>
        {
            if (--_busy == 0 && !IsDisposed)
            {
                _progress.Visible = false;
                _status.Text = "";
            }
        });
    }

    /// <summary>Said over what runs now: a helper is downloaded the first time, which takes a while. Any thread.</summary>
    public void SayPreparing(string helper)
    {
        if (IsHandleCreated && !IsDisposed)
        {
            BeginInvoke(() =>
            {
                if (_busy > 0)
                {
                    _status.Text = $"Downloading {helper} (first time only)...";
                }
            });
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _closing.Cancel();
            _entered?.Dispose();
            // The pages not shown are in no parent.
            foreach (WizardPage page in _visited)
            {
                page.Dispose();
            }

            _titleFont.Dispose();
        }

        base.Dispose(disposing);
    }

    private sealed class Ending(Action end) : IDisposable
    {
        private Action? _end = end;

        public void Dispose() => Interlocked.Exchange(ref _end, null)?.Invoke();
    }
}
