// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace WinFormsNT.Designer.Server.Documents;

/// <summary>The first page: where the data comes from.</summary>
internal sealed class SourceKindPage : WizardPage
{
    private readonly ListBox _kinds;
    private readonly Font _nameFont;
    private readonly Dictionary<int, WizardPage> _next = [];

    /// <summary>A kind of source: what it is, and the page that asks for the rest.</summary>
    private sealed record Kind(string Name, string Description, Action<Graphics, Pen, Rectangle> Icon, Func<DataSourceWizardDialog, WizardPage> Create, bool WritesCode)
    {
        /// <summary>What a screen reader says of the item.</summary>
        public override string ToString() => $"{Name}. {Description}";
    }

    private static readonly Kind[] s_kinds =
    [
        new("Project classes", "Bind to a class your project already has, or one from a library it references.", DrawClass, w => new ProjectClassPage(w), WritesCode: false),
        new("Database with Entity Framework Core", "Generate a class per table and a context that loads and saves them. Recommended for new code.", DrawDatabase, w => new ConnectionPage(w, DatabaseSource.EntityFramework), WritesCode: true),
        new("Database with a typed DataSet", "Generate a DataSet with a typed table and a table adapter per table, as Visual Studio does for .NET Framework.", DrawTable, w => new ConnectionPage(w, DatabaseSource.TypedDataSet), WritesCode: true),
        new("REST service", "Generate a client and its classes from an OpenAPI (Swagger) description, or from a list the service returns.", DrawService, w => new ServicePage(w), WritesCode: true),
    ];

    public SourceKindPage(DataSourceWizardDialog wizard)
        : base(wizard, "Where does the data come from?", $"The new data source will be bound to {wizard.Context.ComponentName}.")
    {
        _nameFont = new Font(wizard.Font, FontStyle.Bold);
        _kinds = new ListBox
        {
            Name = "kinds",
            Dock = DockStyle.Fill,
            DrawMode = DrawMode.OwnerDrawFixed,
            ItemHeight = 72,
            IntegralHeight = false,
        };
        _kinds.Items.AddRange(s_kinds);
        _kinds.DrawItem += (_, e) => DrawKind(e);
        _kinds.SelectedIndexChanged += (_, _) => Wizard.UpdateButtons();
        _kinds.DoubleClick += (_, _) => (Wizard.AcceptButton as Button)?.PerformClick();
        _kinds.SelectedIndex = 0;
        Controls.Add(_kinds);
    }

    public override bool IsComplete => _kinds.SelectedItem is Kind kind && Allowed(kind);

    /// <summary>The page of the chosen kind, kept so that Back and Next again find what was entered.</summary>
    public override WizardPage? Next
    {
        get
        {
            int index = _kinds.SelectedIndex;
            if (index < 0)
            {
                return null;
            }

            if (!_next.TryGetValue(index, out WizardPage? page) || page.IsDisposed)
            {
                _next[index] = page = s_kinds[index].Create(Wizard);
            }

            return page;
        }
    }

    private bool Allowed(Kind kind) => !kind.WritesCode || !Wizard.Context.Project.IsVisualBasic;

    private void DrawKind(DrawItemEventArgs e)
    {
        if (e.Index < 0)
        {
            return;
        }

        Kind kind = s_kinds[e.Index];
        bool allowed = Allowed(kind);
        bool selected = e.State.HasFlag(DrawItemState.Selected);
        e.DrawBackground();
        Color name = allowed ? e.ForeColor : SystemColors.GrayText;
        Rectangle icon = new(e.Bounds.X + 18, e.Bounds.Y + (e.Bounds.Height - 32) / 2, 32, 32);
        SmoothingMode smoothing = e.Graphics.SmoothingMode;
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using (Pen pen = new(selected ? e.ForeColor : allowed ? WizardColors.Accent(_kinds.BackColor) : SystemColors.GrayText, 1.6f))
        {
            kind.Icon(e.Graphics, pen, icon);
        }

        e.Graphics.SmoothingMode = smoothing;
        Rectangle text = new(e.Bounds.X + 68, e.Bounds.Y + 14, e.Bounds.Width - 80, 20);
        TextRenderer.DrawText(e.Graphics, kind.Name, _nameFont, text, name, TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        text.Offset(0, 22);
        TextRenderer.DrawText(e.Graphics, allowed ? kind.Description : "Available for C# projects.", Font, text, selected ? e.ForeColor : SystemColors.GrayText, TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        e.DrawFocusRectangle();
    }

    private static void DrawClass(Graphics g, Pen pen, Rectangle r)
    {
        g.DrawRectangle(pen, r.X + 3, r.Y + 2, 26, 28);
        g.DrawLine(pen, r.X + 3, r.Y + 10, r.X + 29, r.Y + 10);
        g.DrawLine(pen, r.X + 8, r.Y + 16, r.X + 24, r.Y + 16);
        g.DrawLine(pen, r.X + 8, r.Y + 22, r.X + 20, r.Y + 22);
    }

    private static void DrawService(Graphics g, Pen pen, Rectangle r)
    {
        g.DrawEllipse(pen, r.X + 2, r.Y + 2, 28, 28);
        g.DrawEllipse(pen, r.X + 10, r.Y + 2, 12, 28);
        g.DrawLine(pen, r.X + 2, r.Y + 16, r.X + 30, r.Y + 16);
        g.DrawLine(pen, r.X + 5, r.Y + 9, r.X + 27, r.Y + 9);
        g.DrawLine(pen, r.X + 5, r.Y + 23, r.X + 27, r.Y + 23);
    }

    private static void DrawTable(Graphics g, Pen pen, Rectangle r)
    {
        g.DrawRectangle(pen, r.X + 2, r.Y + 4, 28, 24);
        g.DrawLine(pen, r.X + 2, r.Y + 11, r.X + 30, r.Y + 11);
        g.DrawLine(pen, r.X + 2, r.Y + 19, r.X + 30, r.Y + 19);
        g.DrawLine(pen, r.X + 12, r.Y + 4, r.X + 12, r.Y + 28);
        g.DrawLine(pen, r.X + 21, r.Y + 11, r.X + 21, r.Y + 28);
    }

    private static void DrawDatabase(Graphics g, Pen pen, Rectangle r)
    {
        g.DrawEllipse(pen, r.X + 4, r.Y + 1, 24, 8);
        g.DrawLine(pen, r.X + 4, r.Y + 5, r.X + 4, r.Y + 26);
        g.DrawLine(pen, r.X + 28, r.Y + 5, r.X + 28, r.Y + 26);
        g.DrawArc(pen, r.X + 4, r.Y + 8, 24, 8, 0, 180);
        g.DrawArc(pen, r.X + 4, r.Y + 15, 24, 8, 0, 180);
        g.DrawArc(pen, r.X + 4, r.Y + 22, 24, 8, 0, 180);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _nameFont.Dispose();
            foreach (WizardPage page in _next.Values)
            {
                page.Dispose();
            }
        }

        base.Dispose(disposing);
    }
}
