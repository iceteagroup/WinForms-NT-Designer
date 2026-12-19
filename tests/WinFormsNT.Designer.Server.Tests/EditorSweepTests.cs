// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.ComponentModel;
using System.Drawing;
using System.Text;
using System.Text.Json;
using System.Windows.Forms;
using WinFormsNT.Designer.Protocol.Frames;
using WinFormsNT.Designer.Serialization;
using WinFormsNT.Designer.Server.Documents;
using WinFormsNT.Designer.Server.Hosting;
using WinFormsNT.Designer.Tests.Shared;

namespace WinFormsNT.Designer.Server.Tests;

/// <summary>
///  The sweep of the editors: every form of a project is opened, and for every component every property the
///  grid shows with an editor button (a drop-down's chevron or a dialog's "…": <c>editor</c> other than "none" in
///  <c>property/list</c>, the sub-properties of an expandable one and the rows of (DataBindings) too) is opened with
///  <c>property/openEditor</c> as the page opens it, and so are the editors of the smart tag's panel (its property
///  items with an editor, and its "Edit …" methods, which ask the host for a dialog). What happened is recorded for
///  each: opened (the surface is there and its first frame shows something), refused (the reason), threw, hung,
///  blank, or left something behind (a cancelled editor that wrote, a dialog that did not close).
///  <para>
///  The corpus's outcome is a checked-in snapshot (Golden/EditorSweep.txt; UPDATE_GOLDEN=1 writes it, for review).
///  It runs when EDITOR_SWEEP=1 (it takes over a minute: the full run before a push sets it; skipped otherwise):
///  an editor that stops opening, or a new property whose editor does not open, changes it. One row per kind of
///  component, property and outcome, with the number of places it was seen at.
///  </para>
///  <para>
///  Another project is swept when EDITOR_SWEEP_PROJECT names its .csproj (the project is used where it is: give it a
///  copy); the table is written to the file EDITOR_SWEEP_REPORT names, every place listed (EDITOR_SWEEP_LOG: the
///  server's log, for a failure's stack; EDITOR_SWEEP_IN_OWNER=1: the dialogs asked for as a tool window asks).
///  The rows "no button" are not failures: properties whose <c>[Editor]</c> names an editor winforms-nt does not
///  have yet and the designer has no fallback for (request R-3, the first section of Golden/EditorAudit.txt), which
///  the grid edits as text or as a list.
///  </para>
/// </summary>
[Collection(nameof(ProjectTests))]
public sealed class EditorSweepTests
{
    private const string Token = "editor-sweep-token-0123456789abcdef01234567";

    [SweepFact("EDITOR_SWEEP")]
    public async Task TheCorpus_EveryEditorOpens_AsTheSnapshotSays()
    {
        using SampleProject sample = SampleProject.Copy("Corpus");
        Sweep sweep = await Sweep.RunAsync(sample.ProjectPath, sample.Directory);
        string actual = sweep.Summary();
        string path = Path.Combine(SampleProject.RepoRoot, "tests", "WinFormsNT.Designer.Server.Tests", "Golden", "EditorSweep.txt");
        if (Environment.GetEnvironmentVariable("UPDATE_GOLDEN") == "1")
        {
            await File.WriteAllTextAsync(path, actual);
        }

        if (Environment.GetEnvironmentVariable("EDITOR_SWEEP_REPORT") is { Length: > 0 } report && Environment.GetEnvironmentVariable("EDITOR_SWEEP_PROJECT") is not { Length: > 0 })
        {
            await File.WriteAllTextAsync(report, sweep.Details());
        }

        Assert.True(File.Exists(path), $"{path} is missing; run the tests with UPDATE_GOLDEN=1 and review it.");
        Assert.Equal((await File.ReadAllTextAsync(path)).ReplaceLineEndings("\n"), actual);
    }

    /// <summary>The sweep of the project EDITOR_SWEEP_PROJECT names (skipped without it): no editor may fail there.</summary>
    [SweepFact("EDITOR_SWEEP_PROJECT")]
    public async Task AnotherProject_EveryEditorOpens()
    {
        string project = Environment.GetEnvironmentVariable("EDITOR_SWEEP_PROJECT")!;

        Sweep sweep = await Sweep.RunAsync(project, Path.GetDirectoryName(project)!);
        if (Environment.GetEnvironmentVariable("EDITOR_SWEEP_REPORT") is { Length: > 0 } report)
        {
            await File.WriteAllTextAsync(report, sweep.Details());
        }

        Assert.True(sweep.Failures.Count == 0 && sweep.Problems.Count == 0, sweep.Summary());
    }

    /// <summary>A test of the sweep: skipped, and reported as skipped, unless the environment variable is set.</summary>
    [AttributeUsage(AttributeTargets.Method)]
    public sealed class SweepFactAttribute : FactAttribute
    {
        public SweepFactAttribute(string variable)
        {
            if (Environment.GetEnvironmentVariable(variable) is not { Length: > 0 })
            {
                Skip = $"Set {variable} to run it (the corpus's sweep takes over a minute: the full run before a push sets EDITOR_SWEEP=1).";
            }
        }
    }

    /// <summary>One editor of one place, and what happened when it was opened.</summary>
    internal sealed record Row(string Form, string Component, string ComponentType, string Via, string Property, string Kind, string Editor, string Outcome, string Detail)
    {
        public bool Failed => Outcome is not ("opened" or "refused" or "no button");
    }

    internal sealed class Sweep
    {
        private static readonly TimeSpan s_openTimeout = TimeSpan.FromSeconds(20);
        private readonly DesignerServer _server;
        private readonly string _directory;
        private int _id = 100;

        public List<Row> Rows { get; } = [];

        public List<string> Problems { get; } = [];

        public IReadOnlyList<Row> Failures => [.. Rows.Where(r => r.Failed)];

        private Sweep(DesignerServer server, string directory)
        {
            _server = server;
            _directory = directory;
        }

        public static async Task<Sweep> RunAsync(string projectPath, string directory)
        {
            // The server's log, for a failure's stack: in the file EDITOR_SWEEP_LOG names.
            string? log = Environment.GetEnvironmentVariable("EDITOR_SWEEP_LOG") is { Length: > 0 } named ? named : null;
            DesignerServer server = DesignerServer.Create(new ServerOptions { ClassicCode = true, ProjectPath = projectPath, LogLevel = log is null ? ServerLogLevel.None : ServerLogLevel.Debug, LogPath = log, Host = HostKind.Standalone }, SessionToken.Resolve(HostKind.VSCode, Token, out _)!);
            await server.StartAsync();
            try
            {
                await server.Project!.Initialized;
                Assert.True(server.Project.Current is not null, $"{projectPath} did not build.");
                Sweep sweep = new(server, directory);
                if (Environment.GetEnvironmentVariable("EDITOR_SWEEP_REPORT") is { Length: > 0 } report)
                {
                    // The rows written as the sweep goes are this run's.
                    File.WriteAllText(report + ".rows", "");
                }

                foreach (string form in Forms(directory))
                {
                    await sweep.FormAsync(form);
                }

                return sweep;
            }
            finally
            {
                await server.DisposeAsync();
            }
        }

        /// <summary>The designed classes: every X.cs beside an X.Designer.cs, by path.</summary>
        private static IEnumerable<string> Forms(string directory)
            => Directory.EnumerateFiles(directory, "*.Designer.cs", SearchOption.AllDirectories)
                .Select(f => Path.GetRelativePath(directory, f))
                // Spelled exactly: Windows's and macOS's file systems also match LowerCaseForm.designer.cs, Linux's
                // does not, and the snapshot is the same on every OS.
                .Where(f => f.EndsWith(".Designer.cs", StringComparison.Ordinal))
                .Where(f => !f.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).Any(p => p is "bin" or "obj" or "Properties"))
                .Select(f => f[..^".Designer.cs".Length] + ".cs")
                .Where(f => File.Exists(Path.Combine(directory, f)))
                .Order(StringComparer.Ordinal);

        private string Request(string method, object parameters, out int id)
        {
            id = Interlocked.Increment(ref _id);
            return JsonSerializer.Serialize(new { jsonrpc = "2.0", id, method, @params = parameters });
        }

        /// <summary>A request and its response, or null when none came in time (the connection is unusable then).</summary>
        private async Task<JsonElement?> SendAsync(TestClient client, string method, object parameters, TimeSpan? timeout = null)
        {
            await client.SendAsync(Request(method, parameters, out int id));
            try
            {
                return await client.WaitForResponseAsync(id, timeout ?? TimeSpan.FromSeconds(30));
            }
            catch (Exception ex) when (ex is TimeoutException or OperationCanceledException)
            {
                return null;
            }
        }

        private static bool Failed(JsonElement? response, out string message)
        {
            if (response is not { } r)
            {
                message = "no response";
                return true;
            }

            if (r.TryGetProperty("error", out JsonElement error))
            {
                message = $"{error.GetProperty("code").GetInt32()}: {error.GetProperty("message").GetString()}";
                return true;
            }

            message = "";
            return false;
        }

        private async Task<(TestClient Client, int DocumentId)?> OpenAsync(string form)
        {
            TestClient client = await TestClient.ConnectAsync(_server.Port, Token);
            await client.RequestAsync(TestClient.InitializeJson);
            JsonElement? opened = await SendAsync(client, "document/open", new { path = form }, TimeSpan.FromSeconds(60));
            if (Failed(opened, out string message))
            {
                Problems.Add($"{form}: not opened ({message})");
                await client.DisposeAsync();
                return null;
            }

            return (client, opened!.Value.GetProperty("result").GetProperty("documentId").GetInt32());
        }

        private string? Text(int documentId) => _server.Documents.Find(documentId)?.File?.Editor.Text;

        private async Task FormAsync(string form)
        {
            if (await OpenAsync(form) is not { } open)
            {
                return;
            }

            (TestClient client, int documentId) = open;
            try
            {
                DesignerFile? file = _server.Documents.Find(documentId)?.File;
                if (file?.Design is null)
                {
                    Problems.Add($"{form}: no design");
                    return;
                }

                (string Id, string Type)[] components = await Core.Platform.UiThread.Current.InvokeAsync(() =>
                {
                    LoadedDesign design = file.Design!;
                    List<(string, string)> all = [(design.Code.ClassName, design.Root.GetType().FullName!)];
                    foreach (IComponent component in design.Container.Components)
                    {
                        if (component != design.Root && component.Site?.Name is { } name)
                        {
                            all.Add((name, component.GetType().FullName!));
                            if (component is Control control)
                            {
                                // The parts (a split container's panels) are selected and have a grid too.
                                all.AddRange(control.Controls.Cast<Control>().Where(c => DesignGeometry.IsPart(design, c)).Select(c => (DesignGeometry.Name(design, c)!, c.GetType().FullName!)));
                            }
                        }
                    }

                    return all.ToArray();
                });

                foreach ((string id, string type) in components)
                {
                    List<(string Via, string Name, string Kind)> editors = [];
                    JsonElement? listed = await SendAsync(client, "property/list", new { documentId, componentIds = new[] { id } });
                    if (Failed(listed, out string listError))
                    {
                        Problems.Add($"{form}: property/list of {id}: {listError}");
                    }
                    else
                    {
                        Collect(listed!.Value.GetProperty("result").GetProperty("properties"), "grid", editors);

                        // The rows without a button whose [Editor] names one (winforms-nt has no such editor, and the
                        // designer no fallback for it): listed, so that the table says what cannot be opened at all.
                        Dictionary<string, string> named = await NamedWithoutAsync(file, id);
                        foreach (JsonElement item in listed.Value.GetProperty("result").GetProperty("properties").EnumerateArray())
                        {
                            if (item.GetProperty("editor").GetString() == "none" && named.TryGetValue(item.GetProperty("name").GetString()!, out string? names))
                            {
                                string how = item.GetProperty("isReadOnly").GetBoolean() ? "read-only"
                                    : item.TryGetProperty("standardValues", out JsonElement values) && values.ValueKind == JsonValueKind.Array ? "a list of values"
                                    : "typed";
                                bool parts = item.TryGetProperty("children", out JsonElement children) && children.ValueKind == JsonValueKind.Array && children.GetArrayLength() > 0;
                                Add(new Row(form, id, type, "grid", item.GetProperty("name").GetString()!, "none", names, "no button", how + (parts ? ", its parts" : "")));
                            }
                        }
                    }

                    List<(string Id, string Name)> methods = [];
                    JsonElement? actions = await SendAsync(client, "action/list", new { documentId, componentId = id });
                    if (!Failed(actions, out _))
                    {
                        foreach (JsonElement item in actions!.Value.GetProperty("result").GetProperty("items").EnumerateArray())
                        {
                            if (item.TryGetProperty("property", out JsonElement p) && p.ValueKind == JsonValueKind.Object && p.GetProperty("editor").GetString() is { } kind and not "none")
                            {
                                editors.Add(("smart tag", p.GetProperty("name").GetString()!, kind));
                            }
                            else if (item.GetProperty("kind").GetString() == "method" && item.GetProperty("displayName").GetString() is { } display && display.StartsWith("Edit ", StringComparison.Ordinal))
                            {
                                methods.Add((item.GetProperty("id").GetString()!, display));
                            }
                        }
                    }

                    foreach ((string via, string name, string kind) in editors)
                    {
                        string editor = await EditorNameAsync(file, id, name);
                        if (await AttemptAsync(() => OpenEditorAsync(client, documentId, id, name, kind)) is not { } result)
                        {
                            return;
                        }

                        Add(new Row(form, id, type, via, name, kind, editor, result.Outcome, result.Detail));
                    }

                    foreach ((string actionId, string display) in methods)
                    {
                        if (await AttemptAsync(() => InvokeEditorAsync(client, documentId, id, actionId)) is not { } result)
                        {
                            return;
                        }

                        Add(new Row(form, id, type, "smart tag", display, "method", "", result.Outcome, result.Detail));
                    }
                }

                // One place: an outcome that left the connection or the UI thread held (a time-out, a lost
                // connection) closes what is open and opens the form again; such a place is tried once more before
                // it is recorded (a slow machine is not a failing editor), and what the second try says is kept.
                // Null when the form cannot be opened again.
                async Task<(string Outcome, string Detail)?> AttemptAsync(Func<Task<(string Outcome, string Detail, bool Usable)>> run)
                {
                    for (int attempt = 1; ; attempt++)
                    {
                        (string outcome, string detail, bool usable) = await GuardedAsync(run);
                        if (usable)
                        {
                            return (outcome, detail);
                        }

                        await client.DisposeAsync();
                        await CloseDialogsAsync();
                        if (await OpenAsync(form) is not { } again)
                        {
                            Add(new Row(form, "", "", "", "", "", "", outcome, detail));
                            return null;
                        }

                        (client, documentId) = again;
                        file = _server.Documents.Find(documentId)!.File!;
                        if (attempt == 2)
                        {
                            return (outcome, detail + " (twice)");
                        }
                    }
                }
            }
            finally
            {
                await client.DisposeAsync();
            }
        }

        /// <summary>An editor's run; a connection the server ended (or any other failure of the exchange) is its outcome, not the sweep's end.</summary>
        private static async Task<(string Outcome, string Detail, bool Usable)> GuardedAsync(Func<Task<(string Outcome, string Detail, bool Usable)>> run)
        {
            try
            {
                return await run();
            }
            catch (Exception ex) when (ex is not (OutOfMemoryException or Xunit.Sdk.XunitException))
            {
                return ("connection lost", $"{ex.GetType().Name}: {ex.GetBaseException().Message}", false);
            }
        }

        /// <summary>Keeps a row, and writes it at once beside the report (a sweep that does not end still says where it was).</summary>
        private void Add(Row row)
        {
            Rows.Add(row);
            if (Environment.GetEnvironmentVariable("EDITOR_SWEEP_REPORT") is { Length: > 0 } report)
            {
                File.AppendAllText(report + ".rows", string.Join(" | ", row.Form, row.Component, row.Via, row.Property, row.Outcome, row.Detail.ReplaceLineEndings(" ")) + Environment.NewLine);
            }
        }

        /// <summary>The rows with an editor button, the sub-properties' too.</summary>
        private static void Collect(JsonElement items, string via, List<(string Via, string Name, string Kind)> editors)
        {
            foreach (JsonElement item in items.EnumerateArray())
            {
                if (item.GetProperty("editor").GetString() is { } kind and not "none")
                {
                    editors.Add((via, item.GetProperty("name").GetString()!, kind));
                }

                if (item.TryGetProperty("children", out JsonElement children) && children.ValueKind == JsonValueKind.Array)
                {
                    Collect(children, via, editors);
                }
            }
        }

        /// <summary>The browsable properties of a component whose [Editor] names a type editor, and the name.</summary>
        private static Task<Dictionary<string, string>> NamedWithoutAsync(DesignerFile file, string componentId)
            => Core.Platform.UiThread.Current.InvokeAsync(() =>
            {
                Dictionary<string, string> named = new(StringComparer.Ordinal);
                LoadedDesign design = file.Design!;
                if ((componentId == design.Code.ClassName ? design.Root : design.Find(componentId)) is { } component)
                {
                    foreach (PropertyDescriptor property in TypeDescriptor.GetProperties(component, [BrowsableAttribute.Yes]))
                    {
                        if (EditorCatalog.NamedEditor(property) is { } name)
                        {
                            named[property.Name] = name;
                        }
                    }
                }

                return named;
            });

        /// <summary>The editor the catalog resolves for a property of the component ("" for a row that is not one: a binding's, a sub-property's).</summary>
        private static Task<string> EditorNameAsync(DesignerFile file, string componentId, string name)
            => Core.Platform.UiThread.Current.InvokeAsync(() =>
            {
                try
                {
                    LoadedDesign design = file.Design!;
                    IComponent? component = componentId == design.Code.ClassName ? design.Root : design.Find(componentId);
                    if (component is null || TypeDescriptor.GetProperties(component)[name] is not { } property)
                    {
                        return "";
                    }

                    ResolvedEditor resolved = EditorCatalog.Resolve(component, property);
                    return $"{resolved.Name} ({resolved.Source})";
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    return $"? {ex.GetBaseException().Message}";
                }
            });

        private async Task<(string Outcome, string Detail, bool Usable)> OpenEditorAsync(TestClient client, int documentId, string componentId, string name, string kind)
        {
            // A tool window's grid (Visual Studio's, VS Code's side panel) asks for a dialog in the designer's page
            //; the page's own grid for every editor where it is. EDITOR_SWEEP_IN_OWNER=1 sweeps the first way.
            bool inOwner = kind == "modal" && Environment.GetEnvironmentVariable("EDITOR_SWEEP_IN_OWNER") == "1";
            string? before = Text(documentId);
            client.Notifications.Clear();
            client.Frames.Clear();
            JsonElement? opened = await SendAsync(client, "property/openEditor", new { documentId, componentIds = new[] { componentId }, name, inOwner }, s_openTimeout);
            if (opened is null)
            {
                return ("hung", "no answer to property/openEditor in " + s_openTimeout.TotalSeconds + " s", false);
            }

            if (Failed(opened, out string message))
            {
                // -32603 is a failure inside the editor; the others are the host's refusals, with their reason.
                return (message.StartsWith("-32603", StringComparison.Ordinal) ? "threw" : "refused", message, true);
            }

            JsonElement result = opened.Value.GetProperty("result");
            int editorId = result.GetProperty("editorDocumentId").GetInt32();
            return await ShownAsync(client, documentId, editorId, result.GetProperty("size"), before);
        }

        /// <summary>A smart tag's "Edit …" method: the dialog it asks the host for is shown in the page (<c>editor/shown</c>).</summary>
        private async Task<(string Outcome, string Detail, bool Usable)> InvokeEditorAsync(TestClient client, int documentId, string componentId, string actionId)
        {
            string? before = Text(documentId);
            client.Notifications.Clear();
            client.Frames.Clear();
            JsonElement? invoked = await SendAsync(client, "action/invoke", new { documentId, componentId, actionId }, s_openTimeout);
            if (invoked is null)
            {
                return ("hung", "no answer to action/invoke in " + s_openTimeout.TotalSeconds + " s", false);
            }

            if (Failed(invoked, out string message))
            {
                return (message.StartsWith("-32603", StringComparison.Ordinal) ? "threw" : "refused", message, true);
            }

            JsonElement shown;
            try
            {
                shown = (await client.WaitForNotificationAsync("editor/shown", TimeSpan.FromSeconds(5))).GetProperty("params");
            }
            catch (Exception ex) when (ex is TimeoutException or OperationCanceledException)
            {
                return ("nothing shown", "no editor/shown after the method", false);
            }

            return await ShownAsync(client, documentId, shown.GetProperty("editorDocumentId").GetInt32(), shown.GetProperty("size"), before);
        }

        /// <summary>An editor that answered: its first frame, what it shows, and its end when the page cancels it.</summary>
        private async Task<(string Outcome, string Detail, bool Usable)> ShownAsync(TestClient client, int documentId, int editorId, JsonElement size, string? before)
        {
            double width = size.GetProperty("width").GetDouble(), height = size.GetProperty("height").GetDouble();
            string outcome = "opened", detail = "";
            if (width < 8 || height < 8)
            {
                (outcome, detail) = ("blank", $"a surface of {width} x {height}");
            }

            if (Failed(await SendAsync(client, "viewport/set", new { documentId = editorId, zoom = 1, dpr = 1, scrollX = 0, scrollY = 0, width, height }), out string viewport))
            {
                (outcome, detail) = ("no surface", "viewport/set: " + viewport);
            }
            else if (outcome == "opened")
            {
                // The first frame, as the page waits for it.
                try
                {
                    DateTime deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
                    while (true)
                    {
                        Frame frame = Frame.Decode(await client.ReceiveFrameAsync(Left(deadline)));
                        if (frame.DocumentId == (uint)editorId && frame.Rects.Count > 0)
                        {
                            break;
                        }
                    }
                }
                catch (Exception ex) when (ex is TimeoutException or OperationCanceledException)
                {
                    return ("no frame", "no frame of the editor in 10 s", false);
                }

                // Something is drawn: more than one color on the surface.
                if (_server.Documents.Find(editorId) is { } surface)
                {
                    Size pixels = surface.Pixels.Size;
                    byte[] rgba = new byte[Math.Max(1, pixels.Width * pixels.Height * 4)];
                    await Core.Platform.UiThread.Current.InvokeAsync(() => surface.Pixels.CopyTo(new Rectangle(Point.Empty, pixels), rgba));
                    HashSet<int> colors = [];
                    for (int i = 0; i + 3 < rgba.Length && colors.Count < 3; i += 4)
                    {
                        colors.Add(BitConverter.ToInt32(rgba, i));
                    }

                    if (colors.Count < 2)
                    {
                        (outcome, detail) = ("blank", $"one color on a surface of {pixels.Width} x {pixels.Height}");
                    }
                }
            }

            // The page's cancel (Escape, a click outside): the editor's document is closed, and the editor says so.
            if (Failed(await SendAsync(client, "document/close", new { documentId = editorId }), out string close))
            {
                return (outcome == "opened" ? "not closed" : outcome, (detail + " document/close: " + close).Trim(), false);
            }

            try
            {
                DateTime deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
                while (true)
                {
                    JsonElement closed = (await client.WaitForNotificationAsync("editor/closed", Left(deadline))).GetProperty("params");
                    if (closed.GetProperty("editorDocumentId").GetInt32() == editorId)
                    {
                        if (closed.GetProperty("committed").GetBoolean() && outcome == "opened")
                        {
                            (outcome, detail) = ("wrote", "cancelled, and closed as committed");
                        }

                        break;
                    }
                }
            }
            catch (Exception ex) when (ex is TimeoutException or OperationCanceledException)
            {
                return (outcome == "opened" ? "not closed" : outcome, (detail + " no editor/closed after the cancel").Trim(), false);
            }

            if (outcome == "opened" && !string.Equals(before, Text(documentId), StringComparison.Ordinal))
            {
                (outcome, detail) = ("wrote", "cancelled, and the source changed");
            }

            return (outcome, detail, true);
        }

        /// <summary>The time left until <paramref name="deadline"/>, a moment at least.</summary>
        private static TimeSpan Left(DateTime deadline) => deadline - DateTime.UtcNow > TimeSpan.Zero ? deadline - DateTime.UtcNow : TimeSpan.FromMilliseconds(1);

        /// <summary>Closes the dialogs an editor left open (so that the next one is not opened over them).</summary>
        private static async Task CloseDialogsAsync()
        {
            Task closing = Core.Platform.UiThread.Current.InvokeAsync(() =>
            {
                foreach (Form form in Application.OpenForms.Cast<Form>().Where(f => f.Modal && !f.IsDisposed).Reverse().ToArray())
                {
                    form.DialogResult = DialogResult.Cancel;
                    form.Close();
                }
            });
            await Task.WhenAny(closing, Task.Delay(TimeSpan.FromSeconds(5)));
        }

        private static string Short(string type) => type.StartsWith("System.Windows.Forms.", StringComparison.Ordinal) ? type["System.Windows.Forms.".Length..] : type;

        /// <summary>
        ///  The table by kind: component type, where, property, button, editor, outcome, and the number of places; the
        ///  failures first, each with what was said at its first place.
        /// </summary>
        public string Summary()
        {
            StringBuilder text = new();
            text.Append("# The editors of the designed forms, opened one by one (EditorSweepTests; UPDATE_GOLDEN=1 writes this file).\n");
            text.Append("# component type | where | property | button | editor | outcome | places\n");
            foreach (string problem in Problems)
            {
                text.Append("! ").Append(problem).Append('\n');
            }

            var groups = Rows.GroupBy(r => (Type: Short(r.ComponentType), r.Via, r.Property, r.Kind, r.Editor, r.Outcome, Detail: r.Outcome == "opened" ? "" : Generic(r.Detail, r.Component)))
                .OrderBy(g => g.First().Failed ? 0 : g.Key.Outcome == "refused" ? 1 : g.Key.Outcome == "no button" ? 2 : 3).ThenBy(g => g.Key.Type, StringComparer.Ordinal).ThenBy(g => g.Key.Via, StringComparer.Ordinal).ThenBy(g => g.Key.Property, StringComparer.Ordinal).ThenBy(g => g.Key.Kind, StringComparer.Ordinal).ThenBy(g => g.Key.Editor, StringComparer.Ordinal).ThenBy(g => g.Key.Outcome, StringComparer.Ordinal).ThenBy(g => g.Key.Detail, StringComparer.Ordinal);
            foreach (var group in groups)
            {
                text.Append(string.Join(" | ", group.Key.Type, group.Key.Via, group.Key.Property, group.Key.Kind, group.Key.Editor, group.Key.Outcome, group.Count()));
                if (group.Key.Outcome != "opened")
                {
                    text.Append(" | ").Append(group.Key.Detail);
                }

                text.Append('\n');
            }

            return text.ToString();
        }

        /// <summary>A message without the name of the place it was said at (one row stands for all its places).</summary>
        private static string Generic(string detail, string component) => detail.Replace(component, "{component}", StringComparison.Ordinal).ReplaceLineEndings(" ");

        /// <summary>Every place: form, component, and the row's columns.</summary>
        public string Details()
        {
            StringBuilder text = new();
            foreach (string problem in Problems)
            {
                text.Append("! ").Append(problem).Append('\n');
            }

            foreach (Row row in Rows.OrderBy(r => r.Failed ? 0 : r.Outcome == "refused" ? 1 : r.Outcome == "no button" ? 2 : 3))
            {
                text.Append(string.Join(" | ", row.Form, row.Component, Short(row.ComponentType), row.Via, row.Property, row.Kind, row.Editor, row.Outcome, row.Detail.ReplaceLineEndings(" "))).Append('\n');
            }

            return text.ToString();
        }
    }
}
