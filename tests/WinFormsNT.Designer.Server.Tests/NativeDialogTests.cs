// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Windows.Forms;
using System.Windows.Forms.Platform;
using WinFormsNT.Designer.Core.Platform;

namespace WinFormsNT.Designer.Server.Tests;

/// <summary>
///  Native editor dialogs: with <c>--dialogs native</c> an editor's dialog opens as a window of the operating
///  system, made by winforms-nt's own backend of that system (Win32 here), not as a streamed surface. The design surface
///  stays headless. The editor is answered as <c>native</c>, the page shows nothing for it, and <c>document/close</c>
///  still cancels it with <c>editor/closed</c>.
/// </summary>
[Collection(nameof(ProjectTests))]
public sealed class NativeDialogTests : FormServerTests
{
    [Fact]
    public async Task TheFontDialog_OpensAsAWindowOfTheSystem_AndClosingItCancelsTheEditor()
    {
        if (!OperatingSystem.IsWindows())
        {
            return; // The macOS and X11 backends need a desktop session; this machine's backend is checked where it runs.
        }

        DesignPlatform platform = UiThread.Current.Platform;
        List<IPlatformWindow> created = [];
        void OnCreated(IPlatformWindow window) => created.Add(window);
        platform.NativeDialogs = true;
        platform.NativeWindowCreated += OnCreated;
        try
        {
            (TestClient client, int documentId, _) = await OpenAsync("ColorsForm");
            await using (client)
            {
                string text = Text(documentId);
                int designWindows = platform.Windows.Count;

                JsonElement opened = await CallAsync(client, "property/openEditor", new { documentId, componentIds = new[] { "titleLabel" }, name = "Font" });
                Assert.True(opened.GetProperty("native").GetBoolean());
                int editorId = opened.GetProperty("editorDocumentId").GetInt32();

                // One top-level window of the Win32 backend, with a real handle, shown; no headless window for it.
                (string? backend, nint handle, bool visible, string? title) = await UiThread.Current.InvokeAsync(() =>
                {
                    IPlatformWindow window = Assert.Single(created);
                    return (platform.Native?.Name, window.NativeHandle, window.Visible, Application.OpenForms.Cast<Form>().LastOrDefault(f => f.Modal)?.Text);
                });
                Assert.Equal("Win32", backend);
                Assert.NotEqual(0, handle);
                // The page passes that handle to its IDE, which owns the dialog.
                Assert.Equal((long)handle, opened.GetProperty("nativeHandle").GetInt64());
                Assert.True(visible);
                Assert.False(string.IsNullOrEmpty(title));
                Assert.Equal(designWindows, platform.Windows.Count);

                // A picture of the window as the system shows it, next to the test assembly (CaptureWindow is the Win32
                // backend's, called by name: the designer does not compile against a backend).
                await UiThread.Current.InvokeAsync(() =>
                {
                    object? picture = platform.Native!.GetType().GetMethod("CaptureWindow", [typeof(IPlatformWindow)])?.Invoke(platform.Native, [created[0]]);
                    if (picture is System.Drawing.Bitmap bitmap)
                    {
                        using (bitmap)
                        {
                            Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, "screenshots"));
                            bitmap.Save(Path.Combine(AppContext.BaseDirectory, "screenshots", "native-font-dialog.png"), System.Drawing.Imaging.ImageFormat.Png);
                        }
                    }
                });

                // The page's close (Escape, another editor) cancels the dialog: nothing is written.
                client.Notifications.Clear();
                await CallAsync(client, "document/close", new { documentId = editorId });
                JsonElement closed = Params(await client.WaitForNotificationAsync("editor/closed"));
                Assert.Equal(editorId, closed.GetProperty("editorDocumentId").GetInt32());
                Assert.False(closed.GetProperty("committed").GetBoolean());
                Assert.Equal(text, Text(documentId));
                Assert.False(await UiThread.Current.InvokeAsync(() => created[0].Visible));
            }
        }
        finally
        {
            platform.NativeWindowCreated -= OnCreated;
            platform.NativeDialogs = false;
        }
    }

    /// <summary>
    ///  The image editor (Select Resource) as a window of the system: its Import... opens the system's own Open dialog
    ///  (winforms-nt's Win32 backend shows comdlg32's, the Explorer dialog, not a form of its own), owned by this
    ///  process; the path box of a streamed editor is hidden. Cancel there, then in the editor, writes nothing.
    /// </summary>
    [Fact]
    public async Task TheImageEditorsImport_OpensTheOpenDialog_AsAWindowOfTheSystem()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        DesignPlatform platform = UiThread.Current.Platform;
        platform.NativeDialogs = true;
        try
        {
            (TestClient client, int documentId, _) = await OpenAsync("ImageForm");
            await using (client)
            {
                string text = Text(documentId);
                JsonElement opened = await CallAsync(client, "property/openEditor", new { documentId, componentIds = new[] { "plainButton" }, name = "Image" });
                Assert.True(opened.GetProperty("native").GetBoolean());
                int editorId = opened.GetProperty("editorDocumentId").GetInt32();

                // The path box is hidden; Import... is clicked as the user would. The system dialog's own loop runs on the
                // UI thread until it closes, so it is looked for from here, among the windows of the system.
                Assert.False(await UiThread.Current.InvokeAsync(() => Editor().Controls.Find("importPath", true).Single().Visible));
                HashSet<nint> before = SystemDialogs.Find();
                UiThread.Current.Post(() => ((Button)Editor().Controls.Find("localImport", true).Single()).PerformClick());

                // The Open dialog: a dialog window of the system (class #32770) of this process, shown.
                nint dialog = 0;
                for (int i = 0; i < 400 && dialog == 0; i++)
                {
                    await Task.Delay(25);
                    dialog = SystemDialogs.Find().Except(before).FirstOrDefault();
                }

                Assert.NotEqual(0, dialog);
                Assert.False(string.IsNullOrEmpty(SystemDialogs.Title(dialog)));

                // Cancel the Open dialog (its Cancel button's command), then the editor: nothing is written.
                SystemDialogs.Cancel(dialog);
                for (int i = 0; i < 200 && SystemDialogs.Find().Contains(dialog); i++)
                {
                    await Task.Delay(25);
                }

                Assert.DoesNotContain(dialog, SystemDialogs.Find());
                await UiThread.Current.InvokeAsync(() => Editor());
                client.Notifications.Clear();
                await CallAsync(client, "document/close", new { documentId = editorId });
                Assert.False(Params(await client.WaitForNotificationAsync("editor/closed")).GetProperty("committed").GetBoolean());
                Assert.Equal(text, Text(documentId));
            }
        }
        finally
        {
            platform.NativeDialogs = false;
        }

        static Form Editor() => Application.OpenForms.Cast<Form>().First(f => f.Modal && !f.IsDisposed && f.Text == "Select Resource");
    }

    /// <summary>The dialog windows of the system (Win32 class <c>#32770</c>) that this process shows.</summary>
    private static class SystemDialogs
    {
        private const uint WM_COMMAND = 0x0111;
        private const int IDCANCEL = 2;

        public static HashSet<nint> Find()
        {
            HashSet<nint> found = [];
            uint process = (uint)Environment.ProcessId;
            EnumWindows((window, _) =>
            {
                StringBuilder name = new(64);
                if (IsWindowVisible(window) && GetWindowThreadProcessId(window, out uint owner) != 0 && owner == process
                    && GetClassName(window, name, name.Capacity) > 0 && name.ToString() == "#32770")
                {
                    found.Add(window);
                }

                return true;
            }, 0);
            return found;
        }

        public static string Title(nint window)
        {
            StringBuilder title = new(256);
            GetWindowText(window, title, title.Capacity);
            return title.ToString();
        }

        public static void Cancel(nint window) => PostMessage(window, WM_COMMAND, IDCANCEL, 0);

        private delegate bool EnumWindowsProc(nint window, nint parameter);

        [DllImport("user32.dll")]
        private static extern bool EnumWindows(EnumWindowsProc callback, nint parameter);

        [DllImport("user32.dll")]
        private static extern bool IsWindowVisible(nint window);

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(nint window, out uint processId);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetClassName(nint window, StringBuilder name, int capacity);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetWindowText(nint window, StringBuilder text, int capacity);

        [DllImport("user32.dll")]
        private static extern bool PostMessage(nint window, uint message, nint wParam, nint lParam);
    }

    [Fact]
    public async Task WithNativeDialogsOff_TheFontDialogIsStreamedAsBefore()
    {
        (TestClient client, int documentId, _) = await OpenAsync("ColorsForm");
        await using (client)
        {
            JsonElement opened = await CallAsync(client, "property/openEditor", new { documentId, componentIds = new[] { "titleLabel" }, name = "Font" });
            Assert.False(opened.GetProperty("native").GetBoolean());
            Assert.True(opened.GetProperty("size").GetProperty("width").GetInt32() > 0);
            await CallAsync(client, "document/close", new { documentId = opened.GetProperty("editorDocumentId").GetInt32() });
            Assert.False(Params(await client.WaitForNotificationAsync("editor/closed")).GetProperty("committed").GetBoolean());
        }
    }

    /// <summary>
    ///  A streamed image editor (no native dialogs): Import... opens the Open dialog, streamed over the editor as its
    ///  popups are (surface/popups); Cancel there, then in the editor, writes nothing.
    /// </summary>
    [Fact]
    public async Task AStreamedImageEditorsImport_StreamsTheOpenDialogOverIt()
    {
        (TestClient client, int documentId, _) = await OpenAsync("ImageForm");
        await using (client)
        {
            string text = Text(documentId);
            JsonElement opened = await CallAsync(client, "property/openEditor", new { documentId, componentIds = new[] { "plainButton" }, name = "Image" });
            Assert.False(opened.GetProperty("native").GetBoolean());
            int editorId = opened.GetProperty("editorDocumentId").GetInt32();
            JsonElement size = opened.GetProperty("size");
            await CallAsync(client, "viewport/set", new { documentId = editorId, zoom = 1.0, dpr = 1.0, scrollX = 0, scrollY = 0, width = size.GetProperty("width").GetInt32(), height = size.GetProperty("height").GetInt32() });
            Assert.False(await UiThread.Current.InvokeAsync(() => Editor().Controls.Find("importPath", true).Single().Visible));

            client.Notifications.Clear();
            UiThread.Current.Post(() => ((Button)Editor().Controls.Find("localImport", true).Single()).PerformClick());
            Form? open = null;
            for (int i = 0; i < 200 && open is null; i++)
            {
                await Task.Delay(25);
                open = await UiThread.Current.InvokeAsync(() => Application.OpenForms.Cast<Form>().LastOrDefault(f => f.GetType().Name == "NTFileDialogForm" && f.Visible));
            }

            Assert.NotNull(open);
            // Announced to the page as a popup of the editor: its surface over the editor's.
            JsonElement popups = Params(await client.WaitForNotificationAsync("surface/popups"));
            Assert.Equal(editorId, popups.GetProperty("documentId").GetInt32());
            Assert.NotEmpty(popups.GetProperty("popups").EnumerateArray());

            await UiThread.Current.InvokeAsync(() => open!.DialogResult = DialogResult.Cancel);
            await Task.Delay(300);
            client.Notifications.Clear();
            await CallAsync(client, "document/close", new { documentId = editorId });
            Assert.False(Params(await client.WaitForNotificationAsync("editor/closed")).GetProperty("committed").GetBoolean());
            Assert.Equal(text, Text(documentId));
        }

        static Form Editor() => Application.OpenForms.Cast<Form>().First(f => f.Modal && !f.IsDisposed && f.Text == "Select Resource");
    }
}
