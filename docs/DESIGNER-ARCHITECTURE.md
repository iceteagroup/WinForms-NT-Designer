# How the WinForms-NT Designer works, and how it is extended

A brief for the documentation writer. It explains the designer's architecture end to end and its extensibility
model, and notes where the WPF-NT and MAUI-NT designers differ. Every statement points at the source that backs it
(paths are relative to this repository unless they name another one). The vendor-facing reference stays
[EXTENDING.md](EXTENDING.md); this document is the "how it works" companion and should not duplicate its API tables.

Checked against `main` at `1b6e05f` (December 2026), protocol version 26
(`src/WinFormsNT.Designer.Protocol/ProtocolInfo.cs`). The design-time services (section 9.5) and API level 4 closed
the service gaps and are on `main` since `1b6e05f`.

---

## 1. The idea in one paragraph

The real WinForms-NT controls run, headless, in a .NET **designer server** process. They paint into managed bitmaps
(System.Drawing.Managed), and only the regions that changed are streamed to a **web client** that draws them on an
HTML canvas. Selection, handles, snap lines, the property grid, the toolbox and the outline are drawn in TypeScript
on top. Each IDE (Visual Studio, VS Code, Rider) only embeds that web page and keeps the file's text. That is why the
same designer runs in three IDEs on Windows, Linux and macOS, and why there is no Win32 or stock System.Design
anywhere in it (`tests/WinFormsNT.Designer.Architecture.Tests` enforces "no P/Invoke, no Win32, no stock
System.Windows.Forms / PresentationFramework").

```
 IDE host (VS / VS Code / Rider)            Designer server (.NET, one per project)
 ┌───────────────────────────────┐          ┌──────────────────────────────────────────────┐
 │ keeps the .Designer.cs text,  │  bridge  │ RpcSession (JSON-RPC over WebSocket)          │
 │ undo, dirty state, save       │◄────────►│ DocumentHost: load, edit, select, drag, ...   │
 │ ┌───────────────────────────┐ │          │ DesignerLoader → live controls (headless)     │
 │ │ web client (WebView2/     │ │ WebSocket│ DesignPlatform → SurfacePixels → FrameStreamer│
 │ │ webview/JCEF)             │◄┼──────────┤ ComponentDesigners + design assemblies (ALC)  │
 │ │ canvas + TS overlays      │ │ JSON-RPC │ DesignerCodeEditor → minimal text edits       │
 │ └───────────────────────────┘ │ + binary │ MCP tools (optional)                          │
 └───────────────────────────────┘  frames  └──────────────────────────────────────────────┘
```

## 2. Repository map

| Path | What it is |
|---|---|
| `src/WinFormsNT.Designer.Server` | The server: `Hosting/DesignerServer.cs` (Kestrel on 127.0.0.1, token), `Rpc/` (JSON-RPC session), `Documents/` (everything about an open form, split into `DocumentHost.*.cs` by feature), `Streaming/` (frames), `Mcp/` (agent tools). |
| `src/WinFormsNT.Designer.Core` | `Platform/DesignPlatform.cs` (the headless WinForms-NT platform), `Rendering/SurfacePixels.cs` (a window's RGBA pixels and dirty rectangles). |
| `src/WinFormsNT.Designer.Serialization` | Reading and writing `InitializeComponent` in C# and Visual Basic, `.resx`, project resources and settings. |
| `src/WinFormsNT.Designer.ProjectSystem` | Building the user's project and loading it in a collectible `AssemblyLoadContext` (`ProjectLoadContext.cs`). |
| `src/WinFormsNT.Designer.DataSources` | The data source wizard without its dialogs: databases, REST services, generated classes, changes to the project's files. `Tool/` is the source of the helpers. |
| `src/WinFormsNT.Designer.Protocol` | The wire contract: `JsonRpc/RpcMethods.cs`, `Messages/*.cs`, `Frames/FrameFormat.cs`. TypeScript types are generated from it (`tools/ProtocolGen`). |
| `src/WinFormsNT.Designer.Extensibility` | The public API for vendors (namespace `WinFormsNT.Design`), shipped as `IceTeaGroup.WinForms-NT.Designer.Extensibility`. |
| `src/WinFormsNT.Designer.Extensibility.Analyzers` | The Roslyn analyzer (WFDA001 to WFDA006) packed into that package. |
| `src/WinFormsNT.Designer.Designers` | The 22 built-in designers, written on the public API only. |
| `shared/web-client`, `shared/protocol-ts` | The TypeScript client and the generated protocol types. |
| `hosts/visualstudio`, `hosts/vscode`, `hosts/rider` | One thin host per IDE. |

## 3. Process model and hosting

- **One server per project.** Each IDE host starts `winforms-nt-designer.dll` with `dotnet` for the project of the
  form (`hosts/vscode/README.md`, `hosts/rider/README.md`, `hosts/visualstudio/README.md`). It binds to 127.0.0.1
  only and requires a host-supplied session token, passed in the URL fragment so it is never logged
  (`Hosting/SessionToken.cs`, `shared/web-client/src/page.ts`). `Hosting/ParentProcessWatcher.cs` ends the server
  with its IDE.
- **The user's code runs in the server.** The project is built (`ProjectSystem/ProjectBuilder.cs`) and loaded into a
  collectible `AssemblyLoadContext`, one generation per build (`ProjectSystem/ProjectLoadContext.cs`). WinForms-NT,
  System.Drawing.Managed and the framework resolve to the server's copies so a user control *is* a
  `System.Windows.Forms.Control` of the designer; the project's WinForms-NT version comes from its restore
  (`ProjectSystem/ProjectPackages.cs`). A reference that the build does not copy to the output (`Private` false) is
  loaded from a copy of the referenced file. After a rebuild a new context is loaded and the documents reload.
- **Contrast with WPF and MAUI:** those designers split the work in two processes, see section 12.

## 4. Loading a form

1. `Serialization/DesignerLoader.cs` parses the `.Designer.cs` (or `.Designer.vb`) with Roslyn. It creates the root
   from the designed class's **base type** (the designed class's constructor never runs) and then **interprets** each
   statement of `InitializeComponent` against live components sited in a `DesignContainer`
   (`Serialization/DesignContainer.cs`, `ISite.DesignMode` true). It does not compile or execute the method.
2. Expressions are evaluated by `Serialization/ExpressionEvaluator.cs`; type names resolve through
   `Serialization/TypeResolver.cs` (framework, WinForms-NT, System.Drawing.Managed, the project, file and global usings).
3. `new ComponentResourceManager(typeof(Form1))` is replaced at design time by `Serialization/DesignResources.cs`,
   which reads the `.resx` text directly, so an unsaved resource edit shows at once.
4. Some values are **shadowed**, kept rather than applied: `Visible` and `Enabled` on every component, and the root
   form's window placement. Every control stays visible and clickable, and editing the value only rewrites the
   statement.
5. A statement that cannot be interpreted is reported and kept verbatim. A control whose constructor throws is
   replaced by `DesignErrorPlaceholder` (a box naming the failure, WFD4001); the source is never rewritten for it.
6. Event hookups are recorded, never wired, so user code does not run at design time.

## 5. Rendering and streaming

- **Headless platform.** `Core/Platform/DesignPlatform.cs` is WinForms-NT's headless `IPlatform` with every window
  wrapped in a `DesignWindow` that reports what WinForms-NT presents: the surface and its **dirty rectangle**. Design
  windows never get a screen window. The virtual screen is 16384 x 16384 so no form is clamped.
- **Pixels.** `Core/Rendering/SurfacePixels.cs` keeps each window's pixels as RGBA8, composited over the design-area
  background, and raises `Changed(rect)` on the UI thread. WinForms-NT reports the exact dirty rectangles, so there is
  no frame diffing (WPF and MAUI diff renders, see section 12).
- **Zoom** (25% to 800%) is only a render scale on the server. Layout stays at 100% in design units, so zooming can
  never move a control (`shared/web-client/src/zoom.ts`).
- **Frame streamer** (`Server/Streaming/FrameStreamer.cs`). One per document and client. Dirty rectangles accumulate
  in a `RectSet`; a frame carries only the part inside the client's viewport. At most **2 frames** wait for
  `frame/ack`; while they wait, dirty regions keep merging, so a slow client gets fewer, larger updates and never a
  queue. When the page is hidden (minimised, locked) nothing is built; the next shown viewport gets one full frame
  (`Rpc/PageVisibility.cs`, `shared/web-client/src/visibility.ts`).
- **Compression** (`Streaming/FrameCompressor.cs`): LZ4 block compression for frames of at least 64 KB of raw pixels
  (`--frame-compression auto|none|lz4`). Small updates such as a caret go raw.
- **Binary frame format** (`Protocol/Frames/FrameFormat.cs`): a 40-byte header (`NTFR`, version, flags, document id,
  sequence, scale, viewport) and per rectangle `x, y, w, h, length, payload`. Payloads are canvas `ImageData` layout:
  RGBA, straight alpha. Flags: `FullFrame`, `DragPreview` (a drag picture, not the surface), `GlyphLayer` (the
  server-painted adorner layer).
- **Client side** (`shared/web-client/src/surface.ts`, `shared/protocol-ts/src/frames.ts`, `lz4.ts`): decodes and
  `putImageData`s each rectangle onto the frame canvas, then acknowledges.

## 6. The web client and its layers

The client is plain TypeScript, no framework (`shared/web-client/src`, ~18k lines). The surface is a stack of canvases:

1. **Frame canvas**: the streamed pixels of the form.
2. **Glyph layer**: server-painted `Adorner`s of vendor designers (frames flagged `GlyphLayer`).
3. **Popup canvases** (`popups.ts`): windows a designed control shows while designing (an open drop-down) streamed as
   surfaces of their own at the place the server names.
4. **Overlay canvas** (`editor.ts`, `glyphs.ts`, `adorners.ts`, `dropslots.ts`, `snap.ts`): selection frames and
   handles, input adorners, drop marks, snap lines, the rubber band. It owns the pointer.

The user's own snap lines are added and removed with a click on a ruler, and dragged on the surface or by their marker;
the server moves the line and the controls on it in one undo step (`guide/*`, kept in the form's `.resx`).

Around the surface: toolbox (`toolbox.ts`), property grid (`properties.ts`, `layout.ts`), outline (`outline.ts`),
component tray (`tray.ts`), smart-tag panel (`smarttag.ts`), the problems bar (`problems.ts`), and an accessible
hidden tree for screen readers (`surfacetree.ts`). The UI is localized in five languages (`i18n.ts`) and takes the
IDE's own theme colors (`hosttheme.ts`).

**Pickers drawn in the browser.** The color picker (`colorpicker.ts`), the font editor (`fonteditor.ts`,
`fontproperty.ts`) and the drop-downs for Anchor, Dock, ContentAlignment and Padding-like properties
(`layoutpopups.ts`) are drawn by the page, shared across the three NT designers. The server marks a property for them
with `PropertyItem.webEditor`. Every other editor is server-rendered (section 9).

**No designer code runs in the client.** It draws what the server describes and forwards gestures; the server owns
selection, commands, the model and the source (`editor.ts` header comment).

## 7. Interaction: selection, drag, resize, drop

**Selection.** Hit testing and selection are on the server (`selection/hitTest`, `selection/set`,
`selection/selectRect`). The server sends glyphs (`glyphs/update`): selection frames, grab handles, adorners. The
client draws them at a constant screen size and decides locally which glyph is under the pointer.

**Move and resize: the server paints only twice** (`Documents/DocumentHost.Drag.cs`, `shared/web-client/src/editor.ts`):

1. `drag/begin`: the server returns a **drag package**: snap lines (the dragged control's own and the ones it may
   snap to), the grid, drop targets in a contract order (parent before child, siblings back to front), selection
   constraints and, for a single component, the **drop slots** its possible parents' designers offer. For a move it
   hides the dragged controls by giving each an **empty `Region`**, so nothing reflows, and streams that repaint. The
   client keeps the controls' pictures from the frame as it was.
2. During the drag the client moves the pictures, snaps (`snap.ts`, nearest line within reach, priority as
   tie-break) and picks the drop target or slot at 60 fps with **no round trip**.
3. `drag/commit`: the server restores the regions, applies the new bounds and parent (or copies with Ctrl) as **one
   transaction and one undo step**, writes the code, reloads and streams the repainted area. `drag/cancel` restores.

Components that are not controls (a strip's items) are dragged only over slots, and their drop calls the owning
control's designer's `OnDrop`. Toolbox drops use `drag/begin` with `create` for the marks, then `component/add`.
Arrow keys nudge (Shift resizes), and Snap to Grid is a per-document option.

**In-place gestures without round trips.** Input adorners (drag, click, text) run locally in the client
(`adorners.ts`, `textentry.ts`) and call back once when the gesture ends (`adorner/drag`, `adorner/click`,
`adorner/text`, `adorner/menuInvoke`).

**Where the web view gives the page no drags back** (Avalonia's on Linux: its window takes the drop), the host adds
`drags=pointer` to the page's address, and the pointer does the toolbox's and the outline's drags (`pointerdrag.ts`).

## 8. Editing, source and undo

- **Every change is a transaction over the designer file's text**, then the design is **reloaded from the text**
  (`Documents/DocumentHost.Editing.cs`). One edit at a time per session. The client is then told what changed: source,
  dirty state, diagnostics, size, selection, glyphs, command states.
- **Minimal edits.** `Serialization/DesignerCodeEditor.cs` and `CodeValueWriter.cs` write only the statements that
  change, in Visual Studio's CodeDom style (`this.button1 = new System.Windows.Forms.Button();`) or, with "Write modern
  C#", target-typed `new()` and method groups (`DesignerCodeStyle.cs`). Untouched text stays byte for byte, with the
  original encoding and line endings (`DesignerFile.cs`). Visual Basic is supported (`Serialization/VisualBasic`).
- **Rewrite in Modern C#** (the surface's context menu beside the Format items, VS Code's command palette, Rider's
  Tools > WinForms NT Designer and Find Action; `code.rewriteModern` and `code.rewriteModernShort`) rewrites the
  statements InitializeComponent already has in place (`DesignerCodeEditor.Rewrite.cs`), the second also without
  `this.` and with the short names the file's usings and the project's global usings allow. The new code is loaded
  and compared with the old one (`DesignComparison.cs`) before it is kept; one undo step (`DocumentHost.Rewrite.cs`).
- **Forms in XAML.** A form whose InitializeComponent loads `Form1.Designer.xaml` (`XamlLoader.Load`; the format is
  WinForms-NT's `docs/XAML.md`) is edited through a projection (`Serialization/Xaml/XamlDesign.cs`): the XAML and the
  statements beside the Load call become the C# the loader and the code editor work on, and after an edit the change
  goes back as a minimal edit of the XAML (`XamlEditor.cs`). What XAML cannot say is written as code after the Load
  call; a VB form's events stay `Handles` clauses. XAML that cannot be read is reported at its line (`WFD4008`).
- **Writing the XAML** (the MCP tool `winforms_write_source`, `DesignerFile.WriteXaml`): edits or a whole text, one undo
  step, loaded at once, its problems returned. While the XAML is not well formed (written so, or typed) the form stays
  as the last XAML that loaded has it, and other edits are refused. The designer file's fields follow the names.
- **Convert to XAML / Convert to Code** (the surface's context menu, VS Code's command palette, the MCP tool
  `winforms_convert_design`; `code.convertToXaml` and `code.convertToCode`) moves a design between the two, in C# and
  VB (`DocumentHost.Xaml.cs`). The converted form is loaded and compared with the form as it was before it is kept, and
  a project whose WinForms-NT has no `XamlLoader` is refused. One undo step, which creates or deletes the file.
- **Localizable forms** write localizable values to the culture's `.resx` with `resources.ApplyResources`
  (`ResxData.cs`); design-time metadata such as `Locked` goes to `.resx <metadata>` (`ResxMetadata.cs`).
- **The IDE owns the text.** The client relays each `document/sourceChanged` to the host, which applies it to its
  buffer as one undo step, and sends back external edits as `document/reload` (`shared/web-client/src/hostbridge.ts`,
  `hosts/*/README.md`). The IDE's undo, dirty state, save and git therefore see every designer change. The server also
  keeps its own undo stack per file (`DesignerFile.cs`).
- **Code-behind.** Event handlers are created in, and found from, the form's main file (`CodeBehind.cs`,
  `DocumentHost.Events.cs`).

## 9. Extensibility model

The vendor guide is [EXTENDING.md](EXTENDING.md). What the writer should explain conceptually:

### 9.1 Two assemblies, no stock System.Design

The runtime assembly holds the controls and names its designer and editors **by string**
(`[Designer("Vendor.Gauges.Design.DialDesigner, Vendor.Gauges.Design")]`), so it never references the designer. The
design assembly references `IceTeaGroup.WinForms-NT.Designer.Extensibility`, is found next to the runtime assembly
or in the package's `design/` folder (with API-level subfolders `design/<level>/<tfm>/`), and is loaded into the
project's load context (`Documents/ComponentDesigners.cs`).

### 9.2 Designers are declarative

`ComponentDesigner`, `ControlDesigner`, `ParentControlDesigner` and `DocumentDesigner` keep the familiar names but are
NT's own classes (`src/WinFormsNT.Designer.Extensibility`). Instead of painting, hooking window messages and handling
mouse events, a designer **returns data** that the server sends and the client acts on:

| Member | Returns |
|---|---|
| `SelectionRules` | Which edges resize, whether it moves. |
| `SnapLines` | Extra lines (text baseline), with `SnapLinePriority`. |
| `Adorners` | Paint-only overlays drawn on the server glyph layer. |
| `InputAdorners` (level 2) | `DragAdorner`, `ClickAdorner`, `TextAdorner`, with cursor, look, scope, tooltip and menu. Their callbacks run on the server as one recorded change. |
| `GetDropSlots` / `OnDrop` (level 2) | Places offered to a dragged component and how a non-control is placed. |
| `ActionLists` | Smart-tag items (`DesignerActionList`). The smart tag opens when the component is dropped from the toolbox, unless `AutoShow` says no. A property marked with `[DesignerActionList]` is added without a designer. |
| `InitializeNewComponent` | Default values, `AddChild`, `AddItem` for toolbox drops. |
| `GetHitTest` | Whether a click goes to the control itself. |
| `CanParent` / `CanBeParentedTo`, `DesignPadding` | Containment rules. |
| `IToolboxUser` (level 3, root designers) | Which toolbox items a design accepts. |

**Built-in designers (22)**, written only on the public API (`src/WinFormsNT.Designer.Designers`): ButtonBase, ComboBox,
DataGridView, DataRepeater, DataRepeaterItem, FixedHeight, FlowLayoutPanel, GroupBox, ImageList, Label, ListBox,
ListView, Panel, PictureBox, SplitContainer, SplitterPanel, TabControl, TabPage, TableLayoutPanel, TextBox, ToolStrip,
TreeView. They show what the API can do: layout-panel slots, table rails and track menus, splitter and column-edge
adorners, "Type Here" entries for strips.

**Verbs and the default action:** with the gap fixes, a designer's `Verbs` appear in `IMenuCommandService.Verbs`
(`DocumentHost.HostServices.cs`), but the page has no menu that shows verbs. `DoDefaultAction` is still never called:
a double click uses the server's own default-event logic.

### 9.3 Recorded changes and undo

Callbacks (smart-tag methods, adorner callbacks, `OnDrop`) run on the server inside `DesignChanges.Record` /
`RecordAll`. Whatever they change through property descriptors (`SetProperty`), `IDesignerHost.CreateComponent` /
`DestroyComponent`, or `IComponentChangeService.OnComponentChanging/OnComponentChanged` is collected and written as
**one undo step**. A callback that changes nothing writes nothing. Components can only be created or destroyed while
a change is recording (`Documents/DesignHost.cs`).

### 9.4 Property editors

`PropertyEditor` replaces `UITypeEditor` (`src/WinFormsNT.Designer.Extensibility/PropertyEditor.cs`). `GetStyle`
returns `DropDown` or `Modal`, and `CreateEditor` returns an **ordinary WinForms-NT control**. The server renders it
headless as a surface of its own and streams it into a popup. This is the only kind of surface that takes the user's
pointer and keyboard (`input/pointer`, `input/key`), so the editor works in every IDE with no web or IDE code. The
editor ends with `context.Commit(value)` (one undo step) or `Cancel()`. What the editor's own controls open (a combo
list) comes as popup surfaces (`shared/web-client/src/propertyeditor.ts`).

In every host the form refuses edits while a dialog is open on it, and holds the host's reloads until it has ended
(`Documents/DocumentHost.DialogLock.cs`). How VS Code shows a dialog is described at the end of this section.

Editor resolution when a property names no `PropertyEditor` (`Documents/EditorCatalog.cs`,
`DocumentHost.TypeEditors.cs`, `FallbackEditors.cs`): the designer's own editors (images, image lists, data sources,
list view groups, table styles...), then WinForms-NT's stock `UITypeEditor`s by name, run on the server against a
designer-provided `IWindowsFormsEditorService`. Anchor, Dock and the collection editors are reimplemented on NT. Color,
font, Anchor/Dock/alignment and Padding are replaced by the browser pickers. Lists of plain objects, arrays of simple
values and `Nullable<T>` get generic editors.

#### The data source wizard

"Add New Data Source..." of a DataSource list opens the wizard (`Documents/DataSourceWizard/`,
`DocumentHost.DataSourceWizard.cs`). What it generates is in `WinFormsNT.Designer.DataSources`:

- **No database driver is in the designer.** `DataToolHost.cs` builds a small helper from `Tool/Database` on the user's
  computer the first time a kind of database is used, with the driver from the user's NuGet sources, and keeps it in the
  user's cache folder. Each request is a process of its own: JSON on its standard input and output. The connection
  string is only ever on that input, never an argument, a file or a log.
- **Planned, then written.** A source is a `DataSourcePlan`: every file with its text before and after. The last page
  shows it; Finish writes all of it or nothing (`DataSourcePlan.Write`). Then the project is built, and the binding, the
  `BindingSource` and the loading code are one undo step of the form.
- **Passwords stay out of the project.** `App.config` has the connection string without the password, which goes to the
  project's .NET user secrets (`ConnectionFiles.cs`).
- **REST services.** `ServiceAddress.cs` finds and reads the OpenAPI description, `Tool/OpenApi` (NSwag) makes the client
  from it, and `RestSource.cs` picks the operations a control can show: a GET that answers with objects and needs no
  argument without a default. A service without a description gets its classes from an answer (`SampleClasses.cs`). The
  address goes to `App.config`; a token or key goes to the user secrets, and never to the helper.

#### Dialogs in VS Code: the modal editor

A property editor's dialog must block the IDE. VS Code gives an extension no modal loop and no window of its own, and a
window of another process cannot be made modal over it on every platform (not on Wayland, nor on macOS). Since version
1.110 VS Code has **modal editors**: an editor in the middle of the window, over a scrim, with nothing behind it usable.
The designer shows its dialogs in one, on every platform. The code is `hosts/vscode/src/editordialogs.ts` and
`hosts/vscode/src/modaleditors.ts`. The pattern works for any designer whose dialogs are web content.

**1. A custom editor for the dialogs.** `package.json` contributes a custom editor with a file name pattern of its own
and `"priority": "option"`. The extension registers a `CustomReadonlyEditorProvider` for it with
`retainContextWhenHidden`. There is no file: the document is a URI of a made-up scheme that names the open dialog.

```json
{ "viewType": "winformsNT.editorDialog", "displayName": "WinForms NT Editor Dialog",
  "selector": [{ "filenamePattern": "*.winformsnt-dialog" }], "priority": "option" }
```

VS Code's caption shows the panel's title and, beside it, the URI's folder. The URI is therefore
`winformsnt-dialog:<component>/<property>.winformsnt-dialog?<designer>#<dialog>`, and `panel.title` is the property.

**2. Opening it.** The public `vscode.openWith` does not pass a modal editor's options, so the extension runs the
command behind it. `-4` is VS Code's `MODAL_GROUP`:

```ts
vscode.commands.executeCommand("_workbench.openWith", uri, viewType, [-4, { modal: { size: { width, height } } }]);
```

The command is internal to VS Code and may change. A dialog that did not open (an error, or no panel afterwards) is shown
in the designer's page instead.

**3. The size.** `size` is the whole modal editor: the content, 33 pixels of caption and a line of 1 pixel around it. VS
Code shows none smaller than 400 x 300. An open modal editor takes no other size, only `modal: { maximized: true }`,
and `false` for back. A dialog that can be resized gets at least 600 x 480, because what it opens over itself (a color
list, the Font dialog) cannot be drawn outside the modal editor; when that does not fit, the page asks for the whole
window (`editorDialogRoom`).

**4. The content.** The modal editor's webview loads a second page of the designer server, which takes the open dialog
over from the designer's page (`document/attach` of its surface). The dialog itself goes on: it was not started again.
VS Code's caption is the only one: the page cuts off the dialog's own (`Content`, its client area). A dialog that can be
resized is laid out in the size of the page (`viewport/set` with `Fill`), so its controls must be anchored or docked. A
fixed one, such as a message box, stays in the middle. The page puts the focus in the dialog whenever it gets it.

**5. Closing.** A modal editor closes by its X or by a click outside. An extension cannot refuse that, so both are the
dialog's **Cancel** (`onDidDispose` of a panel that is still listed as open). When the dialog ends by itself
(OK, Cancel, or Escape, which the dialog's page handles: it closes an open list first), the extension first takes it off that list and then disposes the panel. Closing or reloading the
designer closes its dialogs too.

**6. The button that docks it.** VS Code's caption has a button that moves a modal editor to a tab, which would let the
window be used under the dialog. `onDidChangeViewState` with another `viewColumn` tells it. The extension opens a **new**
modal editor on a new URI, and disposes the tab after that. Moving the same editor back does not work: its webview then
gets no keys.

**7. Where there are none.** Before VS Code 1.110, or with `workbench.editor.useModal` set to `off`, the dialog is shown
in the designer's page (`modalEditorsAvailable`). `engines.vscode` need not be raised.

| Message | Direction | Meaning |
|---|---|---|
| `editorDialog` (`editorId`, `width`, `height`, `component`, `property`, `resizable`) | page to extension | show this dialog |
| `editorDialogClosed` (`editorId`) | page to extension | it has ended: close the modal editor |
| `editorDialogRoom` (`needed`) | dialog's page to extension | the whole window, or back |
| `editorDialog` (`editorId`, `action`: `show` or `cancel`) | extension to page | show it in the page; or the user closed it |

The designer's page gives its dialogs away only when it was opened with `dialogs=host`. Visual Studio and Rider do not
pass it: there the dialog is a window of the system, owned by the IDE's (`NativeDialogOwner` in both hosts).

The theme is the IDE's, light or dark, given to the page from `vscode.window.activeColorTheme`. The dialogs are drawn in
the designer's own light and dark themes (`Documents/SurfaceTheme.cs`), not in the form's.

### 9.5 Design-time services

The server implements the standard `System.ComponentModel.Design` interfaces itself and registers them on the
design container (`Documents/DocumentHost.Actions.cs`, `DocumentHost.HostServices.cs`). Designers reach them with
`GetService`. The table is the state on `main`, verified in its source; the vendor
reference is `docs/EXTENDING.md`, "Design-time services".

| Service | Implementation | What it does |
|---|---|---|
| `IComponentChangeService` | `Documents/DesignChanges.cs` | `ComponentChanging` / `ComponentChanged` for every property change to the live design (grid, smart tag, adorner callback, drag). `ComponentAdding/Added` and `ComponentRemoving/Removed` for components the host creates or destroys and for Delete. `ComponentRename` for a rename. Components added from the toolbox, pasted or copied by a Ctrl drag are created by the load after the edit: `ComponentAdding` / `ComponentAdded` fire for them on the reloaded design, after `InitializeNewComponent`, and what a listener changes goes into the same undo step. |
| `IDesignerHost` | `Documents/DesignHost.cs` | Create and destroy inside a callback, transactions, `GetDesigner`, `GetType`. `Loading` is true until every designer of the load exists; then `LoadComplete` and `Activated` fire once. `Deactivated` fires when the design is replaced by the next load or closed. |
| `ISelectionService` | `Documents/DesignSelection.cs` | Complete, including `SelectionChanged` and `SetSelectedComponents` inside a callback. |
| `INameCreationService` | `Documents/DesignServices.cs` | Toolbox-style names (`dial1`), validity of a field name. |
| `IReferenceService` | `Documents/DesignServices.cs` | Components by name and type; the component a part belongs to. |
| `IExtenderProviderService`, `IExtenderListService` | `Documents/DesignServices.cs` | Providers a designer adds extend the components for `TypeDescriptor`. |
| `IEventBindingService` | `Documents/DocumentHost.EventBinding.cs` | Events as properties; setting one in a callback writes the `+=` line and an empty handler. `ShowCode` returns false. |
| `IMenuCommandService` | `Documents/DocumentHost.HostServices.cs` | Add, remove and find commands and verbs. `GlobalInvoke` on a standard command (Delete, Copy, Paste, Undo, align, size...) runs the server's own command after the callback's change is written. The page shows no menu of designer commands or verbs, and `ShowContextMenu` does nothing. |
| `IDesignerSerializationService` | `Documents/DocumentHost.HostServices.cs` | Serialize works like Copy; deserialize works like Paste, after the callback. |
| `DesignerActionService`, `DesignerActionUIService` (level 4, NT types) | `Documents/DocumentHost.HostServices.cs` | Smart-tag lists of any component, and lists a designer adds. `ShowUI` and `HideUI` are accepted and change nothing (the page owns the panel). |
| `IUIService` | `Documents/DesignUi.cs` | `ShowMessage` / `ShowError` become document problems (WFD6002); dialogs and choices throw `NotSupportedException`. |
| `IWindowsFormsEditorService` | `DocumentHost.TypeEditors.cs` | Given to stock `UITypeEditor`s the server runs. |

**The one rule a ported designer must know:** the design is **reloaded from text after every edit** (section 8). Each
load has new components, designers and services, so a designer subscribes in `Initialize` and unsubscribes in
`Dispose`. A handler that throws is not called again; if it is a designer's method, that counts as the designer's
failure (WFD6001).

### 9.6 Fault isolation

Every call into a design assembly goes through `ComponentDesigners.Call`. If a designer throws, the component gets
its built-in designer, the document reports **WFD6001** with the stack trace, and the session continues. A designer
type that fails **three times** is disabled until the project is rebuilt. A callback's half-applied changes cause a
reload inside the same edit, so no request sees a diverged design.

### 9.7 The analyzer

`src/WinFormsNT.Designer.Extensibility.Analyzers` ships in the package: WFDA001 (stock desktop or design assemblies
referenced), WFDA002 (P/Invoke), WFDA003 and WFDA004 (a `[Designer]` / `[Editor]` naming a missing, wrong or
uncreatable type), WFDA005 (API used above the targeted level, `WinFormsNTDesignerApiLevel`), WFDA006 (invalid level).
WPF and MAUI have no such analyzer; they rely on the public API analyzers and architecture tests in their own repos.

### 9.8 Versioning

`DesignerApi.Level` is read at run time: **4** (3 before the design-time services). Level 2 added input adorners,
drop slots, `SetProperty`, `AddChild`/`AddItem`, `AutoShow`, snap-line priority. Level 3 added `IToolboxUser`. Level 4
adds `DesignerActionService` and `DesignerActionUIService`, and the analyzer knows it. Packages can carry one build per
level in `design/<level>/`. The WPF and MAUI APIs version differently: a frozen 1.x surface tracked by
`PublicAPI.Shipped.txt`.

## 10. Porting a stock WinForms designer

A designer written for Visual Studio's `System.Design` / `System.Windows.Forms.Design` **will not load**: those
assemblies do not exist in the designer (WFDA001). Porting means rewriting it on the declarative API. A writer can
present this as a mapping:

| Stock (`System.Windows.Forms.Design`) | NT (`WinFormsNT.Design`) |
|---|---|
| `ControlDesigner.SelectionRules`, `SnapLines`, `GetHitTest`, `InitializeNewComponent` | Same names, same meaning. |
| `OnPaintAdornments`, `BehaviorService` glyphs and `Behavior` | `Adorners` (paint only) and `InputAdorners` (drag, click, text, menus). |
| `DesignerActionList`, `DesignerActionItem`s | Same model: `DesignerActionList` with header, text, property and method items. |
| `UITypeEditor` + `IWindowsFormsEditorService.DropDownControl/ShowDialog` | `PropertyEditor.CreateEditor` returning a control, `Commit` / `Cancel`. |
| `WndProc`, `OnMouseDragBegin/Move/End`, `OnSetCursor` | Not available. Use input adorners, drop slots and `OnDrop`. |
| `IComponentChangeService` events, `IMenuCommandService`, `IEventBindingService`, `DesignerActionService` | Available (9.5), with one limit: the page shows no menu for commands and verbs. |
| `ParentControlDesigner` drag-drop overrides | `GetDropSlots`, `CanParent`, `DesignPadding`. |
| `ToolboxItem` subclasses | Not used. The toolbox reflects over types and reads `[ToolboxItem]`, `[ToolboxItemFilter]`, `[ToolboxBitmap]`; `IToolboxUser` for custom filters. |

The sample `samples/ThirdPartyControl` (Dial, Deck, Rack, Legend, Ruler, Marker designers and `AccentEditor`) is
the reference port.

## 11. Agents (MCP)

The server can serve MCP tools (`Server/Mcp/DesignerTools.cs`, `DesignerTools.Bulk.cs`) that read the outline,
properties and a rendered picture, and edit as the designer does: add controls, set properties, wire events, align,
undo, save. A discovery file lets IDEs find it (`Hosting/McpDiscoveryFile.cs`, `src/WinFormsNT.Designer.McpLauncher`).

## 12. The three stacks compared

The WPF-NT and MAUI-NT designers share the client and protocol shape. The MAUI designer started as a copy of the WPF
one (`MAUI-NT-Designer/docs/UPSTREAM.md`). The WinForms designer is a separate code base with the same ideas.

| Aspect | WinForms-NT | WPF-NT | MAUI-NT |
|---|---|---|---|
| Source format | `InitializeComponent` code (C#, VB) + `.resx` | XAML | XAML |
| Loading | Roslyn parse, statements interpreted against live components | Lossless XAML text model; WPF NT loads the live tree | Same as WPF, with MAUI NT |
| Processes | One server; the project is in a collectible ALC in the server | Server + **surface host process** (`--surface-host`, stdin/stdout `HostChannel`) that owns rendering and the project's code | Server + separate `MauiNT.Designer.SurfaceHost` process over a pipe |
| Reload after a rebuild | New load context | Surface host restarted (WPF's static caches would pin a collectible context) | Same as WPF |
| Dirty regions | Reported exactly by WinForms-NT's present | Two renders diffed in 64 px tiles (`Core/Rendering/DirtyRegion.cs`) | Same as WPF |
| Pixel format | RGBA straight alpha | BGRA premultiplied, decoded in a Web Worker for large frames | Same as WPF |
| Compression | LZ4 when a frame is at least 64 KB | LZ4 when it saves at least 10% | Same as WPF |
| Hiding a dragged element | Empty `Control.Region` | `Opacity = 0` (layout unchanged) | `Opacity = 0` |
| After an edit | Full reload from text | Incremental: changed property values and simple child changes are applied in place (`SurfaceHost/IncrementalReload.cs`), else full reload | Full reload of the page every time (`SurfaceHost/SurfaceHostMain.cs` answers `InPlace = false`), although `docs/PLAN.md` lists incremental reload as done in M3 |
| Undo | IDE buffer + server stack per file | Server `TextHistory` with rebase of IDE edits; IDE buffer | Same as WPF |
| Extensibility model | WinForms designer model (`ComponentDesigner`, smart tags, `PropertyEditor`) | XAML designer model: `[ProvideMetadata]` attribute tables, `FeatureProvider`s (`AdornerProvider`, `PlacementAdapter`, `ParentAdapter`, `ContextMenuProvider`, `ActionProvider`, `DefaultInitializer`, `SelectionBehavior`, `SnapLineProvider`), `PropertyValueEditor` family, `ModelItem` and `ModelEditingScope` | Same API on MAUI types |
| Design-time services | Standard `System.ComponentModel.Design` interfaces, change events, menu commands, event binding (9.5) | `EditingContext` services and context items; `ModelService.ModelChanged` and `ModelItem.PropertyChanged` added in 1.1 | Same as WPF |
| API versioning | Levels 1 to 4, `design/<level>/` folders | Frozen 1.x (`PublicAPI.Shipped.txt`), 1.1 adds snap lines | Same as WPF |
| Vendor analyzer | Yes (WFDA001 to 006) | No | No |
| Failure limit | 3 failures, then the built-in designer until rebuild | 3 failures, then the provider is disabled for the session (`Model/FeatureHost.cs`) | Same as WPF |
| Stack-specific | Component tray, inheritance, localizable forms, VB | Template editing scope, resources panel, design-time `d:` values, rotate/skew adorners | MAUI preview (device, platform, idiom, theme), Shell and page roots |

## 13. Suggested outline for the published documentation

1. Overview: what "headless, streamed" means, and why it is cross-IDE and cross-OS.
2. Architecture: processes, the protocol, frames, the client's layers (sections 3 to 6, with the diagram).
3. A gesture end to end: a drag (section 7) and a property edit (section 8).
4. Writing a design assembly: packaging, discovery, levels (EXTENDING.md).
5. Designers, adorners, drop slots, smart tags (9.2, 9.3).
6. Property editors (9.4).
7. Design-time services and the reload-per-edit rule (9.5).
8. Robustness: fault isolation, the analyzer (9.6, 9.7).
9. Porting from Visual Studio's WinForms designer (10).
10. Agents and MCP (11).
11. Differences in the WPF-NT and MAUI-NT designers (12), linking to their own `docs/DESIGNER-ARCHITECTURE.md`.
