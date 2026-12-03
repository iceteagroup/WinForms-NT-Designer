// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.ComponentModel;
using System.Drawing;
using System.Globalization;
using System.Windows.Forms;
using WinFormsNT.Designer.Protocol.JsonRpc;
using WinFormsNT.Designer.Protocol.Messages;
using WinFormsNT.Designer.Serialization;
using WinFormsNT.Designer.Server.Rpc;

namespace WinFormsNT.Designer.Server.Documents;

/// <summary>
///  The tab order (Phase 8.1), as Visual Studio's View > Tab Order: while it is shown, every control has a badge
///  with its tab index (the path of indexes through its containers, "1.0"), and each click gives the clicked control
///  the next index of its container, one transaction per click. Showing it again starts the count over.
/// </summary>
public sealed partial class DocumentHost
{
    public const string TabOrderCommand = "view.tabOrder";

    private static readonly CommandInfo s_tabOrder = new(TabOrderCommand, "Tab Order", "view");

    private void RegisterTabOrder(RpcSession session)
        => session.Handle<ComponentRef, object>(RpcMethods.TabOrderSet, SetTabOrderAsync);

    private async ValueTask<bool> TryTabOrderAsync(DesignDocument document, string commandId)
    {
        if (commandId != TabOrderCommand)
        {
            return false;
        }

        document.ShowTabOrder = !document.ShowTabOrder;
        document.TabOrderNext.Clear();
        await NotifySelectionAsync(document, document.File!).ConfigureAwait(false);
        return true;
    }

    private async ValueTask<object?> SetTabOrderAsync(ComponentRef? parameters, CancellationToken cancellationToken)
    {
        ComponentRef p = parameters!;
        (DesignDocument document, DesignerFile tabFile) = Editable(p.DocumentId);
        if (!document.ShowTabOrder)
        {
            throw new RpcException(RpcErrorCodes.InvalidParams, "The tab order is not shown.");
        }

        RefuseReadOnlyInherited(tabFile, [p.ComponentId]);
        return await EditAsync(p.DocumentId, file =>
        {
            string parent = _ui.InvokeAsync(() => file.Design!.Find(p.ComponentId) is Control { Parent: { } c } control && control != file.Design.Root
                ? DesignGeometry.Name(file.Design, DesignedParent(file.Design, control) ?? c) ?? ""
                : throw new RpcException(RpcErrorCodes.InvalidParams, $"{p.ComponentId} has no tab index here.")).GetAwaiter().GetResult();
            int next = document.TabOrderNext.GetValueOrDefault(parent);
            TextEdit? edit = PropertyChange(file, [p.ComponentId], "Tab Order", (_, component) =>
            {
                PropertyDescriptor tabIndex = TypeDescriptor.GetProperties(component)[nameof(Control.TabIndex)]!;
                tabIndex.SetValue(component, next);
                return (tabIndex.Name, next);
            });
            document.TabOrderNext[parent] = next + 1;
            return edit;
        }, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The badges of the tab order: one per designed control, at its top-left corner, labelled with its index path.</summary>
    private static IEnumerable<Glyph> TabOrderGlyphs(LoadedDesign design, Form host)
    {
        foreach (IComponent component in design.Container.Components)
        {
            if (component is not Control control || control == design.Root || DesignGeometry.Name(design, control) is not { } id || !control.Visible)
            {
                continue;
            }

            List<string> path = [];
            for (Control? c = control; c is not null && c != design.Root; c = DesignedParent(design, c))
            {
                if (DesignGeometry.Name(design, c) is not null)
                {
                    path.Insert(0, c.TabIndex.ToString(CultureInfo.InvariantCulture));
                }
            }

            string label = string.Join('.', path);
            Rectangle bounds = DesignGeometry.Bounds(control, host);
            yield return new Glyph($"{id}:tab", GlyphKind.TabOrder, new DesignRect(bounds.X, bounds.Y, Math.Max(18, 7 * label.Length + 6), 15), "pointer", id, false) { Label = label };
        }
    }
}
