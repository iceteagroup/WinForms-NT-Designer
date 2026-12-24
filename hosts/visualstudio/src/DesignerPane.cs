// The designer as a Visual Studio editor (Phase 12): a WebView2 that shows the web client, served by the
// project's designer server; the form's text buffers stay the truth (FormBuffers), saving and the Edit menu's commands
// go through this pane.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Microsoft.VisualStudio;
using Microsoft.VisualStudio.OLE.Interop;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;
using Microsoft.VisualStudio.TextManager.Interop;
using Microsoft.Web.WebView2.Wpf;
using Newtonsoft.Json.Linq;
using Constants = Microsoft.VisualStudio.OLE.Interop.Constants;

namespace WinFormsNT.Designer.VisualStudio
{
    internal sealed class DesignerPane : WindowPane, IOleCommandTarget, IVsRunningDocTableEvents, IVsDocOutlineProvider
    {
        private static readonly Dictionary<uint, string> s_editCommands = new Dictionary<uint, string>
        {
            [(uint)VSConstants.VSStd97CmdID.Undo] = "edit.undo",
            [(uint)VSConstants.VSStd97CmdID.Redo] = "edit.redo",
            // The standard toolbar's Undo and Redo (the buttons with the list).
            [(uint)VSConstants.VSStd97CmdID.MultiLevelUndo] = "edit.undo",
            [(uint)VSConstants.VSStd97CmdID.MultiLevelRedo] = "edit.redo",
            // The Layout toolbar and the Format menu.
            [(uint)VSConstants.VSStd97CmdID.AlignLeft] = "format.alignLefts",
            [(uint)VSConstants.VSStd97CmdID.AlignVerticalCenters] = "format.alignCenters",
            [(uint)VSConstants.VSStd97CmdID.AlignRight] = "format.alignRights",
            [(uint)VSConstants.VSStd97CmdID.AlignTop] = "format.alignTops",
            [(uint)VSConstants.VSStd97CmdID.AlignHorizontalCenters] = "format.alignMiddles",
            [(uint)VSConstants.VSStd97CmdID.AlignBottom] = "format.alignBottoms",
            [(uint)VSConstants.VSStd97CmdID.AlignToGrid] = "format.alignToGrid",
            [(uint)VSConstants.VSStd97CmdID.SizeToGrid] = "format.sizeToGrid",
            [(uint)VSConstants.VSStd97CmdID.SizeToControlWidth] = "format.makeSameWidth",
            [(uint)VSConstants.VSStd97CmdID.SizeToControlHeight] = "format.makeSameHeight",
            [(uint)VSConstants.VSStd97CmdID.SizeToControl] = "format.makeSameSize",
            [(uint)VSConstants.VSStd97CmdID.HorizSpaceMakeEqual] = "format.horizontalSpacingEqual",
            [(uint)VSConstants.VSStd97CmdID.HorizSpaceIncrease] = "format.horizontalSpacingIncrease",
            [(uint)VSConstants.VSStd97CmdID.HorizSpaceDecrease] = "format.horizontalSpacingDecrease",
            [(uint)VSConstants.VSStd97CmdID.HorizSpaceConcatenate] = "format.horizontalSpacingRemove",
            [(uint)VSConstants.VSStd97CmdID.VertSpaceMakeEqual] = "format.verticalSpacingEqual",
            [(uint)VSConstants.VSStd97CmdID.VertSpaceIncrease] = "format.verticalSpacingIncrease",
            [(uint)VSConstants.VSStd97CmdID.VertSpaceDecrease] = "format.verticalSpacingDecrease",
            [(uint)VSConstants.VSStd97CmdID.VertSpaceConcatenate] = "format.verticalSpacingRemove",
            [(uint)VSConstants.VSStd97CmdID.CenterHorizontally] = "format.centerHorizontally",
            [(uint)VSConstants.VSStd97CmdID.CenterVertically] = "format.centerVertically",
            [(uint)VSConstants.VSStd97CmdID.BringToFront] = "format.bringToFront",
            [(uint)VSConstants.VSStd97CmdID.SendToBack] = "format.sendToBack",
            [(uint)VSConstants.VSStd97CmdID.TabOrder] = "view.tabOrder",
            [(uint)VSConstants.VSStd97CmdID.LockControls] = "format.lockControls",
            [(uint)VSConstants.VSStd97CmdID.Cut] = "edit.cut",
            [(uint)VSConstants.VSStd97CmdID.Copy] = "edit.copy",
            [(uint)VSConstants.VSStd97CmdID.Paste] = "edit.paste",
            [(uint)VSConstants.VSStd97CmdID.Delete] = "edit.delete",
            [(uint)VSConstants.VSStd97CmdID.SelectAll] = "edit.selectAll",
        };

        /// <summary>
        ///  The keys Visual Studio sends to an editor as commands (its designer gets them the same way): arrows,
        ///  Shift+arrows, Ctrl+arrows and Ctrl+Shift+arrows (the designer's nudge ids), Tab, Shift+Tab, Escape, Enter.
        /// </summary>
        private static readonly Dictionary<uint, string> s_keyCommands = new Dictionary<uint, string>
        {
            [(uint)VSConstants.VSStd2KCmdID.LEFT] = "edit.moveLeft",
            [(uint)VSConstants.VSStd2KCmdID.RIGHT] = "edit.moveRight",
            [(uint)VSConstants.VSStd2KCmdID.UP] = "edit.moveUp",
            [(uint)VSConstants.VSStd2KCmdID.DOWN] = "edit.moveDown",
            [(uint)VSConstants.VSStd2KCmdID.LEFT_EXT] = "edit.sizeNarrower",
            [(uint)VSConstants.VSStd2KCmdID.RIGHT_EXT] = "edit.sizeWider",
            [(uint)VSConstants.VSStd2KCmdID.UP_EXT] = "edit.sizeShorter",
            [(uint)VSConstants.VSStd2KCmdID.DOWN_EXT] = "edit.sizeTaller",
            [1224] = "edit.nudgeLeft",
            [1225] = "edit.nudgeDown",
            [1226] = "edit.nudgeRight",
            [1227] = "edit.nudgeUp",
            [1228] = "edit.nudgeTaller",
            [1229] = "edit.nudgeShorter",
            [1230] = "edit.nudgeNarrower",
            [1231] = "edit.nudgeWider",
            [(uint)VSConstants.VSStd2KCmdID.TAB] = "edit.selectNext",
            [(uint)VSConstants.VSStd2KCmdID.BACKTAB] = "edit.selectPrevious",
            [(uint)VSConstants.VSStd2KCmdID.CANCEL] = "edit.selectParent",
            [(uint)VSConstants.VSStd2KCmdID.RETURN] = "edit.defaultAction",
            [(uint)VSConstants.VSStd2KCmdID.DELETE] = "edit.delete",
            [(uint)VSConstants.VSStd2KCmdID.SELECTALL] = "edit.selectAll",
        };

        private readonly DesignerPackage _package;
        private readonly string _file;
        private readonly string? _project;
        private readonly Dictionary<string, FormBuffer> _buffers = new Dictionary<string, FormBuffer>(StringComparer.OrdinalIgnoreCase);
        private readonly TextBlock _status = new TextBlock { Margin = new Thickness(16), TextWrapping = TextWrapping.Wrap };
        private readonly Button _restart = new Button
        {
            Content = "Restart the designer",
            Margin = new Thickness(16, 0, 16, 16),
            Padding = new Thickness(12, 4, 12, 4),
            HorizontalAlignment = HorizontalAlignment.Left,
            Visibility = Visibility.Collapsed,
        };
        private WebView2? _view;
        private uint _rdtCookie;
        private RunningServer? _server;
        private bool _disposed;
        /// <summary>The latest start: an earlier one still waiting for its server lets it go.</summary>
        private int _starts;
        private DocumentOutline? _outline;
        private readonly DesignerInfoBars _infoBars;
        /// <summary>Which of the project's notices have an info bar (step 19).</summary>
        private readonly NoticeBoard _notices = new NoticeBoard();

        /// <summary>The info bar of a designer change to a file that was not applied (step 16): this, then the file.</summary>
        private const string EditNotice = "edit:";

        /// <summary>
        ///  The designer's changes that wait to be applied, in order (review): they are not applied inside the
        ///  WebView2 event that brought them (asking Visual Studio may show a dialog, and WebView2 does not take calls
        ///  from inside its own event), and a change of several files is handled as one (<see cref="EditTransaction"/>).
        ///  A file to open that comes while they wait is opened after them.
        /// </summary>
        private readonly Queue<JObject> _changes = new Queue<JObject>();
        private readonly EditTransaction _edits = new EditTransaction();
        private bool _draining;
        /// <summary>The files of the changes that were not applied or dropped: the reload sends them, with the form's own.</summary>
        private readonly HashSet<string> _rollback = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        public DesignerPane(DesignerPackage package, string file)
            : base(package)
        {
            _package = package;
            _infoBars = new DesignerInfoBars(GetService, package.Log);
            // A notice the user closed is not shown again while it stays the same.
            _infoBars.Dismissed += _notices.Dismissed;
            _file = file;
            _project = Messages.FindProject(file);
            // The status (starting, a failed start, a stopped server) in the theme's text color, with Restart under it.
            _status.SetResourceReference(TextBlock.ForegroundProperty, Microsoft.VisualStudio.PlatformUI.EnvironmentColors.ToolWindowTextBrushKey);
            // And in the environment font. Its change is how the pages hear of a new font: Visual Studio raises
            // no event for it, but the resource changes under the elements that refer to it.
            _status.SetResourceReference(TextBlock.FontFamilyProperty, VsFonts.EnvironmentFontFamilyKey);
            _status.SetResourceReference(TextBlock.FontSizeProperty, VsFonts.EnvironmentFontSizeKey);
            System.ComponentModel.DependencyPropertyDescriptor.FromProperty(TextBlock.FontFamilyProperty, typeof(TextBlock)).AddValueChanged(_status, OnEnvironmentFontChanged);
            System.ComponentModel.DependencyPropertyDescriptor.FromProperty(TextBlock.FontSizeProperty, typeof(TextBlock)).AddValueChanged(_status, OnEnvironmentFontChanged);
            _restart.Click += (_, _) => Restart();
            StackPanel status = new StackPanel();
            status.Children.Add(_status);
            status.Children.Add(_restart);
            Grid grid = new Grid();
            grid.Children.Add(status);
            Content = grid;
        }

        public string File => _file;

        /// <summary>The project the form is in (its server's), or null.</summary>
        public string? Project => _project;

        /// <summary>
        ///  The project's server exited without being stopped: the page is gone with it; the designer says so and
        ///  offers Restart. The form's changes stay in Visual Studio's buffers and go to the new server when it is ready.
        /// </summary>
        public void ServerExited(int? exitCode)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            if (_disposed || _server == null)
            {
                return;
            }

            DropPage();
            _status.Text = $"The designer server stopped unexpectedly{(exitCode is int code ? $" (exit code {code})" : "")}. The form's unsaved changes are kept; the WinForms NT Designer output pane may say why.";
            _restart.Visibility = Visibility.Visible;
        }

        /// <summary>The configuration the designer's server builds the project in, or null while it has none.</summary>
        public string? Configuration => _server?.Configuration;

        /// <summary>
        ///  The project's active configuration or a start option (step 13) changed: the page lets go of the old
        ///  server (the package stops it) and the designer starts again on the new one. The form's changes stay in the
        ///  buffers. <paramref name="reason"/> says what changed (<see cref="RestartPlan.Reason"/>).
        /// </summary>
        public void ServerRestarts(string reason) => StartAgain($"{reason}: the designer starts again on its new server...");

        /// <summary>
        ///  The project did not build when the form was loaded (WFD3005, step 19): the form is shown without the
        ///  project's own types, and a build made since is not loaded by itself (the server watches the outputs of a
        ///  build it has loaded).
        /// </summary>
        public bool ProjectNotBuilt { get; private set; }

        /// <summary>
        ///  Visual Studio built the project the form did not have a build of (step 19): the designer opens the form
        ///  again, on the same server, which loads that build. The form's changes stay in the buffers.
        /// </summary>
        public void ProjectBuilt() => StartAgain("The project was built: the designer loads the form again...", keepDismissed: true);

        /// <summary>
        ///  The page is dropped and the designer starts again (its server may be a new one), saying why meanwhile. With
        ///  <paramref name="keepDismissed"/> an info bar the user closed stays closed when the new page says the same.
        /// </summary>
        private void StartAgain(string status, bool keepDismissed = false)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            if (_disposed)
            {
                return;
            }

            DropPage(keepDismissed);
            _restart.Visibility = Visibility.Collapsed;
            _status.Text = status;
            _package.JoinableTaskFactory.RunAsync(StartAsync).FileAndForget("WinFormsNT.Designer/StartAgain");
        }

        /// <summary>The page is gone with its server: the status shows instead.</summary>
        private void DropPage(bool keepDismissed = false)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            DocumentId = null;
            _server = null;
            // Its selection leaves the status bar with it (step 21), and its build's progress the background tasks.
            SelectionText = null;
            _package.OnSelectionText(this);
            _package.Builds.Set(this, null, false);
            // Its changes that still wait are of a designer that is gone: the buffers are what the next page opens with.
            _changes.Clear();
            _edits.Reset();
            _rollback.Clear();
            // What the page said goes with it (step 19): the next page says it again.
            _package.ErrorList.Remove(this);
            ProjectNotBuilt = false;
            _notices.Clear(keepDismissed);
            _infoBars.Clear();
            if (_view != null)
            {
                ((Grid)Content).Children.Remove(_view);
                _view.Dispose();
                _view = null;
            }
        }

        /// <summary>Starts the designer again (a new server when the project's has exited).</summary>
        private void Restart()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            _restart.Visibility = Visibility.Collapsed;
            _package.JoinableTaskFactory.RunAsync(StartAsync).FileAndForget("WinFormsNT.Designer/Restart");
        }

        /// <summary>The designed document's id on the server, once the client is ready.</summary>
        public int? DocumentId { get; private set; }

        public string Theme { get; private set; } = "dark";

        /// <summary>A tool window's page attached to this designer, or null before the client is ready.</summary>
        public string? ToolWindowUrl(string kind)
            => _server == null || DocumentId == null ? null : Messages.ToolWindowUrl(_server.Port, kind, DocumentId.Value, Theme, _server.Token);

        protected override void Initialize()
        {
            base.Initialize();
            ThreadHelper.ThrowIfNotOnUIThread();
            IVsRunningDocumentTable rdt = (IVsRunningDocumentTable)GetService(typeof(SVsRunningDocumentTable));
            rdt.AdviseRunningDocTableEvents(this, out _rdtCookie);
            _package.OnOpened(this);
            _package.JoinableTaskFactory.RunAsync(StartAsync).FileAndForget("WinFormsNT.Designer/Start");
        }

        private async Task StartAsync()
        {
            await _package.JoinableTaskFactory.SwitchToMainThreadAsync();
            if (_project == null)
            {
                _status.Text = "This file is not in a .NET project (no .csproj or .vbproj above it).";
                return;
            }

            _status.Text = $"Starting the designer for {Path.GetFileName(_project)}...";
            int start = ++_starts;
            try
            {
                // The form's files, its XAML file and its culture files (F.it.resx): what is typed in them reaches the designer.
                foreach (string path in Messages.DesignFiles(_file).Concat(Messages.CultureFiles(_file)))
                {
                    Buffer(path);
                }

                Theme = WebViews.Theme();
                StartOptions options = _package.StartOptionsOf(_project);
                RunningServer server = await _package.Servers.GetAsync(_project, options);
                await _package.JoinableTaskFactory.SwitchToMainThreadAsync();
                if (_disposed || start != _starts)
                {
                    // Closed while its server started, or started again since (the configuration changed): no page.
                    return;
                }

                _server = server;
                if (!_server.Options.Equals(options))
                {
                    // The project's server was started in another configuration or with other options (step 13):
                    // it restarts with these, and this designer with it.
                    _package.RequestConfigurationCheck();
                }

                _view = WebViews.Create(OnMessage, "Designer");
                ((Grid)Content).Children.Add(_view);
                WebViews.Navigate(_view, Messages.EditorUrl(_server.Port, _file, Theme, panelsHidden: true, _server.Token), "Designer");
            }
            catch (Exception e)
            {
                await _package.JoinableTaskFactory.SwitchToMainThreadAsync();
                if (start != _starts)
                {
                    // A start that was replaced (its server was stopped for a configuration change).
                    return;
                }

                _status.Text = $"The designer could not start: {e.Message}";
                _restart.Visibility = _disposed ? Visibility.Collapsed : Visibility.Visible;
                _package.Log(e.ToString());
            }
        }

        public void Post(string json) => WebViews.Post(_view, json);

        /// <summary>This designer became the active editor (the MCP tools and the tool windows follow it).</summary>
        public void PostActive() => Post(Messages.Active());

        /// <summary>The page's primary selection as the status bar shows it (step 21); null: nothing selected, or no page.</summary>
        internal string? SelectionText { get; private set; }

        /// <summary>Visual Studio's theme changed: the page follows it, and the tool windows' pages are asked for in it.</summary>
        public void SetTheme(string theme)
        {
            Theme = theme;
            // With the theme, its colors and font: the page's panels take them.
            string message = WebViews.ThemeMessage();
            Post(message);
            _outline?.Post(message);
        }

        private FormBuffer Buffer(string path)
        {
            if (!_buffers.TryGetValue(path, out FormBuffer? buffer))
            {
                buffer = FormBuffer.Open(path, Post);
                _buffers[path] = buffer;
            }

            return buffer;
        }

        private void OnMessage(string json)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            try
            {
                Handle(json);
            }
            catch (Exception e)
            {
                _package.Log($"Designer message: {e}");
            }
        }

        private void Handle(string json)
        {
            JObject? message = Messages.ToHost(json);
            switch ((string?)message?["type"])
            {
                case "viewReady":
                    // Visual Studio has loaded the designer's own file by now: what is typed in it from here on reaches the
                    // designer, also when its page is an error page.
                    foreach (FormBuffer buffer in _buffers.Values)
                    {
                        buffer.FindBuffer();
                    }

                    // The page asks for Visual Studio's look before its document is open.
                    Post(WebViews.ThemeMessage());
                    // A page from its start: the build line its last page left (a page loaded again while its build
                    // ran) is no page's any more, and neither is its notice. The new page says its own next.
                    _package.Builds.Set(this, null, false);
                    _infoBars.Remove(PageNotice);
                    _notice = null;
                    break;
                case "ready":
                    DocumentId = (int)message!["documentId"]!;
                    _package.Log($"{Path.GetFileName(_file)}: the designer is ready (document {DocumentId}); its files: {string.Join(", ", _buffers.Values.Select(b => Path.GetFileName(b.Path) + (b.Buffer != null ? " (buffer)" : System.IO.File.Exists(b.Path) ? " (disk)" : " (none)")))}.");
                    _status.Text = "";
                    // A theme change while the page loaded was not heard (it listens from now on): it gets the current one.
                    SetTheme(WebViews.Theme());
                    // The page, and maybe its server, are new: the host's state again.
                    _package.PostHostState(this);
                    // Buffers edited and not saved: the designer opened the files on disk.
                    foreach (FormBuffer buffer in _buffers.Values.Where(b => b.Buffer != null && System.IO.File.Exists(b.Path) && b.Text != System.IO.File.ReadAllText(b.Path)))
                    {
                        buffer.SendReload();
                    }

                    _package.OnReady(this);
                    _outline?.Update();
                    break;
                case "sourceChanged":
                    // Applied after this event, in order (ApplyChange).
                    _changes.Enqueue(message!);
                    if (!_draining)
                    {
                        _draining = true;
                        _package.JoinableTaskFactory.RunAsync(DrainChangesAsync).FileAndForget("WinFormsNT.Designer/Changes");
                    }

                    break;
                case "openFile":
                    if (_draining)
                    {
                        // After the changes that came before it: a new event handler's line is in the text of
                        // its change, which may still wait to be applied.
                        _changes.Enqueue(message!);
                    }
                    else
                    {
                        OpenFile((string)message!["path"]!, (int?)message["line"], (int?)message["column"]);
                    }

                    break;
                case "openDesigner":
                    OpenDesigner((string)message!["path"]!);
                    break;
                case "toolWindow":
                    _package.ShowToolWindow((string)message!["panel"]!, message["toggle"]?.Type == JTokenType.Boolean && (bool)message["toggle"]!);
                    break;
                case "diagnostics":
                    ShowProblems(Problems.Read(message!, _file, _project));
                    break;
                case "commandStates":
                    // Which of the designer's commands are enabled: Visual Studio asks QueryStatus.
                    if (DocumentId is int document && (int)message!["documentId"]! == document)
                    {
                        _enabled = new HashSet<string>(((JArray)message["enabled"]!).Select(id => (string)id!), StringComparer.Ordinal);
                        (_package.GetService<SVsUIShell, IVsUIShell>() as IVsUIShell)?.UpdateCommandUI(0);
                    }

                    break;
                case "selectionBounds":
                    // The primary selection, for the status bar (step 21): this designer's own document's only.
                    if (DocumentId is int own && (int)message!["documentId"]! == own)
                    {
                        SelectionText = Messages.SelectionText(message);
                        _package.OnSelectionText(this);
                    }

                    break;
                case "buildProgress":
                    // Where the server's build is: the page has no status line; Visual Studio's background
                    // tasks show it, with Cancel when the page can cancel it. Also before the document is open.
                    // Not from a page whose server is gone (a late message): its line was taken away with it.
                    if (_server != null)
                    {
                        _package.Builds.Set(this, (string?)message!["text"], (bool)message["cancellable"]!);
                    }

                    break;
                case "notice":
                    if (_server != null)
                    {
                        ShowNotice((string)message!["message"]!);
                    }

                    break;
                case "nativeDialog":
                    // An editor's dialog as a window of the system: modal over Visual Studio.
                    NativeDialogOwner.Own((long)message!["handle"]!, _package.Log);
                    break;
                case "noticeCleared":
                    // What the notice said is over (the request went through): its bar goes.
                    _infoBars.Remove(PageNotice);
                    _notice = null;
                    break;
                case "saveRequested":
                    // Ctrl+S in the designer, when the page has the keyboard: the form's files are saved.
                    if (_server != null)
                    {
                        SaveAll();
                    }

                    break;
                case "restart":
                    // The page lost its connection and the user asks for the designer again: the designer's
                    // own start (a new page; a new server when the project's has exited). The page's changes that
                    // still wait go with it (DropPage): the buffers are what the next page opens with.
                    if (_server != null)
                    {
                        _package.Log($"{Path.GetFileName(_file)}: the page lost its connection; the designer starts again.");
                        StartAgain("The designer lost its connection: it starts again...");
                    }

                    break;
                case "timings":
                    // Once per page (step 13).
                    _package.Log(Messages.PageTiming(_file, (int)message!["openMs"]!, (int)message["firstFrameMs"]!, (int?)message["protocolVersion"], (string?)message["serverVersion"]));
                    break;
            }
        }

        /// <summary>
        ///  The page's problems (step 19; each message replaces the ones before, also the one of a form that did not
        ///  open): the designer's own go to the Error List, and the two of the project show as info bars on this window,
        ///  "the project did not build" with Build.
        /// </summary>
        /// <summary>The info bar's key of what the page has to say (one bar: a new notice takes the last one's place).</summary>
        private const string PageNotice = "page-notice";

        /// <summary>
        ///  Something the page, or a tool window's page of this designer, has to say that nothing else shows (a
        ///  request the server refused): an info bar of the designer's window, and the output pane.
        /// </summary>
        internal void ShowNotice(string text)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            // Said once in the output pane while it stands (a request refused again and again says the same).
            if (_notice != text)
            {
                _notice = text;
                _package.Log($"{Path.GetFileName(_file)}: {text}");
            }

            _infoBars.Show(PageNotice, text);
        }

        /// <summary>The notice that was logged last and not taken away since.</summary>
        private string? _notice;

        private void ShowProblems(DesignerProblems problems)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            _package.ErrorList.Replace(this, problems.ErrorList);
            ProjectNotBuilt = problems.Notices.Any(n => n.Code == Problems.ProjectNotBuilt);
            _notices.Update(problems.Notices, out IReadOnlyList<ProjectNotice> show, out IReadOnlyList<string> remove);
            foreach (string code in remove)
            {
                _infoBars.Remove(code);
            }

            foreach (ProjectNotice notice in show)
            {
                if (notice.OffersBuild && _project is string project)
                {
                    _infoBars.Show(notice.Code, notice.Message, "Build", () => _package.BuildProject(project));
                }
                else
                {
                    _infoBars.Show(notice.Code, notice.Message);
                }
            }
        }

        /// <summary>The path, resolved, when it is in the project's folder (the only files the client may change or open).</summary>
        private string? InProject(string path)
        {
            if (_project == null)
            {
                return null;
            }

            string folder = Path.GetDirectoryName(_project)!.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            string resolved = Path.GetFullPath(Path.Combine(folder, path));
            return resolved.StartsWith(folder, StringComparison.OrdinalIgnoreCase) ? resolved : null;
        }

        /// <summary>
        ///  Applies the changes that wait, after the WebView2 event that queued them returned, on the UI thread. The ones
        ///  that wait together are one batch (Visual Studio is asked once for them). After a change that was not applied
        ///  the following ones are dropped, also those that arrive during one more turn of the UI thread (the rest of
        ///  the same change of the designer); then the files' texts go back to the designer.
        /// </summary>
        private async Task DrainChangesAsync()
        {
            try
            {
                while (true)
                {
                    await _package.JoinableTaskFactory.SwitchToMainThreadAsync(alwaysYield: true);
                    if (_changes.Count == 0)
                    {
                        if (_edits.RollingBack && !_disposed)
                        {
                            SendRollback();
                        }

                        return;
                    }

                    _edits.BeginBatch();
                    while (_changes.Count > 0)
                    {
                        JObject change = _changes.Dequeue();
                        try
                        {
                            if ((string?)change["type"] == "openFile")
                            {
                                OpenFile((string)change["path"]!, (int?)change["line"], (int?)change["column"]);
                            }
                            else
                            {
                                ApplyChange(change);
                            }
                        }
                        catch (Exception e)
                        {
                            _package.Log($"Designer change: {e}");
                        }
                    }
                }
            }
            finally
            {
                _draining = false;
            }
        }

        /// <summary>One file's edits of a designer change (a sourceChanged message).</summary>
        private void ApplyChange(JObject message)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            if (_disposed)
            {
                return;
            }

            string path = (string)message["path"]!;
            if (InProject(path) is not string file)
            {
                _package.Log($"A designer change for {path} was not applied: the file is not in the project's folder.");
                return;
            }

            FormBuffer target = Buffer(file);
            IReadOnlyList<TextEdit> edits = Messages.Edits(message);
            // Asked first, then applied (step 16): not while debugging, not when Visual Studio refuses the edit (the
            // check-out prompt, once for all the form's files), and the buffer may still cancel it.
            // Another file of the form's class is edited only when Visual Studio's text of it is the one the
            // designer changed: text typed before the designer knew the file would get the edit at the wrong place.
            bool part = !Messages.IsFollowed(_file, file);
            Func<bool>? known = part
                ? () => EditGate.PartAccepts(target.Synced, target.Text, () => System.IO.File.Exists(file) ? System.IO.File.ReadAllText(file) : null)
                : null;
            EditResult result = _edits.Apply(file, edits.Count, target.Buffer != null, _package.Debugging, FilesToAsk(file), QueryEdit, () => target.Apply(edits), known);
            // What became of the designer's change: into Visual Studio's buffer of the file, or the file
            // itself, or nowhere.
            _package.Log(result.Log);
            if (result.Applied)
            {
                target.Agree();
                _infoBars.Remove(EditNotice + file);
            }
            else
            {
                // The designer has made the change already: the reload (SendRollback) takes it back.
                _rollback.Add(file);
                if (result.Notice != null)
                {
                    _infoBars.Show(EditNotice + file, result.Notice);
                }
            }

            UpdateDirty();
        }

        /// <summary>
        ///  A change was not applied: the designer gets the texts of the form's files as Visual Studio has them (and of
        ///  the files of the changes that were not applied or dropped), so designer and Visual Studio are equal again;
        ///  from here on changes are taken again.
        /// </summary>
        private void SendRollback()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            int dropped = _edits.RolledBack();
            List<FormBuffer> buffers = _buffers.Values.Where(b => b.Buffer != null || System.IO.File.Exists(b.Path) || _rollback.Contains(b.Path)).ToList();
            _rollback.Clear();
            foreach (FormBuffer buffer in buffers)
            {
                buffer.SendReload();
            }

            _package.Log($"{Path.GetFileName(_file)}: the designer was sent {string.Join(", ", buffers.Select(b => Path.GetFileName(b.Path)))} as Visual Studio has {(buffers.Count == 1 ? "it" : "them")}{(dropped > 0 ? $"; {dropped} further change{(dropped == 1 ? " was" : "s were")} dropped" : "")}.");
        }

        /// <summary>The files Visual Studio is asked for before a change: the form's files and the changed one, those that exist (a new .resx has nothing to ask).</summary>
        private IReadOnlyList<string> FilesToAsk(string file)
            => Messages.DesignFiles(_file).Concat(new[] { file }).Distinct(StringComparer.OrdinalIgnoreCase).Where(System.IO.File.Exists).ToList();

        /// <summary>
        ///  Asks Visual Studio whether the files may be edited (step 16), in one call: for files under source control
        ///  this is the check-out, with one prompt for all of them; for a read-only file, Visual Studio's question. A
        ///  query that fails leaves the answer to the buffer's own edit (<see cref="EditGate.Query"/>).
        /// </summary>
        private EditQuery QueryEdit(IReadOnlyList<string> files)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            if (files.Count == 0 || GetService(typeof(SVsQueryEditQuerySave)) is not IVsQueryEditQuerySave2 query)
            {
                return EditQuery.Allowed;
            }

            int hr = query.QueryEditFiles(0, files.Count, files.ToArray(), null, null, out uint verdict, out uint moreInfo);
            return EditGate.Query(ErrorHandler.Failed(hr), verdict, moreInfo);
        }

        /// <summary>
        ///  View Code and event handlers: the file in Visual Studio's code editor, at a line and column (1-based) when
        ///  given. False when the file is not in the project's folder: it is not opened.
        /// </summary>
        public bool OpenFile(string path, int? line, int? column = null)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            if (InProject(path) is not string file)
            {
                return false;
            }

            VsShellUtilities.OpenDocument(_package, file, VSConstants.LOGVIEWID_Code, out _, out _, out IVsWindowFrame frame, out IVsTextView view);
            frame?.Show();
            if (view != null && line is int l && l > 0)
            {
                view.SetCaretPos(l - 1, column is int c && c > 0 ? c - 1 : 0);
                view.CenterLines(l - 1, 1);
            }

            return true;
        }

        /// <summary>
        ///  An agent's open_document (MCP): the form in this designer, as Open in Designer opens it. False when the file
        ///  is not in the project's folder: it is not opened.
        /// </summary>
        public bool OpenDesigner(string path)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            if (InProject(Messages.CodeFile(path)) is not string file)
            {
                return false;
            }

            try
            {
                VsShellUtilities.OpenDocumentWithSpecificEditor(_package, file, new Guid(Guids.EditorFactory), VSConstants.LOGVIEWID_Primary, out _, out _, out IVsWindowFrame frame);
                frame?.Show();
                return true;
            }
            catch (Exception e)
            {
                _package.Log($"{Path.GetFileName(file)} could not be opened in the designer: {e.Message}");
                return false;
            }
        }

        /// <summary>Saves the form's files (the .Designer.cs and .resx have no window of their own).</summary>
        private void SaveAll()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            _package.Log($"{Path.GetFileName(_file)}: Save from the designer saves the form's files.");
            IVsRunningDocumentTable rdt = (IVsRunningDocumentTable)GetService(typeof(SVsRunningDocumentTable));
            foreach (string path in DesignerFiles())
            {
                if (ErrorHandler.Succeeded(rdt.FindAndLockDocument((uint)_VSRDTFLAGS.RDT_NoLock, path, out _, out _, out IntPtr data, out uint cookie)) && cookie != 0)
                {
                    if (data != IntPtr.Zero)
                    {
                        System.Runtime.InteropServices.Marshal.Release(data);
                    }

                    rdt.SaveDocuments((uint)__VSRDTSAVEOPTIONS.RDTSAVEOPT_SaveIfDirty, null, VSConstants.VSITEMID_NIL, cookie);
                }
            }
        }

        /// <summary>
        ///  The tab's "*": Visual Studio shows the state of the frame's document only (the .cs), so the frame's
        ///  dirty state is overridden with that of all the form's files.
        /// </summary>
        private void UpdateDirty()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            if (GetService(typeof(SVsWindowFrame)) is IVsWindowFrame frame)
            {
                frame.SetProperty((int)__VSFPROPID2.VSFPROPID_OverrideDirtyState, Unsaved(includeOwn: true).Count > 0);
            }
        }

        /// <summary>
        ///  The files the designer changes: the form's three and every other file a change went to (another file of the
        ///  form's class; the project's resources), so that a rename's edit of one is saved, shown as unsaved
        ///  and asked about on close with the form's.
        /// </summary>
        private IReadOnlyList<string> DesignerFiles()
            => Messages.DesignFiles(_file).Concat(_buffers.Keys).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

        /// <summary>Form files changed and not saved (by default the companions: closing the designer asks to save them).</summary>
        private IReadOnlyList<string> Unsaved(bool includeOwn = false)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            List<string> unsaved = new List<string>();
            IVsRunningDocumentTable rdt = (IVsRunningDocumentTable)GetService(typeof(SVsRunningDocumentTable));
            foreach (string path in DesignerFiles().Where(f => includeOwn || !string.Equals(f, _file, StringComparison.OrdinalIgnoreCase)))
            {
                if (ErrorHandler.Succeeded(rdt.FindAndLockDocument((uint)_VSRDTFLAGS.RDT_NoLock, path, out _, out _, out IntPtr data, out _)) && data != IntPtr.Zero)
                {
                    object docData = System.Runtime.InteropServices.Marshal.GetObjectForIUnknown(data);
                    System.Runtime.InteropServices.Marshal.Release(data);
                    if (docData is IVsPersistDocData persist && ErrorHandler.Succeeded(persist.IsDocDataDirty(out int dirty)) && dirty != 0)
                    {
                        unsaved.Add(path);
                    }
                }
            }

            return unsaved;
        }

        /// <summary>The ids of the designer's enabled commands (the page's last commandStates); null until it says.</summary>
        private HashSet<string>? _enabled;

        /// <summary>Whether a designer command is enabled: as the page last said, enabled until it has.</summary>
        private bool IsEnabled(string command) => _enabled == null || _enabled.Contains(command);

        int IOleCommandTarget.QueryStatus(ref Guid group, uint count, OLECMD[] commands, IntPtr text)
        {
            if (group == VSConstants.GUID_VSStandardCommandSet97)
            {
                for (int i = 0; i < count; i++)
                {
                    if (commands[i].cmdID == (uint)VSConstants.VSStd97CmdID.SaveProjectItem || commands[i].cmdID == (uint)VSConstants.VSStd97CmdID.PropertiesWindow)
                    {
                        commands[i].cmdf = (uint)(OLECMDF.OLECMDF_SUPPORTED | OLECMDF.OLECMDF_ENABLED);
                    }
                    else if (s_editCommands.TryGetValue(commands[i].cmdID, out string? command))
                    {
                        commands[i].cmdf = (uint)(OLECMDF.OLECMDF_SUPPORTED | (IsEnabled(command) ? OLECMDF.OLECMDF_ENABLED : 0));
                    }
                    else
                    {
                        return (int)Constants.OLECMDERR_E_NOTSUPPORTED;
                    }
                }

                return VSConstants.S_OK;
            }

            if (group == VSConstants.VSStd2K)
            {
                for (int i = 0; i < count; i++)
                {
                    if (!s_keyCommands.ContainsKey(commands[i].cmdID))
                    {
                        return (int)Constants.OLECMDERR_E_NOTSUPPORTED;
                    }

                    // The keys stay the designer's (they move or select whatever the state): only the menus follow it.
                    commands[i].cmdf = (uint)(OLECMDF.OLECMDF_SUPPORTED | OLECMDF.OLECMDF_ENABLED);
                }

                return VSConstants.S_OK;
            }

            return (int)Constants.OLECMDERR_E_UNKNOWNGROUP;
        }

        int IOleCommandTarget.Exec(ref Guid group, uint id, uint options, IntPtr input, IntPtr output)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            if (group == VSConstants.GUID_VSStandardCommandSet97)
            {
                if (id == (uint)VSConstants.VSStd97CmdID.SaveProjectItem)
                {
                    SaveAll();
                    return VSConstants.S_OK;
                }

                // F4 (View > Properties Window) while the designer has focus shows its property grid.
                if (id == (uint)VSConstants.VSStd97CmdID.PropertiesWindow)
                {
                    _package.ShowToolWindow("properties");
                    return VSConstants.S_OK;
                }

                if (s_editCommands.TryGetValue(id, out string? command))
                {
                    Post(Messages.Command(command));
                    return VSConstants.S_OK;
                }

                return (int)Constants.OLECMDERR_E_NOTSUPPORTED;
            }

            if (group == VSConstants.VSStd2K && s_keyCommands.TryGetValue(id, out string? key))
            {
                Post(Messages.Command(key));
                return VSConstants.S_OK;
            }

            return group == VSConstants.VSStd2K ? (int)Constants.OLECMDERR_E_NOTSUPPORTED : (int)Constants.OLECMDERR_E_UNKNOWNGROUP;
        }

        // Visual Studio's Document Outline window. The window takes the caption given here as its whole title:
        // the other designer's, with the form's name.
        int IVsDocOutlineProvider.GetOutlineCaption(VSOUTLINECAPTION nCaptionType, out string pbstrCaption)
        {
            pbstrCaption = Messages.OutlineCaption(_file);
            return VSConstants.S_OK;
        }

        int IVsDocOutlineProvider.GetOutline(out IntPtr phwnd, out IOleCommandTarget? ppCmdTarget)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            ppCmdTarget = null;
            phwnd = IntPtr.Zero;
            try
            {
                IntPtr parent = IntPtr.Zero;
                (GetService(typeof(SVsUIShell)) as IVsUIShell)?.GetDialogOwnerHwnd(out parent);
                _outline?.Dispose();
                _outline = new DocumentOutline(this, parent);
                phwnd = _outline.Handle;
                return VSConstants.S_OK;
            }
            catch (Exception e)
            {
                _package.Log("Document Outline: " + e);
                return VSConstants.E_FAIL;
            }
        }

        int IVsDocOutlineProvider.ReleaseOutline(IntPtr hwnd, IOleCommandTarget? pCmdTarget)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            _outline?.Dispose();
            _outline = null;
            return VSConstants.S_OK;
        }

        int IVsDocOutlineProvider.OnOutlineStateChange(uint dwMask, uint dwState) => VSConstants.S_OK;

        int IVsRunningDocTableEvents.OnAfterSave(uint docCookie)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            IVsRunningDocumentTable rdt = (IVsRunningDocumentTable)GetService(typeof(SVsRunningDocumentTable));
            if (ErrorHandler.Succeeded(rdt.GetDocumentInfo(docCookie, out _, out _, out _, out string moniker, out _, out _, out IntPtr data)))
            {
                if (data != IntPtr.Zero)
                {
                    System.Runtime.InteropServices.Marshal.Release(data);
                }

                if (Messages.IsFollowed(_file, moniker))
                {
                    Post(Messages.Save());
                    UpdateDirty();
                }
            }

            return VSConstants.S_OK;
        }

        int IVsRunningDocTableEvents.OnAfterFirstDocumentLock(uint docCookie, uint lockType, uint readLocks, uint editLocks) => VSConstants.S_OK;

        int IVsRunningDocTableEvents.OnBeforeLastDocumentUnlock(uint docCookie, uint lockType, uint readLocks, uint editLocks) => VSConstants.S_OK;

        int IVsRunningDocTableEvents.OnAfterAttributeChange(uint docCookie, uint grfAttribs)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            if ((grfAttribs & (uint)__VSRDTATTRIB.RDTA_DocDataIsDirty) != 0 || (grfAttribs & (uint)__VSRDTATTRIB.RDTA_DocDataIsNotDirty) != 0)
            {
                UpdateDirty();
            }

            return VSConstants.S_OK;
        }

        int IVsRunningDocTableEvents.OnBeforeDocumentWindowShow(uint docCookie, int fFirstShow, IVsWindowFrame pFrame) => VSConstants.S_OK;

        int IVsRunningDocTableEvents.OnAfterDocumentWindowHide(uint docCookie, IVsWindowFrame pFrame) => VSConstants.S_OK;

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                DisposeOnMainThread();
            }

            base.Dispose(disposing);
        }

        /// <summary>Closing the designer (Visual Studio disposes panes on its main thread; a finalizer never comes here).</summary>
        private void OnEnvironmentFontChanged(object sender, EventArgs e)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            if (!_disposed)
            {
                _package.OnEnvironmentFontChanged();
            }
        }

        private void DisposeOnMainThread()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            _disposed = true;
            // The descriptors hold the pane through the handler until it is taken off.
            System.ComponentModel.DependencyPropertyDescriptor.FromProperty(TextBlock.FontFamilyProperty, typeof(TextBlock)).RemoveValueChanged(_status, OnEnvironmentFontChanged);
            System.ComponentModel.DependencyPropertyDescriptor.FromProperty(TextBlock.FontSizeProperty, typeof(TextBlock)).RemoveValueChanged(_status, OnEnvironmentFontChanged);
            IReadOnlyList<string> unsaved = Unsaved();
            if (unsaved.Count > 0)
            {
                int answer = VsShellUtilities.ShowMessageBox(_package, "Save the designer's changes to " + string.Join(", ", unsaved.Select(Path.GetFileName)) + "?",
                    "WinForms NT Designer", OLEMSGICON.OLEMSGICON_QUERY, OLEMSGBUTTON.OLEMSGBUTTON_YESNO, OLEMSGDEFBUTTON.OLEMSGDEFBUTTON_FIRST);
                if (answer == 6)
                {
                    SaveAll();
                }
            }

            if (_rdtCookie != 0)
            {
                ((IVsRunningDocumentTable)GetService(typeof(SVsRunningDocumentTable)))?.UnadviseRunningDocTableEvents(_rdtCookie);
                _rdtCookie = 0;
            }

            foreach (FormBuffer buffer in _buffers.Values)
            {
                buffer.Dispose();
            }

            _buffers.Clear();
            _package.ErrorList.Remove(this);
            _package.Builds.Set(this, null, false);
            _infoBars.Clear();
            _outline?.Dispose();
            _outline = null;
            _view?.Dispose();
            _view = null;
            _package.OnClosed(this);
        }
    }
}
