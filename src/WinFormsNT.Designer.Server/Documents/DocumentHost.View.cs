// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Windows.Forms;
using WinFormsNT.Designer.Protocol.JsonRpc;
using WinFormsNT.Designer.Protocol.Messages;
using WinFormsNT.Designer.Serialization;
using WinFormsNT.Designer.Server.Rpc;

namespace WinFormsNT.Designer.Server.Documents;

/// <summary>
///  View options of the toolbar: Visibility shows (the default) or hides the controls whose Visible is false
///  in the source (a design-time shadow: they are drawn anyway, as in Visual Studio); the form theme draws the designed
///  forms with one of winforms-nt's themes (<see cref="Application.SetTheme(string?)"/>). Neither changes the source.
/// </summary>
public sealed partial class DocumentHost
{
    public const string ShowHiddenCommand = "view.showHidden";

    /// <summary>The prefix of the form theme commands: <c>view.theme:windows11-dark</c>; <c>view.theme:system</c> is the default.</summary>
    public const string ThemeCommandPrefix = "view.theme:";

    private const string DefaultTheme = "system";

    private static readonly CommandInfo s_showHidden = new(ShowHiddenCommand, "Visibility", "view");

    /// <summary>The theme the designed forms are drawn with; winforms-nt has one per process, so it is shared by every document.</summary>
    private static string s_formTheme = DefaultTheme;

    private static IReadOnlyList<CommandInfo> ThemeCommands
        => [new(ThemeCommandPrefix + DefaultTheme, "Default", "theme"), .. Application.BuiltInThemes.Select(t => new CommandInfo(ThemeCommandPrefix + t, t, "theme"))];

    private IEnumerable<CommandState> ViewStates(DesignDocument document)
        => [new(ShowHiddenCommand, true, document.ShowHidden), .. ThemeCommands.Select(c => new CommandState(c.Id, true, c.Id == ThemeCommandPrefix + s_formTheme))];

    private async ValueTask<bool> TryViewAsync(DesignDocument document, string commandId)
    {
        if (commandId == ShowHiddenCommand)
        {
            document.ShowHidden = !document.ShowHidden;
            await _ui.InvokeAsync(() => ApplyVisibility(document)).ConfigureAwait(false);
            await NotifySelectionAsync(document, document.File!).ConfigureAwait(false);
            await NotifyCommandsAsync(document).ConfigureAwait(false);
            return true;
        }

        if (!commandId.StartsWith(ThemeCommandPrefix, StringComparison.Ordinal))
        {
            return false;
        }

        string theme = commandId[ThemeCommandPrefix.Length..];
        if (theme != DefaultTheme && !Application.BuiltInThemes.Contains(theme, StringComparer.Ordinal))
        {
            throw new RpcException(RpcErrorCodes.NotFound, $"No theme {theme}.");
        }

        // Every window is laid out and repainted by winforms-nt; the streams send the new frames.
        await _ui.InvokeAsync(() => Application.SetTheme(theme)).ConfigureAwait(false);
        s_formTheme = theme;
        DesignDocument[] documents;
        lock (_open)
        {
            documents = [.. _open.Values.Select(e => e.Document).Where(d => d.File is not null)];
        }

        foreach (DesignDocument open in documents)
        {
            await NotifySelectionAsync(open, open.File!).ConfigureAwait(false);
            await NotifyCommandsAsync(open).ConfigureAwait(false);
        }

        return true;
    }

    /// <summary>
    ///  Shows or hides the controls whose Visible is false in the source, as the document's Visibility says. After each
    ///  load (a reload makes new controls, all shown). UI thread.
    /// </summary>
    private static void ApplyVisibility(DesignDocument document)
    {
        if (document.File?.Design is not { } design)
        {
            return;
        }

        foreach (((string component, string property), object? value) in design.Shadowed)
        {
            if (property == nameof(Control.Visible) && value is false && design.Find(component) is Control control && control != design.Root)
            {
                control.Visible = document.ShowHidden;
            }
        }
    }

    private Task NotifyCommandsAsync(DesignDocument document)
        => _session.NotifyAsync(RpcMethods.CommandsChanged, new CommandsChangedParams(document.Id, CommandStates(document, document.File!)), CancellationToken.None);
}
