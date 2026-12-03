// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Diagnostics;
using System.Drawing;
using System.Text.Json;
using System.Windows.Forms;
using WinFormsNT.Designer.Core.Platform;
using WinFormsNT.Designer.Protocol.Frames;

namespace WinFormsNT.Designer.Server.Tests;

/// <summary>
///  The tooltips of a streamed dialog's controls: winforms-nt shows a tip in a window of kind tooltip, owned
///  by the dialog's window, after its own delays; it is a popup surface of the editor that says it is a tooltip,
///  announced when winforms-nt shows it (no input says so) and gone when winforms-nt hides it.
/// </summary>
public sealed partial class EditorPopupTests
{
    /// <summary>A popup of <c>surface/popups</c> with its tooltip flag.</summary>
    private sealed record Tip(int SurfaceId, Rectangle Bounds, bool Tooltip);

    /// <summary>The popups of the next <c>surface/popups</c> of an editor.</summary>
    private static async Task<Tip[]> NextPopupsAsync(TestClient client, int editorId, TimeSpan? timeout = null)
    {
        while (true)
        {
            JsonElement p = Params(await client.WaitForNotificationAsync("surface/popups", timeout ?? TimeSpan.FromSeconds(10)));
            if (p.GetProperty("documentId").GetInt32() == editorId)
            {
                return [.. p.GetProperty("popups").EnumerateArray().Select(e =>
                {
                    JsonElement b = e.GetProperty("bounds");
                    return new Tip(e.GetProperty("surfaceId").GetInt32(), new Rectangle(b.GetProperty("x").GetInt32(), b.GetProperty("y").GetInt32(), b.GetProperty("width").GetInt32(), b.GetProperty("height").GetInt32()),
                        e.TryGetProperty("tooltip", out JsonElement t) && t.GetBoolean());
                })];
            }
        }
    }

    /// <summary>
    ///  The OK button of the Styles dialog has a tip. The pointer resting on the button shows it after winforms-nt's
    ///  initial delay (half a second, as is usual), under the pointer (20 below it, as is usual places a tip at the
    ///  cursor): a popup of the editor that says it is a tooltip, with a frame of its own, announced without any input.
    ///  It is not a popup that takes input: a press on its place is a press on the button under it. The pointer
    ///  leaving the editor hides it at once; left alone it goes after its time.
    /// </summary>
    [Fact]
    public async Task ATooltipOfADialogsControl_IsShownUnderThePointer_AndTakesNoInput()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LayoutGridForm");
        await using (client)
        {
            string original = Text(documentId);
            Dialog dialog = await OpenStylesAsync(client, documentId);
            (int initialDelay, int autoPop) = await dialog.ReadAsync(d =>
            {
                // As the dialog's own code would give its button a tip; it goes sooner than a tip's five seconds.
                ToolTip tip = new() { AutoPopDelay = 1500 };
                tip.SetToolTip(Dialog.Named(d, "ok"), "Writes the rows and columns");
                return (tip.InitialDelay, tip.AutoPopDelay);
            });
            Assert.Equal((500, 1500), (initialDelay, autoPop));
            Rectangle ok = await dialog.BoundsAsync("ok");
            Point at = new(ok.X + (ok.Width / 2), ok.Y + 1);

            // The pointer comes to rest on the button: nothing at once, the tip after the initial delay.
            Stopwatch resting = Stopwatch.StartNew();
            Assert.Null(Popups(await dialog.PointerAsync("move", at.X, at.Y), dialog.EditorId));
            Tip shown = Assert.Single(await NextPopupsAsync(client, dialog.EditorId));
            Assert.InRange(resting.ElapsedMilliseconds, 400, 3000);
            Assert.True(shown.Tooltip);
            Assert.Equal(new Point(at.X, at.Y + 20), shown.Bounds.Location);
            Assert.InRange(shown.Bounds.Width, 60, 400);
            Assert.InRange(shown.Bounds.Height, 14, 40);
            Frame frame = await FrameAsync(client, shown.SurfaceId);
            Assert.True(frame.Flags.HasFlag(FrameFlags.FullFrame));
            await SaveScreenshotAsync(dialog.EditorId, "-tooltip");

            // Not one of the popups that take input (a press elsewhere has nothing to close).
            Assert.Equal(0, await PopupWindowsAsync(dialog.EditorId));

            // Left alone, it goes after its time, and the page is told without an input.
            Stopwatch showing = Stopwatch.StartNew();
            Assert.Empty(await NextPopupsAsync(client, dialog.EditorId));
            Assert.InRange(showing.ElapsedMilliseconds, 500, 4000);

            // The pointer leaves the editor and comes back: the tip again; leaving hides it at once.
            await dialog.PointerAsync("leave", at.X, at.Y);
            await Task.Delay(700);
            await dialog.PointerAsync("move", at.X - 1, at.Y);
            shown = Assert.Single(await NextPopupsAsync(client, dialog.EditorId));
            Assert.True(shown.Tooltip);
            client.Notifications.Clear();
            await dialog.PointerAsync("leave", at.X, at.Y);
            Assert.Empty(await NextPopupsAsync(client, dialog.EditorId, TimeSpan.FromSeconds(1)));

            // A press on the place of a tip is a press on what is under it: OK, through its own tip.
            await Task.Delay(700);
            await dialog.PointerAsync("move", at.X, at.Y);
            shown = Assert.Single(await NextPopupsAsync(client, dialog.EditorId));
            Point through = new(shown.Bounds.X + 3, shown.Bounds.Y);
            Assert.True(ok.Contains(through), $"{through} must be on OK {ok}");
            await dialog.ClickAsync(through.X, through.Y);
            Assert.False(await ClosedAsync(client));
            Assert.Equal(original, Text(documentId));
            Assert.Equal(0, await UiThread.Current.InvokeAsync(() => UiThread.Current.Platform.Windows.Count(w => w.Options.Kind == System.Windows.Forms.Platform.PlatformWindowKind.Tooltip && w.Visible)));
        }
    }
}
