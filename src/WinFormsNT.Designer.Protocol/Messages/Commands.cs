// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

namespace WinFormsNT.Designer.Protocol.Messages;

/// <summary>
///  A designer command: the server owns it, the client's
///  toolbar and shortcuts and each IDE's native commands invoke it by <see cref="Id"/>.
/// </summary>
/// <param name="Id">Stable id, e.g. <c>edit.undo</c>.</param>
/// <param name="Label">Text for menus and tooltips.</param>
/// <param name="Group">Menu group, e.g. <c>edit</c>, <c>layout</c>.</param>
public sealed record CommandInfo(string Id, string Label, string Group)
{
    /// <summary>The default shortcut in the client, e.g. <c>Ctrl+Z</c> (hosts may map their own).</summary>
    public string? Shortcut { get; init; }
}

public sealed record CommandListResult(IReadOnlyList<CommandInfo> Commands);

/// <summary>Whether a command can run now (for the current selection) and, for toggles, whether it is on.</summary>
public sealed record CommandState(string Id, bool Enabled, bool Checked = false);

public sealed record CommandStatusResult(IReadOnlyList<CommandState> States);

/// <summary><c>command/invoke</c>.</summary>
public sealed record CommandInvokeParams(int DocumentId, string CommandId);

/// <summary><c>commands/changed</c> (server notification): the states of every command of the document.</summary>
public sealed record CommandsChangedParams(int DocumentId, IReadOnlyList<CommandState> States);
