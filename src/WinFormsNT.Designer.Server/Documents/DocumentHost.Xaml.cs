// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using WinFormsNT.Designer.Protocol.JsonRpc;
using WinFormsNT.Designer.Protocol.Messages;
using WinFormsNT.Designer.Server.Rpc;

namespace WinFormsNT.Designer.Server.Documents;

/// <summary>
///  Convert to XAML and Convert to Code: the design of a form moves from InitializeComponent to Form1.Designer.xaml, or
///  back. What XAML cannot say stays code after the Load call. The converted form is loaded before it is kept: when it
///  would not load as the same form, nothing changes and the command says where it differs. One undo step.
/// </summary>
public sealed partial class DocumentHost
{
    public const string ConvertToXamlCommand = "code.convertToXaml";

    public const string ConvertToCodeCommand = "code.convertToCode";

    private static readonly CommandInfo s_convertToXaml = new(ConvertToXamlCommand, "Convert to XAML", "code");

    private static readonly CommandInfo s_convertToCode = new(ConvertToCodeCommand, "Convert to Code", "code");

    private async ValueTask<bool> TryConvertAsync(DesignDocument document, string commandId, CancellationToken cancellationToken)
    {
        if (commandId is not (ConvertToXamlCommand or ConvertToCodeCommand))
        {
            return false;
        }

        await ConvertAsync(document, commandId == ConvertToXamlCommand, cancellationToken).ConfigureAwait(false);
        return true;
    }

    /// <summary>Converts a form's design; a form whose design is there already stays as it is.</summary>
    private async Task ConvertAsync(DesignDocument document, bool toXaml, CancellationToken cancellationToken)
    {
        DesignerFile file = document.File!;
        if (file.IsXaml == toXaml)
        {
            return;
        }

        if (file.Design is null || file.CodeFirst)
        {
            throw new RpcException(RpcErrorCodes.InvalidParams, "This form has no InitializeComponent the designer loaded.");
        }

        if (toXaml && _project?.Current?.Outputs is { } outputs && !HasLoader(Path.Combine(outputs.TargetDirectory, "System.Windows.Forms.dll")))
        {
            throw new RpcException(RpcErrorCodes.InvalidParams, "The project's WinForms NT version does not load forms from XAML: update its IceTeaGroup.WinForms-NT package first.");
        }

        await EditAsync(document.Id, f =>
        {
            DesignerFile.XamlConversion conversion = f.ConvertDesign(toXaml);
            if (conversion.Differences.Count > 0)
            {
                throw new RpcException(RpcErrorCodes.InvalidParams,
                    $"The form was left as it was: converted, it would not load as the same form. {string.Join(" ", conversion.Differences.Take(3))}");
            }

            return f.ApplyConversion(toXaml ? "Convert to XAML" : "Convert to Code", conversion);
        }, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>What tells whether the project's winforms-nt loads XAML (tests convert against a package that does not yet).</summary>
    internal static Func<string, bool> HasLoader { get; set; } = HasXamlLoader;

    /// <summary>Whether a build of winforms-nt has XamlLoader; true when there is none to ask.</summary>
    internal static bool HasXamlLoader(string assembly)
    {
        try
        {
            using FileStream stream = File.OpenRead(assembly);
            using PEReader reader = new(stream);
            MetadataReader metadata = reader.GetMetadataReader();
            return metadata.TypeDefinitions.Any(t => metadata.GetTypeDefinition(t) is var type && metadata.StringComparer.Equals(type.Name, "XamlLoader") && metadata.StringComparer.Equals(type.Namespace, "System.Windows.Forms"));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or BadImageFormatException)
        {
            return true;
        }
    }

    /// <summary>The convert commands: the one to where the design is not.</summary>
    private static IEnumerable<CommandState> ConvertStates(DesignerFile file)
    {
        bool enabled = file.Design is not null && !file.CodeFirst;
        return [new CommandState(ConvertToXamlCommand, enabled && !file.IsXaml), new CommandState(ConvertToCodeCommand, enabled && file.IsXaml)];
    }
}
