// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Drawing;
using System.Text.Json;
using System.Windows.Forms;
using WinFormsNT.Designer.Core.Platform;

namespace WinFormsNT.Designer.Server.Tests;

/// <summary>
///  The part of the page that can show an editor (<c>viewport/set</c>'s <c>visibleArea</c>) is the screen for
///  what the editor opens: winforms-nt places a list, a calendar, a menu and a tooltip in the working area of the
///  screen, so a list with no room below opens upwards, as at run time near the screen's lower edge.
/// </summary>
public sealed partial class EditorPopupTests
{
    private Task SetAreaAsync(Dialog dialog, object? visibleArea)
        => CallAsync(dialog.Client, "viewport/set", new { documentId = dialog.EditorId, zoom = 1.0, dpr = 1.0, scrollX = 0, scrollY = 0, width = 700, height = 500, visibleArea });

    /// <summary>
    ///  The Show box of the Styles dialog. With no area said, or with room under the box, its list opens under it.
    ///  When the page ends just under the box and has room above, the list opens above the box, where a click on an
    ///  entry chooses it; with no room above either it is kept in the page (moved up over the box), as winforms-nt
    ///  keeps a list on the screen. The area is the page's again for each editor, and gone when the editor closes.
    /// </summary>
    [Fact]
    public async Task AListWithNoRoomBelowInThePage_OpensUpwards()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LayoutGridForm");
        await using (client)
        {
            string original = Text(documentId);
            Dialog dialog = await OpenStylesAsync(client, documentId);
            Rectangle box = await dialog.BoundsAsync("axis");

            // Nothing said: under the box.
            Popup below = await DropShowAsync(dialog);
            Assert.Equal((box.X, box.Bottom), (below.X, below.Y));
            await dialog.KeyAsync("Escape");

            // The dialog is 300 down a page that ends 10 under the box: the list has no room there, and opens above.
            await SetAreaAsync(dialog, new { x = -100.5, y = -300, width = 1280, height = 300 + box.Bottom + 10 });
            Popup above = await DropShowAsync(dialog);
            Assert.Equal((box.X, box.Y, below.Width, below.Height), (above.X, above.Y + above.Height, above.Width, above.Height));
            await SaveScreenshotAsync(dialog.EditorId, "-flipped");
            Point rows = Entry(above, 1, 2);
            Assert.Empty(Popups(await dialog.ClickAsync(rows.X, rows.Y), dialog.EditorId)!);
            Assert.Equal("Rows", await dialog.TextAsync("axis"));

            // A page that shows the dialog from 30 down (its top is out of the page) to 10 under the box: no room
            // above either. The list is moved into the page from its top, where winforms-nt (since nt/alaa's package,
            // D-454) puts a list that fits neither under nor above its box.
            await SetAreaAsync(dialog, new { x = 0, y = 30, width = 1280, height = box.Bottom + 10 - 30 });
            Popup kept = await DropShowAsync(dialog);
            Assert.Equal(30, kept.Y);
            await dialog.KeyAsync("Escape");

            // Room under the box: under it; and the page that says no area leaves the screen as it was.
            await SetAreaAsync(dialog, new { x = -100, y = -300, width = 1280, height = 1000 });
            Assert.Equal(box.Bottom, (await DropShowAsync(dialog)).Y);
            await dialog.KeyAsync("Escape");
            await SetAreaAsync(dialog, null);
            Assert.Null(await UiThread.Current.InvokeAsync(() => UiThread.Current.Platform.WorkingArea));
            Assert.Equal(box.Bottom, (await DropShowAsync(dialog)).Y);
            await dialog.KeyAsync("Escape");

            // A tooltip follows the same screen: with no room under the pointer it is shown above it.
            await dialog.ReadAsync(d =>
            {
                new ToolTip().SetToolTip(Dialog.Named(d, "ok"), "Writes the rows and columns");
                return true;
            });
            Rectangle ok = await dialog.BoundsAsync("ok");
            Point at = new(ok.X + 10, ok.Y + 4);
            await SetAreaAsync(dialog, new { x = -100, y = -300, width = 1280, height = 300 + ok.Bottom + 6 });
            await dialog.PointerAsync("move", at.X, at.Y);
            Tip tip = Assert.Single(await NextPopupsAsync(client, dialog.EditorId));
            Assert.True(tip.Tooltip);
            Assert.Equal((at.X, at.Y), (tip.Bounds.X, tip.Bounds.Bottom));
            await dialog.PointerAsync("leave", at.X, at.Y);

            // A value that is no area is refused.
            JsonElement refused = await client.RequestAsync(JsonSerializer.Serialize(new { jsonrpc = "2.0", id = 9100, method = "viewport/set", @params = new { documentId = dialog.EditorId, zoom = 1.0, dpr = 1.0, scrollX = 0, scrollY = 0, width = 700, height = 500, visibleArea = new { x = 0, y = 0, width = -5, height = 100 } } }));
            Assert.Equal(-32602, refused.GetProperty("error").GetProperty("code").GetInt32());

            // The screen is the editor's page only while the editor is open.
            await SetAreaAsync(dialog, new { x = -100, y = -300, width = 1280, height = 700 });
            Assert.Equal(new Rectangle(-100, -300, 1280, 700), await UiThread.Current.InvokeAsync(() => UiThread.Current.Platform.WorkingArea));
            await dialog.ClickAsync("cancel");
            Assert.False(await ClosedAsync(client));
            Assert.Null(await UiThread.Current.InvokeAsync(() => UiThread.Current.Platform.WorkingArea));
            Assert.Equal(original, Text(documentId));
        }
    }
}
