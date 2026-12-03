// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.ComponentModel;
using System.Drawing;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Forms;
using Microsoft.Extensions.Logging;
using WinFormsNT.Design;
using WinFormsNT.Design.Designers;
using WinFormsNT.Designer.Protocol.JsonRpc;
using WinFormsNT.Designer.Protocol.Messages;
using WinFormsNT.Designer.Serialization;
using WinFormsNT.Designer.Server.Rpc;

namespace WinFormsNT.Designer.Server.Documents;

/// <summary>An input adorner as it was sent to the client: its instance, the control whose designer declared it, and that designer.</summary>
internal sealed record PublishedAdorner(InputAdorner Adorner, Control Owner, ControlDesigner Designer);

/// <summary>
///  Input adorners: the regions a designer declares over its control that
///  take the pointer. They are collected with the glyphs and sent in <c>glyphs/update</c>; the client runs the gesture
///  and sends one request when it ends (<c>adorner/drag</c>, <c>adorner/click</c>, <c>adorner/text</c>,
///  <c>adorner/menu</c>, <c>adorner/menuInvoke</c>). The designer's callback then runs inside one recorded change
///  (<see cref="DesignerChange"/>), so an interaction is one undo step; a callback that records nothing writes nothing.
///  A request names an adorner by the id it was sent with; one that is no longer among the last ones sent is refused
///  as stale, and the adorners are sent again.
/// </summary>
public sealed partial class DocumentHost
{
    private void RegisterAdorners(RpcSession session)
    {
        // A drop that rounds or clamps to no distance at all runs nothing.
        session.Handle<AdornerDragParams, object>(RpcMethods.AdornerDrag, (p, c) => RunAdornerAsync(p!.DocumentId, p.AdornerId, "Adorner drag",
            (_, published) => published.Adorner is not DragAdorner drag ? throw new RpcException(RpcErrorCodes.InvalidParams, $"The adorner {p.AdornerId} is not dragged.")
                : Clamp(drag, p.Delta) is { IsEmpty: false } delta ? () => drag.Dropped(delta)
                : () => { }, c));
        session.Handle<AdornerRef, object>(RpcMethods.AdornerClick, (p, c) => RunAdornerAsync(p!.DocumentId, p.AdornerId, "Adorner click",
            (_, published) => published.Adorner is ClickAdorner click ? click.Clicked : throw new RpcException(RpcErrorCodes.InvalidParams, $"The adorner {p.AdornerId} is not clicked."), c));
        session.Handle<AdornerTextParams, AdornerTextResult>(RpcMethods.AdornerText, AdornerTextAsync);
        session.Handle<AdornerRef, AdornerMenuResult>(RpcMethods.AdornerMenu, AdornerMenuAsync);

        // An item id that is not of this menu (the menu changed since the client got it) is stale: null.
        session.Handle<AdornerMenuInvokeParams, object>(RpcMethods.AdornerMenuInvoke, (p, c) => RunAdornerAsync(p!.DocumentId, p.AdornerId, "Adorner menu",
            (_, published) => MenuItem(published.Adorner.Menu, p.ItemId) switch
            {
                null => null,
                { IsSeparator: false, Enabled: true, Invoked: { } invoked } => invoked,
                _ => throw new RpcException(RpcErrorCodes.InvalidParams, $"The item {p.ItemId} of the adorner {p.AdornerId}'s menu cannot be run."),
            }, c));
    }

    /// <summary>The id an adorner is sent with: the id of the component whose designer declares it, a colon, the designer's own id for it.</summary>
    internal static string AdornerId(string componentId, string id) => componentId + ":" + id;

    /// <summary>
    ///  The id, as sent to the client, of the text adorner a text entry asks to open next (<see cref="TextEntry.EditNext"/>),
    ///  or null: the designer's plain id, prefixed with the component whose designer declares it, which is
    ///  <see cref="TextEntry.EditNextComponent"/> when set and <paramref name="declaring"/> (the component of the
    ///  designer that declared the adorner being answered) otherwise.
    /// </summary>
    internal static string? EditNextId(LoadedDesign design, IComponent declaring, TextEntry entry)
        => entry.EditNext is not { } next ? null
            : DesignGeometry.Name(design, entry.EditNextComponent ?? declaring) is { } owner ? AdornerId(owner, next)
            : throw new InvalidOperationException("The component named for the next text entry is not part of the design.");

    /// <summary>
    ///  Asks every visible designed control's designer for its input adorners, keeps on the document those the rules
    ///  allow and returns them as the client gets them. The rules: the scope against the selection; none while the tab
    ///  order is shown; none declared by or standing for a locked control or an inherited component,
    ///  but those a built-in designer says the derived form can write all the same (<see cref="IInheritedAdorners"/>:
    ///  a strip's "Type Here" on an inherited strip, the form's own items on it; a locked control offers none);
    ///  none that lies wholly outside what the control's containers show (scrolled out of view); none that is always
    ///  offered over a place where something else covers its control (<see cref="IsCovered"/>). One control's failure
    ///  (a built-in designer that throws) leaves the others' adorners. UI thread.
    /// </summary>
    private List<InputAdornerInfo> PublishInputAdorners(DesignerFile file, DesignDocument document)
    {
        LoadedDesign design = file.Design!;
        document.InputAdorners.Clear();
        document.InputAdornersDesign = design;
        List<InputAdornerInfo> infos = [];
        // None while the tab order is shown, and none on a read-only document (an input adorner edits).
        if (document.ShowTabOrder || document.ReadOnlyReason is not null)
        {
            return infos;
        }

        IComponent[] selected = [.. document.Selection.Select(design.Find).OfType<IComponent>()];

        // Whether a component takes no adorner: asked for those in scope only and once each. The lock is read from
        // the form's .resx, and only a control has one (a column, a strip's item: never looked up).
        Dictionary<string, bool> refused = new(StringComparer.Ordinal), locked = new(StringComparer.Ordinal);
        bool Refused(string id, IComponent component) => refused.TryGetValue(id, out bool known) ? known
            : refused[id] = InheritanceOf(file, id) != InheritanceLevel.NotInherited || Locked(id, component);
        bool Locked(string id, IComponent component) => locked.TryGetValue(id, out bool known) ? known
            : locked[id] = component is Control && IsLocked(file, id);

        foreach (Control control in design.Container.Components.OfType<Control>().ToArray())
        {
            if (!control.Visible || DesignGeometry.Name(design, control) is not { } id)
            {
                continue;
            }

            int first = infos.Count;
            try
            {
                IReadOnlyList<InputAdorner> adorners = ComponentDesigners.InputAdorners(design, control);
                if (adorners.Count == 0)
                {
                    continue;
                }

                ControlDesigner designer = ComponentDesigners.OfControl(design, control);
                Rectangle bounds = DesignGeometry.Bounds(control, document.Form);
                Rectangle? view = ViewOf(control, design.Root as Control, document.Form);
                foreach (InputAdorner adorner in adorners)
                {
                    // The component the adorner stands for: scope and the rules follow it.
                    IComponent target = adorner.Component ?? control;
                    string targetId = DesignGeometry.Name(design, target)!;
                    Rectangle rect = new(bounds.X + adorner.Bounds.X, bounds.Y + adorner.Bounds.Y, adorner.Bounds.Width, adorner.Bounds.Height);
                    // An adorner the designer says the derived form can write is kept from the inherited rule, not from the lock.
                    bool inheritedOk = designer is IInheritedAdorners rules && rules.OfferedWhenInherited(adorner);
                    if (!InScope(adorner.Scope, target, selected) || !IsInView(rect, view)
                        || (inheritedOk ? Locked(id, control) || Locked(targetId, target) : Refused(id, control) || Refused(targetId, target))
                        || (adorner.Scope == AdornerScope.Always && IsCovered(design, document.Form, control, bounds, rect)))
                    {
                        continue;
                    }

                    string adornerId = AdornerId(id, adorner.Id);
                    document.InputAdorners[adornerId] = new PublishedAdorner(adorner, control, designer);
                    infos.Add(Describe(adornerId, targetId, adorner, rect));
                }
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                // A vendor's designer does not get here (its failure replaced it, and the built-in one answered).
                _logger.LogWarning(ex, "The input adorners of {Component} could not be published (document {DocumentId}).", id, document.Id);
                foreach (InputAdornerInfo info in infos.Skip(first))
                {
                    document.InputAdorners.Remove(info.Id);
                }

                infos.RemoveRange(first, infos.Count - first);
            }
        }

        return infos;
    }

    /// <summary>
    ///  What a control's containers show of the surface where it is: the client areas of its ancestors below the root,
    ///  intersected (a scrolled panel shows only part of its content). Null when the control sits on the root, which
    ///  clips nothing here: adorners may lie beside the form.
    /// </summary>
    internal static Rectangle? ViewOf(Control control, Control? root, Form host)
    {
        Rectangle? view = null;
        for (Control? parent = control.Parent; parent is not null && parent != root && parent != host; parent = parent.Parent)
        {
            Rectangle client = DesignSnapLines.ClientBounds(parent, host);
            view = view is { } seen ? Rectangle.Intersect(seen, client) : client;
        }

        return view;
    }

    /// <summary>
    ///  Whether an adorner that is always offered lies over its control where the control does not show: its centre
    ///  is inside the control's bounds, and what the surface has there is neither the control nor something in it (a
    ///  sibling in front, or the part of a scrolled container that hides it). Such an adorner would take presses meant
    ///  for what covers it. One whose centre lies beside its control (a button next to it) is not judged here.
    /// </summary>
    internal static bool IsCovered(LoadedDesign design, Form host, Control control, Rectangle bounds, Rectangle rect)
    {
        // An open drop-down lies over everything: an adorner any part of which is under one would take its presses.
        if (DesignGeometry.OpenDropDowns(design, host).Exists(d => DesignGeometry.DropDownBounds(d, host).IntersectsWith(new Rectangle(rect.X, rect.Y, Math.Max(1, rect.Width), Math.Max(1, rect.Height)))))
        {
            return true;
        }

        Point centre = new(rect.X + rect.Width / 2, rect.Y + rect.Height / 2);
        return bounds.Contains(centre)
            && !(DesignGeometry.HitTest(design, host, centre) is { } hit && design.Find(hit) is { } shown && IsWithin(shown, control));
    }

    /// <summary>Whether any of an adorner's rectangle (an empty one counts as a point) is inside <paramref name="view"/>; all is when there is none.</summary>
    internal static bool IsInView(Rectangle rect, Rectangle? view)
        => view is not { } v || v.IntersectsWith(new Rectangle(rect.X, rect.Y, Math.Max(1, rect.Width), Math.Max(1, rect.Height)));

    private static InputAdornerInfo Describe(string id, string componentId, InputAdorner adorner, Rectangle rect)
    {
        InputAdornerKind kind = adorner switch
        {
            DragAdorner => InputAdornerKind.Drag,
            ClickAdorner => InputAdornerKind.Click,
            _ => InputAdornerKind.Text,
        };
        return new InputAdornerInfo(id, componentId, kind, new DesignRect(rect.X, rect.Y, rect.Width, rect.Height),
            Map<AdornerCursor, InputAdornerCursor>(adorner.Cursor), Map<AdornerLook, InputAdornerLook>(adorner.Look), adorner.Menu.Count > 0)
        {
            ToolTip = adorner.ToolTip,
            Drag = adorner is DragAdorner drag ? new InputAdornerDrag(Map<DragAxis, InputAdornerAxis>(drag.Axis)) { Min = drag.Minimum, Max = drag.Maximum } : null,
            Click = adorner is ClickAdorner click ? new InputAdornerClick(Map<AdornerIcon, InputAdornerIcon>(click.Icon)) { Text = click.Text } : null,
            Text = adorner is TextAdorner text
                ? new InputAdornerText(text.Text, [.. Enum.GetValues<TextActivation>().Where(a => a != TextActivation.None && text.Activation.HasFlag(a)).Select(Map<TextActivation, InputAdornerActivation>)])
                {
                    Placeholder = text.Placeholder,
                }
                : null,
        };
    }

    /// <summary>A value of the public API's enum as the protocol's enum of the same names (they are declared apart).</summary>
    internal static TTo Map<TFrom, TTo>(TFrom value)
        where TFrom : struct, Enum
        where TTo : struct, Enum
        => Enum.Parse<TTo>(value.ToString());

    /// <summary>Whether an adorner of <paramref name="scope"/> standing for <paramref name="target"/> is offered with this selection.</summary>
    internal static bool InScope(AdornerScope scope, IComponent target, IReadOnlyList<IComponent> selected) => scope switch
    {
        AdornerScope.Always => true,
        AdornerScope.SelectedWithin => selected.Any(s => IsWithin(s, target)),
        _ => selected.Contains(target),
    };

    /// <summary>
    ///  Whether <paramref name="component"/> is <paramref name="ancestor"/> or something it contains or owns: a control
    ///  inside it at any depth, an item of its strip or of a menu under one of its items, a column of its list or grid.
    /// </summary>
    internal static bool IsWithin(IComponent component, IComponent ancestor)
    {
        for (IComponent? c = component; c is not null; c = OwnerOf(c))
        {
            if (ReferenceEquals(c, ancestor))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>What a component is in or belongs to: a control's parent, the strip or the opening item of a strip's item, the list or grid of a column.</summary>
    internal static IComponent? OwnerOf(IComponent component) => component switch
    {
        // A drop-down belongs to the item that opens it.
        ToolStripDropDown { OwnerItem: { } opener } => opener,
        Control control => control.Parent,
        ToolStripItem item => (IComponent?)item.OwnerItem ?? item.Owner,
        ColumnHeader column => column.ListView,
        DataGridViewColumn column => column.DataGridView,
        _ => null,
    };

    /// <summary>The distance a drag adorner is dropped at: whole design units, on its axis only, within its limits (the client clamps too).</summary>
    internal static Point Clamp(DragAdorner drag, DesignPoint delta)
    {
        int Limit(double value) => (int)Math.Clamp(Math.Round(value), drag.Minimum ?? int.MinValue, drag.Maximum ?? int.MaxValue);
        return new Point(drag.Axis == DragAxis.Vertical ? 0 : Limit(delta.X), drag.Axis == DragAxis.Horizontal ? 0 : Limit(delta.Y));
    }

    /// <summary>The adorner last sent with <paramref name="adornerId"/>, or null when it is stale: not sent, sent for a design since reloaded, or its designer since replaced. UI thread.</summary>
    private static PublishedAdorner? Published(DesignDocument document, LoadedDesign design, string adornerId)
        => ReferenceEquals(document.InputAdornersDesign, design) && document.InputAdorners.TryGetValue(adornerId, out PublishedAdorner? published)
            && ReferenceEquals(ComponentDesigners.Of(design, published.Owner), published.Designer)
            ? published
            : null;

    private static RpcException Stale(string adornerId) => new(RpcErrorCodes.InvalidParams, $"The adorner {adornerId} is stale: the design changed since it was shown.");

    /// <summary>
    ///  Runs the callback of a published adorner inside one recorded change and writes what it did (one undo step).
    ///  <paramref name="callback"/> gives what to run for the adorner found, null when the request is stale after all
    ///  (a menu item of another menu), or refuses the request. Nothing recorded: nothing is written, and the selection
    ///  and adorners are sent again (the callback may have changed what is shown, or the selection). When the run does
    ///  not end as meant (a vendor's callback throws, which is its designer's failure, WFD6001; a built-in designer's
    ///  throws; what it changed cannot be written), nothing is written and the design is loaded again from the source
    ///  inside the same edit, so nothing the callback had changed stays; an exception still answers the request.
    /// </summary>
    private async ValueTask<object?> RunAdornerAsync(int documentId, string adornerId, string description, Func<LoadedDesign, PublishedAdorner, Action?> callback, CancellationToken cancellationToken)
    {
        await RunAdornerCoreAsync(documentId, adornerId, description, callback, cancellationToken).ConfigureAwait(false);
        return null;
    }

    /// <summary><see cref="RunAdornerAsync"/>; answers whether the run ended as meant (written, or nothing recorded).</summary>
    private async ValueTask<bool> RunAdornerCoreAsync(int documentId, string adornerId, string description, Func<LoadedDesign, PublishedAdorner, Action?> callback, CancellationToken cancellationToken)
    {
        (DesignDocument document, DesignerFile adornerFile) = Editable(documentId);
        bool stale = false;
        DesignerRun run = new();
        try
        {
            await EditAsync(documentId, file => DesignerChange(file, description, run, design =>
            {
                if (Published(document, design, adornerId) is not { } published || callback(design, published) is not { } action)
                {
                    stale = true;
                    throw Stale(adornerId);
                }

                return (published.Owner, designer =>
                {
                    // The fault isolation calls again with the built-in designer once the adorner's own has failed:
                    // that one declared no such adorner, and the failed callback's changes are not written.
                    if (!ReferenceEquals(designer, published.Designer))
                    {
                        return false;
                    }

                    action();
                    return true;
                });
            }, stylesMustBeWritten: true), cancellationToken, diverged: () => run.Diverged).ConfigureAwait(false);
        }
        catch (RpcException) when (stale)
        {
            await NotifySelectionAsync(document, adornerFile).ConfigureAwait(false);
            throw;
        }
        finally
        {
            await ReportAsync(documentId, run.Messages).ConfigureAwait(false);
        }

        if (run.Completed && !run.Written)
        {
            await NotifySelectionAsync(document, adornerFile).ConfigureAwait(false);
        }

        await OpenRequestedEditorAsync(documentId, run).ConfigureAwait(false);

        return run.Completed;
    }

    /// <summary>
    ///  <c>adorner/text</c>: a text entry ended, by a key or because it lost the focus
    ///  (Escape is the client's: it sends nothing). The designer's callback gets the text and the key and runs as every
    ///  adorner's does: what it records is one undo step, and a text it leaves as it was writes nothing. The answer
    ///  names the entry the callback asked to open next (<see cref="TextEntry.EditNext"/>), by the id it has among
    ///  the adorners sent after the change (they are sent before the answer); nothing when no text adorner of that
    ///  id is offered then (it is out of scope: its component is not selected, or it is not declared at all).
    /// </summary>
    private async ValueTask<AdornerTextResult?> AdornerTextAsync(AdornerTextParams? parameters, CancellationToken cancellationToken)
    {
        AdornerTextParams p = parameters!;
        (DesignDocument document, _) = Editable(p.DocumentId);
        string? next = null;
        bool completed = await RunAdornerCoreAsync(p.DocumentId, p.AdornerId, "Text entry", (design, published) =>
        {
            if (published.Adorner is not TextAdorner text)
            {
                throw new RpcException(RpcErrorCodes.InvalidParams, $"The adorner {p.AdornerId} takes no text.");
            }

            TextEntry entry = new(p.Text, Map<InputAdornerKey, TextEntryKey>(p.Key));
            return () =>
            {
                text.Entered(entry);

                // Named while the design the callback ran in is still the live one: a component it created has its
                // name by now, and keeps it through the reload that follows a written change.
                next = EditNextId(design, published.Owner, entry);
            };
        }, cancellationToken).ConfigureAwait(false);

        // A run that did not end as meant (its changes were dropped, the design was loaded again) names no entry.
        if (!completed)
        {
            next = null;
        }

        if (next is { } asked && !await _ui.InvokeAsync(() => document.InputAdorners.TryGetValue(asked, out PublishedAdorner? offered) && offered.Adorner is TextAdorner).ConfigureAwait(false))
        {
            _logger.LogDebug("The text entry {Adorner} asked for a next entry that is not offered (document {DocumentId}).", p.AdornerId, p.DocumentId);
            next = null;
        }

        return new AdornerTextResult { EditNext = next };
    }

    private async ValueTask<AdornerMenuResult?> AdornerMenuAsync(AdornerRef? parameters, CancellationToken cancellationToken)
    {
        AdornerRef p = parameters!;
        (DesignDocument document, DesignerFile file) = Editable(p.DocumentId);
        AdornerMenuResult? menu = await _ui.InvokeAsync(() => Published(document, file.Design!, p.AdornerId) is { } published ? new AdornerMenuResult(MenuEntries(published.Adorner.Menu, "", "")) : null).ConfigureAwait(false);
        if (menu is null)
        {
            await NotifySelectionAsync(document, file).ConfigureAwait(false);
            throw Stale(p.AdornerId);
        }

        return menu;
    }

    /// <summary>
    ///  A menu's items as the client gets them. An item's id is its place in the menu (<c>2</c>, <c>2.0</c> in a
    ///  sub-menu), a tilde, and a short hash of the texts on the way to it: an id of another menu does not name an
    ///  item of this one by its place alone.
    /// </summary>
    private static List<AdornerMenuEntry> MenuEntries(IReadOnlyList<AdornerMenuItem> items, string place, string texts)
        => [.. items.Select((item, i) =>
        {
            string at = place + i.ToString(CultureInfo.InvariantCulture);
            string path = texts + "\n" + item.DisplayName;
            return new AdornerMenuEntry(at + "~" + TextHash(path), item.DisplayName, item.Enabled, item.Checked, item.IsSeparator)
            {
                Items = item.Items.Count > 0 ? MenuEntries(item.Items, at + ".", path) : null,
            };
        })];

    /// <summary>Eight hexadecimal digits of the SHA-256 of a text: the same in every run of the server.</summary>
    private static string TextHash(string text) => System.Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)), 0, 4);

    /// <summary>The item of a menu by the id <see cref="MenuEntries"/> gave it, or null when the id is not of this menu.</summary>
    internal static AdornerMenuItem? MenuItem(IReadOnlyList<AdornerMenuItem> items, string id)
    {
        string[] parts = id.Split('~');
        if (parts.Length != 2)
        {
            return null;
        }

        AdornerMenuItem? item = null;
        string texts = "";
        foreach (string part in parts[0].Split('.'))
        {
            if (!int.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out int index) || index >= items.Count)
            {
                return null;
            }

            item = items[index];
            texts += "\n" + item.DisplayName;
            items = item.Items;
        }

        return item is not null && TextHash(texts) == parts[1] ? item : null;
    }
}
