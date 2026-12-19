// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Runtime.CompilerServices;
using System.Windows.Forms;
using WinFormsNT.Designer.Protocol.JsonRpc;
using WinFormsNT.Designer.Protocol.Messages;
using WinFormsNT.Designer.Serialization;
using WinFormsNT.Designer.Server.Rpc;

namespace WinFormsNT.Designer.Server.Documents;

/// <summary>
///  The document outline's eye and padlock (<c>component/setDesignFlags</c>), as the WPF and MAUI designers have them.
///  The eye hides a control on the design surface only, kept in the form's .resx beside Locked (<c>button1.Hidden</c>):
///  the control's <c>Visible</c>, the code and the form at run time are not changed. A hidden control is not drawn, not
///  hit and has no glyphs, and its children go with it. The padlock is the design-time <c>Locked</c> (Lock Controls).
/// </summary>
public sealed partial class DocumentHost
{
    private const string HiddenProperty = "Hidden";

    /// <summary>The controls hidden on the surface by the eye: their live Visible is false for that alone, not for the code.</summary>
    private static readonly ConditionalWeakTable<Control, object> s_hiddenOnSurface = [];

    /// <summary>The .resx metadata name of a control's hidden state.</summary>
    private static string HiddenKey(string id) => id + "." + HiddenProperty;

    /// <summary>Whether the control is hidden on the design surface (the outline's eye).</summary>
    private static bool IsHidden(DesignerFile file, string id) => ResxMetadata.GetBoolean(file.ResxText, HiddenKey(id)) == true;

    /// <summary>Whether the live control is hidden by the eye (its Visible says nothing of the code then). UI thread.</summary>
    internal static bool IsHiddenOnSurface(object component) => component is Control control && s_hiddenOnSurface.TryGetValue(control, out _);

    /// <summary>Hides the controls the .resx marks hidden, after a load. UI thread.</summary>
    private static void HideOnSurface(DesignerFile file, LoadedDesign design)
    {
        if (file.ResxText is null)
        {
            return;
        }

        foreach (object component in design.Container.Components)
        {
            if (component is Control control && control != design.Root && DesignGeometry.Name(design, control) is { } id && IsHidden(file, id))
            {
                control.Visible = false;
                s_hiddenOnSurface.AddOrUpdate(control, HiddenProperty);
            }
        }
    }

    private async ValueTask<object?> SetDesignFlagsAsync(ComponentSetDesignFlagsParams? parameters, CancellationToken cancellationToken)
    {
        ComponentSetDesignFlagsParams p = parameters!;
        (_, DesignerFile file) = Editable(p.DocumentId);
        if (p.ComponentIds.Count == 0 || (p.IsHidden is null && p.IsLocked is null))
        {
            return null;
        }

        // Controls other than the root, and none a private field of the base class.
        await _ui.InvokeAsync(() =>
        {
            LoadedDesign design = file.Design!;
            foreach (string id in p.ComponentIds)
            {
                if (design.Find(id) is not Control control || control == design.Root)
                {
                    throw new RpcException(RpcErrorCodes.InvalidParams, $"{id} is not a control of the form that can be hidden or locked.");
                }
            }
        }).ConfigureAwait(false);
        RefuseReadOnlyInherited(file, p.ComponentIds);

        string description = p.IsHidden is { } h ? (h ? "Hide" : "Show") : p.IsLocked == true ? "Lock" : "Unlock";
        return await EditAsync(p.DocumentId, f => f.Apply(description, _ => { }, resxChange: text => p.ComponentIds.Aggregate(text, (t, id) =>
        {
            if (p.IsHidden is { } hidden)
            {
                t = ResxMetadata.SetBoolean(t, HiddenKey(id), hidden ? true : null);
            }

            if (p.IsLocked is { } locked)
            {
                t = ResxMetadata.SetBoolean(t, LockKey(f, id), locked ? true : null);
            }

            return t;
        })), cancellationToken).ConfigureAwait(false);
    }
}
