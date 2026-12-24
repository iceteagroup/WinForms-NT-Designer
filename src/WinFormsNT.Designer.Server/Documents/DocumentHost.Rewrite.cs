// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using WinFormsNT.Designer.Protocol.JsonRpc;
using WinFormsNT.Designer.Protocol.Messages;
using WinFormsNT.Designer.Serialization;
using WinFormsNT.Designer.Server.Rpc;

namespace WinFormsNT.Designer.Server.Documents;

/// <summary>
///  Rewrite in Modern C#: InitializeComponent's statements written again, in place, in today's C# (target-typed
///  <c>new()</c>, method group event handlers, collection expressions, as the project's language version allows), and
///  with its second command also without <c>this.</c> and with short type names. Comments, the order of the lines and
///  the lines the designer does not understand stay. The new code is loaded before it is kept: when it would not load
///  as the same form, nothing changes and the command says where it differs. One undo step.
/// </summary>
public sealed partial class DocumentHost
{
    public const string RewriteModernCommand = "code.rewriteModern";

    public const string RewriteModernShortCommand = "code.rewriteModernShort";

    private static readonly CommandInfo s_rewriteModern = new(RewriteModernCommand, "Rewrite in Modern C#", "code");

    private static readonly CommandInfo s_rewriteModernShort = new(RewriteModernShortCommand, "Rewrite in Modern C# without this. and Namespaces", "code");

    private const string RewriteDescription = "Rewrite in Modern C#";

    private async ValueTask<bool> TryRewriteAsync(DesignDocument document, string commandId, CancellationToken cancellationToken)
    {
        if (commandId is not (RewriteModernCommand or RewriteModernShortCommand))
        {
            return false;
        }

        DesignerFile file = document.File!;
        if (file.IsVisualBasic)
        {
            throw new RpcException(RpcErrorCodes.InvalidParams, "Rewrite in Modern C# rewrites C# designer files; this form is Visual Basic.");
        }

        if (file.IsXaml)
        {
            throw new RpcException(RpcErrorCodes.InvalidParams, "Rewrite in Modern C# rewrites designer code; the design of this form is in XAML.");
        }

        if (file.Design is null)
        {
            throw new RpcException(RpcErrorCodes.InvalidParams, "This form has no InitializeComponent the designer loaded.");
        }

        bool shortNames = commandId == RewriteModernShortCommand;
        DesignerCodeStyle style = DesignerCodeStyle.Modern(_project?.Current?.Outputs.LangVersion);
        string textBefore = file.Editor.Text;
        (string rewritten, IReadOnlyList<string> differences) = await _ui.InvokeAsync(() => file.RewriteDifferences(style, shortNames)).ConfigureAwait(false);
        if (differences.Count > 0)
        {
            throw new RpcException(RpcErrorCodes.InvalidParams,
                $"The form's code was left as it was: rewritten, it would not load as the same form. {string.Join(" ", differences.Take(3))}");
        }

        if (rewritten == textBefore)
        {
            return true;
        }

        await EditAsync(document.Id, f =>
        {
            // The code was checked as it was then: a change in between (another view's edit) is not rewritten unchecked.
            if (f.Editor.Text != textBefore)
            {
                throw new RpcException(RpcErrorCodes.InvalidParams, "The form changed while its rewritten code was checked. Run the command again.");
            }

            return f.Apply(RewriteDescription, e => DesignerFile.Rewrite(e, style, shortNames, f.ProjectImports));
        }, cancellationToken).ConfigureAwait(false);
        return true;
    }

    /// <summary>The rewrite commands: for a C# form the designer loaded.</summary>
    private static IEnumerable<CommandState> RewriteStates(DesignerFile file)
    {
        bool enabled = !file.IsVisualBasic && !file.IsXaml && file.Design is not null;
        return [new CommandState(RewriteModernCommand, enabled), new CommandState(RewriteModernShortCommand, enabled)];
    }
}
