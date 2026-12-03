// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Drawing;
using System.Text.Json;
using System.Windows.Forms;
using WinFormsNT.Designer.Core.Platform;
using WinFormsNT.Designer.Protocol.Frames;
using WinFormsNT.Designer.Server.Documents;

namespace WinFormsNT.Designer.Server.Tests;

/// <summary>
///  A date picker's calendar and a menu's drop-down inside a streamed editor: D-390 expected them to work as
///  a combo box's list does and no editor of the designer has either, so they are held here with a vendor's editor
///  (samples/ThirdPartyControl: Planner.Due, a date picker under a menu of presets, 260 x 112). Each opens as a popup
///  surface of the editor, takes the pointer and the keys, and closes as winforms-nt closes it.
/// </summary>
public sealed partial class EditorTests
{
    private sealed record OpenPopup(int SurfaceId, Rectangle Bounds, bool Tooltip);

    /// <summary>The editor of PlannerForm's planner1.Due, and the input of its surface.</summary>
    private sealed class DueEditor(EditorTests tests, TestClient client, int editorId)
    {
        public int Id => editorId;

        /// <summary>The editor's own form (a frame around the vendor's control), on the UI thread.</summary>
        public static Task<T> ReadAsync<T>(Func<Form, T> read)
            => UiThread.Current.InvokeAsync(() => read(Application.OpenForms.Cast<Form>().Last(f => !f.IsDisposed && f.Controls.Find("due", searchAllChildren: true).Length > 0)));

        public static Task<DateTime> ValueAsync() => ReadAsync(f => ((DateTimePicker)f.Controls.Find("due", true)[0]).Value.Date);

        /// <summary>One pointer event; the editor's popups as the last <c>surface/popups</c> it sent says, or null when it sent none.</summary>
        public async Task<OpenPopup[]?> PointerAsync(string kind, double x, double y)
        {
            client.Notifications.Clear();
            await tests.CallAsync(client, "input/pointer", new { documentId = editorId, kind, position = new { x, y }, button = kind == "move" ? "none" : "left", modifiers = s_noModifiers, clickCount = 1 });
            return Told();
        }

        public async Task<OpenPopup[]?> ClickAsync(double x, double y)
        {
            OpenPopup[]? down = await PointerAsync("down", x, y);
            return await PointerAsync("up", x, y) ?? down;
        }

        public async Task<OpenPopup[]?> KeyAsync(string key)
        {
            client.Notifications.Clear();
            await tests.CallAsync(client, "input/key", new { documentId = editorId, kind = "down", key, code = key, modifiers = s_noModifiers });
            return Told();
        }

        private OpenPopup[]? Told()
        {
            JsonElement[] sent = [.. client.Notifications.Where(n => n.GetProperty("method").GetString() == "surface/popups" && Params(n).GetProperty("documentId").GetInt32() == editorId)];
            return sent.Length == 0 ? null : [.. Params(sent[^1]).GetProperty("popups").EnumerateArray().Select(p =>
            {
                JsonElement b = p.GetProperty("bounds");
                return new OpenPopup(p.GetProperty("surfaceId").GetInt32(), new Rectangle(b.GetProperty("x").GetInt32(), b.GetProperty("y").GetInt32(), b.GetProperty("width").GetInt32(), b.GetProperty("height").GetInt32()),
                    p.TryGetProperty("tooltip", out JsonElement t) && t.GetBoolean());
            })];
        }

        /// <summary>With EDITOR_SCREENSHOTS set to a folder: the editor with its popups drawn over it, to look at.</summary>
        public async Task ScreenshotAsync(string name)
        {
            if (Environment.GetEnvironmentVariable("EDITOR_SCREENSHOTS") is not { Length: > 0 } folder)
            {
                return;
            }

            await Task.Delay(500);
            byte[] png = await UiThread.Current.InvokeAsync(() =>
            {
                DesignDocument surface = tests._server.Documents.Find(editorId)!;
                Rectangle all = new(Point.Empty, surface.Pixels.Size);
                foreach (PopupSurface popup in surface.Popups)
                {
                    all = Rectangle.Union(all, new Rectangle(popup.Bounds.X - surface.Window.Bounds.X, popup.Bounds.Y - surface.Window.Bounds.Y, popup.Pixels.Size.Width, popup.Pixels.Size.Height));
                }

                byte[] rgba = new byte[all.Width * all.Height * 4];
                Array.Fill(rgba, (byte)255);
                void Draw(Core.Rendering.SurfacePixels pixels, Point at)
                {
                    Size s = pixels.Size;
                    byte[] own = new byte[s.Width * s.Height * 4];
                    pixels.CopyTo(new Rectangle(Point.Empty, s), own);
                    for (int y = 0; y < s.Height; y++)
                    {
                        for (int x = 0; x < s.Width; x++)
                        {
                            int from = ((y * s.Width) + x) * 4, to = (((y + at.Y - all.Y) * all.Width) + x + at.X - all.X) * 4;
                            if (own[from + 3] != 0)
                            {
                                Buffer.BlockCopy(own, from, rgba, to, 4);
                            }
                        }
                    }
                }

                Draw(surface.Pixels, Point.Empty);
                foreach (PopupSurface popup in surface.Popups)
                {
                    Draw(popup.Pixels, new Point(popup.Bounds.X - surface.Window.Bounds.X, popup.Bounds.Y - surface.Window.Bounds.Y));
                }

                return WinFormsNT.Designer.Server.Mcp.McpDesigner.Png(rgba, all.Size);
            });
            Directory.CreateDirectory(folder);
            await File.WriteAllBytesAsync(Path.Combine(folder, name + ".png"), png);
        }
    }

    private async Task<DueEditor> OpenDueAsync(TestClient client, int documentId)
    {
        JsonElement opened = await CallAsync(client, "property/openEditor", new { documentId, componentIds = new[] { "planner1" }, name = "Due" });
        Assert.Equal((260, 112), (opened.GetProperty("size").GetProperty("width").GetInt32(), opened.GetProperty("size").GetProperty("height").GetInt32()));
        DueEditor editor = new(this, client, opened.GetProperty("editorDocumentId").GetInt32());
        await CallAsync(client, "viewport/set", new { documentId = editor.Id, zoom = 1, dpr = 1, scrollX = 0, scrollY = 0, width = 260, height = 112 });
        Assert.Equal(new DateTime(2026, 1, 15), await DueEditor.ValueAsync());
        return editor;
    }

    /// <summary>The picker's drop-down button: the right end of the box at (12, 40), 150 x 23.</summary>
    private static readonly Point s_pickerButton = new(12 + 150 - 9, 40 + 11);

    /// <summary>
    ///  The date picker's button opens its calendar: a popup surface of the editor under the box, larger than the
    ///  editor is high, with a frame of its own. The calendar takes the keyboard (Right is the next day, Enter chooses
    ///  it and closes the calendar) and the pointer (a click on a day chooses that day and closes it); Escape and a
    ///  press on the editor beside it close it without a change, and that press is not a click. OK then commits the
    ///  day chosen.
    /// </summary>
    [Fact]
    public async Task ADatePickersCalendar_InAnEditor_Opens_TakesInput_AndCloses()
    {
        (TestClient client, int documentId, _) = await OpenAsync("PlannerForm");
        await using (client)
        {
            DueEditor editor = await OpenDueAsync(client, documentId);

            // Opened by its button: one popup, under the box, reaching below the editor.
            OpenPopup calendar = Assert.Single((await editor.ClickAsync(s_pickerButton.X, s_pickerButton.Y))!);
            Assert.False(calendar.Tooltip);
            Assert.Equal((12, 63), (calendar.Bounds.X, calendar.Bounds.Y));
            Assert.InRange(calendar.Bounds.Width, 150, 400);
            Assert.InRange(calendar.Bounds.Height, 120, 400);
            Assert.True(calendar.Bounds.Bottom > 112);
            Frame frame = await NextFrameAsync(client, calendar.SurfaceId, FrameFlags.FullFrame);
            Assert.Equal((calendar.Bounds.Width, calendar.Bounds.Height), (frame.Rects.Max(r => r.X + r.Width), frame.Rects.Max(r => r.Y + r.Height)));
            await client.SendAsync($$$"""{"jsonrpc":"2.0","method":"frame/ack","params":{"documentId":{{{frame.DocumentId}}},"seq":{{{frame.FrameSeq}}}}}""");
            await editor.ScreenshotAsync("due-calendar");

            // The keys are the calendar's: the next day, chosen by Enter, which closes it.
            Assert.Null(await editor.KeyAsync("ArrowRight"));
            Assert.Empty((await editor.KeyAsync("Enter"))!);
            Assert.Equal(new DateTime(2026, 1, 16), await DueEditor.ValueAsync());

            // Escape closes it and changes nothing; the editor stays.
            Assert.Single((await editor.ClickAsync(s_pickerButton.X, s_pickerButton.Y))!);
            Assert.Empty((await editor.KeyAsync("Escape"))!);
            Assert.Equal(new DateTime(2026, 1, 16), await DueEditor.ValueAsync());
            Assert.False(await client.SeesNotificationAsync("editor/closed", TimeSpan.FromMilliseconds(300)));

            // A press on the editor beside it (on OK, which it does not cover) closes it and is not a click.
            calendar = Assert.Single((await editor.ClickAsync(s_pickerButton.X, s_pickerButton.Y))!);
            Point onOk = new(calendar.Bounds.Right + 4 < 248 ? calendar.Bounds.Right + 4 : 252, 60);
            Assert.False(calendar.Bounds.Contains(onOk));
            Assert.Empty((await editor.ClickAsync(onOk.X, onOk.Y))!);
            Assert.False(await client.SeesNotificationAsync("editor/closed", TimeSpan.FromMilliseconds(300)));

            // A click on a day of the calendar (in the lower rows of its grid, there below the editor) chooses it.
            calendar = Assert.Single((await editor.ClickAsync(s_pickerButton.X, s_pickerButton.Y))!);
            Point day = new(calendar.Bounds.X + (calendar.Bounds.Width / 4), calendar.Bounds.Y + (calendar.Bounds.Height * 7 / 10));
            Assert.True(day.Y > 112, $"{day} must be below the editor");
            Assert.Empty((await editor.ClickAsync(day.X, day.Y))!);
            DateTime chosen = await DueEditor.ValueAsync();
            Assert.NotEqual(new DateTime(2026, 1, 16), chosen);
            Assert.InRange(chosen, new DateTime(2025, 12, 28), new DateTime(2026, 2, 8));

            // OK commits the day as the editor writes it.
            await editor.ClickAsync(173 + 37, 76 + 12);
            JsonElement closed = Params(await client.WaitForNotificationAsync("editor/closed"));
            Assert.True(closed.GetProperty("committed").GetBoolean());
            Assert.Contains($"this.planner1.Due = \"{chosen:yyyy-MM-dd}\";", Text(documentId), StringComparison.Ordinal);
        }
    }

    /// <summary>
    ///  The editor's menu: a click on Presets opens its drop-down, a popup surface under the menu. A click on an entry
    ///  runs it and closes the drop-down; with the keys, Down and Enter choose the first entry (a menu takes the
    ///  keyboard); Escape closes it. The pointer resting on OK shows OK's tooltip, the editor's own.
    /// </summary>
    [Fact]
    public async Task AMenusDropDown_InAnEditor_Opens_TakesInput_AndCloses()
    {
        (TestClient client, int documentId, _) = await OpenAsync("PlannerForm");
        await using (client)
        {
            DueEditor editor = await OpenDueAsync(client, documentId);
            (Rectangle presets, Rectangle leapDay) = await DueEditor.ReadAsync(f =>
            {
                MenuStrip menu = (MenuStrip)f.Controls.Find("menu", true)[0];
                ToolStripMenuItem item = (ToolStripMenuItem)menu.Items["presets"]!;
                Point corner = menu.PointToScreen(Point.Empty);
                return (new Rectangle(corner.X - f.Location.X + item.Bounds.X, corner.Y - f.Location.Y + item.Bounds.Y, item.Bounds.Width, item.Bounds.Height), item.DropDownItems["leapDay"]!.Bounds);
            });
            Point onPresets = new(presets.X + (presets.Width / 2), presets.Y + (presets.Height / 2));

            // A click on the menu's item opens its drop-down under the menu.
            OpenPopup dropDown = Assert.Single((await editor.ClickAsync(onPresets.X, onPresets.Y))!);
            Assert.False(dropDown.Tooltip);
            Assert.InRange(dropDown.Bounds.Y, presets.Bottom - 2, presets.Bottom + 6);
            Assert.InRange(dropDown.Bounds.X, presets.X - 4, presets.X + 4);
            Assert.InRange(dropDown.Bounds.Height, 40, 120);
            await NextFrameAsync(client, dropDown.SurfaceId, FrameFlags.FullFrame);
            await editor.ScreenshotAsync("due-menu");

            // A click on its second entry runs it and closes the drop-down.
            leapDay = await DueEditor.ReadAsync(f => ((ToolStripMenuItem)((MenuStrip)f.Controls.Find("menu", true)[0]).Items["presets"]!).DropDownItems["leapDay"]!.Bounds);
            Point onLeapDay = new(dropDown.Bounds.X + leapDay.X + (leapDay.Width / 2), dropDown.Bounds.Y + leapDay.Y + (leapDay.Height / 2));
            await editor.PointerAsync("move", onLeapDay.X, onLeapDay.Y);
            Assert.Empty((await editor.ClickAsync(onLeapDay.X, onLeapDay.Y))!);
            Assert.Equal(new DateTime(2028, 2, 29), await DueEditor.ValueAsync());

            // The keys: the drop-down takes them. Down and Enter choose its first entry.
            Assert.Single((await editor.ClickAsync(onPresets.X, onPresets.Y))!);
            await editor.KeyAsync("ArrowDown");
            OpenPopup[]? afterEnter = await editor.KeyAsync("Enter");
            if (await DueEditor.ValueAsync() != new DateTime(2027, 1, 1))
            {
                // The first Down selected nothing yet on this winforms-nt (it only armed the menu): once more.
                Assert.Null(afterEnter);
                await editor.KeyAsync("ArrowDown");
                afterEnter = await editor.KeyAsync("Enter");
            }

            Assert.Empty(afterEnter!);
            Assert.Equal(new DateTime(2027, 1, 1), await DueEditor.ValueAsync());

            // Escape closes the drop-down, not the editor.
            Assert.Single((await editor.ClickAsync(onPresets.X, onPresets.Y))!);
            Assert.Empty((await editor.KeyAsync("Escape"))!);
            Assert.False(await client.SeesNotificationAsync("editor/closed", TimeSpan.FromMilliseconds(300)));
            Assert.Equal(new DateTime(2027, 1, 1), await DueEditor.ValueAsync());

            // The pointer rests on OK: its tooltip, a popup that says so, under the pointer.
            client.Notifications.Clear();
            Point onOk = new(173 + 30, 76 + 4);
            Assert.Null(await editor.PointerAsync("move", onOk.X, onOk.Y));
            JsonElement told = Params(await client.WaitForNotificationAsync("surface/popups", TimeSpan.FromSeconds(10)));
            JsonElement tip = Assert.Single(told.GetProperty("popups").EnumerateArray());
            Assert.True(tip.GetProperty("tooltip").GetBoolean());
            Assert.Equal((onOk.X, onOk.Y + 20), (tip.GetProperty("bounds").GetProperty("x").GetInt32(), tip.GetProperty("bounds").GetProperty("y").GetInt32()));
            await editor.ScreenshotAsync("due-tooltip");

            // OK, through its tip, commits.
            await editor.ClickAsync(onOk.X, onOk.Y);
            Assert.True(Params(await client.WaitForNotificationAsync("editor/closed")).GetProperty("committed").GetBoolean());
            Assert.Contains("this.planner1.Due = \"2027-01-01\";", Text(documentId), StringComparison.Ordinal);
        }
    }
}
