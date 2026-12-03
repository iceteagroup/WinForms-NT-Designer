// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.ComponentModel;
using System.Windows.Forms;
using WinFormsNT.Designer.Serialization;

namespace WinFormsNT.Designer.Server.Documents;

/// <summary>
///  The arrow keys on a selected strip item: a strip places its items
///  itself, so there is nothing to nudge, and the arrows go from item to item as in a menu. Along the level (left and
///  right on a strip across the form, up and down in a menu) they select the item before or after; across it they go
///  into the item's own menu (its first item) or back to the item that opens the menu. The up arrow on the first item
///  of a menu goes back to the item that opens it. The selection opens and closes the drop-downs (the strip's designer
///  follows it), so nothing else is done here, and nothing is written.
/// </summary>
public sealed partial class DocumentHost
{
    /// <summary>Runs an arrow key on a selection that is one strip item; false when the command is not an arrow's or the selection is something else.</summary>
    private async ValueTask<bool> TryStripKeyAsync(DesignDocument document, string commandId)
    {
        (int dx, int dy) = commandId switch
        {
            "edit.moveLeft" => (-1, 0),
            "edit.moveRight" => (1, 0),
            "edit.moveUp" => (0, -1),
            "edit.moveDown" => (0, 1),
            _ => (0, 0),
        };
        if ((dx, dy) == (0, 0) || document.File is not { } file)
        {
            return false;
        }

        (IReadOnlyList<string> selection, _) = document.SelectionNow;
        bool? moved = await _ui.InvokeAsync<bool?>(() =>
        {
            if (selection is not [string id] || file.Design is not { } design || design.Find(id) is not ToolStripItem item)
            {
                return null;
            }

            return StripNeighbour(design, item, dx, dy) is { } next && document.SetSelection([next]);
        }).ConfigureAwait(false);
        if (moved == true)
        {
            await NotifySelectionAsync(document, file).ConfigureAwait(false);
        }

        return moved is not null;
    }

    /// <summary>The designed item an arrow key goes to from <paramref name="item"/>, or null when there is none that way.</summary>
    internal static string? StripNeighbour(LoadedDesign design, ToolStripItem item, int dx, int dy)
    {
        if (item.Owner is not { } owner)
        {
            return null;
        }

        bool menu = owner is ToolStripDropDown;
        bool vertical = menu || owner.Orientation == Orientation.Vertical;
        (int along, int across) = vertical ? (dy, dx) : (dx, dy);
        ToolStripItem? opener = menu ? ((ToolStripDropDown)owner).OwnerItem : null;
        if (along != 0)
        {
            List<ToolStripItem> items = [.. owner.Items.Cast<ToolStripItem>().Where(i => i.Available && DesignGeometry.Name(design, i) is not null)];
            int index = items.IndexOf(item) + along;
            return index >= 0 && index < items.Count ? DesignGeometry.Name(design, items[index])
                : index < 0 && opener is { Owner: not ToolStripDropDown } ? DesignGeometry.Name(design, opener)
                : null;
        }

        if (across > 0)
        {
            return item is ToolStripDropDownItem { HasDropDownItems: true } own
                ? own.DropDownItems.Cast<ToolStripItem>().Where(i => i.Available).Select(i => DesignGeometry.Name(design, i)).FirstOrDefault(n => n is not null)
                : null;
        }

        return opener is null ? null : DesignGeometry.Name(design, (IComponent)opener);
    }
}
