// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Drawing;
using WinFormsNT.Designer.Core.Platform;
using WinFormsNT.Designer.Server.Documents;

namespace WinFormsNT.Designer.Server.Tests;

/// <summary>
///  The grid's dots: Snap to Grid shows a dot at each grid step on the form's containers, painted in
///  the frame under the controls; turned off, the frame is as it was. The source is never touched.
/// </summary>
[Collection(nameof(ProjectTests))]
public sealed class GridDotsTests : FormServerTests
{
    private Task<byte[]> PixelsAsync(int documentId) => UiThread.Current.InvokeAsync(() =>
    {
        DesignDocument document = _server.Documents.Find(documentId)!;
        Size size = document.Pixels.Size;
        byte[] rgba = new byte[size.Width * size.Height * 4];
        document.Pixels.CopyTo(new Rectangle(Point.Empty, size), rgba);
        return rgba;
    });

    /// <summary>The pixels that differ between two frames of the same size, and whether all of them are black in the second.</summary>
    private static (int Count, bool AllBlack) Changed(byte[] before, byte[] after)
    {
        int count = 0;
        bool black = true;
        for (int i = 0; i + 3 < Math.Min(before.Length, after.Length); i += 4)
        {
            if (before[i] != after[i] || before[i + 1] != after[i + 1] || before[i + 2] != after[i + 2])
            {
                count++;
                black &= after[i] == 0 && after[i + 1] == 0 && after[i + 2] == 0;
            }
        }

        return (count, black);
    }

    private async Task<byte[]> SettledAsync(int documentId, Func<byte[], bool> done)
    {
        DateTime deadline = DateTime.UtcNow + TimeSpan.FromSeconds(20);
        while (true)
        {
            await UiThread.Current.InvokeAsync(() => { });
            byte[] pixels = await PixelsAsync(documentId);
            if (done(pixels) || DateTime.UtcNow > deadline)
            {
                return pixels;
            }

            await Task.Delay(100);
        }
    }

    [Fact]
    public async Task SnapToGrid_ShowsBlackDotsOnTheLightForm_AndTheyGoWhenItIsOff()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LoginForm");
        await using (client)
        {
            string text = Text(documentId);
            await Task.Delay(500);
            byte[] before = await SettledAsync(documentId, _ => true);

            await CallAsync(client, "command/invoke", new { documentId, commandId = "view.snapToGrid" });
            byte[] dotted = await SettledAsync(documentId, p => Changed(before, p).Count > 100);
            (int count, bool allBlack) = Changed(before, dotted);
            // Many dots (a 8 px grid on the form's empty area), each one a black pixel on the light form.
            Assert.True(count > 100, $"{count} pixels changed");
            Assert.True(allBlack);

            await CallAsync(client, "command/invoke", new { documentId, commandId = "view.snapToGrid" });
            byte[] after = await SettledAsync(documentId, p => Changed(before, p).Count == 0);
            Assert.Equal(0, Changed(before, after).Count);
            Assert.Equal(text, Text(documentId));
        }
    }

    [Fact]
    public void TheDots_AreAtEachGridStep_InTheDisplayRectangle_InAContrastingColor()
    {
        Assert.Equal([new Point(2, 3), new Point(10, 3), new Point(2, 11), new Point(10, 11)], DesignGridDots.Dots(new Rectangle(2, 3, 16, 9), 8));
        Assert.Equal(Color.Black, DesignGridDots.DotColor(SystemColors.Control));
        Assert.Equal(Color.White, DesignGridDots.DotColor(Color.FromArgb(30, 30, 30)));
    }
}
