// The extension's package (Phase 12): the editor factory, the servers, the output pane, the tool windows, and
// which designer is active (the frame Visual Studio shows; the tool windows and the MCP tools follow it).
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.VisualStudio;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Events;
using Microsoft.VisualStudio.Shell.Interop;
using Task = System.Threading.Tasks.Task;

namespace WinFormsNT.Designer.VisualStudio
{
    // The registration is the hand-written vsix/WinFormsNT.Designer.VisualStudio.pkgdef (the attributes document it; the
    // pkgdef generator runs only on Windows).
    [PackageRegistration(UseManagedResourcesOnly = true, AllowsBackgroundLoading = true)]
    [ProvideEditorFactory(typeof(DesignerEditorFactory), 110)]
    [ProvideEditorExtension(typeof(DesignerEditorFactory), ".cs", 0x1000)]
    [ProvideEditorExtension(typeof(DesignerEditorFactory), ".vb", 0x1000)]
    [ProvideEditorLogicalView(typeof(DesignerEditorFactory), VSConstants.LOGVIEWID.Designer_string)]
    [ProvideToolWindow(typeof(ToolboxToolWindow), Style = VsDockStyle.Tabbed, Window = ToolWindowGuids80.Toolbox)]
    [ProvideToolWindow(typeof(PropertiesToolWindow), Style = VsDockStyle.Tabbed, Window = ToolWindowGuids80.PropertiesWindow)]
    [ProvideToolWindow(typeof(OutlineToolWindow), Style = VsDockStyle.Tabbed, Window = ToolWindowGuids80.SolutionExplorer)]
    [ProvideAutoLoad(VSConstants.UICONTEXT.ShellInitialized_string, PackageAutoLoadFlags.BackgroundLoad)]
    [ProvideAutoLoad(VSConstants.UICONTEXT.SolutionExists_string, PackageAutoLoadFlags.BackgroundLoad)]
    [ProvideOptionPage(typeof(DesignerOptions), "WinForms NT Designer", "General", 0, 0, true, IsInUnifiedSettings = true)]
    [ProvideSettingsManifest]
    [ProvideMenuResource("Menus.ctmenu", 4)]
    [Guid(Guids.Package)]
    public sealed class DesignerPackage : AsyncPackage, IVsSelectionEvents, IVsUpdateSolutionEvents, IVsUpdateSolutionEvents2, IVsDebuggerEvents
    {
        private readonly List<DesignerPane> _panes = new List<DesignerPane>();
        /// <summary>Every open designer, ready or not (a configuration change also restarts those still starting).</summary>
        private readonly List<DesignerPane> _open = new List<DesignerPane>();
        private IVsOutputWindowPane? _output;
        private readonly LogQueue _log;
        private uint _selectionCookie;
        private uint _buildCookie;
        private uint _debugCookie;
        private bool _debuggerAsked;
        /// <summary>Visual Studio's build runs (step 16): each designer's server holds its reload until the end.</summary>
        private bool _building;
        /// <summary>The projects the build that runs has built successfully so far: their designers without a build reload at its end.</summary>
        private readonly HashSet<string> _builtProjects = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private bool _configurationCheckPending;
        /// <summary>The designer options the open designers have (step 13): a change of them is sent, nothing else.</summary>
        private int _gridSize = 8;
        private bool _snapToGrid;
        private bool _modernCode = true;
        /// <summary>The log file refusal last written to the output pane (once per value, not once per start).</summary>
        private string? _refusedLogFile;
        private bool _toolWindowsShown;
        private DesignerOptions _options = new DesignerOptions();
        /// <summary>The options' twin in Visual Studio 2026's Options page (UnifiedOptions; not its type, see AttachSettings).</summary>
        private IDisposable? _settings;
        private McpRegistration? _mcp;

        public DesignerPackage()
        {
            // the pane is written on the UI thread only (LogQueue; the delegates run when a line is logged).
            ErrorList = new DesignerErrorList(this);
            Builds = new BuildTask(GetService, JoinableTaskFactory, Log);
            _log = new LogQueue(
                ThreadHelper.CheckAccess,
                flush => JoinableTaskFactory.RunAsync(async () =>
                {
                    await JoinableTaskFactory.SwitchToMainThreadAsync();
                    flush();
                }).FileAndForget("WinFormsNT.Designer/Log"),
                line =>
                {
                    ThreadHelper.ThrowIfNotOnUIThread();
                    _output?.OutputStringThreadSafe(line + Environment.NewLine);
                });
        }

        internal static DesignerPackage? Instance { get; private set; }

        /// <summary>The designers' problems in the Error List (step 19).</summary>
        internal DesignerErrorList ErrorList { get; private set; } = null!;

        /// <summary>
        ///  A notice of a tool window's page: on the active designer, else on any open one, else in the output
        ///  pane alone. Never dropped: it is what the page could not show.
        /// </summary>
        internal void ShowNotice(string text)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            DesignerPane? pane = ActivePane ?? (_panes.Count > 0 ? _panes[_panes.Count - 1] : null);
            if (pane != null)
            {
                pane.ShowNotice(text);
            }
            else
            {
                Log(text);
            }
        }

        /// <summary>The designer servers' builds among Visual Studio's background tasks.</summary>
        internal BuildTask Builds { get; private set; } = null!;

        internal ServerManager Servers { get; private set; } = null!;

        /// <summary>The designer the user works in (the last one activated), or null.</summary>
        internal DesignerPane? ActivePane { get; private set; }

        protected override async Task InitializeAsync(CancellationToken cancellationToken, IProgress<ServiceProgressData> progress)
        {
            string folder = Path.GetDirectoryName(typeof(DesignerPackage).Assembly.Location)!;
            await JoinableTaskFactory.SwitchToMainThreadAsync(cancellationToken);
            Instance = this;
            // The output pane first: every later step reports there, and one that fails does not stop the others.
            if (await GetServiceAsync(typeof(SVsOutputWindow)) is IVsOutputWindow output)
            {
                Guid pane = new Guid(Guids.OutputPane);
                output.CreatePane(ref pane, "WinForms NT Designer", 1, 0);
                output.GetPane(ref pane, out _output);
            }

            Log($"WinForms NT Designer {typeof(DesignerPackage).Assembly.GetName().Version} loaded from {folder}.");
            Step("options", () =>
            {
                _options = (DesignerOptions)GetDialogPage(typeof(DesignerOptions));
                AttachSettings();
                _gridSize = _options.GridSize;
                _snapToGrid = _options.SnapToGrid;
                _modernCode = _options.ModernCode;
                // Every option applies at once (step 13).
                _options.Applied += (_, _) => OnOptionsApplied();
            });
            Servers = new ServerManager(Path.Combine(folder, "server", "winforms-nt-designer.dll"), Log, () => _options.ServeMcp, () => _options.StartTimeoutSeconds);
            _mcp = new McpRegistration(Servers, Log);
            Servers.ServerExited += OnServerExited;
            Step("editor", () => RegisterEditorFactory(new DesignerEditorFactory(this)));
            try
            {
                await Commands.InitializeAsync(this);
            }
            catch (Exception e)
            {
                Log($"Startup step 'commands' failed: {e}");
            }

            Step("form images", () => FormImages.Initialize(this, Log));
            Step("theme", () => Microsoft.VisualStudio.PlatformUI.VSColorTheme.ThemeChanged += OnThemeChanged);
            if (await GetServiceAsync(typeof(SVsRunningDocumentTable)) is IVsRunningDocumentTable rdt)
            {
                DesignerTakeover takeover = new DesignerTakeover(this);
                Step("takeover", () => rdt.AdviseRunningDocTableEvents(takeover, out _));
                // The windows Visual Studio showed before this package loaded.
                Step("takeover of open windows", takeover.SweepOpenWindows);
            }

            if (await GetServiceAsync(typeof(SVsShellMonitorSelection)) is IVsMonitorSelection selection)
            {
                Step("selection", () => selection.AdviseSelectionEvents(this, out _selectionCookie));
            }

            // The servers build the project's active configuration and follow its changes.
            if (await GetServiceAsync(typeof(SVsSolutionBuildManager)) is IVsSolutionBuildManager build)
            {
                Step("configuration events", () => build.AdviseUpdateSolutionEvents(this, out _buildCookie));
            }

            // The servers follow the solution: started when it opens (option), registered with Copilot, stopped when it closes.
            Step("solution events", () =>
            {
                SolutionEvents.OnAfterOpenSolution += (_, _) => SolutionOpened();
                SolutionEvents.OnAfterCloseSolution += (_, _) => SolutionClosed();
            });
            if (await GetServiceAsync(typeof(SVsSolution)) is IVsSolution solution
                && ErrorHandler.Succeeded(solution.GetProperty((int)__VSPROPID.VSPROPID_IsSolutionOpen, out object open)) && open is bool isOpen && isOpen)
            {
                Step("solution", SolutionOpened);
            }
        }

        /// <summary>
        ///  The options in Visual Studio 2026's Options page (registration.json). Where it is not there the options stay
        ///  the older dialog's; an early Visual Studio 2022 does not even have the types UnifiedOptions uses, so nothing
        ///  outside the lambda names it.
        /// </summary>
        private void AttachSettings()
        {
            try
            {
                Action attach = () => _settings = UnifiedOptions.Attach(this, _options, _options.RaiseApplied, Log);
                attach();
            }
            catch (Exception e) when (e is TypeLoadException || e is MissingMemberException || e is FileNotFoundException || e is FileLoadException)
            {
                Log("This Visual Studio has no settings of extensions in its Options page: the options are in the older Options dialog.");
            }
        }

        private void Step(string name, Action step)
        {
            try
            {
                step();
            }
            catch (Exception e)
            {
                Log($"Startup step '{name}' failed: {e}");
            }
        }

        private string? SolutionFolder()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            return GetService(typeof(SVsSolution)) is IVsSolution solution && ErrorHandler.Succeeded(solution.GetSolutionInfo(out string folder, out _, out _))
                && !string.IsNullOrEmpty(folder) ? folder : null;
        }

        private void SolutionOpened()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            string? folder = SolutionFolder();
            if (folder == null || _mcp == null)
            {
                return;
            }

            _mcp.SolutionFolder = folder;
            if (_options.StartWithSolution)
            {
                // The first form opens without waiting for its server (and its build), and Copilot has the tools at once.
                // The projects are found off the UI thread; their configurations are read on it.
                JoinableTaskFactory.RunAsync(async () =>
                {
                    List<string> projects = await System.Threading.Tasks.Task.Run(() => new List<string>(Messages.ProjectsWithForms(folder, limit: 3)));
                    await JoinableTaskFactory.SwitchToMainThreadAsync(DisposalToken);
                    foreach (string project in projects)
                    {
                        StartServer(project, StartOptionsOf(project));
                    }
                }).FileAndForget("WinFormsNT.Designer/StartWithSolution");
            }
        }

        /// <summary>Starts a project's server in the background (its failure goes to the output pane).</summary>
        private void StartServer(string project, StartOptions options)
        {
            _ = Servers.GetAsync(project, options).ContinueWith(
                t => Log($"The designer server for {Path.GetFileName(project)} did not start: {t.Exception?.GetBaseException().Message}"),
                CancellationToken.None, System.Threading.Tasks.TaskContinuationOptions.OnlyOnFaulted, System.Threading.Tasks.TaskScheduler.Default);
        }

        /// <summary>
        ///  What a project's server is started with now (step 13): the project's active configuration and the
        ///  options. A log file path that cannot be used is said in the output pane, once, and no file is written.
        /// </summary>
        internal StartOptions StartOptionsOf(string project)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            string? logFile = Messages.LogFile(_options.LogFile, project, out string? refused);
            if (refused != null && refused != _refusedLogFile)
            {
                Log(refused);
            }

            _refusedLogFile = refused;
            return new StartOptions(ConfigurationOf(project), _options.ServeMcp, _options.LogLevel.ToString(), logFile, _options.RegisterWithCopilot);
        }

        /// <summary>
        ///  The options were applied (Tools > Options, on the UI thread; step 13): the servers started with other start
        ///  options restart (soon, not inside the options dialog's call), the open designers get the designer options
        ///  that changed, and the registration with Copilot follows its option. The start timeout is read by the next
        ///  start, and "Start with the solution" by the next solution: they concern nothing that runs.
        /// </summary>
        private void OnOptionsApplied()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            RequestConfigurationCheck();
            if (Messages.SettingsChange(_gridSize, _snapToGrid, _modernCode, _options.GridSize, _options.SnapToGrid, _options.ModernCode) is string settings)
            {
                _gridSize = _options.GridSize;
                _snapToGrid = _options.SnapToGrid;
                _modernCode = _options.ModernCode;
                Log($"The designer options changed (grid size {_gridSize}, snap to grid {(_snapToGrid ? "on" : "off")}, modern C# {(_modernCode ? "on" : "off")}): the open designers follow.");
                foreach (DesignerPane pane in _panes)
                {
                    pane.Post(settings);
                }
            }

            if (_mcp is McpRegistration mcp)
            {
                // It writes a file.
                _ = System.Threading.Tasks.Task.Run(mcp.Update);
            }
        }

        /// <summary>
        ///  A designer's page is ready: it, and maybe its server, are new and know nothing of this host's state,
        ///  so the host sends it all again: the designer options (step 13), read-only while a debug session runs and
        ///  the build that runs (step 16).
        /// </summary>
        internal void PostHostState(DesignerPane pane)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            foreach (string message in Messages.HostState(_gridSize, _snapToGrid, Debugging, _building, _modernCode))
            {
                pane.Post(message);
            }
        }

        /// <summary>A debug session runs (step 16): the designers are read-only, and their changes are not applied.</summary>
        internal bool Debugging { get; private set; }

        /// <summary>
        ///  Listens to the debugger from the first designer on (asking for the debugger at startup would load it with
        ///  every solution), and reads the mode it is in now.
        /// </summary>
        private void EnsureDebuggerEvents()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            if (_debuggerAsked)
            {
                return;
            }

            Step("debugger events", () =>
            {
                // Without the service (it is not there yet) the next designer asks again.
                if (GetService(typeof(SVsShellDebugger)) is IVsDebugger debugger)
                {
                    _debuggerAsked = true;
                    debugger.AdviseDebuggerEvents(this, out _debugCookie);
                    DBGMODE[] mode = new DBGMODE[1];
                    if (ErrorHandler.Succeeded(debugger.GetMode(mode)))
                    {
                        SetDebugging(EditGate.ReadOnlyWhileDebugging((int)mode[0]));
                    }
                }
            });
        }

        int IVsDebuggerEvents.OnModeChange(DBGMODE dbgmodeNew)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            SetDebugging(EditGate.ReadOnlyWhileDebugging((int)dbgmodeNew));
            return VSConstants.S_OK;
        }

        private void SetDebugging(bool debugging)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            if (Debugging == debugging)
            {
                // Run to break and back: nothing changes for the designers.
                return;
            }

            Debugging = debugging;
            Log(debugging ? "A debug session began: the designers are read-only until it ends." : "The debug session ended: the designers can be edited again.");
            string message = Messages.ReadOnly(debugging, debugging ? EditGate.DebuggingReason : null);
            foreach (DesignerPane pane in _panes)
            {
                pane.Post(message);
            }
        }

        /// <summary>
        ///  Visual Studio's build began or ended (step 16): every designer tells its server, which holds the reload of
        ///  the rebuilt outputs until the end and then reloads once.
        /// </summary>
        private void SetBuilding(bool building)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            if (_building == building)
            {
                return;
            }

            _building = building;
            if (_panes.Count > 0)
            {
                Log(building ? "Visual Studio builds: the designers reload once, at its end." : "Visual Studio's build ended.");
            }

            string message = Messages.BuildState(building);
            foreach (DesignerPane pane in _panes)
            {
                pane.Post(message);
            }
        }

        /// <summary>
        ///  The active configuration of a project: the configuration part of its active project configuration
        ///  ("Release" of "Release|AnyCPU"), or Debug when Visual Studio does not have the project loaded.
        /// </summary>
        internal string ConfigurationOf(string project)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            try
            {
                if (GetService(typeof(SVsSolution)) is IVsSolution solution && GetService(typeof(SVsSolutionBuildManager)) is IVsSolutionBuildManager build
                    && HierarchyOf(solution, project) is IVsHierarchy hierarchy)
                {
                    IVsProjectCfg[] active = new IVsProjectCfg[1];
                    if (ErrorHandler.Succeeded(build.FindActiveProjectCfg(IntPtr.Zero, IntPtr.Zero, hierarchy, active)) && active[0] != null
                        && ErrorHandler.Succeeded(active[0].get_CanonicalName(out string name)))
                    {
                        if (Messages.ConfigurationName(name) is string configuration)
                        {
                            return configuration;
                        }

                        Log($"The active configuration of {Path.GetFileName(project)} ('{name}') is not a name the designer can build (letters, digits, '.', '_' and '-'): it builds Debug.");
                        return "Debug";
                    }
                }

                Log($"The active configuration of {Path.GetFileName(project)} could not be read (the project is not loaded): the designer builds Debug.");
            }
            catch (Exception e)
            {
                Log($"The active configuration of {Path.GetFileName(project)} could not be read: {e.Message}");
            }

            return "Debug";
        }

        /// <summary>The loaded project whose file is <paramref name="project"/>, or null.</summary>
        private static IVsHierarchy? HierarchyOf(IVsSolution solution, string project)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            Guid any = Guid.Empty;
            if (ErrorHandler.Failed(solution.GetProjectEnum((uint)__VSENUMPROJFLAGS.EPF_LOADEDINSOLUTION, ref any, out IEnumHierarchies projects)) || projects == null)
            {
                return null;
            }

            IVsHierarchy[] one = new IVsHierarchy[1];
            while (projects.Next(1, one, out uint fetched) == VSConstants.S_OK && fetched == 1)
            {
                if (ErrorHandler.Succeeded(one[0].GetCanonicalName((uint)VSConstants.VSITEMID.Root, out string path)) && SamePath(path, project))
                {
                    return one[0];
                }
            }

            return null;
        }

        private static bool SamePath(string? path, string project)
        {
            try
            {
                return !string.IsNullOrEmpty(path) && Path.IsPathRooted(path) && string.Equals(Path.GetFullPath(path), Path.GetFullPath(project), StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception e) when (e is ArgumentException || e is NotSupportedException || e is PathTooLongException)
            {
                return false;
            }
        }

        /// <summary>
        ///  The active configuration or a start option (step 13) changed: each server started with something
        ///  else than is wanted now, running or still starting, restarts with it, and every designer of the project
        ///  (ready or not) starts again on the new server; a server the change does not concern is left alone. Visual
        ///  Studio reports a configuration change once per project: they are handled together.
        /// </summary>
        private void CheckConfigurations()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            IReadOnlyList<KeyValuePair<string, StartOptions>> started = Servers.Started();
            foreach (KeyValuePair<string, StartOptions> server in RestartPlan.Servers(started, StartOptionsOf))
            {
                string project = server.Key;
                string reason = RestartPlan.Reason(started.First(s => s.Key == project).Value, server.Value);
                Log($"{Path.GetFileName(project)}: {reason}. Its designer server restarts.");
                Servers.Restart(project);
                StartServer(project, server.Value);
                foreach (DesignerPane pane in RestartPlan.Designers(_open, p => p.Project, project))
                {
                    // Ready again (OnReady) once its new page is.
                    ActivePane = RestartPlan.Reloading(_panes, ActivePane, pane);
                    pane.ServerRestarts(reason);
                }

                UpdateToolWindows();
            }
        }

        /// <summary>
        ///  Checks the servers' start options soon, once for a batch of requests: Visual Studio's configuration change
        ///  events, the options page applied (step 13), or a designer whose server turned out to have been started with
        ///  other options than the project's now.
        /// </summary>
        internal void RequestConfigurationCheck()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            if (!_configurationCheckPending)
            {
                _configurationCheckPending = true;
                JoinableTaskFactory.RunAsync(async () =>
                {
                    try
                    {
                        await JoinableTaskFactory.SwitchToMainThreadAsync(alwaysYield: true, DisposalToken);
                    }
                    finally
                    {
                        _configurationCheckPending = false;
                    }

                    CheckConfigurations();
                }).FileAndForget("WinFormsNT.Designer/Configuration");
            }
        }

        // IVsUpdateSolutionEvents and IVsUpdateSolutionEvents2 (the second adds each project's begin and end): one
        // method serves both.
        public int OnActiveProjectCfgChange(IVsHierarchy pIVsHierarchy)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            RequestConfigurationCheck();
            return VSConstants.S_OK;
        }

        public int UpdateSolution_Begin(ref int pfCancelUpdate)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            _builtProjects.Clear();
            SetBuilding(true);
            return VSConstants.S_OK;
        }

        public int UpdateProjectCfg_Begin(IVsHierarchy pHierProj, IVsCfg pCfgProj, IVsCfg pCfgSln, uint dwAction, ref int pfCancel) => VSConstants.S_OK;

        /// <summary>A project's part of the build ended: one that was built successfully is remembered until the build's end.</summary>
        public int UpdateProjectCfg_Done(IVsHierarchy pHierProj, IVsCfg pCfgProj, IVsCfg pCfgSln, uint dwAction, int fSuccess, int fCancel)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            try
            {
                if (RestartPlan.BuiltSuccessfully(dwAction, fSuccess, fCancel) && pHierProj != null
                    && ErrorHandler.Succeeded(pHierProj.GetCanonicalName((uint)VSConstants.VSITEMID.Root, out string path)) && !string.IsNullOrEmpty(path) && Path.IsPathRooted(path))
                {
                    _builtProjects.Add(Path.GetFullPath(path));
                }
            }
            catch (Exception e) when (e is ArgumentException || e is NotSupportedException || e is PathTooLongException)
            {
                // Not a project file's path: no designer is of it.
            }

            return VSConstants.S_OK;
        }

        // Also after a build that failed or was cancelled.
        public int UpdateSolution_Done(int fSucceeded, int fModified, int fCancelCommand)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            SetBuilding(false);
            // A form loaded without a build of its project (WFD3005, step 19) is opened again when this build built that
            // project (not another one, not a clean): its server does not watch for a build it never loaded.
            List<DesignerPane> built = RestartPlan.BuiltDesigners(_open, p => p.Project, p => p.ProjectNotBuilt, _builtProjects);
            _builtProjects.Clear();
            foreach (DesignerPane pane in built)
            {
                Log($"{Path.GetFileName(pane.File)}: its project was built; the designer loads the form again.");
                ActivePane = RestartPlan.Reloading(_panes, ActivePane, pane);
                pane.ProjectBuilt();
            }

            if (built.Count > 0)
            {
                UpdateToolWindows();
            }

            return VSConstants.S_OK;
        }

        /// <summary>The loaded project of a project file, for the Error List's project column; null when it is not loaded.</summary>
        internal IVsHierarchy? ProjectHierarchy(string project)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            return GetService(typeof(SVsSolution)) is IVsSolution solution ? HierarchyOf(solution, project) : null;
        }

        /// <summary>
        ///  Builds a project in Visual Studio (the info bar "the project did not build", step 19): its errors show in
        ///  the Error List, and the designers that had no build load the form again when it succeeds.
        /// </summary>
        internal void BuildProject(string project)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            if (ProjectHierarchy(project) is IVsHierarchy hierarchy && GetService(typeof(SVsSolutionBuildManager)) is IVsSolutionBuildManager build)
            {
                int hr = build.StartSimpleUpdateProjectConfiguration(hierarchy, null, null, (uint)VSSOLNBUILDUPDATEFLAGS.SBF_OPERATION_BUILD, 0, 0);
                if (ErrorHandler.Failed(hr))
                {
                    Log($"{Path.GetFileName(project)} could not be built from the designer (0x{hr:X8}): build it from the Build menu.");
                }
            }
            else
            {
                Log($"{Path.GetFileName(project)} is not loaded in Visual Studio: build it from the Build menu.");
            }
        }

        public int UpdateSolution_StartUpdate(ref int pfCancelUpdate) => VSConstants.S_OK;

        public int UpdateSolution_Cancel() => VSConstants.S_OK;

        private void SolutionClosed()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            _mcp?.Clear();
            Servers.StopAll();
            if (_mcp != null)
            {
                _mcp.SolutionFolder = null;
            }
        }

        internal object GetServiceOnMain(Type service) => GetService(service);

        /// <summary>
        ///  Writes a line to the output pane, from any thread. Only the UI thread calls the pane: it is a COM object
        ///  of the UI thread, so a call from another thread waits for the UI thread, and the project system calls the
        ///  Solution Explorer icons (which log) on its own threads while the UI thread waits for it to open a project,
        ///  without pumping: Visual Studio hung. Lines from other threads are queued and written when the UI thread is free.
        /// </summary>
        internal void Log(string line) => _log.Log(line);

        /// <summary>A designer opened (its page is not ready yet).</summary>
        internal void OnOpened(DesignerPane pane)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            if (!_open.Contains(pane))
            {
                _open.Add(pane);
            }

            EnsureDebuggerEvents();
        }

        /// <summary>
        ///  A designer's client is ready: the tool windows attach to it (shown with the first one) when it is the document in
        ///  front or no designer is active (designers reloading after a configuration change do not take the tool
        ///  windows from the one the user looks at).
        /// </summary>
        internal void OnReady(DesignerPane pane)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            if (!_panes.Contains(pane))
            {
                _panes.Add(pane);
            }

            if (ActivePane == null || ActivePane == pane || IsFrontDocument(pane))
            {
                Activate(pane);
            }
            else
            {
                // Behind the active one in the order OnClosed falls back on.
                _panes.Remove(pane);
                _panes.Insert(0, pane);
            }

            if (!_toolWindowsShown)
            {
                _toolWindowsShown = true;
                // After the WebView2 message that called this: a new WebView2 is not created inside another's event.
                JoinableTaskFactory.RunAsync(async () =>
                {
                    await JoinableTaskFactory.SwitchToMainThreadAsync(alwaysYield: true);
                    ShowToolWindow("properties");
                    ShowToolWindow("toolbox");
                }).FileAndForget("WinFormsNT.Designer/ToolWindows");
            }
        }

        /// <summary>The selection text this package put in the status bar and has not cleared (step 21).</summary>
        private string? _selectionStatus;

        /// <summary>A designer's selection text changed: the status bar follows when it is the document in front.</summary>
        internal void OnSelectionText(DesignerPane pane)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            // The designer in front, or the one last activated: while another application has the focus (a
            // click that reached the page without activating Visual Studio), the shell names no document frame.
            if (IsFrontDocument(pane) || ActivePane == pane)
            {
                ShowSelection(pane.SelectionText);
            }
        }

        /// <summary>
        ///  The status bar shows the selection of the designer in front: its
        ///  name, Location and Size, in the status bar's text. Null: no designer is in front, or it has nothing
        ///  selected; the text is then cleared if it is still this package's (<see cref="Messages.StatusChange"/>).
        ///  A frozen status bar (another component holds its text) is left alone.
        /// </summary>
        private void ShowSelection(string? selection)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            try
            {
                if (!(GetService(typeof(SVsStatusbar)) is IVsStatusbar bar) || !ErrorHandler.Succeeded(bar.IsFrozen(out int frozen)) || frozen != 0)
                {
                    return;
                }

                string shown = ErrorHandler.Succeeded(bar.GetText(out string current)) ? current ?? "" : "";
                string? set = Messages.StatusChange(selection, _selectionStatus, shown, out _);
                if (set != null)
                {
                    bar.SetText(set);
                }

                _selectionStatus = selection;
            }
            catch (Exception e) when (e is System.Runtime.InteropServices.COMException || e is InvalidOperationException)
            {
                // The shell is closing, or the status bar is not there: nothing to show it in.
            }
        }

        /// <summary>Whether the designer is the document Visual Studio shows in front.</summary>
        /// <summary>The designer in front among the documents (the one a menu command runs in), or null.</summary>
        internal DesignerPane? FrontPane
        {
            get
            {
                ThreadHelper.ThrowIfNotOnUIThread();
                return _panes.FirstOrDefault(IsFrontDocument);
            }
        }

        private bool IsFrontDocument(DesignerPane pane)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            return GetService(typeof(SVsShellMonitorSelection)) is IVsMonitorSelection selection
                && ErrorHandler.Succeeded(selection.GetCurrentElementValue((uint)VSConstants.VSSELELEMID.SEID_DocumentFrame, out object value))
                && value is IVsWindowFrame frame && ErrorHandler.Succeeded(frame.GetProperty((int)__VSFPROPID.VSFPROPID_DocView, out object view))
                && view == pane;
        }

        internal void OnClosed(DesignerPane pane)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            _open.Remove(pane);
            _panes.Remove(pane);
            bool shown = ToolWindowTarget == pane;
            if (_front == pane)
            {
                _front = null;
            }

            if (ActivePane == pane)
            {
                ActivePane = _panes.Count > 0 ? _panes[_panes.Count - 1] : null;
            }

            if (shown)
            {
                UpdateToolWindows();
            }
        }

        /// <summary>The designer of ours last in front (a code document in front leaves it), or null.</summary>
        private DesignerPane? _front;

        /// <summary>
        ///  The designer the tool windows show: the active one, unless the one of ours last in front has no form
        ///  open, whose tool windows then name it instead of showing another form's toolbox and properties (EP-2).
        /// </summary>
        private DesignerPane? ToolWindowTarget => ToolWindowFollow.Shown(ActivePane, _front, p => p.DocumentId != null);

        private void Activate(DesignerPane pane)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            ActivePane = pane;
            _panes.Remove(pane);
            _panes.Add(pane);
            pane.PostActive();
            UpdateToolWindows();
        }

        private static Type? ToolWindowType(string panel) => panel switch
        {
            "toolbox" => typeof(ToolboxToolWindow),
            "properties" => typeof(PropertiesToolWindow),
            "outline" => typeof(OutlineToolWindow),
            _ => null,
        };

        /// <summary>Shows a tool window (the designer's toolbar asks for it, or the first designer opened).</summary>
        /// <summary>
        ///  Shows a panel's tool window. With <paramref name="toggle"/> (the designer toolbar's panel buttons) a tool
        ///  window that is on screen is hidden instead.
        /// </summary>
        internal void ShowToolWindow(string panel, bool toggle = false)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            try
            {
                // The outline is in Visual Studio's Document Outline window.
                if (panel == "outline" && GetService(typeof(SVsUIShell)) is IVsUIShell shell)
                {
                    Guid documentOutline = new Guid(ToolWindowGuids80.DocumentOutline);
                    if (ErrorHandler.Succeeded(shell.FindToolWindow((uint)__VSFINDTOOLWIN.FTW_fForceCreate, ref documentOutline, out IVsWindowFrame outline)) && outline != null)
                    {
                        if (toggle && OnScreen(outline))
                        {
                            outline.Hide();
                        }
                        else
                        {
                            outline.Show();
                        }

                        return;
                    }
                }

                if (ToolWindowType(panel) is Type type && FindToolWindow(type, 0, true) is DesignerToolWindow window && window.Frame is IVsWindowFrame frame)
                {
                    if (toggle && OnScreen(frame))
                    {
                        frame.Hide();
                        return;
                    }

                    frame.Show();
                    window.Attach(ToolWindowTarget);
                }
            }
            catch (Exception e)
            {
                Log($"The {panel} tool window could not be shown: {e}");
            }
        }

        private static bool OnScreen(IVsWindowFrame frame)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            return ErrorHandler.Succeeded(frame.IsOnScreen(out int onScreen)) && onScreen != 0;
        }

        /// <summary>
        ///  Visual Studio's theme changed: every designer, tool window and Document Outline page follows it (their
        ///  Auto theme; a theme the user picked in the page stays).
        /// </summary>
        private void OnThemeChanged(Microsoft.VisualStudio.PlatformUI.ThemeChangedEventArgs e)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            Log($"Visual Studio's theme changed: the designer pages follow it ({WebViews.Theme()}).");
            BroadcastTheme();
        }

        /// <summary>
        ///  Visual Studio's environment font changed (Tools > Options > Fonts and Colors): the pages' panels take it
        ///. A pane tells it (its status text is in the environment font); one change is told by every pane, and
        ///  the pages are told once.
        /// </summary>
        internal void OnEnvironmentFontChanged()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            string before = WebViews.ThemeMessage();
            WebViews.InvalidateThemeMessage();
            if (WebViews.ThemeMessage() != before)
            {
                Log("Visual Studio's environment font changed: the designer pages follow it.");
                BroadcastTheme();
            }
        }

        /// <summary>The theme message, built once, to every designer, Document Outline and tool window page.</summary>
        private void BroadcastTheme()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            WebViews.InvalidateThemeMessage();
            string message = WebViews.ThemeMessage();
            string theme = WebViews.Theme();
            // Every open designer, also one whose form is not open (EP-3): its page, an error page among them,
            // stayed in the theme it started with.
            foreach (DesignerPane pane in _open.Union(_panes))
            {
                pane.SetTheme(theme);
            }

            foreach (string panel in new[] { "toolbox", "properties" })
            {
                if (FindToolWindow(ToolWindowType(panel)!, 0, false) is DesignerToolWindow window)
                {
                    window.Post(message);
                }
            }
        }

        /// <summary>
        ///  A project's server exited unexpectedly (on a background thread): its designers show it and offer Restart,
        ///  and the tool windows let go of its pages.
        /// </summary>
        private void OnServerExited(string project, int? exitCode)
        {
            JoinableTaskFactory.RunAsync(async () =>
            {
                await JoinableTaskFactory.SwitchToMainThreadAsync(DisposalToken);
                // Every open designer of the project, also one whose page is not ready yet (it has the server, and would
                // wait for a page that does not come).
                foreach (DesignerPane pane in RestartPlan.Designers(_open, p => p.Project, project))
                {
                    pane.ServerExited(exitCode);
                }

                UpdateToolWindows();
            }).FileAndForget("WinFormsNT.Designer/ServerExited");
        }

        private void UpdateToolWindows()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            DesignerPane? shown = ToolWindowTarget;
            foreach (string panel in new[] { "toolbox", "properties", "outline" })
            {
                if (FindToolWindow(ToolWindowType(panel)!, 0, false) is DesignerToolWindow window)
                {
                    window.Attach(shown);
                }
            }
        }

        int IVsSelectionEvents.OnElementValueChanged(uint elementid, object varValueOld, object varValueNew)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            if (elementid == (uint)VSConstants.VSSELELEMID.SEID_DocumentFrame)
            {
                // The status bar has the selection of the designer in front, and none of ours for another document.
                ShowSelection(varValueNew is IVsWindowFrame front && ErrorHandler.Succeeded(front.GetProperty((int)__VSFPROPID.VSFPROPID_DocView, out object frontView))
                    && frontView is DesignerPane designer ? designer.SelectionText : null);
            }

            if (elementid == (uint)VSConstants.VSSELELEMID.SEID_DocumentFrame)
            {
                FollowFrontDocument(varValueNew as IVsWindowFrame);
            }

            if (elementid == (uint)VSConstants.VSSELELEMID.SEID_DocumentFrame && varValueNew is IVsWindowFrame frame
                && ErrorHandler.Succeeded(frame.GetProperty((int)__VSFPROPID.VSFPROPID_DocView, out object view)) && view is DesignerPane pane)
            {
                // The tool windows follow it, also when its form is not open: then they name it.
                DesignerPane? before = ToolWindowTarget;
                _front = pane;
                if (pane.DocumentId != null && pane != ActivePane)
                {
                    Activate(pane);
                }
                else if (ToolWindowTarget != before)
                {
                    UpdateToolWindows();
                }
            }

            return VSConstants.S_OK;
        }

        /// <summary>The tool windows this package hid because another designer came in front.</summary>
        private readonly System.Collections.Generic.HashSet<string> _steppedAside = new System.Collections.Generic.HashSet<string>();

        /// <summary>Whether this package made Visual Studio's Layout toolbar visible for a designer in front.</summary>
        private bool _layoutShown;

        /// <summary>
        ///  The tool windows follow the document in front: another designer in front (the built-in Windows
        ///  Forms or XAML designer, the WPF NT designer's) and the toolbox and properties of this designer
        ///  step aside, hidden; a WinForms NT designer in front again and they come back where they were. A code
        ///  document leaves them as they are, as Visual Studio leaves its own toolbox. With a WinForms NT designer in
        ///  front the Layout toolbar is shown, as another designer shows it; it goes again when this package
        ///  showed it and the designer is no longer in front.
        /// </summary>
        private void FollowFrontDocument(IVsWindowFrame? front)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            object? view = null;
            object? physical = null;
            Guid editor = Guid.Empty;
            if (front != null)
            {
                front.GetProperty((int)__VSFPROPID.VSFPROPID_DocView, out view);
                front.GetProperty((int)__VSFPROPID.VSFPROPID_pszPhysicalView, out physical);
                front.GetGuidProperty((int)__VSFPROPID.VSFPROPID_guidEditorType, out editor);
            }

            FrontKind kind = ToolWindowFollow.Kind(view is DesignerPane, physical as string, editor);
            foreach ((string panel, bool hide) in ToolWindowFollow.Steps(kind, Visible("toolbox"), Visible("properties"), _steppedAside))
            {
                try
                {
                    if (FindToolWindow(ToolWindowType(panel)!, 0, false) is DesignerToolWindow window && window.Frame is IVsWindowFrame frame)
                    {
                        if (hide)
                        {
                            frame.Hide();
                            _steppedAside.Add(panel);
                        }
                        else
                        {
                            frame.ShowNoActivate();
                            _steppedAside.Remove(panel);
                        }
                    }
                }
                catch (Exception e)
                {
                    Log($"The {panel} tool window could not follow the document in front: {e.Message}");
                }
            }

            ShowLayoutToolbar(ToolWindowFollow.ShowsLayoutToolbar(kind, physical as string));
        }

        /// <summary>Whether one of this package's tool windows is open and visible.</summary>
        private bool Visible(string panel)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            return FindToolWindow(ToolWindowType(panel)!, 0, false) is DesignerToolWindow window && window.Frame is IVsWindowFrame frame && frame.IsVisible() == VSConstants.S_OK;
        }

        /// <summary>Shows Visual Studio's Layout toolbar for a WinForms NT designer in front, and hides it again after (only when this package showed it).</summary>
        private void ShowLayoutToolbar(bool designerInFront)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            try
            {
                if (GetService(typeof(EnvDTE.DTE)) is not EnvDTE.DTE dte)
                {
                    return;
                }

                // The command bars by IDispatch (no reference to the Office command bar types).
                object bars = dte.CommandBars;
                const System.Reflection.BindingFlags Get = System.Reflection.BindingFlags.GetProperty;
                object layout = bars.GetType().InvokeMember("Item", Get, null, bars, new object[] { "Layout" });
                bool visible = (bool)layout.GetType().InvokeMember("Visible", Get, null, layout, null);
                if (designerInFront && !visible)
                {
                    layout.GetType().InvokeMember("Visible", System.Reflection.BindingFlags.SetProperty, null, layout, new object[] { true });
                    _layoutShown = true;
                }
                else if (!designerInFront && _layoutShown)
                {
                    layout.GetType().InvokeMember("Visible", System.Reflection.BindingFlags.SetProperty, null, layout, new object[] { false });
                    _layoutShown = false;
                }
            }
            catch (Exception e)
            {
                // No Layout toolbar in this edition or layout: the Format menu still has the commands.
                Log($"The Layout toolbar could not be shown: {e.Message}");
            }
        }

        int IVsSelectionEvents.OnSelectionChanged(IVsHierarchy pHierOld, uint itemidOld, IVsMultiItemSelect pMISOld, ISelectionContainer pSCOld, IVsHierarchy pHierNew, uint itemidNew, IVsMultiItemSelect pMISNew, ISelectionContainer pSCNew) => VSConstants.S_OK;

        int IVsSelectionEvents.OnCmdUIContextChanged(uint dwCmdUICookie, int fActive) => VSConstants.S_OK;

        /// <summary>A step of the disposal: one that fails (a service already gone) does not stop the others.</summary>
        private static void Quietly(Action step)
        {
            try
            {
                step();
            }
            catch (Exception)
            {
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                // The servers first: whatever of Visual Studio fails below while it shuts down, no server is left.
                Quietly(() => _mcp?.Clear());
                Quietly(() => Servers?.Dispose());
                Quietly(() => _settings?.Dispose());
                Quietly(() => Microsoft.VisualStudio.PlatformUI.VSColorTheme.ThemeChanged -= OnThemeChanged);
                Quietly(() =>
                {
                    if (_buildCookie != 0 && GetService(typeof(SVsSolutionBuildManager)) is IVsSolutionBuildManager build)
                    {
                        build.UnadviseUpdateSolutionEvents(_buildCookie);
                        _buildCookie = 0;
                    }
                });
                Quietly(() => ErrorList.Dispose());
                Quietly(() =>
                {
                    if (_debugCookie != 0 && GetService(typeof(SVsShellDebugger)) is IVsDebugger debugger)
                    {
                        debugger.UnadviseDebuggerEvents(_debugCookie);
                        _debugCookie = 0;
                    }
                });
                if (Instance == this)
                {
                    Instance = null;
                }
            }

            base.Dispose(disposing);
        }
    }
}
