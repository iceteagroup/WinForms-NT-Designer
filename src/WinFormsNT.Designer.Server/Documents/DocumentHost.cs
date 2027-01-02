// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Drawing;
using System.Windows.Forms;
using Microsoft.Extensions.Logging;
using WinFormsNT.Designer.Core.Platform;
using WinFormsNT.Designer.ProjectSystem;
using WinFormsNT.Designer.Protocol.JsonRpc;
using WinFormsNT.Designer.Protocol.Messages;
using WinFormsNT.Designer.Serialization;
using WinFormsNT.Designer.Server.Rpc;
using WinFormsNT.Designer.Server.Streaming;

namespace WinFormsNT.Designer.Server.Documents;

/// <summary>
///  The documents of one session: <c>document/open</c>, <c>document/save</c>, <c>document/close</c>,
///  <c>viewport/set</c> and <c>frame/ack</c>. Each open document has a <see cref="FrameStreamer"/> to this session's
///  client. A document is a form of the project (its .Designer.cs file), or with <c>--samples</c> a sample surface
///  (<c>sample:</c>) or a preview of one of the project's controls (<c>type:</c>).
/// </summary>
public sealed partial class DocumentHost : IDisposable
{
    /// <summary>Largest viewport side accepted, in device pixels.</summary>
    public const int MaxViewportPixels = 16384;

    /// <summary>Largest side of the window rendered at a zoom, in device pixels.</summary>
    public const int MaxSurfaceSide = 16384;

    /// <summary>
    ///  Most device pixels of the window rendered at a zoom: 32 million, 128 MB a bitmap. A 640 x 480 form renders
    ///  at 800% at a device pixel ratio of 1, and at 400% at 2.
    /// </summary>
    public const long MaxSurfacePixels = 32_000_000;

    private readonly RpcSession _session;
    private readonly UiThread _ui;
    private readonly DocumentRegistry _registry;
    private readonly ServerOptions _options;
    private readonly ILogger _logger;
    private readonly ProjectHost? _project;
    private readonly Dictionary<int, (DesignDocument Document, FrameStreamer Streamer)> _open = [];

    /// <summary>Documents whose root is built from the project's types: how to rebuild it, on every reload.</summary>
    private readonly Dictionary<int, Func<ProjectLoadContext?, Root>> _projectDocuments = [];

    public DocumentHost(RpcSession session, UiThread ui, DocumentRegistry registry, ServerOptions options, ILogger logger, ProjectHost? project = null)
    {
        _session = session;
        _ui = ui;
        _registry = registry;
        _options = options;
        _logger = logger;
        _project = project;
        session.Handle<DocumentOpenParams, DocumentOpenResult>(RpcMethods.DocumentOpen, OpenAsync);
        session.Handle<object, ProjectBuildResult>(RpcMethods.ProjectBuild, BuildAsync);
        project?.OnReloaded(OnProjectReloadedAsync);
        if (project is not null)
        {
            // project/buildState: the IDE's own build began or ended; the project's reload waits for its end.
            // Kept when it comes before the session is initialized (a host that says "building" as its page starts).
            session.OnNotification<ProjectBuildStateParams>(RpcMethods.ProjectBuildState, p => project.SetBuilding(_session, p!.Building), keepUntilInitialized: true);
            project.Progress += OnBuildProgress;

            // A session that begins during a build is told where the build is, in order with the reports that follow.
            session.Initialized += _ => project.ReplayProgress(OnBuildProgress);
        }

        session.Handle<DocumentRef, object>(RpcMethods.DocumentSave, SaveAsync);
        session.Handle<DocumentReloadParams, object>(RpcMethods.DocumentReload, (p, c) => ReloadFromHostAsync(p!, c));
        session.Handle<DocumentRef, DocumentSourceResult>(RpcMethods.DocumentSource, async (p, c) =>
        {
            (_, DesignerFile file) = Editable(p!.DocumentId);
            return await _ui.InvokeAsync(() => (file.IsXaml && file.XamlText is { } xaml ? new DocumentSourceResult(file.XamlPath, xaml) : new DocumentSourceResult(file.DesignerPath, file.Text)) with { CodePath = file.CodePath }).ConfigureAwait(false);
        });
        session.Handle<ProjectFileParams, DocumentSourceResult>(RpcMethods.ProjectReadFile, (p, c) => ValueTask.FromResult<DocumentSourceResult?>(ReadProjectFile(p!.Path)));
        session.Handle<SetThemeParams, SetThemeResult>(RpcMethods.SessionSetTheme, SetThemeAsync);
        session.Handle<DocumentRef, object>(RpcMethods.DocumentClose, CloseAsync);
        session.Handle<DocumentRef, object>(RpcMethods.EditorCloseDropDown, CloseDropDownAsync);
        session.Handle<DocumentRef, DocumentAttachResult>(RpcMethods.DocumentAttach, AttachAsync);
        session.Route = RouteToOwner;
        session.Views = registry.Views;
        session.Handle<ViewportSetParams, object>(RpcMethods.ViewportSet, SetViewportAsync);
        session.OnNotification<FrameAckParams>(RpcMethods.FrameAck, p =>
        {
            // An editor this session shows for another one (opened from an attached view) is acknowledged to that one.
            if (Find(p!.DocumentId) is { } entry)
            {
                entry.Streamer.Acknowledge(p.Seq);
            }
            else if (AcknowledgePopup(p.DocumentId, p.Seq))
            {
                // A popup surface of one of this session's documents.
            }
            else
            {
                _registry.AcknowledgeEditorView(p.DocumentId, _session, p.Seq);
            }
        });
        session.OnNotification<DocumentRef>(RpcMethods.DocumentActivate, p =>
        {
            // Only the view that opened the document (a tool window attached to it is not where the user designs).
            if (p is not null && _registry.Owner(p.DocumentId) == _session)
            {
                _registry.Activate(p.DocumentId);
            }
        });
        RegisterEditing(session);
        RegisterHost(session);
        session.OwnResource(this);
    }

    /// <summary>Raised when a frame of one of this session's documents is acknowledged.</summary>
    public event Action<FrameTiming>? FrameAcknowledged;

    private async ValueTask<DocumentOpenResult?> OpenAsync(DocumentOpenParams? parameters, CancellationToken cancellationToken)
    {
        string path = parameters!.Path;
        if (path.StartsWith(ControlPreview.Scheme, StringComparison.Ordinal))
        {
            return await OpenTypeAsync(path, cancellationToken).ConfigureAwait(false);
        }

        if (!path.StartsWith(SampleSurfaces.Scheme, StringComparison.Ordinal))
        {
            return await OpenFileAsync(path, cancellationToken).ConfigureAwait(false);
        }

        if (!_options.Samples)
        {
            throw new RpcException(RpcErrorCodes.InvalidParams, "Sample surfaces are available only when the server runs with --samples.");
        }

        string name = path[SampleSurfaces.Scheme.Length..];
        Color background = SurfaceTheme.Background(_session.Client!.Theme);
        int id = _registry.NextId();
        DesignDocument document = await _ui.InvokeAsync(() =>
        {
            Form form = SampleSurfaces.Create(name)
                ?? throw new RpcException(RpcErrorCodes.NotFound, $"No sample surface named {name}. Samples: {string.Join(", ", SampleSurfaces.Names)}.");
            return DesignDocument.Open(_ui, id, path, form, background);
        }).ConfigureAwait(false);

        Register(document);
        return new DocumentOpenResult(id, document.RootBounds, []) { FrameOrigin = document.FrameOrigin };
    }

    /// <summary>
    ///  A form of the project: its .cs or .Designer.cs path, absolute or relative to the project's folder. The design is
    ///  loaded from the designer file against the project's current build.
    ///  <paramref name="cancellationToken"/> (request/cancel) ends the wait for the project's build only: the
    ///  build goes on, and a load that began on the designer's UI thread runs to its end.
    /// </summary>
    /// <summary>The style the designer writes code in: the "Write modern C#" option, for the project's LangVersion.</summary>
    private DesignerCodeStyle CodeStyle() => DesignerCodeStyle.For(_registry.Preferences.ModernCode, _project?.Current?.Outputs.LangVersion);

    private async Task<DocumentOpenResult> OpenFileAsync(string path, CancellationToken cancellationToken)
    {
        if (_project is null)
        {
            throw new RpcException(RpcErrorCodes.InvalidParams, "No project is open: start the server with --project.");
        }

        await _project.EnsureCurrentAsync(cancellationToken).ConfigureAwait(false);
        DesignerFile file;
        try
        {
            file = DesignerFile.Open(path, Path.GetDirectoryName(_project.ProjectPath)!, _project.Current?.Outputs.RootNamespace);
            file.CodeStyle = CodeStyle();
            if (_options.Host != HostKind.Standalone)
            {
                // The IDE has the files' text.
                file.HostOwnsText();
            }
        }
        catch (FormatException ex)
        {
            // The designer file has no InitializeComponent to read.
            string designerPath = Path.GetFullPath(path, Path.GetDirectoryName(_project.ProjectPath)!);
            string extension = Path.GetExtension(designerPath);
            designerPath = designerPath.EndsWith(".Designer" + extension, StringComparison.OrdinalIgnoreCase) ? designerPath : designerPath[..^extension.Length] + ".Designer" + extension;
            throw LoadFailure(designerPath, File.ReadAllText(designerPath), ex);
        }

        Root Load(ProjectLoadContext? loaded)
        {
            // Without a build (the project's first build failed) the form loads against winforms-nt alone: its
            // own controls and types are reported, and the next good build reloads it with them.
            // The design shown so far stops being the document's (IDesignerHost.Deactivated).
            DesignHost.Of(file.Design)?.Deactivate();
            LoadedDesign design = file.Load(loaded?.DesignAssemblies() ?? [], GlobalUsings(loaded));
            Prepare(design, () => file.Language is not null, file);
            PrepareHostServices(design, file);
            HideOnSurface(file, design);
            try
            {
                // A syntax error the build reports too (at the same line of the same file) is listed once, as the build's.
                // Compared by file name: the build may name the file by another path to it (macOS's /var is
                // /private/var), and the designer file's name is the form's own.
                IReadOnlyList<Diagnostic> build = BuildDiagnostics(loaded);
                IEnumerable<Diagnostic> own = design.Diagnostics.Where(d => d.Code != "WFD4004"
                    || !build.Any(b => b.Line == d.Line && string.Equals(Path.GetFileName(b.Path), Path.GetFileName(d.Path), StringComparison.OrdinalIgnoreCase)));
                Form host = DesignerFile.Host(design);
                return new Root(host, design.Container, AutoScaleNotice(design, file) is { } notice ? [.. build, .. own, notice] : [.. build, .. own]);
            }
            catch
            {
                design.Container.Dispose();
                throw;
            }
        }

        DocumentOpenResult result;
        try
        {
            result = await OpenProjectDocumentAsync(file.DesignerPath, _project.Current, Load, file).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not RpcException and not OperationCanceledException)
        {
            throw LoadFailure(file.DesignerPath, file.Text, ex);
        }

        // The root starts selected, as in Visual Studio; the client asks for the glyphs with selection/set.
        string root = file.Editor.Code.ClassName;
        Find(result.DocumentId)?.Document.SetSelection([root]);

        // A class without InitializeComponent is shown as its constructor builds it, and is not edited here.
        if (file.CodeFirst && Find(result.DocumentId)?.Document is { } shown)
        {
            shown.ReadOnlyReason = DesignerFile.CodeFirstReason;
        }

        return result with { RootComponentId = root, Language = file.Language, ReadOnlyReason = file.CodeFirst ? DesignerFile.CodeFirstReason : null };
    }

    /// <summary><c>type:&lt;FullTypeName&gt;</c>: a preview of one of the project's controls (development and tests, with <c>--samples</c>).</summary>
    private async Task<DocumentOpenResult> OpenTypeAsync(string path, CancellationToken cancellationToken)
    {
        if (!_options.Samples)
        {
            throw new RpcException(RpcErrorCodes.InvalidParams, "Control previews (type:) are available only when the server runs with --samples.");
        }

        ProjectLoadContext context = await LoadedProjectAsync(cancellationToken).ConfigureAwait(false);
        string typeName = path[ControlPreview.Scheme.Length..];
        return await OpenProjectDocumentAsync(path, context, loaded => new Root(ControlPreview.Create(loaded ?? throw new InvalidOperationException("A control preview needs the project's build."), typeName), null, []), null).ConfigureAwait(false);
    }

    private async Task<ProjectLoadContext> LoadedProjectAsync(CancellationToken cancellationToken)
    {
        if (_project is null)
        {
            throw new RpcException(RpcErrorCodes.InvalidParams, "No project is open: start the server with --project.");
        }

        await _project.EnsureCurrentAsync(cancellationToken).ConfigureAwait(false);
        return _project.Current
            ?? throw new RpcException(RpcErrorCodes.NotFound, $"The project is not loaded (its build failed: {string.Join("; ", _project.Diagnostics.Take(3).Select(d => d.Message))}).");
    }

    private async Task<DocumentOpenResult> OpenProjectDocumentAsync(string path, ProjectLoadContext? context, Func<ProjectLoadContext?, Root> create, DesignerFile? file)
    {
        Color background = SurfaceTheme.Background(_session.Client!.Theme);
        int id = _registry.NextId();
        (DesignDocument document, IReadOnlyList<Diagnostic> diagnostics) = await _ui.InvokeAsync(() =>
        {
            // The newest generation, read on the UI thread (as ReloadAsync does): a load may have replaced the
            // one the open began with.
            if (_project?.Current is { } newest && newest.Generation > (context?.Generation ?? 0))
            {
                context = newest;
            }

            Root root = create(context);
            try
            {
                return (DesignDocument.Open(_ui, id, path, root.Form, background, context?.Generation ?? 0, root.Attachment, file), root.Diagnostics);
            }
            catch
            {
                root.Attachment?.Dispose();
                throw;
            }
        }).ConfigureAwait(false);
        document.LoadDiagnostics = diagnostics;
        Register(document);
        lock (_open)
        {
            _projectDocuments[id] = create;
        }

        // A load that ran between the creation and the registration did not know this document: it would stay on the
        // generation that load retired. From here on the loads recreate it themselves.
        if (_project?.Current is { } loaded && loaded.Generation > document.Generation)
        {
            await _editGate.WaitAsync().ConfigureAwait(false);
            try
            {
                diagnostics = await ReloadAsync(document, loaded).ConfigureAwait(false);
            }
            finally
            {
                _editGate.Release();
            }
        }

        return new DocumentOpenResult(id, document.RootBounds, diagnostics) { FrameOrigin = document.FrameOrigin };
    }

    /// <summary>
    ///  <c>session/setTheme</c>: the session's documents are recomposited over the theme's design-area color, and its
    ///  open editors are drawn in the theme (the designed forms keep their own).
    /// </summary>
    private async ValueTask<SetThemeResult?> SetThemeAsync(SetThemeParams? parameters, CancellationToken cancellationToken)
    {
        ThemeKind theme = parameters!.Theme;
        _session.SetTheme(theme);
        Color background = SurfaceTheme.Background(theme);
        DesignDocument[] documents;
        lock (_open)
        {
            documents = [.. _open.Values.Select(e => e.Document)];
        }

        foreach (DesignDocument document in documents)
        {
            bool editor;
            lock (_open)
            {
                editor = _editors.ContainsKey(document.Id);
            }

            await _ui.InvokeAsync(() =>
            {
                if (editor && !document.Form.IsDisposed)
                {
                    SurfaceTheme.ApplyToEditor(document.Form, theme);
                }

                document.SetBackground(background);
            }).ConfigureAwait(false);
        }

        return new SetThemeResult(SurfaceTheme.BackgroundHex(theme));
    }

    /// <summary><c>document/save</c>: writes a form's edited designer file (nothing to do when it is unchanged).</summary>
    private async ValueTask<object?> SaveAsync(DocumentRef? parameters, CancellationToken cancellationToken)
    {
        (DesignDocument document, _) = Find(parameters!.DocumentId) ?? throw NotOpen(parameters.DocumentId);
        DesignerFile file = document.File ?? throw new RpcException(RpcErrorCodes.InvalidParams, $"Document {document.Id} is not a file.");
        // A save asked for by another session (an agent's winforms_save) while an IDE host owns the text: the IDE's
        // view of the form (this session) saves it, as Ctrl+S in it does; its save then reaches here from that view.
        if (_options.Host != HostKind.Standalone && RpcSession.RoutedFrom is { } from && from != _session)
        {
            await _session.NotifyAsync(RpcMethods.DocumentSaveRequested, new DocumentRef(document.Id), CancellationToken.None).ConfigureAwait(false);
            return null;
        }

        // An IDE host owns the text and saves it: the files only count as saved.
        bool written = _options.Host == HostKind.Standalone
            ? await _ui.InvokeAsync(file.Save).ConfigureAwait(false)
            : await _ui.InvokeAsync(() =>
            {
                bool dirty = file.IsDirty;
                file.MarkSaved();
                return dirty;
            }).ConfigureAwait(false);
        if (written)
        {
            _logger.LogInformation("Document {DocumentId} saved.", document.Id);
            await _session.NotifyAsync(RpcMethods.DocumentDirtyChanged, new DirtyChangedParams(document.Id, false), CancellationToken.None).ConfigureAwait(false);
        }

        // The form is saved while the last build failed: the project is built again when its sources changed, so
        // the build's errors follow the fix, on the error page and after Ignore and Continue alike, without Try again.
        if (_project is { } project && project.Diagnostics.Any(d => d.Severity == DiagnosticSeverity.Error))
        {
            _ = RebuildAfterSaveAsync(project);
        }

        return null;
    }

    /// <summary>
    ///  The build after a save of a form while the last build failed. A build that succeeds loads a new
    ///  generation, which reloads the documents with their new problems (<see cref="OnProjectReloadedAsync"/>); one that
    ///  fails again reloads them on the generation they have, for the new build's errors.
    /// </summary>
    private async Task RebuildAfterSaveAsync(ProjectHost project)
    {
        IReadOnlyList<Diagnostic> before = project.Diagnostics;
        try
        {
            await project.EnsureCurrentAsync().ConfigureAwait(false);
            if (!ReferenceEquals(before, project.Diagnostics) && project.Diagnostics.Any(d => d.Severity == DiagnosticSeverity.Error))
            {
                // On the last build that loaded, or none (the project never built: the forms show without its types).
                await ReloadDocumentsAsync(project.Current).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _logger.LogDebug("The build after a save failed to run: {Error}", ex.GetType().Name);
        }
    }

    /// <summary>
    ///  <c>project/build</c>: a concurrent method, so it runs outside the session's request queue and dispatch
    ///  gate and the session's other requests are answered while it builds. The project host keeps builds and loads one
    ///  at a time; the load recreates each document on the UI thread, as after a build by the IDE. request/cancel ends
    ///  the build with its processes and answers <c>RequestCancelled</c>, until the load begins.
    /// </summary>
    private async ValueTask<ProjectBuildResult?> BuildAsync(object? parameters, CancellationToken cancellationToken)
    {
        ProjectHost project = _project ?? throw new RpcException(RpcErrorCodes.InvalidParams, "No project is open: start the server with --project.");
        return await project.BuildAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>project/buildProgress to this session: every session of the project is told, whoever started the build.</summary>
    private void OnBuildProgress(ProjectBuildProgressParams progress)
        => _ = _session.NotifyAsync(RpcMethods.ProjectBuildProgress, progress, CancellationToken.None).ContinueWith(
            t => _logger.LogDebug("project/buildProgress could not be sent: {Error}", t.Exception?.InnerException?.GetType().Name),
            CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);

    /// <summary>A new generation is loaded: rebuild the roots that use project types, then tell the client.</summary>
    private async Task OnProjectReloadedAsync(ProjectLoadContext context)
    {
        await ReloadDocumentsAsync(context).ConfigureAwait(false);
        await _session.NotifyAsync(RpcMethods.ProjectLoaded,
            new ProjectLoadedParams(context.Generation, context.Outputs.AssemblyName, _project?.Diagnostics ?? []), CancellationToken.None).ConfigureAwait(false);
    }

    /// <summary>Rebuilds the roots that use project types on <paramref name="context"/>, each with its problems now.</summary>
    private async Task ReloadDocumentsAsync(ProjectLoadContext? context)
    {
        int[] documents;
        lock (_open)
        {
            documents = [.. _projectDocuments.Keys];
        }

        foreach (int id in documents)
        {
            if (!HoldProjectReload(id))
            {
                await ReloadProjectDocumentAsync(id, context).ConfigureAwait(false);
            }
        }
    }

    /// <summary>Rebuilds one document's root on <paramref name="context"/> and tells the client.</summary>
    private async Task ReloadProjectDocumentAsync(int id, ProjectLoadContext? context)
    {
        if (Find(id) is { } entry)
        {
            // One at a time with the session's edits: an edit's reload and notifications and this reload's are each sent
            // whole, in the order they happened, never interleaved. This is the session's edit gate, not a gate around
            // the load: what holds it (an edit: its reload on the UI thread and its notifications) never waits
            // for a build, a load or another session's gate, so the load cannot wait in a circle.
            await _editGate.WaitAsync().ConfigureAwait(false);
            try
            {
                IReadOnlyList<Diagnostic> diagnostics = await ReloadAsync(entry.Document, context).ConfigureAwait(false);
                await _session.NotifyAsync(RpcMethods.SurfaceSizeChanged, new SurfaceSizeChangedParams(id, entry.Document.RootBounds.Width, entry.Document.RootBounds.Height) { FrameOrigin = entry.Document.FrameOrigin }, CancellationToken.None).ConfigureAwait(false);
                await _session.NotifyAsync(RpcMethods.DiagnosticsUpdate, new DiagnosticsUpdateParams(id, diagnostics), CancellationToken.None).ConfigureAwait(false);
                if (entry.Document.File is { } file)
                {
                    await KeepSelectionAsync(entry.Document, file).ConfigureAwait(false);
                }
            }
            catch (RpcException ex)
            {
                // The type is gone or now fails: the document keeps the previous root and reports why.
                await _session.NotifyAsync(RpcMethods.DiagnosticsUpdate, new DiagnosticsUpdateParams(id,
                    [new Diagnostic(DiagnosticSeverity.Error, "WFD3004", ex.Message)]), CancellationToken.None).ConfigureAwait(false);
            }
            finally
            {
                _editGate.Release();
            }
        }
    }

    /// <summary>The text files a problem's place may open (<c>project/readFile</c>).</summary>
    private static readonly HashSet<string> s_readableExtensions = new([".cs", ".vb", ".xaml", ".resx", ".csproj", ".vbproj", ".props", ".targets", ".json", ".xml", ".config", ".txt", ".editorconfig"], StringComparer.OrdinalIgnoreCase);

    /// <summary>
    ///  <c>project/readFile</c>: a text file inside the project's folder, read-only, for a problem's place when no
    ///  IDE opens it; anything outside the folder, of another kind, or larger than 4 MB is refused.
    /// </summary>
    private DocumentSourceResult ReadProjectFile(string path)
    {
        ProjectHost project = _project ?? throw new RpcException(RpcErrorCodes.InvalidParams, "No project is open: start the server with --project.");
        // Compared with links resolved: a build may name a file by another path to it (macOS's /var is /private/var).
        string folder = RealPath(Path.GetDirectoryName(Path.GetFullPath(project.ProjectPath))!);
        string full = RealPath(Path.GetFullPath(path, folder));
        string root = Path.TrimEndingDirectorySeparator(folder) + Path.DirectorySeparatorChar;
        StringComparison comparison = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (!full.StartsWith(root, comparison) || !s_readableExtensions.Contains(Path.GetExtension(full)))
        {
            throw new RpcException(RpcErrorCodes.InvalidParams, "Only the project's own source files can be shown.");
        }

        FileInfo info = new(full);
        if (!info.Exists)
        {
            throw new RpcException(RpcErrorCodes.NotFound, $"{Path.GetFileName(full)} was not found.");
        }

        if (info.Length > 4 * 1024 * 1024)
        {
            throw new RpcException(RpcErrorCodes.InvalidParams, $"{Path.GetFileName(full)} is too large to show.");
        }

        return new DocumentSourceResult(full, File.ReadAllText(full));
    }

    /// <summary>
    ///  A full path with its symbolic links resolved, segment by segment (the parts that exist). A link's target is
    ///  resolved in turn: it may lie under another link (on macOS, a link to /var/... is under /private/var).
    /// </summary>
    private static string RealPath(string path, int depth = 0)
    {
        string full = Path.GetFullPath(path);
        string current = Path.GetPathRoot(full)!;
        foreach (string segment in full[current.Length..].Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
        {
            string next = Path.Combine(current, segment);
            FileSystemInfo info = Directory.Exists(next) ? new DirectoryInfo(next) : new FileInfo(next);
            current = depth < 16 && info.Exists && info.LinkTarget is not null && info.ResolveLinkTarget(returnFinalTarget: true) is { } target
                ? RealPath(target.FullName, depth + 1)
                : next;
        }

        return current;
    }

    /// <summary>
    ///  What a form's load says about the project's build: without a build, that the form is shown without the
    ///  project's own types; after a failed rebuild, that the previous build is used; with the build's errors.
    /// </summary>
    /// <summary>
    ///  The namespaces every file of the project imports: its evaluation's <c>Using</c> items (the SDK's implicit
    ///  usings when on), or before a good build what its project file turns on, and its sources' <c>global using</c>s.
    /// </summary>
    private IReadOnlyList<string> GlobalUsings(ProjectLoadContext? loaded)
    {
        if (_project is null)
        {
            return [];
        }

        IReadOnlyList<string> evaluated = loaded?.Outputs.GlobalUsings is { Count: > 0 } items ? items : ProjectUsings.FromProjectFile(_project.ProjectPath);
        return [.. evaluated.Concat(ProjectUsings.FromSources(Path.GetDirectoryName(_project.ProjectPath)!, loaded?.Outputs.CompileItems)).Distinct(StringComparer.Ordinal)];
    }

    private IReadOnlyList<Diagnostic> BuildDiagnostics(ProjectLoadContext? loaded)
    {
        Diagnostic[] errors = [.. (_project?.Diagnostics ?? []).Where(d => d.Severity == DiagnosticSeverity.Error).Take(10)];
        if (loaded is null)
        {
            return [new Diagnostic(DiagnosticSeverity.Warning, "WFD3005", "The project did not build: the form is shown without the project's own controls and types. Fix the build errors, then rebuild; the form reloads with them.") { Path = _project?.ProjectPath }, .. errors];
        }

        return errors.Length > 0
            ? [new Diagnostic(DiagnosticSeverity.Warning, "WFD3006", "The last build failed: the designer uses the previous build of the project.") { Path = _project?.ProjectPath }, .. errors]
            : [];
    }

    /// <summary>The code of the notice of a form saved at another font or DPI scale.</summary>
    public const string AutoScaleNoticeCode = "WFD4006";

    /// <summary>
    ///  The auto-scale notice: the form's code sets <c>AutoScaleDimensions</c> to
    ///  other dimensions than the form has in the designer (its font at 96 DPI, or 96 DPI itself, as its
    ///  <c>AutoScaleMode</c> says), so it was saved with another font or at another DPI. The designer shows it in its
    ///  code's coordinates, not scaled: the notice says so. None when the form does not scale (no statement,
    ///  <c>AutoScaleMode</c> None or Inherit) or the dimensions are the designer's. UI thread, once the root is hosted.
    /// </summary>
    internal static Diagnostic? AutoScaleNotice(LoadedDesign design, DesignerFile file)
    {
        if (design.Root is not ContainerControl root || root.AutoScaleMode is not (AutoScaleMode.Font or AutoScaleMode.Dpi)
            || !design.Shadowed.TryGetValue((design.Code.ClassName, nameof(ContainerControl.AutoScaleDimensions)), out object? value)
            || value is not SizeF saved || saved.Width <= 0 || saved.Height <= 0)
        {
            return null;
        }

        SizeF current = DesignerScale(root);
        if (current.Width <= 0 || current.Height <= 0 || (Math.Abs(saved.Width - current.Width) < 0.01f && Math.Abs(saved.Height - current.Height) < 0.01f))
        {
            return null;
        }

        static string Text(SizeF size) => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{size.Width:0.##} x {size.Height:0.##}");
        string text = file.Editor.Text;
        // The root's own statement first (a child container's may come before it in the file).
        int at = text.IndexOf("this." + nameof(ContainerControl.AutoScaleDimensions), StringComparison.Ordinal);
        at = at >= 0 ? at : text.IndexOf("." + nameof(ContainerControl.AutoScaleDimensions), StringComparison.Ordinal);
        (string Path, int Line) place = file.LineOf(at < 0 ? 1 : text.AsSpan(0, at).Count('\n') + 1);
        return new Diagnostic(DiagnosticSeverity.Info, AutoScaleNoticeCode,
            $"The form was saved at another font or DPI scale (AutoScaleDimensions {Text(saved)}; the designer's are {Text(current)}). It is shown as its code says, not scaled; the application scales it when it runs.")
        {
            Path = place.Path,
            Line = at < 0 ? null : place.Line,
        };
    }

    /// <summary>The dimensions of the default font at 96 DPI: what a form saved with it has, on every machine.</summary>
    internal static readonly SizeF DefaultFontScale = new(7, 15);

    /// <summary>
    ///  What the root's <c>AutoScaleDimensions</c> are in the designer. By DPI: 96 x 96. By font: a root with the
    ///  default font has <see cref="DefaultFontScale"/>, not measured (a machine whose font measures otherwise, a
    ///  Linux or macOS without the font, would else give every form the notice); a root that sets its own font is
    ///  measured, on a fresh container with that font (the root's own answer may be from before its font was set).
    /// </summary>
    private static SizeF DesignerScale(ContainerControl root)
    {
        if (root.AutoScaleMode == AutoScaleMode.Dpi)
        {
            return new SizeF(96, 96);
        }

        if (root.Font.Equals(Control.DefaultFont))
        {
            return DefaultFontScale;
        }

        using ContainerControl measure = new() { AutoScaleMode = AutoScaleMode.Font, Font = root.Font };
        return measure.CurrentAutoScaleDimensions;
    }

    /// <summary>
    ///  A form that could not be loaded: the error's data says why, by file and line, for the client's error
    ///  page: the designer file's syntax errors, then the failure itself (at the designer file, or at the user code
    ///  that threw).
    /// </summary>
    private static RpcException LoadFailure(string designerPath, string text, Exception ex)
    {
        Exception cause = ex is System.Reflection.TargetInvocationException { InnerException: { } inner } ? inner : ex;
        List<Diagnostic> diagnostics = Serialization.VisualBasic.VisualBasicDesign.IsVisualBasic(designerPath)
            ? [.. Serialization.VisualBasic.VisualBasicCode.SyntaxErrors(text, designerPath)]
            : [.. Serialization.DesignerLoader.SyntaxErrors(Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree.ParseText(text), designerPath)];
        string message = cause is FormatException
            ? cause.Message
            : $"{cause.GetType().Name}: {cause.Message}";
        // The user's code that threw (a control's constructor or property), never the designer's or the framework's.
        static bool IsUserCode(System.Diagnostics.StackFrame f) => f.GetFileName() is { Length: > 0 }
            && f.GetMethod()?.DeclaringType?.Assembly.GetName().Name is { } assembly
            && !assembly.StartsWith("WinFormsNT.Designer", StringComparison.Ordinal) && !assembly.StartsWith("System.", StringComparison.Ordinal)
            && !assembly.StartsWith("Microsoft.", StringComparison.Ordinal) && assembly is not ("System" or "mscorlib" or "netstandard");
        System.Diagnostics.StackFrame? frame = cause is FormatException ? null : new System.Diagnostics.StackTrace(cause, fNeedFileInfo: true).GetFrames()?.FirstOrDefault(IsUserCode);
        diagnostics.Add(frame is { } f
            ? new Diagnostic(DiagnosticSeverity.Error, "WFD4005", $"{message} (in {f.GetMethod()?.DeclaringType?.Name}.{f.GetMethod()?.Name})") { Path = f.GetFileName(), Line = f.GetFileLineNumber() is > 0 and var l ? l : null }
            : new Diagnostic(DiagnosticSeverity.Error, "WFD4005", message) { Path = designerPath });
        return new RpcException(RpcErrorCodes.InternalError, $"The designer could not load {Path.GetFileName(designerPath)}.") { Diagnostics = diagnostics };
    }

    /// <param name="viewer">The attached view an editor was opened from (its frames go there), or null.</param>
    private void Register(DesignDocument document, RpcSession? viewer = null)
    {
        RpcSession target = viewer is not null && viewer != _session && viewer.Peer is not null ? viewer : _session;
        FrameStreamer streamer = new((uint)document.Id, document.Pixels, target.Peer!, _options.FrameCompression, _logger, target.Page);
        streamer.Acknowledged += t => FrameAcknowledged?.Invoke(t);
        if (target != _session)
        {
            _registry.AddEditorView(document.Id, _session, target, streamer.Acknowledge);
        }

        // The grid the IDE's options ask for (settings/changed), until the page's own toggle or a new option changes it.
        document.Grid = _registry.Preferences.Grid;
        lock (_open)
        {
            _open[document.Id] = (document, streamer);
            if (target != _session)
            {
                _viewers[document.Id] = target;
            }
        }

        if (document.File is not null)
        {
            document.Edit = async (change, cancellationToken) => await EditAsync(document.Id, change, cancellationToken).ConfigureAwait(false);
        }

        _registry.Add(document, _session);
        _logger.LogInformation("Document {DocumentId} opened: {Path}.", document.Id, document.Path);
    }

    /// <summary><c>document/attach</c>: this session becomes a view of a document another session opened.</summary>
    private ValueTask<DocumentAttachResult?> AttachAsync(DocumentRef? parameters, CancellationToken cancellationToken)
    {
        int id = parameters!.DocumentId;
        if (_registry.IsEditor(id) && _registry.Owner(id) == _session)
        {
            return AttachEditorAsync(id, RpcSession.RoutedFrom ?? _session);
        }

        DesignDocument document = _registry.Find(id) ?? throw NotOpen(id);
        if (_registry.Owner(id) is not { } owner || owner == _session)
        {
            throw new RpcException(RpcErrorCodes.InvalidParams, $"Document {id} is open in this session already.");
        }

        _registry.Attach(id, _session);
        _logger.LogInformation("Session {SessionId} attached to document {DocumentId}.", _session.SessionId, id);
        return ValueTask.FromResult<DocumentAttachResult?>(new DocumentAttachResult(document.File?.DesignerPath ?? document.Path, document.Selection)
        {
            RootComponentId = document.File?.Editor.Code.ClassName,
            PrimarySelection = document.PrimarySelection,
            ReadOnlyReason = document.ReadOnlyReason,
            Language = document.File?.Language,
        });
    }

    /// <summary>Requests of an attached view go to the document's owner; the ones that drive frames or input are refused.</summary>
    private RpcSession? RouteToOwner(string method, System.Text.Json.JsonElement? parameters)
    {
        if (parameters is not { ValueKind: System.Text.Json.JsonValueKind.Object } p
            || !p.TryGetProperty("documentId", out System.Text.Json.JsonElement idElement) || !idElement.TryGetInt32(out int id))
        {
            return null;
        }

        if (method is RpcMethods.DocumentAttach)
        {
            // An editor's surface is handed over by the session that holds it.
            return _registry.IsEditor(id) && _registry.Owner(id) is { } holder && holder != _session ? holder : null;
        }

        // Nor is anything changed while an editor's dialog is open on the document.
        if (s_editingMethods.Contains(method) && _registry.Find(id) is { } edited)
        {
            RefuseWhileDialogOpen(edited);
        }

        // An edit of a read-only document is refused here, before anything of it runs (a drag session, an editor).
        // The language a form is shown in is a view state, not an edit: the root's Language row is set and
        // reset in a read-only document too. Any other property of that name meets the edit's own refusal.
        if (!(method is RpcMethods.PropertySet or RpcMethods.PropertyReset
            && p.TryGetProperty("name", out System.Text.Json.JsonElement propertyName) && propertyName.ValueKind == System.Text.Json.JsonValueKind.String && propertyName.GetString() == LanguageProperty))
        {
            RefuseEditOfReadOnly(method, id);
        }

        // So is a change of the structure while a language is shown.
        RefuseStructureInLanguage(method, id);

        // An editor this view opened (its viewport, input and close go to the session holding it).
        if (_registry.EditorHost(id, _session) is { } host)
        {
            return host;
        }

        if (method is RpcMethods.DocumentClose || !_registry.IsAttached(id, _session))
        {
            return null;
        }

        // A view's viewport says only whether its page is shown: it is this session's to take.
        if (method is RpcMethods.ViewportSet)
        {
            return null;
        }

        // The designed surface's frames stay with its owner: a view has no surface.
        if (method is RpcMethods.InputPointer or RpcMethods.InputKey)
        {
            throw new RpcException(RpcErrorCodes.InvalidParams, $"{method} is not available in an attached view of document {id}.");
        }

        return _registry.Owner(id);
    }

    /// <summary>
    ///  A drop-down closed as the property grid closes it when the user turns to something else: the editor
    ///  service's CloseDropDown, so the editor returns what was set in it. Anything else that is open (a dialog, a
    ///  vendor's editor) is closed as by <c>document/close</c>.
    /// </summary>
    private ValueTask<object?> CloseDropDownAsync(DocumentRef? parameters, CancellationToken cancellationToken)
        => AcceptTypeEditor(parameters!.DocumentId) ? ValueTask.FromResult<object?>(null) : CloseAsync(parameters, cancellationToken);

    private async ValueTask<object?> CloseAsync(DocumentRef? parameters, CancellationToken cancellationToken)
    {
        // An attached view closes its view only.
        if (_registry.Detach(_session, parameters!.DocumentId))
        {
            return null;
        }

        // A drop-down editor's surface: cancelling ends its loop, and the editor closes it (editor/closed).
        if (CancelTypeEditor(parameters.DocumentId))
        {
            return null;
        }

        (DesignDocument Document, FrameStreamer Streamer) entry = Find(parameters!.DocumentId) ?? throw NotOpen(parameters.DocumentId);
        EndDrags(parameters.DocumentId);
        List<(DesignDocument, FrameStreamer)> editors = [];
        lock (_open)
        {
            _open.Remove(parameters.DocumentId);
            _projectDocuments.Remove(parameters.DocumentId);

            // Closing an editor cancels it (no value is written); closing a document closes its editors.
            _editors.Remove(parameters.DocumentId);
            foreach (int editorId in _editors.Where(e => e.Value == parameters.DocumentId).Select(e => e.Key).ToList())
            {
                _editors.Remove(editorId);
                if (_open.Remove(editorId, out var editor))
                {
                    editors.Add(editor);
                }
            }
        }

        foreach ((DesignDocument, FrameStreamer) editor in editors)
        {
            await CloseEntryAsync(editor).ConfigureAwait(false);
        }

        // The design stops being shown (IDesignerHost.Deactivated).
        await _ui.InvokeAsync(() => DesignHost.Of(entry.Document.File?.Design)?.Deactivate()).ConfigureAwait(false);
        await CloseEntryAsync(entry).ConfigureAwait(false);
        return null;
    }

    private async ValueTask<object?> SetViewportAsync(ViewportSetParams? parameters, CancellationToken cancellationToken)
    {
        ViewportSetParams p = parameters!;
        // Whose page it is: a view's, for an editor it opened and shows (the request was routed here), else this
        // session's own.
        RpcSession page = RpcSession.RoutedFrom ?? _session;
        // No size: the page is hidden. Nothing of the view changes; frames stop until it has a size again.
        bool hidden = p.Width == 0 || p.Height == 0;
        if (_registry.IsAttached(p.DocumentId, _session))
        {
            // A view attached to another session's document has no surface: its viewport says only whether its
            // page is shown.
            if (!(p.Width >= 0) || !(p.Height >= 0))
            {
                throw new RpcException(RpcErrorCodes.InvalidParams, "Invalid viewport.");
            }

            SetPageHidden(page, hidden);
            return null;
        }

        (DesignDocument document, FrameStreamer streamer) = Find(p.DocumentId) ?? throw NotOpen(p.DocumentId);
        // Zoom is a render transform: the window is rendered at zoom * dpr and the frames are cropped to the
        // viewport. Layout stays at 100%, so a zoom never moves a control.
        if (!(p.Zoom is >= 0.25 and <= 8))
        {
            throw new RpcException(RpcErrorCodes.InvalidParams, "The zoom must be 25% to 800%.");
        }

        double surfaceWidth = document.Window.Bounds.Width * p.Zoom * p.Dpr, surfaceHeight = document.Window.Bounds.Height * p.Zoom * p.Dpr;
        if (surfaceWidth > MaxSurfaceSide || surfaceHeight > MaxSurfaceSide || surfaceWidth * surfaceHeight > MaxSurfacePixels)
        {
            throw new RpcException(RpcErrorCodes.InvalidParams, $"The form is too large to render at {p.Zoom:P0} ({surfaceWidth:F0} x {surfaceHeight:F0} device pixels; at most {MaxSurfaceSide} a side and {MaxSurfacePixels / 1_000_000} million in all).");
        }

        if (!(p.Dpr is >= 0.25 and <= 8) || !double.IsFinite(p.ScrollX) || !double.IsFinite(p.ScrollY) || p.Width < 0 || p.Height < 0
            || p.Width * p.Dpr > MaxViewportPixels || p.Height * p.Dpr > MaxViewportPixels)
        {
            throw new RpcException(RpcErrorCodes.InvalidParams, $"Invalid viewport: dpr must be 0.25 to 8 and the viewport at most {MaxViewportPixels} device pixels a side.");
        }

        if (hidden)
        {
            SetPageHidden(page, hidden: true);
            return null;
        }

        Rectangle? visible = null;
        if (p.VisibleArea is { } area)
        {
            if (!double.IsFinite(area.X) || !double.IsFinite(area.Y) || !(area.Width is >= 0 and <= MaxViewportPixels) || !(area.Height is >= 0 and <= MaxViewportPixels)
                || Math.Abs(area.X) > MaxViewportPixels || Math.Abs(area.Y) > MaxViewportPixels)
            {
                throw new RpcException(RpcErrorCodes.InvalidParams, $"Invalid visible area: at most {MaxViewportPixels} a side, and as near.");
            }

            // Whole units, inside what the page shows.
            int left = (int)Math.Ceiling(area.X), top = (int)Math.Ceiling(area.Y);
            visible = new Rectangle(left, top, (int)Math.Floor(area.X + area.Width) - left, (int)Math.Floor(area.Y + area.Height) - top);
        }

        bool ofEditor;
        lock (_open)
        {
            ofEditor = _editors.ContainsKey(p.DocumentId);
        }

        float scale = (float)(p.Zoom * p.Dpr);
        bool isEditor;
        lock (_open)
        {
            isEditor = _editors.ContainsKey(document.Id);
        }

        if (!isEditor)
        {
            document.ViewSize = new Size((int)Math.Floor(p.Width), (int)Math.Floor(p.Height));
        }

        bool rescaled = await _ui.InvokeAsync(() =>
        {
            if (ofEditor)
            {
                // What the page can show of the editor and around it: its drop-downs and tooltips are placed in it.
                document.VisibleArea = visible;
                UseVisibleArea(document);
                if (p.Fill == true && document.IsDialog && visible is { } fill)
                {
                    FillPage(document, fill.Size);
                }
            }

            bool changed = document.Window.Scale != scale;
            document.Window.SetScale(scale);

            // The form's popup surfaces are rendered at its scale (their frames say it; the client resizes their canvases).
            document.Popups.ForEach(p => p.Window.SetScale(PopupScale(p.Window.Bounds.Size, scale)));
            UiThread.DoEvents();
            return changed;
        }).ConfigureAwait(false);

        streamer.SetViewport(new Rectangle(
            (int)Math.Round(p.ScrollX * scale),
            (int)Math.Round(p.ScrollY * scale),
            (int)Math.Round(p.Width * p.Dpr),
            (int)Math.Round(p.Height * p.Dpr)));

        // The page is shown (again): everything that streams to it sends a full frame.
        bool shownAgain = SetPageHidden(page, hidden: false);

        // A new scale: the glyph layer (adorners) is rendered again at it. And a page that was hidden did not get the
        // layer meanwhile.
        bool stale = shownAgain && await _ui.InvokeAsync(() =>
        {
            bool kept = document.AdornerLayerStale;
            document.AdornerLayerStale = false;
            return kept;
        }).ConfigureAwait(false);
        if (document.File is { } file && ((rescaled && document.HasAdornerLayer) || stale))
        {
            await NotifySelectionAsync(document, file).ConfigureAwait(false);
        }

        // An editor's viewport is set by whoever shows it, once it does: it is told what moves the editor.
        await AnnounceEditorCaptionAsync(document).ConfigureAwait(false);

        return null;
    }

    /// <summary>A page said whether it is shown; true when that is news.</summary>
    private bool SetPageHidden(RpcSession page, bool hidden)
    {
        bool changed = page.Page.Set(hidden);
        if (changed)
        {
            _logger.LogDebug("The page of session {SessionId} is {State}.", page.SessionId, hidden ? "hidden: no frames are sent to it" : "shown again");
        }

        return changed;
    }

    private (DesignDocument Document, FrameStreamer Streamer)? Find(int documentId)
    {
        lock (_open)
        {
            return _open.TryGetValue(documentId, out var entry) ? entry : null;
        }
    }

    private static RpcException NotOpen(int documentId) => new(RpcErrorCodes.NotFound, $"Document {documentId} is not open in this session.");

    private async Task CloseEntryAsync((DesignDocument Document, FrameStreamer Streamer) entry)
    {
        // Its popups' streams end with it (a combo box's list open in a dialog that closes); their windows are its own.
        await ClosePopupsAsync(entry.Document).ConfigureAwait(false);
        lock (_open)
        {
            _viewers.Remove(entry.Document.Id);
        }

        entry.Streamer.Dispose();
        _registry.Remove(entry.Document.Id);
        await _ui.InvokeAsync(() =>
        {
            // The screen is no longer this editor's page.
            if (ReferenceEquals(_ui.Platform.WorkingAreaOwner, entry.Document))
            {
                _ui.Platform.SetWorkingArea(null, null);
            }

            entry.Document.Dispose();
        }).ConfigureAwait(false);
        _logger.LogInformation("Document {DocumentId} closed.", entry.Document.Id);
    }

    /// <summary>A root form, what goes with it (the design container), and what loading it reported.</summary>
    private sealed record Root(Form Form, IDisposable? Attachment, IReadOnlyList<Diagnostic> Diagnostics);

    public void Dispose()
    {
        _registry.Detach(_session);
        EndDrags(null);
        _registry.Preferences.Changed -= OnPreferencesChanged;
        _ui.Platform.PopupVisibilityChanged -= OnPopupVisibilityChanged;
        CancelTypeEditors();
        _project?.RemoveReloaded(OnProjectReloadedAsync);
        if (_project is not null)
        {
            _project.Progress -= OnBuildProgress;

            // A session that ends no longer says the IDE builds.
            _project.SetBuilding(_session, false);
        }

        ComponentDesigners.Faulted -= OnDesignerFaulted;
        ComponentDesigners.DesignerNotFound -= OnDesignerNotFound;
        (DesignDocument, FrameStreamer)[] entries;
        lock (_open)
        {
            entries = [.. _open.Values];
            _open.Clear();
            _projectDocuments.Clear();
        }

        foreach ((DesignDocument, FrameStreamer) entry in entries)
        {
            CloseEntryAsync(entry).GetAwaiter().GetResult();
        }
    }
}
