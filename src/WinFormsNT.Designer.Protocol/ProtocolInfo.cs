// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

namespace WinFormsNT.Designer.Protocol;

/// <summary>Protocol identity, exchanged in <c>session/initialize</c>.</summary>
public static class ProtocolInfo
{
    /// <summary>
    ///  The protocol version. Any change to a message, a method or the frame format increments it; a client and a
    ///  server with different versions refuse to talk (<see cref="JsonRpc.RpcErrorCodes.ProtocolVersionMismatch"/>).
    ///  Version 2: frame payloads are RGBA8 with straight alpha. Version 3: project/build, project/loaded.
    ///  Version 4: command/list, command/status, command/invoke, commands/changed;
    ///  DocumentOpenResult.rootComponentId. Version 5: selection/selectRect. Version 6:
    ///  session/setTheme. Version 7: editor/closed, GlyphKind.Adorner. Version 8: document/attach, property/reset,
    ///  PropertyItem.IsMixed, IsFlags and Children. Version 9: event/list, event/set, outline/get, component/move,
    ///  outline/changed. Version 10: tabOrder/set, GlyphKind.TabOrder, Glyph.Label. Version 11: document/reload. Version 12: document/source. Version 13: ToolboxItem.FullName, Assembly, Origin; PropertyItem.IsLocalizable, BoundTo. Version 14: project/readFile. Version 15: document/activate. Version 16: DocumentOpenResult.FrameOrigin, SurfaceSizeChangedParams.FrameOrigin. Version 17: PropertyItem.PaintValue, PropertyOpenEditorParams.InOwner, editor/shown. Version 18: guide/list, guide/set, guide/move.
    ///  Version 19 (several contracts in one increment; every addition is optional or a
    ///  new method). Hosts: request/cancel, project/buildState, settings/changed, document/setReadOnly,
    ///  document/readOnlyChanged, project/buildProgress; DocumentAttachResult.ReadOnlyReason,
    ///  SelectionChangedParams.PrimaryBounds; the errors RequestCancelled and DocumentReadOnly. Adorners: adorner/drag,
    ///  adorner/click, adorner/text, adorner/menu, adorner/menuInvoke, surface/popups; GlyphsUpdateParams.Adorners,
    ///  DropTarget.Slots, DragCommitParams.Slot. Editing: document/languageChanged, snapLines/flash;
    ///  DragCommitParams.Copy, ComponentAddResult.ShowActions, SnapLine.Priority, DocumentOpenResult.Language,
    ///  DocumentAttachResult.Language.
    ///  Version 20: PropertyOpenEditorResult.Native and NativeHandle (an editor's dialog opened as a window
    ///  of the system, and that window's handle for the IDE that owns it); editor/closeDropDown (a drop-down closed
    ///  as the property grid closes it, keeping what was set in it), PropertyOpenEditorParams.DropDownWidth, PropertyListResult.HasPropertyPages.
    ///  Version 21: DocumentOpenResult.ReadOnlyReason (a class without InitializeComponent opens read-only).
    ///  Version 22 (the streamed dialogs; every addition is an optional member): SurfacePopupsParams.Version and
    ///  PointerInputParams.PopupsVersion (the page says which popups it showed when the pointer was pressed),
    ///  SurfacePopup.Tooltip, ViewportSetParams.VisibleArea.
    /// </summary>
    ///  Version 23 (inheritance shown; optional additions): GlyphKind.Inherited (with its tooltip in Glyph.Label),
    ///  GlyphKind.Lock sent for a selected locked or read-only inherited control, OutlineNode.Inheritance;
    ///  HitTestResult.BandsInside and SelectionSelectRectParams.ContainerId (a rubber band inside a container);
    ///  EventItem.IsReadOnly, GlyphKind.DesignBorder, ActionListResult.Title.
    ///  Version 24 (the toolbox's filters follow the selection; optional additions): ToolboxListParams.ComponentId (toolbox/list
    ///  takes ToolboxListParams instead of DocumentRef, the same JSON without it), ToolboxItem.Disabled.
    ///  Version 25 (the outline's eye and padlock; optional additions): component/setDesignFlags,
    ///  OutlineNode.IsHidden and OutlineNode.IsLocked.
    ///  Version 26 (an editor shown in another page; optional addition): document/attach of an open editor's surface,
    ///  DocumentAttachResult.Editor, Content and Resizable of EditorShownParams and PropertyOpenEditorResult,
    ///  ViewportSetParams.Fill.
    ///  Version 27 (forms whose design is in XAML; an optional addition): DocumentSourceResult.CodePath.
    public const int Version = 27;

    /// <summary>The WebSocket path on the server.</summary>
    public const string WebSocketPath = "/ws";

    /// <summary>The query parameter that carries the session token on the WebSocket URL.</summary>
    public const string TokenQueryParameter = "token";
}
