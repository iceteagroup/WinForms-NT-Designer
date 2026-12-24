// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Drawing;
using System.Windows.Forms;
using WinFormsNT.Designer.DataSources;

namespace WinFormsNT.Designer.Server.Documents;

/// <summary>Makes the files of a source, with the names the last page asks for.</summary>
internal delegate Task<DataSourcePlan> SourcePlanner(SourceOptions options, CancellationToken cancellationToken);

/// <summary>A kind of source made of a database's tables.</summary>
internal sealed record DatabaseSource(string TablesNote, Func<DataSourceWizardContext, DatabaseConnection, IReadOnlyList<DatabaseTable>, SourcePlanner> Planner)
{
    public static DatabaseSource EntityFramework { get; } = new("Each table or view becomes a class. Relations between the chosen tables become properties.",
        (context, connection, tables) => (options, token) => EntityFrameworkSource.PlanAsync(context.Client, context.Project, connection, tables, options, token));

    public static DatabaseSource TypedDataSet { get; } = new("Each table or view becomes a table of the DataSet, with an adapter that loads and saves it.",
        (context, connection, tables) => (options, token) => TypedDataSetSource.PlanAsync(context.Client, context.Project, connection, tables, options, token));
}

/// <summary>
///  A page of the data source wizard, laid out in <see cref="PageSize"/> and resized with the dialog. Its work runs
///  asynchronously on the UI thread's context, so the dialog stays alive, and ends with the wizard's token.
/// </summary>
internal abstract class WizardPage : Panel
{
    public static readonly Size PageSize = new(696, 372);

    protected const AnchorStyles Wide = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
    protected const AnchorStyles Fill = Wide | AnchorStyles.Bottom;

    protected WizardPage(DataSourceWizardDialog wizard, string title, string subtitle)
    {
        Wizard = wizard;
        Title = title;
        Subtitle = subtitle;
        Size = PageSize;
    }

    protected DataSourceWizardDialog Wizard { get; }

    public string Title { get; }

    public string Subtitle { get; }

    /// <summary>Whether Next (or Finish) can be pressed.</summary>
    public abstract bool IsComplete { get; }

    /// <summary>What Enter presses here instead of Next, while the page needs something done first.</summary>
    public virtual Button? Accept => null;

    /// <summary>Whether the wizard finishes here: the button is Finish.</summary>
    public virtual bool IsLast => false;

    /// <summary>The page after this one, made when it is asked for; null on the last one.</summary>
    public virtual WizardPage? Next => null;

    /// <summary>What the wizard returns when it finishes on this page.</summary>
    public virtual object? Result => null;

    /// <summary>The page is shown, again also after Back.</summary>
    public virtual Task EnterAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    protected static Label Caption(string text, int x, int y, int width) => new() { Text = text, Bounds = new Rectangle(x, y, width, 20), TextAlign = ContentAlignment.MiddleLeft };
}
