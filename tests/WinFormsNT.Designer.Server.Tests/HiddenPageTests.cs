// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Net.WebSockets;
using System.Text.Json;
using WinFormsNT.Designer.Protocol.Frames;
using WinFormsNT.Designer.Server.Rpc;

namespace WinFormsNT.Designer.Server.Tests;

/// <summary>
///  A page that is hidden (the IDE minimised, the workstation locked, the screen off) says so with a
///  <c>viewport/set</c> of no size. It gets no frames until it has a size again, its requests are answered and its
///  notifications sent as before, and its connection is not given up for what it does not read meanwhile.
/// </summary>
[Collection(nameof(ProjectTests))]
public sealed class HiddenPageTests : FormServerTests
{
    /// <summary>
    ///  A web server that gives a slow reader two seconds, whatever was written before. Kestrel's own limit allows
    ///  240 bytes a second after five: minutes for what the buffers between a server and a suspended page hold, which
    ///  is how long a locked workstation's designer lived. The designer's connections are exempt; without
    ///  that, <see cref="AHiddenPageThatReadsNothing_KeepsItsConnection_BeyondTheDeadline"/> fails here.
    /// </summary>
    private protected override Action<Microsoft.AspNetCore.Server.Kestrel.Core.KestrelServerOptions>? Kestrel
        => k => k.Limits.MinResponseDataRate = new Microsoft.AspNetCore.Server.Kestrel.Core.MinDataRate(100_000_000, TimeSpan.FromSeconds(2));

    private static object Viewport(int documentId, double width, double height) => new { documentId, zoom = 1.0, dpr = 1.0, scrollX = 0, scrollY = 0, width, height };

    /// <summary>What arrives in <paramref name="duration"/> is read (frames are queued), and the connection stays usable.</summary>
    private static Task ReadForAsync(TestClient client, TimeSpan duration) => client.SeesNotificationAsync("no/such", duration);

    private static Task AckAsync(TestClient client, object documentId, uint seq)
        => client.SendAsync(JsonSerializer.Serialize(new { jsonrpc = "2.0", method = "frame/ack", @params = new { documentId, seq } }));

    [Fact]
    public async Task AHiddenPage_GetsNoFrames_ButItsAnswers_AndAFullFrameWhenItIsShownAgain()
    {
        (TestClient client, int documentId, _) = await OpenAsync("LoginForm");
        await using (client)
        {
            await CallAsync(client, "viewport/set", Viewport(documentId, 800, 600));
            Frame first = Frame.Decode(await client.ReceiveFrameAsync(TimeSpan.FromSeconds(30)));
            Assert.Equal(FrameFlags.FullFrame, first.Flags);
            await AckAsync(client, documentId, first.FrameSeq);

            // A change while the page is shown is streamed: the comparison for what follows.
            await CallAsync(client, "property/set", new { documentId, componentIds = new[] { "okButton" }, name = "Text", value = "Shown" });
            Frame changed = Frame.Decode(await client.ReceiveFrameAsync(TimeSpan.FromSeconds(30)));
            Assert.Equal((uint)documentId, changed.DocumentId);
            await AckAsync(client, documentId, changed.FrameSeq);
            await ReadForAsync(client, TimeSpan.FromMilliseconds(500));
            foreach (byte[] late in client.Frames)
            {
                Frame frame = Frame.Decode(late);
                await AckAsync(client, frame.DocumentId, frame.FrameSeq);
            }

            client.Frames.Clear();
            client.Notifications.Clear();

            // Hidden: the request is answered, the view is as it was, and no frame follows a change. What the page
            // is told otherwise (the selection, the glyphs, the commands) still comes.
            await CallAsync(client, "viewport/set", Viewport(documentId, 0, 0));
            await CallAsync(client, "property/set", new { documentId, componentIds = new[] { "okButton" }, name = "Text", value = "Hidden" });
            await CallAsync(client, "selection/set", new { documentId, componentIds = new[] { "cancelButton" } });
            await client.WaitForNotificationAsync("selection/changed");
            await client.WaitForNotificationAsync("glyphs/update");
            await ReadForAsync(client, TimeSpan.FromMilliseconds(700));
            Assert.Empty(client.Frames);
            Assert.Contains("this.okButton.Text = \"Hidden\";", Text(documentId), StringComparison.Ordinal);

            // Shown again: one full frame of the surface as it is now.
            await CallAsync(client, "viewport/set", Viewport(documentId, 800, 600));
            Frame full;
            do
            {
                // The adorner layer, which a hidden page did not get either, may come first.
                full = Frame.Decode(await client.ReceiveFrameAsync(TimeSpan.FromSeconds(30)));
            }
            while (full.DocumentId != (uint)documentId);
            Assert.Equal(FrameFlags.FullFrame, full.Flags);
            Assert.NotEmpty(full.Rects);
        }
    }

    /// <summary>
    ///  A view attached to another page's document (a tool window) has no surface: its <c>viewport/set</c>, which
    ///  was refused, now says only whether its page is shown. Input is refused as before.
    /// </summary>
    [Fact]
    public async Task AnAttachedView_SaysWhetherItsPageIsShown()
    {
        List<RpcSession> sessions = [];
        _server.SessionStarted += (session, _) =>
        {
            lock (sessions)
            {
                sessions.Add(session);
            }
        };
        (TestClient owner, int documentId, _) = await OpenAsync("LoginForm");
        await using (owner)
        await using (TestClient view = await TestClient.ConnectAsync(_server.Port, Token))
        {
            await view.RequestAsync(TestClient.InitializeJson);
            await CallAsync(view, "document/attach", new { documentId });
            RpcSession ownerSession, viewSession;
            lock (sessions)
            {
                (ownerSession, viewSession) = (sessions[0], sessions[1]);
            }

            await CallAsync(view, "viewport/set", Viewport(documentId, 0, 0));
            Assert.True(viewSession.Page.Hidden);
            Assert.False(ownerSession.Page.Hidden);

            await CallAsync(view, "viewport/set", Viewport(documentId, 300, 500));
            Assert.False(viewSession.Page.Hidden);

            JsonElement refused = await view.RequestAsync(JsonSerializer.Serialize(new { jsonrpc = "2.0", id = 900, method = "input/pointer", @params = new { documentId, kind = "move", position = new { x = 1, y = 1 }, button = 0, buttons = 0, modifiers = 0 } }));
            Assert.True(refused.TryGetProperty("error", out _));

            // The owner's page hidden: the view's is not, and the other way round.
            await CallAsync(owner, "viewport/set", Viewport(documentId, 0, 0));
            Assert.True(ownerSession.Page.Hidden);
            Assert.False(viewSession.Page.Hidden);
        }
    }

    /// <summary>
    ///  The source of a form many times over, asked for by a client that reads nothing: more than the buffers between
    ///  the two hold. The form gets a long description first: its own source (about 9 KB) 250 times is 2.2 MB, and
    ///  Linux's loopback buffers hold 2.6 MB with the default limits (and grow to 10 MB), so nothing waited there and
    ///  the deadline was never reached. With it, each answer is about 70 KB, 17 MB in all.
    /// </summary>
    private async Task AskWithoutReadingAsync(TestClient client, int documentId, int count)
    {
        string description = string.Concat(Enumerable.Repeat("A description long enough to fill the buffers. ", 1300));
        await CallAsync(client, "property/set", new { documentId, componentIds = new[] { "closeButton" }, name = "AccessibleDescription", value = description });
        Assert.InRange(Text(documentId).Length, 60_000, int.MaxValue);
        for (int i = 0; i < count; i++)
        {
            await client.SendAsync(JsonSerializer.Serialize(new { jsonrpc = "2.0", id = 1000 + i, method = "document/source", @params = new { documentId } }));
        }
    }

    /// <summary>
    ///  The failure this is for: a hidden page that reads nothing for longer than the write deadline (a browser
    ///  suspends a hidden page) lost its designer. Its connection now waits for it, and everything it asked for
    ///  is there when it reads again.
    /// </summary>
    [Fact]
    public async Task AHiddenPageThatReadsNothing_KeepsItsConnection_BeyondTheDeadline()
    {
        _server.WriteDeadline = TimeSpan.FromSeconds(1);
        (TestClient client, int documentId, _) = await OpenAsync("SettingsForm");
        await using (client)
        {
            await CallAsync(client, "viewport/set", Viewport(documentId, 0, 0));
            const int Count = 250;
            await AskWithoutReadingAsync(client, documentId, Count);

            // Many deadlines, and many times the web server's own patience with a slow reader, which is two
            // seconds here (Kestrel).
            await Task.Delay(TimeSpan.FromSeconds(8));

            for (int i = 0; i < Count; i++)
            {
                JsonElement response = await client.WaitForResponseAsync(1000 + i, TimeSpan.FromSeconds(30));
                Assert.True(response.TryGetProperty("result", out _), response.ToString());
            }

            // And the connection works on.
            await CallAsync(client, "viewport/set", Viewport(documentId, 800, 600));
            Assert.Equal(FrameFlags.FullFrame, Frame.Decode(await client.ReceiveFrameAsync(TimeSpan.FromSeconds(30))).Flags);
        }
    }

    /// <summary>The deadline stands for a page that is shown: one that takes nothing for it is given up, as before.</summary>
    [Fact]
    public async Task APageThatIsShownAndReadsNothing_IsGivenUpAtTheDeadline()
    {
        _server.WriteDeadline = TimeSpan.FromSeconds(1);
        (TestClient client, int documentId, _) = await OpenAsync("SettingsForm");
        await using (client)
        {
            const int Count = 250;
            await AskWithoutReadingAsync(client, documentId, Count);
            await Task.Delay(TimeSpan.FromSeconds(4));

            // What the buffers held is read; then the connection is found aborted, before everything came.
            int answered = 0;
            await Assert.ThrowsAnyAsync<WebSocketException>(async () =>
            {
                for (int i = 0; i < Count; i++)
                {
                    await client.WaitForResponseAsync(1000 + i, TimeSpan.FromSeconds(30));
                    answered++;
                }
            });
            Assert.InRange(answered, 0, Count - 1);
        }
    }
}
