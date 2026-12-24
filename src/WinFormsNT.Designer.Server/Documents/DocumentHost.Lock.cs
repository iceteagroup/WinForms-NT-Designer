// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.ComponentModel;
using System.Text.Json;
using System.Windows.Forms;
using WinFormsNT.Designer.Protocol.JsonRpc;
using WinFormsNT.Designer.Protocol.Messages;
using WinFormsNT.Designer.Serialization;
using WinFormsNT.Designer.Server.Rpc;

namespace WinFormsNT.Designer.Server.Documents;

/// <summary>
///  Lock Controls (Phase 7.3b): a design-time <c>Locked</c> property, kept as Visual Studio keeps it, in
///  the form's .resx (<c>button1.Locked</c>, <c>$this.Locked</c>). A locked control gets no handles and is not moved,
///  resized or nudged on the surface; its properties still change through the grid. Format > Lock Controls locks every
///  control of the form, or unlocks them when all are locked.
/// </summary>
public sealed partial class DocumentHost
{
    public const string LockControlsCommand = "format.lockControls";

    private const string LockedProperty = "Locked";

    private static readonly CommandInfo s_lockControls = new(LockControlsCommand, "Lock Controls", "format");

    /// <summary>The .resx metadata name of a component's Locked value.</summary>
    private static string LockKey(DesignerFile file, string id) => (id == file.Editor.Code.ClassName ? "$this" : id) + "." + LockedProperty;

    // A component inherited from a private field of the base class is locked too.
    private static bool IsLocked(DesignerFile file, string id)
        => ResxMetadata.GetBoolean(file.ResxText, LockKey(file, id)) == true || InheritanceOf(file, id) == InheritanceLevel.InheritedReadOnly;

    /// <summary>The grid's Locked item for the components (controls only), or null.</summary>
    private static PropertyItem? LockedItem(DesignerFile file, IReadOnlyList<string> ids, IComponent[] components)
    {
        if (components.Length == 0 || !components.All(c => c is Control))
        {
            return null;
        }

        bool[] values = [.. ids.Select(id => IsLocked(file, id))];
        bool mixed = values.Distinct().Count() > 1;
        return new PropertyItem(LockedProperty, LockedProperty, "Design", typeof(bool).FullName!, mixed ? "" : values[0] ? "True" : "False", IsReadOnly: false, IsDefault: !values.Any(v => v), PropertyEditorKind.None)
        {
            Description = "Whether the control can be moved or resized on the surface.",
            StandardValues = ["False", "True"],
            Value = mixed ? null : JsonSerializer.SerializeToElement(values[0]),
            IsMixed = mixed,
        };
    }

    /// <summary>Locks or unlocks components: their .resx metadata, one transaction.</summary>
    private static TextEdit? LockChange(DesignerFile file, IReadOnlyList<string> ids, bool locked)
        => file.Apply(locked ? "Lock" : "Unlock", _ => { }, resxChange: text => ids.Aggregate(text, (t, id) => ResxMetadata.SetBoolean(t, LockKey(file, id), locked ? true : null)));

    /// <summary>A text as its converter reads it, True or False; null when it is neither.</summary>
    private static bool? ReadBoolean(string text)
    {
        try
        {
            return (bool?)System.ComponentModel.TypeDescriptor.GetConverter(typeof(bool)).ConvertFromInvariantString(text);
        }
        catch (FormatException)
        {
            return null;
        }
    }

    private static bool ReadLocked(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.True => true,
        JsonValueKind.False => false,
        JsonValueKind.String when ReadBoolean(value.GetString()!) is { } b => b,
        _ => throw new RpcException(RpcErrorCodes.InvalidParams, "Locked is True or False."),
    };

    /// <summary>The form's controls and the root: what Lock Controls locks.</summary>
    private Task<string[]> LockableAsync(DesignerFile file) => _ui.InvokeAsync(() =>
    {
        LoadedDesign design = file.Design!;
        return design.Container.Components.Cast<IComponent>().Where(c => c is Control).Select(c => DesignGeometry.Name(design, c)).OfType<string>().ToArray();
    });

    private async ValueTask<bool> TryLockAsync(DesignDocument document, string commandId, CancellationToken cancellationToken)
    {
        if (commandId != LockControlsCommand)
        {
            return false;
        }

        DesignerFile file = document.File!;
        string[] all = await LockableAsync(file).ConfigureAwait(false);
        bool lockAll = !all.All(id => IsLocked(file, id));
        await EditAsync(document.Id, f => LockChange(f, all, lockAll), cancellationToken).ConfigureAwait(false);
        return true;
    }

    /// <summary>Lock Controls is checked when every control of the form is locked.</summary>
    private CommandState LockState(DesignerFile file)
    {
        string? resx = file.ResxText;
        bool all = resx is not null && file.Design is { } design
            && design.Container.Components.Cast<IComponent>().Where(c => c is Control).Select(c => DesignGeometry.Name(design, c)).OfType<string>().All(id => IsLocked(file, id));
        return new CommandState(LockControlsCommand, true, all);
    }

    /// <summary>The selection's glyphs with locked components' handles removed (a locked control is not moved or resized).</summary>
    private static IEnumerable<Glyph> WithoutLockedHandles(DesignerFile file, IEnumerable<Glyph> glyphs)
    {
        List<Glyph> all = [.. glyphs];
        foreach (Glyph glyph in all)
        {
            if (glyph.Kind is GlyphKind.GrabHandle or GlyphKind.ContainerMove && IsLocked(file, glyph.ComponentId))
            {
                continue;
            }

            if (glyph.Kind == GlyphKind.SelectionBorder && IsLocked(file, glyph.ComponentId))
            {
                yield return glyph with { Cursor = "default" };
                // Its padlock, unless it has one already (a read-only inherited control).
                if (!all.Any(g => g.Kind == GlyphKind.Lock && g.ComponentId == glyph.ComponentId))
                {
                    yield return new Glyph($"{glyph.ComponentId}:lock", GlyphKind.Lock, glyph.Rect with { Width = 0, Height = 0 }, "default", glyph.ComponentId, glyph.IsPrimary);
                }

                continue;
            }

            yield return glyph;
        }
    }

    /// <summary>Refuses to drag locked components.</summary>
    private static void RefuseLocked(DesignerFile file, IEnumerable<string> ids)
    {
        if (ids.FirstOrDefault(id => IsLocked(file, id)) is { } locked)
        {
            throw new RpcException(RpcErrorCodes.InvalidParams, $"{locked} is locked.");
        }
    }
}
