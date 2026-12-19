// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using WinFormsNT.Designer.Protocol.Messages;

namespace WinFormsNT.Designer.Protocol.JsonRpc;

/// <summary>Who sends a method and whether it expects a response.</summary>
public enum RpcMethodKind
{
    /// <summary>Client to server, with a response.</summary>
    ClientRequest,

    /// <summary>Client to server, no response.</summary>
    ClientNotification,

    /// <summary>Server to client, no response.</summary>
    ServerNotification,
}

/// <summary>A protocol method: its name, direction and contract types. <see cref="ResultType"/> is null when the
/// result is JSON <c>null</c> or the method is a notification.</summary>
public sealed record RpcMethodInfo(string Name, RpcMethodKind Kind, Type? ParamsType, Type? ResultType)
{
    /// <summary>
    ///  Not on the wire: a request the server may run beside the connection's other requests, so its response can
    ///  overtake theirs (<c>project/build</c>). The server honors it; other requests run in
    ///  arrival order.
    /// </summary>
    public bool Concurrent { get; init; }
}

/// <summary>Every method of the protocol. The TypeScript types are generated
/// from this table (tools/ProtocolGen), and the server binds handlers through it.</summary>
public static class RpcMethods
{
    public const string SessionInitialize = "session/initialize";
    public const string SessionShutdown = "session/shutdown";
    public const string SessionSetTheme = "session/setTheme";
    public const string DocumentOpen = "document/open";
    public const string DocumentSave = "document/save";
    public const string DocumentClose = "document/close";
    public const string DocumentAttach = "document/attach";
    public const string DocumentReload = "document/reload";
    public const string DocumentSource = "document/source";

    /// <summary>The user is working in this designer view (it got focus or became the IDE's active editor): the MCP
    /// tools act on it when they name no document.</summary>
    public const string DocumentActivate = "document/activate";

    /// <summary>A source file of the project, read-only (a problem's place, without an IDE to open it).</summary>
    public const string ProjectReadFile = "project/readFile";
    public const string ViewportSet = "viewport/set";
    public const string InputPointer = "input/pointer";
    public const string InputKey = "input/key";
    public const string SelectionHitTest = "selection/hitTest";
    public const string SelectionSet = "selection/set";
    public const string SelectionSelectRect = "selection/selectRect";
    public const string DragBegin = "drag/begin";
    public const string DragCommit = "drag/commit";
    public const string DragCancel = "drag/cancel";
    public const string ComponentAdd = "component/add";
    public const string ComponentDelete = "component/delete";
    public const string ClipboardCopy = "clipboard/copy";
    public const string ClipboardCut = "clipboard/cut";
    public const string ClipboardPaste = "clipboard/paste";
    public const string PropertyList = "property/list";
    public const string PropertySet = "property/set";
    public const string PropertyReset = "property/reset";
    public const string PropertyOpenEditor = "property/openEditor";
    public const string EventList = "event/list";
    public const string EventSet = "event/set";
    public const string OutlineGet = "outline/get";
    public const string ComponentMove = "component/move";
    public const string ComponentSetDesignFlags = "component/setDesignFlags";
    public const string TabOrderSet = "tabOrder/set";
    public const string GuideList = "guide/list";
    public const string GuideSet = "guide/set";
    public const string GuideMove = "guide/move";
    public const string ActionList = "action/list";
    public const string ActionInvoke = "action/invoke";
    public const string ToolboxList = "toolbox/list";
    public const string ProjectBuild = "project/build";
    public const string CommandList = "command/list";
    public const string CommandStatus = "command/status";
    public const string CommandInvoke = "command/invoke";
    public const string Undo = "undo";
    public const string Redo = "redo";
    public const string FrameAck = "frame/ack";
    public const string GlyphsUpdate = "glyphs/update";
    public const string SelectionChanged = "selection/changed";
    public const string DocumentDirtyChanged = "document/dirtyChanged";

    /// <summary>An IDE host owns the form's text: the view that shows the form is asked to save it (an agent's
    /// winforms_save), as Ctrl+S in it would.</summary>
    public const string DocumentSaveRequested = "document/saveRequested";
    public const string DocumentSourceChanged = "document/sourceChanged";
    public const string DiagnosticsUpdate = "diagnostics/update";
    public const string SurfaceSizeChanged = "surface/sizeChanged";
    public const string ProjectLoaded = "project/loaded";
    public const string CommandsChanged = "commands/changed";
    public const string EditorClosed = "editor/closed";
    public const string EditorShown = "editor/shown";
    public const string OutlineChanged = "outline/changed";

    /// <summary>
    ///  <c>designer/openDocument</c> (notification to an IDE page): an agent's open_document (MCP) asks the IDE to open
    ///  a form in its designer; the page passes it to its host (<c>openDesigner</c>).
    /// </summary>
    public const string DesignerOpenDocument = "designer/openDocument";

    // Protocol version 19: the IDE hosts' contracts, input adorners and editing.

    /// <summary>The client no longer waits for a request (client notification).</summary>
    public const string RequestCancel = "request/cancel";

    /// <summary>The IDE's own build began or ended (client notification).</summary>
    public const string ProjectBuildState = "project/buildState";

    /// <summary>Designer options kept by the IDE: grid size, snap to grid (client notification).</summary>
    public const string SettingsChanged = "settings/changed";

    /// <summary>The host holds a document read-only, or releases it.</summary>
    public const string DocumentSetReadOnly = "document/setReadOnly";
    public const string DocumentReadOnlyChanged = "document/readOnlyChanged";
    public const string DocumentLanguageChanged = "document/languageChanged";
    public const string ProjectBuildProgress = "project/buildProgress";
    public const string AdornerDrag = "adorner/drag";
    public const string AdornerClick = "adorner/click";
    public const string AdornerText = "adorner/text";
    public const string AdornerMenu = "adorner/menu";
    public const string AdornerMenuInvoke = "adorner/menuInvoke";
    public const string SurfacePopups = "surface/popups";
    public const string SnapLinesFlash = "snapLines/flash";

    // Protocol version 20.

    /// <summary>
    ///  A drop-down editor closes as the property grid closes it when the user turns to something else (a press outside
    ///  it, another window): the editor keeps what was set in it (Anchor, Border Sides, Shortcut Keys...) and one that
    ///  takes a value by a click alone (Dock, Color) keeps the value it had. <c>document/close</c> cancels (Escape).
    /// </summary>
    public const string EditorCloseDropDown = "editor/closeDropDown";

    public static IReadOnlyList<RpcMethodInfo> All { get; } =
    [
        Request(SessionInitialize, typeof(InitializeParams), typeof(InitializeResult)),
        Request(SessionShutdown, null, null),
        Request(SessionSetTheme, typeof(SetThemeParams), typeof(SetThemeResult)),
        Request(DocumentOpen, typeof(DocumentOpenParams), typeof(DocumentOpenResult)),
        Request(DocumentSave, typeof(DocumentRef), null),
        Request(DocumentClose, typeof(DocumentRef), null),
        Request(DocumentAttach, typeof(DocumentRef), typeof(DocumentAttachResult)),
        Request(DocumentReload, typeof(DocumentReloadParams), null),
        Request(DocumentSource, typeof(DocumentRef), typeof(DocumentSourceResult)),
        Request(ProjectReadFile, typeof(ProjectFileParams), typeof(DocumentSourceResult)),
        Request(ViewportSet, typeof(ViewportSetParams), null),
        Request(InputPointer, typeof(PointerInputParams), null),
        Request(InputKey, typeof(KeyInputParams), null),
        Request(SelectionHitTest, typeof(HitTestParams), typeof(HitTestResult)),
        Request(SelectionSet, typeof(SelectionSetParams), null),
        Request(SelectionSelectRect, typeof(SelectionSelectRectParams), null),
        Request(DragBegin, typeof(DragBeginParams), typeof(DragPackage)),
        Request(DragCommit, typeof(DragCommitParams), null),
        Request(DragCancel, typeof(DragSessionRef), null),
        Request(ComponentAdd, typeof(ComponentAddParams), typeof(ComponentAddResult)),
        Request(ComponentDelete, typeof(ComponentsRef), null),
        Request(ClipboardCopy, typeof(ComponentsRef), null),
        Request(ClipboardCut, typeof(ComponentsRef), null),
        Request(ClipboardPaste, typeof(ClipboardPasteParams), typeof(ClipboardPasteResult)),
        Request(PropertyList, typeof(ComponentsRef), typeof(PropertyListResult)),
        Request(PropertySet, typeof(PropertySetParams), null),
        Request(PropertyReset, typeof(PropertyResetParams), null),
        Request(PropertyOpenEditor, typeof(PropertyOpenEditorParams), typeof(PropertyOpenEditorResult)),
        Request(EventList, typeof(ComponentRef), typeof(EventListResult)),
        Request(EventSet, typeof(EventSetParams), typeof(EventSetResult)),
        Request(OutlineGet, typeof(DocumentRef), typeof(OutlineResult)),
        Request(ComponentMove, typeof(ComponentMoveParams), null),
        Request(ComponentSetDesignFlags, typeof(ComponentSetDesignFlagsParams), null),
        Request(TabOrderSet, typeof(ComponentRef), null),
        Request(GuideList, typeof(DocumentRef), typeof(GuideListResult)),
        Request(GuideSet, typeof(GuideSetParams), null),
        Request(GuideMove, typeof(GuideMoveParams), null),
        Request(ActionList, typeof(ComponentRef), typeof(ActionListResult)),
        Request(ActionInvoke, typeof(ActionInvokeParams), null),
        Request(ToolboxList, typeof(ToolboxListParams), typeof(ToolboxListResult)),
        Request(ProjectBuild, null, typeof(ProjectBuildResult)) with { Concurrent = true },
        Request(CommandList, typeof(DocumentRef), typeof(CommandListResult)),
        Request(CommandStatus, typeof(DocumentRef), typeof(CommandStatusResult)),
        Request(CommandInvoke, typeof(CommandInvokeParams), null),
        Request(Undo, typeof(DocumentRef), null),
        Request(Redo, typeof(DocumentRef), null),
        Request(DocumentSetReadOnly, typeof(DocumentReadOnlyParams), null),
        Request(AdornerDrag, typeof(AdornerDragParams), null),
        Request(AdornerClick, typeof(AdornerRef), null),
        Request(AdornerText, typeof(AdornerTextParams), typeof(AdornerTextResult)),
        Request(AdornerMenu, typeof(AdornerRef), typeof(AdornerMenuResult)),
        Request(AdornerMenuInvoke, typeof(AdornerMenuInvokeParams), null),
        Request(EditorCloseDropDown, typeof(DocumentRef), null),
        new(FrameAck, RpcMethodKind.ClientNotification, typeof(FrameAckParams), null),
        new(DocumentActivate, RpcMethodKind.ClientNotification, typeof(DocumentRef), null),
        new(RequestCancel, RpcMethodKind.ClientNotification, typeof(RequestCancelParams), null),
        new(ProjectBuildState, RpcMethodKind.ClientNotification, typeof(ProjectBuildStateParams), null),
        new(SettingsChanged, RpcMethodKind.ClientNotification, typeof(SettingsChangedParams), null),
        Notification(GlyphsUpdate, typeof(GlyphsUpdateParams)),
        Notification(SelectionChanged, typeof(SelectionChangedParams)),
        Notification(DocumentDirtyChanged, typeof(DirtyChangedParams)),
        Notification(DocumentSaveRequested, typeof(DocumentRef)),
        Notification(DocumentSourceChanged, typeof(SourceChangedParams)),
        Notification(DiagnosticsUpdate, typeof(DiagnosticsUpdateParams)),
        Notification(SurfaceSizeChanged, typeof(SurfaceSizeChangedParams)),
        Notification(ProjectLoaded, typeof(ProjectLoadedParams)),
        Notification(CommandsChanged, typeof(CommandsChangedParams)),
        Notification(EditorClosed, typeof(EditorClosedParams)),
        Notification(EditorShown, typeof(EditorShownParams)),
        Notification(OutlineChanged, typeof(OutlineChangedParams)),
        Notification(DesignerOpenDocument, typeof(DesignerOpenDocumentParams)),
        Notification(DocumentReadOnlyChanged, typeof(DocumentReadOnlyParams)),
        Notification(DocumentLanguageChanged, typeof(DocumentLanguageChangedParams)),
        Notification(ProjectBuildProgress, typeof(ProjectBuildProgressParams)),
        Notification(SurfacePopups, typeof(SurfacePopupsParams)),
        Notification(SnapLinesFlash, typeof(SnapLinesFlashParams)),
    ];

    /// <summary>The method with this name, or null.</summary>
    public static RpcMethodInfo? Find(string name) => All.FirstOrDefault(m => m.Name == name);

    private static RpcMethodInfo Request(string name, Type? paramsType, Type? resultType) => new(name, RpcMethodKind.ClientRequest, paramsType, resultType);

    private static RpcMethodInfo Notification(string name, Type paramsType) => new(name, RpcMethodKind.ServerNotification, paramsType, null);
}
