// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Collections;
using System.Drawing;
using System.Windows.Forms;
using System.Windows.Forms.Design;
using WinFormsNT.Designer.Protocol.Messages;
using WinFormsNT.Designer.Serialization;

namespace WinFormsNT.Designer.Server.Documents;

/// <summary>
///  The design's <see cref="IUIService"/>, written for this project:
///  what a designer's callback (a smart-tag method, an input adorner's callback or menu item) uses to tell the user
///  something or to ask the host for an editor that is the host's. A callback runs inside a recorded change, on the
///  UI thread, with the client waiting for its answer, so nothing is shown inside a call: what is asked for is kept,
///  and the host acts on it when the callback's change has ended (<see cref="TakeRequest"/>,
///  <see cref="TakeMessages"/>).
///  <list type="bullet">
///   <item><see cref="ShowComponentEditor"/>: answered for the row or column styles of a designed table layout panel
///    (the Column and Row Styles dialog) and for the items of a designed strip or menu item (the Items editor);
///    false for anything else.</item>
///   <item><see cref="ShowMessage(string)"/>, <see cref="ShowError(string)"/> and their overloads without a choice:
///    reported as problems of the document (<see cref="Code"/>; a message as information, an error as a warning).</item>
///   <item><see cref="Styles"/>: <c>DialogFont</c> and <c>HighlightColor</c>, as existing dialogs read
///    them.</item>
///   <item><see cref="ShowDialog"/>, <see cref="GetDialogOwnerWindow"/> and a message with a choice are refused
///    (<see cref="NotSupportedException"/>): see each.</item>
///  </list>
///  Property editors do not get this service (the descriptor context answers null for it): an editor runs in its own
///  loop with a streamed surface, shows its dialogs itself, and behaves as it did before the design had the service.
///  UI thread.
/// </summary>
internal sealed class DesignUi(LoadedDesign design) : IUIService
{
    /// <summary>The code of the problems a designer's messages are reported as (WFD6001 is a failed designer).</summary>
    public const string Code = "WFD6002";

    private readonly List<Diagnostic> _messages = [];
    private (string Component, string Property)? _requested;

    /// <summary>The font and the highlight color dialogs take from the service, as winforms-nt gives them.</summary>
    public IDictionary Styles { get; } = new Hashtable { ["DialogFont"] = Control.DefaultFont, ["HighlightColor"] = SystemColors.Highlight };

    public bool CanShowComponentEditor(object component) => EditorOf(component) is not null;

    /// <summary>Asks for the editor of <paramref name="component"/>; true when the host will show one.</summary>
    public bool ShowComponentEditor(object component, IWin32Window parent)
    {
        if (EditorOf(component) is not { } editor)
        {
            return false;
        }

        _requested = editor;
        return true;
    }

    /// <summary>The editor asked for since the last call (the component's name and its property), or null; forgotten once taken.</summary>
    public (string Component, string Property)? TakeRequest()
    {
        (string, string)? requested = _requested;
        _requested = null;
        return requested;
    }

    /// <summary>What was said since the last call, in order; forgotten once taken.</summary>
    public IReadOnlyList<Diagnostic> TakeMessages()
    {
        Diagnostic[] messages = [.. _messages];
        _messages.Clear();
        return messages;
    }

    /// <summary>
    ///  The property whose editor stands for an object: the styles of a designed table's rows or columns, and the
    ///  items of a designed strip or of a designed item's menu.
    /// </summary>
    private (string Component, string Property)? EditorOf(object? component)
    {
        if (component is ToolStripItemCollection items)
        {
            // A designed strip first: the items of a context menu strip an item has as its menu are that strip's.
            System.ComponentModel.IComponent[] components = [.. design.Container.Components.Cast<System.ComponentModel.IComponent>()];
            if (components.FirstOrDefault(c => c is ToolStrip strip && ReferenceEquals(strip.Items, items)) is { } designed && DesignGeometry.Name(design, designed) is { } stripName)
            {
                return (stripName, nameof(ToolStrip.Items));
            }

            return components.FirstOrDefault(c => c is ToolStripDropDownItem { HasDropDown: true } opener && ReferenceEquals(opener.DropDownItems, items)) is { } item && DesignGeometry.Name(design, item) is { } itemName
                ? (itemName, nameof(ToolStripDropDownItem.DropDownItems))
                : null;
        }

        if (component is not TableLayoutStyleCollection)
        {
            return null;
        }

        foreach (TableLayoutPanel table in design.Container.Components.OfType<TableLayoutPanel>())
        {
            bool rows = ReferenceEquals(table.RowStyles, component);
            if ((rows || ReferenceEquals(table.ColumnStyles, component)) && DesignGeometry.Name(design, table) is { } name)
            {
                return (name, rows ? nameof(TableLayoutPanel.RowStyles) : nameof(TableLayoutPanel.ColumnStyles));
            }
        }

        return null;
    }

    /// <summary>Nothing to do: the command states and the glyphs are sent again after every change.</summary>
    public void SetUIDirty()
    {
    }

    /// <summary>False: the designer has no tool windows of its own to show by id.</summary>
    public bool ShowToolWindow(Guid toolWindow) => false;

    public void ShowError(string? message) => Say(DiagnosticSeverity.Warning, message);

    public void ShowError(Exception? ex) => Say(DiagnosticSeverity.Warning, ex?.GetBaseException().Message);

    public void ShowError(Exception? ex, string? message)
        => Say(DiagnosticSeverity.Warning, string.IsNullOrEmpty(message) ? ex?.GetBaseException().Message : ex is null ? message : $"{message} ({ex.GetBaseException().Message})");

    public void ShowMessage(string? message) => Say(DiagnosticSeverity.Info, message);

    public void ShowMessage(string? message, string? caption) => Say(DiagnosticSeverity.Info, string.IsNullOrEmpty(caption) ? message : $"{caption}: {message}");

    /// <summary>
    ///  A message with only OK is reported as the others are. One with a choice (Yes or No, OK or Cancel) is refused:
    ///  the user cannot be asked from inside a callback, and an answer made up here could delete what the user would
    ///  have kept. TODO(wave-B).
    /// </summary>
    public DialogResult ShowMessage(string? message, string? caption, MessageBoxButtons buttons)
    {
        if (buttons != MessageBoxButtons.OK)
        {
            throw Unsupported(nameof(ShowMessage) + " with a choice", "the user cannot be asked from inside a designer's callback");
        }

        ShowMessage(message, caption);
        return DialogResult.OK;
    }

    /// <summary>
    ///  Refused: a dialog would run its own loop inside the callback's recorded change, on the UI thread, in a window
    ///  that no client shows (a dialog reaches the user only as a streamed surface the client was told of), and the
    ///  callback's request, with every other one behind it, would wait for a dialog nobody can see or close.
    /// TODO(wave-B).
    /// </summary>
    public DialogResult ShowDialog(Form form) => throw Unsupported(nameof(ShowDialog), "a dialog shown from inside a designer's callback would reach no user");

    /// <summary>Refused for <see cref="ShowDialog"/>'s reason: there is no window of the designer a dialog could be shown over.</summary>
    public IWin32Window GetDialogOwnerWindow() => throw Unsupported(nameof(GetDialogOwnerWindow), "the design surface is not a window a dialog can be shown over");

    private void Say(DiagnosticSeverity severity, string? text)
    {
        if (!string.IsNullOrWhiteSpace(text))
        {
            _messages.Add(new Diagnostic(severity, Code, text));
        }
    }

    private static NotSupportedException Unsupported(string member, string reason)
        => new($"IUIService.{member} is not supported by this designer: {reason}. ShowMessage, ShowError and, for a table layout panel's RowStyles or ColumnStyles, ShowComponentEditor are.");
}
