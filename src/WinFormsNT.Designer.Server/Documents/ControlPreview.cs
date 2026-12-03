// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Drawing;
using System.Reflection;
using System.Windows.Forms;
using WinFormsNT.Designer.ProjectSystem;
using WinFormsNT.Designer.Protocol.JsonRpc;
using WinFormsNT.Designer.Server.Rpc;

namespace WinFormsNT.Designer.Server.Documents;

/// <summary>
///  A form that shows one control of the user's project (<c>type:&lt;FullTypeName&gt;</c>): how Phase 3 renders custom
///  controls before documents come from source (Phase 4).
/// </summary>
public static class ControlPreview
{
    public const string Scheme = "type:";

    /// <summary>Creates the preview form for <paramref name="typeName"/> of <paramref name="context"/>. UI thread.</summary>
    /// <exception cref="RpcException">The type is missing, not a control, a form, or its constructor failed.</exception>
    public static Form Create(ProjectLoadContext context, string typeName)
    {
        Type type = context.ExportedTypes().FirstOrDefault(t => t.FullName == typeName)
            ?? throw new RpcException(RpcErrorCodes.NotFound, $"{context.Outputs.AssemblyName} has no public type {typeName}.");
        if (!typeof(Control).IsAssignableFrom(type) || type.IsAbstract)
        {
            throw new RpcException(RpcErrorCodes.InvalidParams, $"{typeName} is not a concrete control.");
        }

        if (typeof(Form).IsAssignableFrom(type))
        {
            // Designing a form must not run its constructor (InitializeComponent); that is Phase 4's loader.
            throw new RpcException(RpcErrorCodes.InvalidParams, $"{typeName} is a form: forms open from their .Designer.cs files (Phase 4).");
        }

        Control control;
        try
        {
            control = (Control)Activator.CreateInstance(type)!;
        }
        catch (TargetInvocationException ex) when (ex.InnerException is not null)
        {
            throw new RpcException(RpcErrorCodes.InternalError, $"The constructor of {typeName} failed: {ex.InnerException.GetType().Name}: {ex.InnerException.Message}");
        }
        catch (MissingMethodException)
        {
            throw new RpcException(RpcErrorCodes.InvalidParams, $"{typeName} has no public parameterless constructor.");
        }

        PreviewForm form = new($"Preview: {type.Name}");
        control.Location = new Point(16, 16);
        form.ClientSize = new Size(control.Width + 32, control.Height + 32);
        form.Controls.Add(control);
        return form;
    }

    private sealed class PreviewForm : Form
    {
        public PreviewForm(string text)
        {
            Text = text;
            StartPosition = FormStartPosition.Manual;
            Location = Point.Empty;
        }

        protected override bool ShowWithoutActivation => true;
    }
}
