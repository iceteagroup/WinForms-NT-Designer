// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.ComponentModel;
using System.Drawing;
using System.Windows.Forms;
using WinFormsNT.Designer.Protocol.JsonRpc;
using WinFormsNT.Designer.Protocol.Messages;
using WinFormsNT.Designer.Serialization;
using WinFormsNT.Designer.Server.Rpc;

namespace WinFormsNT.Designer.Server.Documents;

/// <summary>
///  The document outline (Phase 7.2): <c>outline/get</c> gives the root's control tree (by <c>Controls</c> order, the
///  front first) and the component tray; <c>component/move</c> and the outline commands (move up and down, promote,
///  demote) reorder and reparent controls as one transaction each, keeping them where they are on screen.
/// </summary>
public sealed partial class DocumentHost
{
    public const string MoveUpCommand = "outline.moveUp";
    public const string MoveDownCommand = "outline.moveDown";
    public const string PromoteCommand = "outline.promote";
    public const string DemoteCommand = "outline.demote";

    private static readonly IReadOnlyList<CommandInfo> s_outlineCommands =
    [
        new(MoveUpCommand, "Move Up", "outline"),
        new(MoveDownCommand, "Move Down", "outline"),
        new(PromoteCommand, "Promote", "outline"),
        new(DemoteCommand, "Demote", "outline"),
    ];

    private void RegisterOutline(RpcSession session)
    {
        session.Handle<DocumentRef, OutlineResult>(RpcMethods.OutlineGet, OutlineAsync);
        session.Handle<ComponentMoveParams, object>(RpcMethods.ComponentMove, MoveAsync);
        session.Handle<ComponentSetDesignFlagsParams, object>(RpcMethods.ComponentSetDesignFlags, SetDesignFlagsAsync);
    }

    private async ValueTask<OutlineResult?> OutlineAsync(DocumentRef? parameters, CancellationToken cancellationToken)
    {
        (_, DesignerFile file) = Editable(parameters!.DocumentId);
        return await _ui.InvokeAsync(() =>
        {
            LoadedDesign design = file.Design!;
            OutlineNode root = design.Root is Control control
                ? Node(file, design, control, design.Code.ClassName)
                : new OutlineNode(design.Code.ClassName, design.RootType.FullName ?? design.RootType.Name, []);
            OutlineNode[] tray = [.. design.Container.Components.Cast<IComponent>()
                // Items of another component (ColumnHeader, ToolStripItem, DataGridViewColumn) are [DesignTimeVisible(false)]:
                // not in the tray, as in Visual Studio.
                // As Visual Studio's tray: the strips too (they are also on the surface), not a base's private
                // components (the derived form cannot reach them).
                .Where(c => (DesignGeometry.InTray(c) || c is ToolStrip) && c != design.Root && DesignGeometry.Name(design, c) is not null
                    && !(DesignGeometry.InTray(c) && DesignGeometry.IsReadOnlyInherited(design, c))
                    && TypeDescriptor.GetAttributes(c)[typeof(DesignTimeVisibleAttribute)] is not DesignTimeVisibleAttribute { Visible: false })
                .Select(c => new OutlineNode(DesignGeometry.Name(design, c)!, c.GetType().FullName ?? c.GetType().Name, []) { Inheritance = DesignGeometry.InheritanceMark(design, c) })];
            HashSet<string> shown = [.. tray.Select(t => t.Id)];
            void Shown(OutlineNode node)
            {
                shown.Add(node.Id);
                foreach (OutlineNode child in node.Children)
                {
                    Shown(child);
                }
            }

            Shown(root);
            OutlineNode[] others = [.. design.Container.Components.Cast<IComponent>()
                .Where(c => c != design.Root && DesignGeometry.Name(design, c) is { } name && !shown.Contains(name) && !DesignGeometry.IsReadOnlyInherited(design, c))
                .Select(c => new OutlineNode(DesignGeometry.Name(design, c)!, c.GetType().FullName ?? c.GetType().Name, []) { Inheritance = DesignGeometry.InheritanceMark(design, c) })];
            return new OutlineResult(root, tray) { Others = others.Length == 0 ? null : others };
        }).ConfigureAwait(false);
    }

    /// <summary>A control and its designed children, front first (controls inside undesigned parts, such as a split container's panels, are shown under the designed control).</summary>
    private static OutlineNode Node(DesignerFile file, LoadedDesign design, Control control, string id)
    {
        List<OutlineNode> children = [];
        void Collect(Control parent)
        {
            foreach (Control child in parent.Controls)
            {
                if (DesignGeometry.Name(design, child) is { } name)
                {
                    // The control a strip item hosts (a progress bar's, a text box's) answers to the item's name: the
                    // item is listed with the strip's items, not its control as well.
                    if (design.Find(name) is not ToolStripItem)
                    {
                        children.Add(Node(file, design, child, name));
                    }
                }
                else
                {
                    Collect(child);
                }
            }
        }

        Collect(control);
        // A strip's items, and their drop-down items, under it, as Visual Studio's outline lists them.
        if (control is ToolStrip strip)
        {
            children.AddRange(ItemNodes(design, strip.Items));
        }

        // The eye and the padlock: for a control other than the root that the form can change.
        bool flags = control != design.Root && !DesignGeometry.IsReadOnlyInherited(design, control);
        return new OutlineNode(id, control.GetType().FullName ?? control.GetType().Name, children)
        {
            AcceptsChildren = control == design.Root || DesignGeometry.IsContainer(design, control),
            Inheritance = DesignGeometry.InheritanceMark(design, control),
            IsHidden = flags ? IsHidden(file, id) : null,
            IsLocked = flags ? IsLocked(file, id) : null,
        };
    }

    /// <summary>The designed items of a strip or a drop-down, in their order, with their own drop-down items.</summary>
    private static IEnumerable<OutlineNode> ItemNodes(LoadedDesign design, ToolStripItemCollection items)
    {
        foreach (ToolStripItem item in items)
        {
            if (DesignGeometry.Name(design, item) is not { } name)
            {
                continue;
            }

            IReadOnlyList<OutlineNode> children = item is ToolStripDropDownItem { HasDropDownItems: true } dropDown
                ? [.. ItemNodes(design, dropDown.DropDownItems)]
                : [];
            yield return new OutlineNode(name, item.GetType().FullName ?? item.GetType().Name, children) { Inheritance = DesignGeometry.InheritanceMark(design, item) };
        }
    }

    private async ValueTask<object?> MoveAsync(ComponentMoveParams? parameters, CancellationToken cancellationToken)
    {
        ComponentMoveParams p = parameters!;
        (DesignDocument document, _) = Editable(p.DocumentId);
        return await EditAsync(p.DocumentId, f => MoveChange(f, document, p.ComponentIds, p.ParentId, p.Index, "Move"), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    ///  Moves controls into <paramref name="parentId"/> at <paramref name="index"/> of its <c>Controls</c> (counted
    ///  without the moved controls; 0 is the front), in order, keeping their place on screen when it is inside the new
    ///  parent (else the nearest place that fits). One transaction.
    /// </summary>
    private TextEdit? MoveChange(DesignerFile file, DesignDocument document, IReadOnlyList<string> ids, string parentId, int index, string description)
    {
        if (ids.Count == 0)
        {
            throw new RpcException(RpcErrorCodes.InvalidParams, "No component to move.");
        }

        RefuseInherited(file, ids, "moved in the outline");
        RefuseReadOnlyInherited(file, [parentId]);

        List<(string Id, Point? Location)> moves = _ui.InvokeAsync(() =>
        {
            LoadedDesign design = file.Design!;
            Form host = document.Form;
            Control parent = design.Find(parentId) as Control ?? throw new RpcException(RpcErrorCodes.InvalidParams, $"{parentId} is not a control.");
            if (parent != design.Root && !DesignGeometry.IsContainer(design, parent))
            {
                throw new RpcException(RpcErrorCodes.InvalidParams, $"{parentId} does not accept children.");
            }

            List<(string, Point?)> list = [];
            foreach (string id in ids)
            {
                Control control = design.Find(id) as Control ?? throw new RpcException(RpcErrorCodes.InvalidParams, $"{id} is not a control.");
                if (control == design.Root || DesignGeometry.IsPart(design, control))
                {
                    throw new RpcException(RpcErrorCodes.InvalidParams, $"{id} cannot be moved.");
                }

                for (Control? c = parent; c is not null; c = c.Parent)
                {
                    if (c == control)
                    {
                        throw new RpcException(RpcErrorCodes.InvalidParams, $"{id} cannot be moved into itself.");
                    }
                }

                // Where it is on screen, in the new parent's client area (layout panels place their children).
                Point? location = null;
                if (control.Parent != parent && parent is not (TableLayoutPanel or FlowLayoutPanel))
                {
                    // Where it is on screen when that is inside the new parent's client area; otherwise as near as fits.
                    Rectangle bounds = DesignGeometry.Bounds(control, host);
                    Rectangle client = DesignSnapLines.ClientBounds(parent, host);
                    location = new Point(
                        Math.Clamp(bounds.X - client.X, 0, Math.Max(0, client.Width - bounds.Width)),
                        Math.Clamp(bounds.Y - client.Y, 0, Math.Max(0, client.Height - bounds.Height)));
                }

                list.Add((id, location));
            }

            return list;
        }).GetAwaiter().GetResult();

        string? newParent = parentId == file.Editor.Code.ClassName ? null : parentId;
        return file.Apply(description, editor =>
        {
            for (int i = 0; i < moves.Count; i++)
            {
                editor.SetParent(moves[i].Id, newParent, index + i);
                if (moves[i].Location is { } location)
                {
                    editor.SetProperty(moves[i].Id, "Location", CodeValueWriter.Write(location));
                }
            }
        });
    }

    private static IEnumerable<CommandState> OutlineStates(int selected) => s_outlineCommands.Select(c => new CommandState(c.Id, selected == 1));

    /// <summary>Runs an outline command on the one selected control; false when it is not one.</summary>
    private async ValueTask<bool> TryOutlineAsync(DesignDocument document, string commandId, CancellationToken cancellationToken)
    {
        if (!s_outlineCommands.Any(c => c.Id == commandId))
        {
            return false;
        }

        DesignerFile file = document.File!;
        string root = file.Editor.Code.ClassName;
        if (document.Selection.Where(s => s != root).ToList() is not [string id])
        {
            return true;
        }

        // Where the command puts the control: a parent and an index (counted without the control), or nowhere.
        (string Parent, int Index)? target = await _ui.InvokeAsync<(string, int)?>(() =>
        {
            LoadedDesign design = file.Design!;
            if (design.Find(id) is not Control { Parent: { } parent } control || DesignGeometry.IsPart(design, control) || DesignedParent(design, control) is not { } designed || designed != parent)
            {
                return null;
            }

            List<Control> siblings = [.. parent.Controls.Cast<Control>().Where(c => DesignGeometry.Name(design, c) is not null)];
            int at = siblings.IndexOf(control);
            string parentName = DesignGeometry.Name(design, designed)!;
            switch (commandId)
            {
                case MoveUpCommand:
                    return at > 0 ? (parentName, at - 1) : null;
                case MoveDownCommand:
                    return at < siblings.Count - 1 ? (parentName, at + 1) : null;
                case PromoteCommand:
                    // Out of its container, just before the container in the container's parent.
                    // Out of a part (a split container's panel): out of the part's control.
                    if (DesignGeometry.IsPart(design, designed))
                    {
                        designed = designed.Parent!;
                    }

                    if (designed == design.Root || DesignedParent(design, designed) is not { } outer)
                    {
                        return null;
                    }

                    List<Control> outerChildren = [.. designed.Parent!.Controls.Cast<Control>().Where(c => DesignGeometry.Name(design, c) is not null)];
                    return (DesignGeometry.Name(design, outer)!, Math.Max(0, outerChildren.IndexOf(designed)));
                default:
                    // Demote: into the sibling container above it (or below it), at the front.
                    Control? container = (at > 0 ? siblings[at - 1] : null) is { } above && DesignGeometry.IsContainer(design, above) ? above
                        : (at < siblings.Count - 1 ? siblings[at + 1] : null) is { } below && DesignGeometry.IsContainer(design, below) ? below
                        : null;
                    return container is null ? null : (DesignGeometry.Name(design, container)!, 0);
            }
        }).ConfigureAwait(false);

        if (target is { } t)
        {
            string label = s_outlineCommands.First(c => c.Id == commandId).Label;
            await EditAsync(document.Id, f => MoveChange(f, document, [id], t.Parent, t.Index, label), cancellationToken).ConfigureAwait(false);
        }

        return true;
    }

    /// <summary>The nearest designed control around <paramref name="control"/> (the root included), or null.</summary>
    private static Control? DesignedParent(LoadedDesign design, Control control)
    {
        for (Control? c = control.Parent; c is not null; c = c.Parent)
        {
            if (c == design.Root || DesignGeometry.Name(design, c) is not null)
            {
                return c;
            }
        }

        return null;
    }
}
