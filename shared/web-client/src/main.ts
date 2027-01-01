// Entry point of the web client: the session, the document's frames, and the designer's chrome (toolbar, rulers,
// themes). The page has no status line: notices.ts says where what it showed goes.

import type { Diagnostic, Guide, HostName, ThemeKind } from "../../protocol-ts/src/protocol.generated";
import { enhanceSelect } from "./selectpopup";
import { languageOf, localizePage, setLanguage, t } from "./i18n";
import { installTooltips } from "./tooltip";
import { closeContextMenu, showContextMenu, type MenuEntry, type MenuItem } from "./contextmenu";
import { readOutline } from "./outlineread";
import { RpcRequestError, type RpcClient } from "./rpc";
import { readPageParameters, preferredTheme, type ViewPanel } from "./page";
import { usePointerDrags } from "./pointerdrag";
import { startSession } from "./session";
import { hiddenViewport, PageVisibility } from "./visibility";
import { mayRecover, recoverConnection } from "./reconnect";
import { BuildProgress, isCancelled, mountBuildProgress, relayBuildProgress } from "./buildprogress";
import { connectionLostAction, errorText, Notices, setStatus, showConnectionLost } from "./notices";
import { ignoreReadOnly, mountReadOnlyBanner, ReadOnlyState } from "./readonly";
import { chooseLanguage, LanguageState, mountLanguageChip, toolboxReason } from "./language";
import { FramePainter, snapToDevicePixels, viewportFor } from "./surface";
import { DocumentEditor } from "./editor";
import { ScreenPoints } from "./screenpoint";
import { hostToolDrag, ToolboxPanel } from "./toolbox";
import { SmartTagPanel } from "./smarttag";
import { extentWithPopups, PopupSurfaces } from "./popups";
import { EditorPopup, paintLayer, routeFrame } from "./propertyeditor";
import { PropertyPanel } from "./properties";
import { OutlinePanel } from "./outline";
import { forwardKeysToVsCode } from "./hostkeys";
import { TrayPanel } from "./tray";
import { installSplitters } from "./splitters";
import { commandsFirst, connectHost, hostMessage, jcefChannel, listenForViewTheme, parentWindowChannel, viewChannel, webView2Channel, type HostChannel, type HostLink, type HostStart, type ToHost } from "./hostbridge";
import { errorDiagnostics, formErrors, ProblemsBar, renderSource, showLoadError, type OpenFile } from "./problems";
import { clampScroll, scrollBar, scrollFromThumb, sliderValue, sliderZoom, stepZoom, zoomAbout, zoomLabel, zoomLevels, type Scroll } from "./zoom";
import { fillToolIcons } from "./icons";
import type { EventSetResult, OutlineNode } from "../../protocol-ts/src/protocol.generated";
import { decodeFrame } from "../../protocol-ts/src/frames";
import type { Box } from "./glyphs";
import { layerBox } from "./adorners";
import { applyHostTheme, hostVariant, recallHostTheme, recallHostVariant, rememberHostTheme, type HostTheme, type HostVariant } from "./hosttheme";
import { SurfaceTree } from "./surfacetree";
import { fittingItems, glyphColorsFor, paintRuler, resolveTheme, rulerColorsFor, selectionAnnouncement, selectionStatus, type ThemeChoice } from "./chrome";

/** Viewport changes are sent at most this often while the window is resized. */
const viewportDebounceMs = 120;


const element = <T extends HTMLElement>(id: string) => document.getElementById(id) as T;

/** Opens a file at a line in the IDE that hosts the page (problems); null in a browser. */
let openInHost: OpenFile = null;

/** The progress line of the server's builds, with Cancel for this page's own; null until the session starts. */
let builds: BuildProgress | null = null;
/** Whether the host holds the page's document read-only (document/setReadOnly), once the document is open. */
let documentReadOnly: ReadOnlyState | null = null;

/** Builds the project: through the progress line, which offers Cancel, once there is one. */
const buildProject = (client: RpcClient) => (builds ? builds.build() : client.request("project/build"));

/** What the page has to say that nothing else shows: the IDE's notification in a host, a message in the page alone. */
const notices = new Notices(element("notice"));
notices.anchor = element("toolbar");
window.addEventListener("resize", () => notices.place());

// A request the server refused that no caller handles (deleting an inherited control, a drop on a taken cell or a
// read-only container, a component gone meanwhile) says why: before, it was only an error in the page's console, and
// the gesture did nothing in silence.
window.addEventListener("unhandledrejection", (event) => {
  if (event.reason instanceof RpcRequestError && !isCancelled(event.reason)) {
    event.preventDefault();
    notices.error(event.reason);
  }
});

/**
 * The theme the page shows now, and what changes it: the IDE's theme, and in a browser alone the operating system's.
 * The designer has no theme of its own to choose.
 */
const theme = {
  choice: "auto" as ThemeChoice,
  current: "light" as ThemeKind,
  auto: (): ThemeKind => preferredTheme((q) => window.matchMedia(q).matches),
};

/**
 * The IDE's look: the host, and the colors and font it last sent with its theme. The panels take them while
 * the page shows the IDE's theme; a theme the user chose against the IDE's shows the host's default theme of that kind.
 */
const hostLook = {
  host: "standalone" as HostName,
  kind: null as "light" | "dark" | null,
  look: null as HostTheme | null,
  /** Visual Studio's variant (2022 or 2026) as last seen, whatever the theme: what a look without colors is shown in. */
  variant: null as HostVariant | null,
};

function applyTheme(kind: ThemeKind): void {
  theme.current = kind;
  const shown = kind === "dark" ? "dark" : "light";
  document.documentElement.dataset["theme"] = shown;
  applyHostTheme(document.documentElement, hostLook.host, shown, hostLook.kind === shown ? hostLook.look : null, hostLook.variant);
}

/** The host said its theme and look: kept, remembered for the next page, and shown when the page is in that theme. */
function takeHostLook(kind: "light" | "dark", look: HostTheme): void {
  hostLook.kind = kind;
  hostLook.look = look;
  if (look.colors !== undefined || look.font !== undefined) {
    rememberHostTheme(hostLook.host, kind, look);
  }

  if (look.colors !== undefined && Object.keys(look.colors).length > 0) {
    hostLook.variant = hostVariant(hostLook.host, look.colors, hostLook.variant);
  }

  applyTheme(theme.current);
}

/** Sizes the surface canvases (frame, glyph layer, overlay) and the rulers in device pixels; returns the viewport in CSS pixels. */
function sizeCanvases(dpr: number): { width: number; height: number } {
  const box = element("surface").getBoundingClientRect();
  const v = viewportFor(box.width, box.height, dpr);
  const { dx, dy } = snapToDevicePixels(box.left, box.top, dpr);
  for (const c of [element<HTMLCanvasElement>("frame"), element<HTMLCanvasElement>("glyph-layer"), element<HTMLCanvasElement>("overlay")]) {
    c.style.transform = dx === 0 && dy === 0 ? "" : `translate(${dx}px, ${dy}px)`;
    if (c.width !== v.deviceWidth || c.height !== v.deviceHeight) {
      c.width = v.deviceWidth;
      c.height = v.deviceHeight;
    }

    // CSS size that maps exactly to the device pixels (no resampling of frames).
    c.style.width = `${v.width}px`;
    c.style.height = `${v.height}px`;
  }

  for (const id of ["ruler-top", "ruler-left"]) {
    const ruler = element<HTMLCanvasElement>(id);
    const r = ruler.getBoundingClientRect();
    ruler.width = Math.max(1, Math.floor(r.width * dpr));
    ruler.height = Math.max(1, Math.floor(r.height * dpr));
  }

  return { width: v.width, height: v.height };
}

/** The rulers and the selection status, from the selection's bounds (design units). */
const selection = { ids: [] as readonly string[], primary: null as string | null, bounds: null as Box | null };

/** The controls as a tree for a screen reader, while a form is designed. */
let surfaceTree: SurfaceTree | null = null;

/** The surface's zoom and scroll (design units; Phase 9). The scroll is from the view's origin (see {@link viewOrigin}). */
const zoomState = { zoom: 1, scroll: { x: 0, y: 0 } as Scroll };

/**
 * the root's visible frame (a form's border, inside its invisible resize margin) is shown {@link frameMargin} CSS
 * pixels from the design area's corner on both axes, at every zoom, and the rulers count from it.
 */
const frameMargin = 10;
const frame = { origin: { x: 0, y: 0 } };

/** The design point at the design area's corner when the scroll is zero (design units; may be negative). */
function viewOrigin(zoom = zoomState.zoom): Scroll {
  return { x: frame.origin.x - frameMargin / zoom, y: frame.origin.y - frameMargin / zoom };
}

/** The design point at the design area's corner: the scroll from the view's origin. */
function viewScroll(): Scroll {
  const origin = viewOrigin();
  return { x: zoomState.scroll.x + origin.x, y: zoomState.scroll.y + origin.y };
}

function paintChrome(dpr: number): void {
  const { ids, bounds } = selection;
  element("selection-status").textContent = selectionStatus(ids, bounds, ids.length === 1 ? surfaceTree?.typeOf(ids[0]!) : undefined);
  // The surface's live region: written only when it changes, so that it is read once.
  const announced = element("surface-selection");
  const announcement = selectionAnnouncement(ids);
  if (announced.textContent !== announcement) {
    announced.textContent = announcement;
  }
  surfaceTree?.select(ids, selection.primary);
  for (const horizontal of [true, false]) {
    const ruler = element<HTMLCanvasElement>(horizontal ? "ruler-top" : "ruler-left");
    const ctx = ruler.getContext("2d");
    const highlight = bounds === null ? null : horizontal ? { start: bounds.x, size: bounds.width } : { start: bounds.y, size: bounds.height };
    ruler.dataset["highlight"] = highlight === null ? "" : `${Math.round(highlight.start)},${Math.round(highlight.size)}`;
    // On the ruler: zoomed, and moved by the scroll (CSS pixels).
    const { zoom } = zoomState;
    const scroll = viewScroll();
    const offset = horizontal ? scroll.x : scroll.y;
    const shown = highlight === null ? null : { start: (highlight.start - offset) * zoom, size: highlight.size * zoom };
    if (ctx) {
      const length = (horizontal ? ruler.width : ruler.height) / dpr;
      const thickness = (horizontal ? ruler.height : ruler.width) / dpr;
      // The ruler's 0 is the visible frame's edge.
      const zero = horizontal ? frame.origin.x : frame.origin.y;
      paintRuler(ctx, horizontal, length, thickness, dpr, rulerColorsFor(theme.current), shown, zoom, (offset - zero) * zoom);
      paintGuideMarkers(ctx, horizontal, thickness, dpr);
    }
  }
}

/**
 * The form's custom snap lines: where its client area is on the surface (design units), the lines (client
 * coordinates) and the one being dragged, on a ruler or on the surface (its new position), if any.
 */
const guides = { origin: { x: 0, y: 0 }, list: [] as Guide[], moving: null as { from: Guide; to: number } | null };

/** The same line, also in a list read again meanwhile. */
function sameGuide(a: Guide, b: Guide): boolean {
  return a.orientation === b.orientation && a.position === b.position;
}

/** The lines as the rulers and the surface show them: the one dragged at its new place. */
function shownGuides(): Guide[] {
  const moving = guides.moving;
  return moving === null ? guides.list : guides.list.map((g) => (sameGuide(g, moving.from) ? { ...g, position: moving.to } : g));
}

/** A snap line's marker on its ruler: a small triangle at its position (CSS pixels along the ruler). */
function paintGuideMarkers(ctx: CanvasRenderingContext2D, horizontal: boolean, thickness: number, dpr: number): void {
  const { zoom } = zoomState;
  const scroll = viewScroll();
  ctx.setTransform(dpr, 0, 0, dpr, 0, 0);
  ctx.fillStyle = "rgb(214, 64, 214)";
  for (const guide of shownGuides()) {
    if ((guide.orientation === "vertical") !== horizontal) {
      continue;
    }

    const at = ((horizontal ? guides.origin.x - scroll.x : guides.origin.y - scroll.y) + guide.position) * zoom;
    ctx.beginPath();
    if (horizontal) {
      ctx.moveTo(at - 5, thickness - 7);
      ctx.lineTo(at + 5, thickness - 7);
      ctx.lineTo(at, thickness);
    } else {
      ctx.moveTo(thickness - 7, at - 5);
      ctx.lineTo(thickness - 7, at + 5);
      ctx.lineTo(thickness, at);
    }

    ctx.fill();
  }
}

/** The narrowest the selection status gets on the toolbar before it moves into the overflow menu. */
const selectionMinWidth = 96;

/** Moves the toolbar items that do not fit the window into the overflow menu (and back as it widens). */
function fitToolbar(): void {
  const bar = element("toolbar-items");
  const menu = element("overflow-menu");
  const button = element("overflow");
  const all = [...document.querySelectorAll<HTMLElement>(".tool")];
  for (const item of all) {
    bar.append(item);
  }

  // An item that is not shown (the language chip, in the default language) takes no room and never overflows.
  const items = all.filter((item) => !item.hidden);

  // Measured without the overflow button: it takes its room only when not all items fit.
  button.hidden = true;

  const gap = parseFloat(getComputedStyle(bar).columnGap) || 0;
  // The selection status shrinks with an ellipsis: it needs only its minimum to stay on the bar.
  // With the room before a group's first item (its rule).
  const margins = (item: HTMLElement) => {
    const style = getComputedStyle(item);
    return (parseFloat(style.marginLeft) || 0) + (parseFloat(style.marginRight) || 0);
  };
  const widths = items.map((item) => (item.id === "selection-status" ? Math.min(item.scrollWidth, selectionMinWidth) : item.getBoundingClientRect().width) + margins(item) + gap);
  const count = fittingItems(widths, bar.clientWidth, 32);
  for (const item of items.slice(count)) {
    menu.append(item);
  }

  button.hidden = count === items.length;
  if (button.hidden) {
    menu.hidden = true;
  }

  element("toolbar").dataset["overflow"] = items.slice(count).map((i) => i.dataset["tool"]).join(",");
  // In the menu an item is a menu's item: a toggle a checked one (its check mark is the styles').
  for (const item of all) {
    const inMenu = item.parentElement === menu;
    if (item instanceof HTMLButtonElement) {
      if (inMenu) {
        item.setAttribute("role", item.hasAttribute("aria-pressed") ? "menuitemcheckbox" : "menuitem");
        syncMenuCheck(item);
      } else {
        item.removeAttribute("role");
        item.removeAttribute("aria-checked");
      }
    }
  }

  if (button.hidden) {
    button.setAttribute("aria-expanded", "false");
  }
}

/** A toggle in the overflow menu says its state as a menu's item does (aria-checked beside the button's aria-pressed). */
function syncMenuCheck(item: HTMLElement): void {
  if (item.getAttribute("role") === "menuitemcheckbox") {
    item.setAttribute("aria-checked", item.getAttribute("aria-pressed") === "true" ? "true" : "false");
  }
}

/** The toolbar's overflow menu: its button opens and closes it, Escape closes it and gives the button the focus back. */
function wireOverflowMenu(): void {
  const menu = element("overflow-menu");
  const button = element("overflow");
  const show = (open: boolean) => {
    menu.hidden = !open;
    button.setAttribute("aria-expanded", String(open));
  };
  button.setAttribute("aria-expanded", "false");
  button.setAttribute("aria-controls", menu.id);
  button.addEventListener("click", () => show(menu.hidden !== false));
  for (const part of [menu, button]) {
    part.addEventListener("keydown", (e) => {
      if (e.key === "Escape" && !menu.hidden) {
        e.preventDefault();
        e.stopPropagation();
        show(false);
        button.focus();
      }
    });
  }

  // A toggle's state changes while it is in the menu (a click on it, a command of the document).
  new MutationObserver((records) => {
    for (const record of records) {
      if (record.target instanceof HTMLElement && record.target.parentElement === menu) {
        syncMenuCheck(record.target);
      }
    }
  }).observe(element("toolbar"), { attributes: true, attributeFilter: ["aria-pressed"], subtree: true });
}

/**
 * Opens a document and streams it into the frame canvas; forms opened from source get the editor and the toolbox.
 * <c>shown</c> is called once the server answered document/open: from then on the surface shows the form and takes
 * the pointer, while the panels are still filled.
 */
async function openDocument(
  client: RpcClient,
  path: string,
  background: string,
  dpr: number,
  shown: () => void,
): Promise<{ painter: FramePainter; editor: DocumentEditor | null; repaintAll: () => Promise<void>; documentId: number; chooseTool: (itemId: string | null) => void; addTool: (itemId: string) => void; hostStart: HostStart }> {
  const frameCanvas = element<HTMLCanvasElement>("frame");
  const context = frameCanvas.getContext("2d", { alpha: false });
  if (!context) {
    throw new Error("The browser has no 2D canvas.");
  }

  const painter = new FramePainter(context, background);
  context.fillStyle = background;
  context.fillRect(0, 0, frameCanvas.width, frameCanvas.height);

  const opened = await client.request("document/open", { path });
  shown();
  const documentId = opened.documentId;
  // For an IDE host's log (its timings): when the document was open and when its first frame was painted, in
  // milliseconds since the page's start.
  const openMs = performance.now();
  let firstFramePainted: (ms: number) => void = () => undefined;
  const firstFrame = new Promise<number>((resolve) => (firstFramePainted = resolve));
  // The designer the user works in: the MCP tools act on it when they name no document. A click or focus here
  // says so; an IDE also says so when the designer becomes its active editor (the host's "active" message).
  const activate = () => client.notify("document/activate", { documentId });
  window.addEventListener("focus", activate);
  window.addEventListener("pointerdown", activate, { capture: true });
  document.addEventListener("visibilitychange", () => {
    if (document.visibilityState === "visible") {
      activate();
    }
  });
  // The form's problems: from its load, then from each reload. Errors in the form's own files show the error
  // page in place of the designer (the form may be shown wrong), until they are fixed or the user goes on anyway.
  const problems = new ProblemsBar(element("problems"), openInHost);
  let goneOn = false;
  const showProblems = (diagnostics: readonly Diagnostic[]) => {
    problems.update(diagnostics);
    const errors = formErrors(diagnostics, path);
    const page = element("load-error");
    if (errors.length === 0 || goneOn) {
      page.hidden = true;
      delete document.body.dataset["loadError"];
      return;
    }

    document.body.dataset["loadError"] = "form";
    showLoadError(page, {
      path,
      message: t("There are errors in the form's code: the designer cannot show the form as written."),
      diagnostics,
      open: openInHost,
      readSource: (file) => client.request("project/readFile", { path: file }).then((r) => r.text),
      // Errors of the build (the compiler's, not the designer's WFD ones): the project is built again first.
      onRetry: diagnostics.some((d) => d.severity === "error" && !d.code.startsWith("WFD"))
        ? () => void buildProject(client).catch(() => undefined).finally(() => location.reload())
        : () => location.reload(),
      onRebuild: async () => {
        setStatus("connecting", "Building the project…");
        await buildProject(client).catch(() => undefined);
      },
      onContinue: () => {
        goneOn = true;
        showProblems(diagnostics);
      },
    });
  };
  showProblems(opened.diagnostics);
  // The problems as last heard: what an IDE host is told first (a change may come before the page connects to it).
  let latestDiagnostics: readonly Diagnostic[] = opened.diagnostics;
  // The selection as last heard, for the same reason: the first one comes while the editor starts.
  let latestSelection: HostStart["selection"];
  client.on("selection/changed", (p) => {
    if (p.documentId === documentId) {
      latestSelection = p;
    }
  });
  // The command states as last heard: the first ones come with that selection.
  let latestCommands: HostStart["commands"];
  client.on("commands/changed", (p) => {
    if (p.documentId === documentId) {
      latestCommands = p.states;
    }
  });
  client.on("diagnostics/update", (p) => {
    if (p.documentId === documentId) {
      latestDiagnostics = p.diagnostics;
      // New errors show the page again.
      if (formErrors(p.diagnostics, path).length === 0) {
        goneOn = false;
      }

      showProblems(p.diagnostics);
    }
  });
  frameCanvas.dataset["documentId"] = String(documentId);
  // Popup surfaces (windows the design shows over the form: a strip's open drop-downs), each on a canvas of its own
  // above the frame and the glyph layer, under the overlay.
  const overlayCanvas = element<HTMLCanvasElement>("overlay");
  const popups = new PopupSurfaces(() => {
    const canvas = document.createElement("canvas");
    canvas.setAttribute("aria-hidden", "true");
    overlayCanvas.before(canvas);
    return canvas;
  }, dpr, undefined, () => {
    const box = overlayCanvas.getBoundingClientRect();
    const host = element("surface").getBoundingClientRect();
    return { x: box.left, y: box.top, dx: box.left - host.left, dy: box.top - host.top };
  });
  // The root's size: it changes when the form is resized (surface/sizeChanged), and the scrolling follows it.
  let { width: rootWidth, height: rootHeight } = opened.rootBounds;
  frame.origin = opened.frameOrigin ?? { x: 0, y: 0 };
  zoomState.scroll = { x: 0, y: 0 };
  // The content to scroll over, from the view's origin: the root, less what lies before the origin.
  const content = (zoom = zoomState.zoom) => {
    const origin = viewOrigin(zoom);
    // An open popup (a menu) may reach beyond the form: it can be scrolled to.
    const extent = extentWithPopups(rootWidth, rootHeight, popups.popups);
    return { width: extent.width - origin.x, height: extent.height - origin.y };
  };

  // Frames of other documents than the designed one: its glyph layer (adorners) and an open property editor.
  const layerCanvas = element<HTMLCanvasElement>("glyph-layer");
  // The scroll in the layer's device pixels (the layer is rendered at zoom * dpr, from the root's top-left corner).
  const layerScroll = () => {
    const scroll = viewScroll();
    return { x: Math.round(scroll.x * zoomState.zoom * dpr), y: Math.round(scroll.y * zoomState.zoom * dpr) };
  };
  let layers = 0;
  // The last layer: a canvas is cleared when it is resized, so the layer is painted again after each resize.
  let lastLayer: ReturnType<typeof decodeFrame> | null = null;
  // The painted adorners of components being dragged (design units): not shown until the drag ends.
  let hiddenInLayer: readonly Box[] = [];
  const hideInLayer = () => {
    const ctx = layerCanvas.getContext("2d");
    for (const box of ctx ? hiddenInLayer : []) {
      const at = layerBox(box, zoomState.zoom * dpr, layerScroll());
      ctx!.clearRect(at.x, at.y, at.width, at.height);
    }
  };
  const repaintLayer = () => {
    const ctx = layerCanvas.getContext("2d");
    if (ctx && lastLayer) {
      paintLayer(ctx, lastLayer, layerCanvas.width, layerCanvas.height, undefined, layerScroll());
      hideInLayer();
    }
  };
  let popup: EditorPopup | null = null;
  let frames = 0;
  client.onFrame = (data) => {
    // A popup surface: one of the design's (an open menu), or one of the open editor's (a combo box's list).
    // The frame is decoded once, whoever paints it.
    const header = decodeFrame(data);
    const ofPopup = popups.paint(data, header) ?? popup?.paintPopup(data, header);
    if (ofPopup) {
      client.notify("frame/ack", { documentId: ofPopup.documentId, seq: ofPopup.frameSeq });
      return;
    }

    const route = routeFrame(header, documentId, popup?.documentId ?? null);
    if (route === "layer") {
      const ctx = layerCanvas.getContext("2d");
      if (ctx) {
        lastLayer = header;
        paintLayer(ctx, lastLayer, layerCanvas.width, layerCanvas.height, undefined, layerScroll());
        hideInLayer();
      }

      layerCanvas.dataset["layers"] = String(++layers);
      return;
    }

    if (route === "editor") {
      const painted = popup?.paint(data, header);
      if (painted) {
        client.notify("frame/ack", { documentId: painted.documentId, seq: painted.frameSeq });
      }

      return;
    }

    if (route === "ignore") {
      return;
    }

    const frame = painter.paint(data, frameCanvas.width, frameCanvas.height, header);
    client.notify("frame/ack", { documentId, seq: frame.frameSeq });
    frames++;
    firstFramePainted(performance.now());
    frameCanvas.dataset["paintedSeq"] = String(frame.frameSeq);
    // For tests and tools: how many frames were painted, and of what.
    document.body.dataset["frames"] = String(frames);
    setStatus("ready", `${path} · ${rootWidth}×${rootHeight} · ${frames} frame${frames === 1 ? "" : "s"}`);
  };

  // Forms opened from source can be edited: glyphs and selection on the overlay.
  const editor = opened.rootComponentId ? new DocumentEditor(client, documentId, opened.rootComponentId, element("overlay"), dpr) : null;
  editor?.setFrameSource(frameCanvas);
  editor?.setColors(glyphColorsFor(theme.current));
  if (editor) {
    popup = new EditorPopup(element("editor-popup"), client, documentId, dpr);
    popup.showsOwnedDialogs();
    popup.onNativeDialog = (handle) => hostLink?.nativeDialog(handle);
    popup.onNativeDialogClosed = (handle) => hostLink?.nativeDialogClosed(handle);
    if (readPageParameters(location.href).hostDialogs) {
      const shown = popup;
      popup.onHostDialog = (dialog) => hostLink?.editorDialog(dialog);
      popup.onHostDialogClosed = (editorId) => hostLink?.editorDialogClosed(editorId);
      hostDialogAction = (editorId, action) => void (action === "show" ? shown.showHere(editorId) : shown.cancelAtHost(editorId)).catch((e: unknown) => notices.error(e));
    }

    editor.smartTags = new SmartTagPanel(element("smart-tag"), client, documentId, popup);
  }
  if (editor) {
    editor.onBounds = (ids, bounds) => {
      selection.ids = ids;
      selection.primary = editor.primaryId;
      selection.bounds = bounds;
      paintChrome(dpr);
    };
  }

  // The controls for a screen reader: read from the outline, again after each change.
  if (editor) {
    const tree = new SurfaceTree(element("overlay"), element("surface-tree"));
    surfaceTree = tree;
    const refreshTree = async () => {
      const outline = await readOutline(client, documentId).catch(() => null);
      tree.setOutline(outline?.root ?? null, outline?.tray ?? []);
      paintChrome(dpr); // the selection's type, on the toolbar
    };
    void refreshTree();
    client.on("outline/changed", (p) => {
      if (p.documentId === documentId) {
        void refreshTree();
      }
    });
  }

  // The form's custom snap lines: read after each change (an undo too), shown on the surface and the rulers;
  // a click on a ruler adds one, a click on its marker removes it, a drag of the line or its marker moves it (and the controls on it).
  if (editor) {
    const showGuides = () => {
      editor.setGuides(shownGuides().map((g) => ({ orientation: g.orientation, offset: (g.orientation === "vertical" ? guides.origin.x : guides.origin.y) + g.position })));
      paintChrome(dpr);
    };
    const refreshGuides = async () => {
      const listed = await client.request("guide/list", { documentId }).catch(() => null);
      if (listed) {
        guides.origin = listed.clientOrigin;
        guides.list = [...listed.guides];
        showGuides();
      }
    };
    void refreshGuides();
    client.on("outline/changed", (p) => {
      if (p.documentId === documentId) {
        void refreshGuides();
      }
    });
    client.on("surface/sizeChanged", (p) => {
      if (p.documentId === documentId) {
        void refreshGuides();
      }
    });
    const moveDone = () => {
      guides.moving = null;
      void refreshGuides();
    };
    const moveGuide = (from: Guide, to: number) =>
      void client
        .request("guide/move", { documentId, from, to })
        .catch(ignoreReadOnly)
        .catch((e: unknown) => notices.error(e))
        .finally(moveDone);
    // Dragged on the surface: the editor speaks of surface units, the lines of the form's client coordinates.
    const clientPosition = (line: { orientation: Guide["orientation"] }, offset: number) => offset - (line.orientation === "vertical" ? guides.origin.x : guides.origin.y);
    editor.onGuideDrag = (line, to) => {
      guides.moving = to === null ? null : { from: { orientation: line.orientation, position: clientPosition(line, line.offset) }, to: clientPosition(line, to) };
      showGuides();
    };
    editor.onGuideDrop = (line, to) => moveGuide({ orientation: line.orientation, position: clientPosition(line, line.offset) }, clientPosition(line, to));
    for (const horizontal of [true, false]) {
      const ruler = element<HTMLCanvasElement>(horizontal ? "ruler-top" : "ruler-left");
      ruler.style.cursor = "pointer";
      ruler.title = "Click: add a snap line. Click its marker: remove it. Drag the line or its marker: move it with the controls on it.";
      // The client coordinate (design units) under the pointer along the ruler.
      const position = (e: PointerEvent) => {
        const box = ruler.getBoundingClientRect();
        const scroll = viewScroll();
        const along = horizontal ? e.clientX - box.left : e.clientY - box.top;
        return Math.round(along / zoomState.zoom + (horizontal ? scroll.x - guides.origin.x : scroll.y - guides.origin.y));
      };
      ruler.addEventListener("pointerdown", (down) => {
        // No snap line is added, removed or moved in a document its host holds read-only.
        if (down.button !== 0 || documentReadOnly?.isReadOnly) {
          return;
        }

        down.preventDefault();
        ruler.setPointerCapture(down.pointerId);
        const orientation = horizontal ? "vertical" : "horizontal";
        const at = position(down);
        const hit = guides.list.find((g) => g.orientation === orientation && Math.abs(g.position - at) * zoomState.zoom <= 5) ?? null;
        let moved = false;
        const move = (m: PointerEvent) => {
          if (hit && Math.abs(position(m) - at) * zoomState.zoom >= 3) {
            moved = true;
            guides.moving = { from: hit, to: position(m) };
            showGuides();
          }
        };
        const end = (u: PointerEvent) => {
          ruler.removeEventListener("pointermove", move);
          ruler.removeEventListener("pointerup", end);
          if (hit && moved) {
            moveGuide(hit, position(u));
          } else if (hit) {
            void client.request("guide/set", { documentId, guides: guides.list.filter((g) => g !== hit) }).catch(ignoreReadOnly).finally(moveDone);
          } else {
            void client.request("guide/set", { documentId, guides: [...guides.list, { orientation, position: at }] }).catch(ignoreReadOnly).finally(moveDone);
          }
        };
        ruler.addEventListener("pointermove", move);
        ruler.addEventListener("pointerup", end);
      });
    }

    // The lines follow the zoom and the scroll.
    const draw = editor.setView.bind(editor);
    editor.setView = (view) => {
      draw(view);
      showGuides();
    };
  }

  // The overlay's view and the rulers follow the zoom and scroll at once; the server renders after viewport/set.
  const applyView = () => {
    repaintLayer();
    const { zoom } = zoomState;
    const scroll = viewScroll();
    editor?.setView({ zoom, scrollX: scroll.x * zoom, scrollY: scroll.y * zoom });
    popups.setView({ zoom, scrollX: scroll.x * zoom, scrollY: scroll.y * zoom });
    frameCanvas.dataset["zoom"] = String(zoom);
    // The view's scroll in CSS pixels, as on the overlay (a document without an editor has no overlay view).
    frameCanvas.dataset["scroll"] = `${scroll.x * zoom},${scroll.y * zoom}`;
    paintChrome(dpr);
    showScrollBars();
  };

  // The design area's scroll bars (the wheel, Shift+wheel and a middle-button drag scroll too).
  const scrollBars = { x: element("scroll-h"), y: element("scroll-v") };
  const showScrollBars = () => {
    const box = element("surface").getBoundingClientRect();
    const size = parseFloat(getComputedStyle(scrollBars.x).getPropertyValue("--scrollbar")) || 12;
    const extent = content();
    const both = scrollBar(zoomState.scroll.x, extent.width, box.width, zoomState.zoom, box.width).visible && scrollBar(zoomState.scroll.y, extent.height, box.height, zoomState.zoom, box.height).visible;
    for (const axis of ["x", "y"] as const) {
      const bar = scrollBars[axis];
      const track = (axis === "x" ? box.width : box.height) - (both ? size : 0);
      const geometry = scrollBar(zoomState.scroll[axis], axis === "x" ? extent.width : extent.height, axis === "x" ? box.width : box.height, zoomState.zoom, track);
      bar.hidden = !geometry.visible;
      bar.toggleAttribute("data-alone", !both);
      const thumb = bar.firstElementChild as HTMLElement;
      thumb.style[axis === "x" ? "left" : "top"] = `${geometry.thumbStart}px`;
      thumb.style[axis === "x" ? "width" : "height"] = `${geometry.thumbLength}px`;
      bar.dataset["scroll"] = String(Math.round(zoomState.scroll[axis]));
    }
  };
  const scrollTo = (axis: "x" | "y", value: number) => {
    const box = element("surface").getBoundingClientRect();
    zoomState.scroll = clampScroll({ ...zoomState.scroll, [axis]: value }, content(), { width: box.width, height: box.height }, zoomState.zoom);
    scheduleViewport();
  };
  for (const axis of ["x", "y"] as const) {
    const bar = scrollBars[axis];
    const thumb = bar.firstElementChild as HTMLElement;
    const along = (e: PointerEvent) => (axis === "x" ? e.clientX - bar.getBoundingClientRect().left : e.clientY - bar.getBoundingClientRect().top);
    const trackLength = () => (axis === "x" ? bar.getBoundingClientRect().width : bar.getBoundingClientRect().height);
    const viewport = () => (axis === "x" ? element("surface").getBoundingClientRect().width : element("surface").getBoundingClientRect().height);
    const extent = () => (axis === "x" ? content().width : content().height);
    // A drag of the thumb follows the pointer; a press on the track pages toward it.
    bar.addEventListener("pointerdown", (e) => {
      if (e.button !== 0) {
        return;
      }

      e.preventDefault();
      e.stopPropagation();
      if (e.target === thumb) {
        const grab = along(e) - (parseFloat(thumb.style[axis === "x" ? "left" : "top"]) || 0);
        bar.setPointerCapture(e.pointerId);
        bar.toggleAttribute("data-dragging", true);
        const move = (m: PointerEvent) => scrollTo(axis, scrollFromThumb(along(m) - grab, extent(), viewport(), zoomState.zoom, trackLength()));
        const end = () => {
          bar.removeEventListener("pointermove", move);
          bar.removeEventListener("pointerup", end);
          bar.removeEventListener("pointercancel", end);
          bar.toggleAttribute("data-dragging", false);
        };
        bar.addEventListener("pointermove", move);
        bar.addEventListener("pointerup", end);
        bar.addEventListener("pointercancel", end);
        return;
      }

      const page = (viewport() / zoomState.zoom) * 0.9;
      const before = along(e) < (parseFloat(thumb.style[axis === "x" ? "left" : "top"]) || 0);
      scrollTo(axis, zoomState.scroll[axis] + (before ? -page : page));
    });
  }

  // A middle-button drag pans the design area (as in Visual Studio's and other editors' canvases).
  element("surface").addEventListener(
    "pointerdown",
    (e) => {
      if (e.button !== 1) {
        return;
      }

      e.preventDefault();
      e.stopPropagation();
      const surface = element("surface");
      surface.setPointerCapture(e.pointerId);
      let last = { x: e.clientX, y: e.clientY };
      surface.style.cursor = "grabbing";
      const move = (m: PointerEvent) => {
        const box = surface.getBoundingClientRect();
        zoomState.scroll = clampScroll(
          { x: zoomState.scroll.x - (m.clientX - last.x) / zoomState.zoom, y: zoomState.scroll.y - (m.clientY - last.y) / zoomState.zoom },
          content(),
          { width: box.width, height: box.height },
          zoomState.zoom,
        );
        last = { x: m.clientX, y: m.clientY };
        scheduleViewport();
      };
      const end = () => {
        surface.removeEventListener("pointermove", move);
        surface.removeEventListener("pointerup", end);
        surface.removeEventListener("pointercancel", end);
        surface.style.cursor = "";
      };
      surface.addEventListener("pointermove", move);
      surface.addEventListener("pointerup", end);
      surface.addEventListener("pointercancel", end);
    },
    { capture: true },
  );
  // The middle button's auto-scroll (a browser feature) would fight the pan.
  element("surface").addEventListener("mousedown", (e) => {
    if (e.button === 1) {
      e.preventDefault();
    }
  });

  // The form was resized (a drag of its handles, the grid, an undo): its new size bounds the scrolling.
  client.on("surface/sizeChanged", (p) => {
    // A reload announces the size too: only a new size changes the scrolling (and asks for a frame).
    const origin = p.frameOrigin ?? { x: 0, y: 0 };
    if (p.documentId !== documentId || (p.width === rootWidth && p.height === rootHeight && origin.x === frame.origin.x && origin.y === frame.origin.y)) {
      return;
    }

    frame.origin = origin;
    rootWidth = p.width;
    rootHeight = p.height;
    scheduleViewport();
  });
  // The design's popups changed (a menu opened or closed over the form): their canvases follow, at the view as it is.
  client.on("surface/popups", (p) => {
    if (p.documentId === documentId) {
      popups.set(p.popups);
      // For tests and tools: the popups as the server sent them.
      overlayCanvas.dataset["popups"] = JSON.stringify(p.popups);
      applyView();
    }
  });
  // A hidden page (the IDE minimised, the workstation locked) gets no frames: the server is told with a
  // viewport of no size, and nothing sets a viewport until the page is shown; the viewport set then brings a full
  // frame, and the open editor's follows.
  const visibility = new PageVisibility(document, () => void client.request("viewport/set", hiddenViewport(documentId, dpr, zoomState.zoom)).catch(() => undefined));
  const sendViewport = async () => {
    if (visibility.hidden) {
      return;
    }

    const { width, height } = sizeCanvases(dpr);
    zoomState.scroll = clampScroll(zoomState.scroll, content(), { width, height }, zoomState.zoom);
    repaintLayer();
    applyView();
    const scroll = viewScroll();
    await client.request("viewport/set", { documentId, zoom: zoomState.zoom, dpr, scrollX: scroll.x, scrollY: scroll.y, width, height });
    frameCanvas.dataset["viewZoom"] = String(zoomState.zoom);
  };

  // Zoom (the toolbar's selector, Ctrl+wheel about the pointer, Ctrl+0) and scrolling (the wheel). viewport/set is sent
  // debounced; a zoom the server refuses (a form too large to render at it) goes back to the last one it took.
  let viewTimer: ReturnType<typeof setTimeout> | undefined;
  const scheduleViewport = () => {
    applyView();
    clearTimeout(viewTimer);
    const zoom = zoomState.zoom;
    viewTimer = setTimeout(() => {
      sendViewport().then(() => notices.ok("viewport"), (e: unknown) => {
        notices.error(e, "viewport");
        if (zoom === zoomState.zoom && zoom !== Number(frameCanvas.dataset["viewZoom"] ?? "1")) {
          setZoom(Number(frameCanvas.dataset["viewZoom"] ?? "1"));
        }
      });
    }, viewportDebounceMs);
  };
  const zoomSelect = element<HTMLSelectElement>("zoom-select");
  enhanceSelect(zoomSelect);
  const zoomSlider = element<HTMLInputElement>("zoom-slider");
  // A zoom between the steps (from the slider) shows in the selector as an option of its own.
  const custom = new Option("", "", false, false);
  custom.dataset["custom"] = "true";
  const showZoom = (zoom: number) => {
    zoomSlider.value = String(sliderValue(zoom));
    if (zoomLevels.includes(zoom)) {
      custom.remove();
    } else {
      custom.text = zoomLabel(zoom);
      custom.value = String(zoom);
      zoomSelect.prepend(custom);
    }

    zoomSelect.value = String(zoom);
  };
  const setZoom = (zoom: number, at?: { x: number; y: number }) => {
    const box = element("surface").getBoundingClientRect();
    const point = at ?? { x: box.width / 2, y: box.height / 2 };
    // About the point: in design points from the corner, then back to the scroll from the new zoom's origin.
    const corner = zoomAbout(viewScroll(), zoomState.zoom, zoom, point);
    const origin = viewOrigin(zoom);
    zoomState.zoom = zoom;
    zoomState.scroll = clampScroll({ x: corner.x - origin.x, y: corner.y - origin.y }, content(zoom), { width: box.width, height: box.height }, zoom);
    showZoom(zoom);
    scheduleViewport();
  };
  zoomSelect.replaceChildren(...zoomLevels.map((z) => new Option(zoomLabel(z), String(z), z === 1, z === 1)));
  zoomSelect.disabled = false;
  zoomSelect.addEventListener("change", () => setZoom(Number(zoomSelect.value)));
  zoomSlider.disabled = false;
  zoomSlider.addEventListener("input", () => setZoom(sliderZoom(Number(zoomSlider.value))));
  // Zoom out and Zoom in step through the presets, as Ctrl+- and Ctrl+= do.
  for (const [id, step] of [["zoom-out", -1], ["zoom-in", 1]] as const) {
    const button = element<HTMLButtonElement>(id);
    button.disabled = false;
    button.addEventListener("click", () => setZoom(stepZoom(zoomState.zoom, step)));
  }
  element("surface").addEventListener(
    "wheel",
    (e) => {
      e.preventDefault();
      const box = element("surface").getBoundingClientRect();
      if (e.ctrlKey || e.metaKey) {
        setZoom(stepZoom(zoomState.zoom, e.deltaY < 0 ? 1 : -1), { x: e.clientX - box.left, y: e.clientY - box.top });
        return;
      }

      const dx = e.shiftKey ? e.deltaY : e.deltaX;
      const dy = e.shiftKey ? 0 : e.deltaY;
      zoomState.scroll = clampScroll({ x: zoomState.scroll.x + dx / zoomState.zoom, y: zoomState.scroll.y + dy / zoomState.zoom }, content(), { width: box.width, height: box.height }, zoomState.zoom);
      scheduleViewport();
    },
    { passive: false },
  );
  window.addEventListener("keydown", (e) => {
    if ((e.ctrlKey || e.metaKey) && !e.altKey && (e.key === "0" || e.key === "=" || e.key === "+" || e.key === "-")) {
      e.preventDefault();
      setZoom(e.key === "0" ? 1 : stepZoom(zoomState.zoom, e.key === "-" ? -1 : 1));
    }
  });

  await sendViewport();
  visibility.onShown(() => void sendViewport().catch(() => undefined));
  popup?.follow(visibility);
  visibility.start();
  await editor?.start();
  if (editor) {
    const toolbox = element("toolbox");
    const panel = new ToolboxPanel(toolbox, (item) => editor.setTool(item), (item) => editor.addDefault(item));
    toolboxPanel = panel;
    editor.onPlaced = () => panel.choose(null);
    // The toolbox for the selection: its items' [ToolboxItemFilter]s are matched against the selected container (else
    // the selection's container, else the form); an item it does not take is greyed.
    const listToolbox = async () => {
      const componentId = editor.selectionIds[0];
      return (await client.request("toolbox/list", componentId === undefined ? { documentId } : { documentId, componentId })).categories;
    };
    // After a selection change (debounced), the availability again; an answer for an older selection is dropped.
    let availabilityTimer: ReturnType<typeof setTimeout> | undefined;
    client.on("selection/changed", (p) => {
      if (p.documentId !== documentId) {
        return;
      }

      clearTimeout(availabilityTimer);
      availabilityTimer = setTimeout(() => {
        const asked = editor.selectionIds[0];
        void listToolbox().then((categories) => {
          if (editor.selectionIds[0] === asked) {
            panel.setAvailability(categories);
          }
        }, () => undefined);
      }, 120);
    });
    // Refresh: rebuild the project (its references reload with it), then list the toolbox again.
    panel.onRefresh = async () => {
      setStatus("connecting", "Building the project…");
      try {
        const build = await buildProject(client);
        panel.show(await listToolbox());
        if (build.succeeded) {
          // What an earlier Refresh failed for is over.
          notices.ok("toolbox");
          notices.show("info", t("Toolbox refreshed"));
        } else {
          notices.show("error", t("The build failed: the toolbox shows the last build's items"), "toolbox");
        }
      } catch (e) {
        if (isCancelled(e)) {
          notices.show("info", t("The build was cancelled"));
        } else {
          notices.error(e, "toolbox");
        }
      }
    };
    panel.show(await listToolbox());
    panelToggle("toolbox-toggle", toolbox);

    // The property grid follows the selection (its own requests; a host can also show it as an attached view).
    const properties = element("properties");
    const grid = new PropertyPanel(properties, client, documentId, popup);
    grid.onShowCode = showCode;
    grid.onError = propertyError;
    properties.hidden = false;
    panelToggle("properties-toggle", properties);
    await grid.show(editor.selectionIds);

    // The component tray: the non-visual components, under the surface (hidden while there are none).
    await new TrayPanel(element("tray"), client, documentId, opened.rootComponentId!).refresh();

    // The document outline (hidden until the toolbar's Outline shows it).
    const outlinePanel = new OutlinePanel(element("outline"), client, documentId);
    panelToggle("outline-toggle", element("outline"));
    await outlinePanel.refresh(editor.selectionIds);

    // Snap to Grid, Tab Order and Visibility: commands of the document; their checked states come with the command states.
    for (const [buttonId, commandId] of [
      ["snap-toggle", "view.snapToGrid"],
      ["taborder-toggle", "view.tabOrder"],
      ["visibility-toggle", "view.showHidden"],
    ] as const) {
      const button = element<HTMLButtonElement>(buttonId);
      button.disabled = false;
      button.addEventListener("click", () => void client.request("command/invoke", { documentId, commandId }));
      client.on("commands/changed", (p) => {
        const state = p.documentId === documentId ? p.states.find((s) => s.id === commandId) : undefined;
        if (state) {
          button.setAttribute("aria-pressed", String(state.checked));
        }
      });
    }

    // The form theme: winforms-nt's themes, commands of the "theme" group (the checked one is in use).
    const formTheme = element<HTMLSelectElement>("form-theme-select");
    enhanceSelect(formTheme);
    const themes = (await client.request("command/list", { documentId })).commands.filter((c) => c.group === "theme");
    formTheme.replaceChildren(...themes.map((c) => new Option(c.label, c.id)));
    formTheme.disabled = themes.length === 0;
    fitToolbar(); // the selectors are wider now they are filled
    formTheme.addEventListener("change", () => void client.request("command/invoke", { documentId, commandId: formTheme.value }));
    client.on("commands/changed", (p) => {
      const current = p.documentId === documentId ? p.states.find((s) => s.checked && themes.some((t) => t.id === s.id)) : undefined;
      if (current) {
        formTheme.value = current.id;
        formTheme.dataset["theme"] = current.id;
      }
    });

    // A double click on a control (or Enter) creates its default event's handler, or goes to it.
    const defaultAction = (): void => {
      const id = editor.primaryId;
      if (id) {
        void client.request("event/set", { documentId, componentId: id, eventName: "", handler: "" }).then(showCode, (e: unknown) => notices.error(e, "event"));
      }
    };
    editor.onDefaultAction = defaultAction;
    editor.onContextMenu = (x, y, id, first, byKeyboard) => void showSurfaceMenu(client, documentId, editor, id, opened.rootComponentId!, x, y, defaultAction, first, byKeyboard);
    outlinePanel.onContextMenu = (x, y, id) => void showSurfaceMenu(client, documentId, editor, id, opened.rootComponentId!, x, y, defaultAction);
    editor.onAdornerMenu = (x, y, entries) => {
      showContextMenu(entries, x, y).dataset["adorner"] = "menu";
    };
    editor.onLayerHidden = (boxes) => {
      hiddenInLayer = boxes ?? [];
      layerCanvas.dataset["hidden"] = String(hiddenInLayer.length);
      repaintLayer();
    };
    // A double click runs the default action too, through the editor: not when the clicks were on an input adorner.
    // What an adorner's request is refused for is said in a notice.
    editor.onError = (message) => notices.show("error", message);

    // A document its host holds read-only (a debug session, a file the IDE may not edit): the banner says why, and
    // nothing here edits. The server refuses the edits and sends no handles; this turns off the page's own ways in.
    // A class without InitializeComponent opens read-only.
    const readOnly = new ReadOnlyState(client, documentId, opened.readOnlyReason ?? null);
    documentReadOnly = readOnly;
    mountReadOnlyBanner(readOnly);
    readOnly.onChange((reason) => {
      editor.readOnly = reason !== null;
      grid.readOnly = reason !== null;
      panel.readOnly = reason !== null;
    });

    // The language a Localizable form is shown in (the root's Language row in the grid): the toolbar says which
    // when it is not the default one and lets another be chosen, and the toolbox is disabled with the reason, as the structure is the default
    // language's. The server disables the structural commands and sends the surface in the language.
    const language = new LanguageState(client, documentId, opened.language ?? null);
    // A click on the chip opens the Language row's list under it: the same values, set the same way.
    const chip = element("language-chip");
    const root = opened.rootComponentId!;
    mountLanguageChip(language, chip, document.body, fitToolbar, (current) => void chooseLanguage(client, documentId, root, chip, current, (message) => setStatus("error", message)));
    language.onChange((shown) => {
      panel.disabledReason = toolboxReason(shown);
      if (shown !== null) {
        editor.setTool(null);
      }
    });
  }

  let timer: ReturnType<typeof setTimeout> | undefined;
  new ResizeObserver(() => {
    clearTimeout(timer);
    timer = setTimeout(() => void sendViewport().catch((e: unknown) => notices.error(e, "viewport")), viewportDebounceMs);
  }).observe(element("surface"));
  if (editor) {
    // The page is ready (for the tests): the editor takes input and the panels are in place, so the surface no longer
    // moves under a pointer (the toolbox and the property grid are shown after the editor started).
    element("overlay").dataset["ready"] = "true";
  }

  return {
    painter,
    editor,
    repaintAll: sendViewport,
    documentId,
    chooseTool: (itemId) => toolboxPanel?.choose(itemId),
    addTool: (itemId) => editor?.addDefault(itemId),
    hostStart: {
      get diagnostics() {
        return latestDiagnostics;
      },
      get selection() {
        return latestSelection;
      },
      get commands() {
        return latestCommands;
      },
      timings: firstFrame.then((firstFrameMs) => ({ openMs, firstFrameMs })),
    },
  };
}

/** A message in the design area while a form opens: the first time, the server builds the project first. */
function showLoading(path: string): HTMLElement {
  const box = document.createElement("div");
  box.id = "loading";
  box.setAttribute("role", "status");
  const name = path.replace(/\\/g, "/").split("/").pop() ?? path;
  box.textContent = `Opening ${name}… The first time, the project is built before the form is shown.`;
  element("surface").append(box);
  return box;
}

/** The IDE host, when the client runs in one (it opens files in its own editor). */
let hostLink: HostLink | null = null;

/** What the host answers to an editor's dialog it was given to show (<c>dialogs=host</c>). */
let hostDialogAction: ((editorId: number, action: "show" | "cancel") => void) | null = null;

/** The designer page's toolbox (a toolbox tool window's choice arms it). */
let toolboxPanel: ToolboxPanel | null = null;

/** Where an event handler is: a host opens the code there; alone in a browser a notice says where it is. */
function showCode(result: EventSetResult): void {
  if (result.handler && result.path) {
    hostLink?.openFile(result.path, result.line);
    notices.ok("event");
    const file = result.path.split(/[\\/]/).pop();
    notices.show("info", `${result.handler} · ${file}:${result.line}`);
    // For tests and tools: the place the code was shown at.
    document.body.dataset["code"] = `${file}:${result.line}`;
  }
}

/** What a tool window's menu asks of the host: the page has no code view nor property grid of its own. */
interface ToolWindowHost {
  openCode(path: string): void;
  showProperties(): void;
}

/** The states of the document's commands, as the menu shows them: the editor's, or an outline tool window's own. */
interface CommandStates {
  readonly enabled: ReadonlyMap<string, boolean>;
  readonly checked: ReadonlyMap<string, boolean>;
}

/**
 * The surface's context menu (the outline's too), as Visual Studio's: View Code, the order and grid commands, Lock Controls, a
 * Select item for each container around the control, the clipboard, the control designer's verbs, and Properties.
 * <c>first</c>: the items of the input adorner that was right-clicked, shown above them.
 */
async function showSurfaceMenu(client: RpcClient, documentId: number, editor: CommandStates, id: string, root: string, x: number, y: number, defaultAction: () => void, first: readonly MenuEntry[] = [], byKeyboard = false, toolWindow: ToolWindowHost | null = null): Promise<void> {
  const [outline, actions] = await Promise.all([
    client.request("outline/get", { documentId }).catch(() => null),
    client.request("action/list", { documentId, componentId: id }).catch(() => null),
  ]);
  const command = (commandId: string, label: string, shortcut?: string): MenuItem => ({
    label: t(label),
    ...(shortcut ? { shortcut } : {}),
    enabled: editor.enabled.get(commandId) ?? true,
    run: () => void client.request("command/invoke", { documentId, commandId }),
  });
  // The containers around the control, the nearest first (the root last).
  const ancestors: string[] = [];
  const find = (node: OutlineNode, path: readonly string[]): boolean => {
    if (node.id === id) {
      ancestors.push(...[...path].reverse());
      return true;
    }

    return node.children.some((c) => find(c, [...path, node.id]));
  };
  if (outline) {
    find(outline.root, []);
  }

  const isRoot = id === root;
  // A designer's verbs edit: none while the document is read-only.
  const verbs = documentReadOnly?.isReadOnly ? [] : (actions?.items ?? []).filter((a) => a.kind === "method");
  const entries: MenuEntry[] = [
    ...first,
    ...(first.length > 0 ? ["separator" as const] : []),
    {
      label: t("View Code"),
      shortcut: "F7",
      run: () =>
        void client.request("document/source", { documentId }).then((source) => {
          const code = source.codePath ?? source.path;
          if (toolWindow) {
            toolWindow.openCode(code);
          } else if (hostLink) {
            hostLink.openFile(code);
          } else {
            element("code-toggle").click();
          }
        }),
    },
    ...(isRoot ? [] : [{ label: t("Default Event Handler"), shortcut: "Enter", run: defaultAction } satisfies MenuEntry]),
    "separator",
    ...(isRoot ? [] : [command("format.bringToFront", "Bring to Front"), command("format.sendToBack", "Send to Back"), "separator" as const]),
    command("format.alignToGrid", "Align to Grid"),
    // Visual Studio's Format menu: in VS Code, Rider and a browser the page's own menu is where they are; the
    // primary selection is the reference. Each item is enabled as the server says (two controls to align, three to
    // space equally).
    ...(isRoot ? [] : formatMenu(command)),
    { ...command("format.lockControls", "Lock Controls"), checked: editor.checked.get("format.lockControls") ?? false },
    // With the Format items: InitializeComponent written again in today's C#; the second also without this. and the namespaces the file imports.
    {
      label: t("Rewrite in Modern C#"),
      items: [command("code.rewriteModern", "Keep this. and Namespaces"), command("code.rewriteModernShort", "Without this. and Namespaces")],
      enabled: (editor.enabled.get("code.rewriteModern") ?? true) && !documentReadOnly?.isReadOnly,
    },
    // The design moves between InitializeComponent and Form1.Designer.xaml: the way back once it is there.
    editor.enabled.get("code.convertToCode") ? command("code.convertToCode", "Convert to Code") : command("code.convertToXaml", "Convert to XAML"),
    ...(ancestors.length > 0 ? ["separator" as const, ...ancestors.map((a): MenuEntry => ({ label: t("Select '{0}'", a), run: () => void client.request("selection/set", { documentId, componentIds: [a] }) }))] : []),
    "separator",
    command("edit.cut", "Cut", "Ctrl+X"),
    command("edit.copy", "Copy", "Ctrl+C"),
    command("edit.paste", "Paste", "Ctrl+V"),
    command("edit.delete", "Delete", "Del"),
    ...(verbs.length > 0
      ? ["separator" as const, ...verbs.map((v): MenuEntry => ({ label: v.displayName, run: () => void client.request("action/invoke", { documentId, componentId: id, actionId: v.id }) }))]
      : []),
    "separator",
    {
      label: t("Properties"),
      shortcut: "F4",
      run: () => {
        if (toolWindow) {
          toolWindow.showProperties();
        } else if (hostPanels) {
          hostPanels("properties");
        } else if (element("properties").hidden) {
          element("properties-toggle").click();
        }
      },
    },
  ];
  showContextMenu(entries, x, y, byKeyboard && first.length > 0 ? first.length + 1 : 0).dataset["component"] = id;
}

/**
 * The toolbar's View Code: a host opens the designer file in its own editor; standalone shows it, read only, in a
 * panel that follows the edits while it is open.
 */
function wireViewCode(client: RpcClient, documentId: number): void {
  const button = element<HTMLButtonElement>("code-toggle");
  const view = element("code-view");
  button.disabled = false;
  const refresh = async () => {
    const source = await client.request("document/source", { documentId });
    element("code-path").textContent = source.path.split(/[\\/]/).pop() ?? source.path;
    element("code-path").title = source.path;
    element("code-text").textContent = source.text;
    view.dataset["path"] = source.path;
    return source;
  };
  const close = () => {
    view.hidden = true;
    button.setAttribute("aria-pressed", "false");
  };
  button.addEventListener("click", () => {
    if (!view.hidden) {
      close();
      return;
    }

    void refresh().then(
      (source) => {
        notices.ok("code");
        if (hostLink) {
          hostLink.openFile(source.path);
          return;
        }

        view.hidden = false;
        button.setAttribute("aria-pressed", "true");
      },
      (e: unknown) => notices.error(e, "code"),
    );
  });
  element("code-close").addEventListener("click", close);
  view.addEventListener("keydown", (e) => {
    if (e.key === "Escape") {
      close();
    }
  });
  client.on("document/sourceChanged", (p) => {
    if (p.documentId === documentId && !view.hidden) {
      void refresh();
    }
  });
}

/** A toolbar button that shows and hides a panel. */
/** Where the IDE shows the panels as its own tool windows: the toolbar's panel buttons show those instead. */
let hostPanels: ((panel: "toolbox" | "properties" | "outline", toggle?: boolean) => void) | null = null;

/** A value the property grid's server refused: the reason in an error notice, until a value is taken. */
function propertyError(message: string | null): void {
  if (message === null) {
    notices.ok("property");
  } else {
    notices.show("error", t("Invalid property value: {0}", message), "property");
  }
}

function panelToggle(id: string, panel: HTMLElement): void {
  const toggle = element<HTMLButtonElement>(id);
  toggle.disabled = false;
  toggle.setAttribute("aria-pressed", String(!panel.hidden));
  toggle.addEventListener("click", () => {
    if (hostPanels && (panel.id === "toolbox" || panel.id === "properties" || panel.id === "outline")) {
      // The IDE's tool window opens, or closes when it is on screen.
      hostPanels(panel.id, true);
      return;
    }

    panel.hidden = !panel.hidden;
    toggle.setAttribute("aria-pressed", String(!panel.hidden));
  });
}

/**
 * An editor's dialog alone in the page (an IDE's modal editor): this page shows the open editor in place of the
 * designer's page, which goes on holding it.
 */
async function attachEditor(client: RpcClient, editorId: number, dpr: number, send: ((message: ToHost) => void) | null): Promise<void> {
  document.body.dataset["view"] = "editor";
  const { editor } = await client.request("document/attach", { documentId: editorId });
  if (!editor) {
    throw new Error(`Document ${editorId} is not an editor.`);
  }

  // The designed document's notifications too: the editor's end is one of them.
  await client.request("document/attach", { documentId: editor.documentId });
  const popupElement = element("editor-popup");
  document.body.append(popupElement);
  const popup = new EditorPopup(popupElement, client, editor.documentId, dpr);
  popup.alone = true;
  popup.onNeedsRoom = (needed) => send?.(hostMessage.editorDialogRoom(needed));
  const visibility = new PageVisibility(document, () => void client.request("viewport/set", hiddenViewport(editorId, dpr)).catch(() => undefined));
  popup.follow(visibility);
  visibility.start();
  client.onFrame = (data) => paintEditorFrame(client, popup, editor.documentId, data);
  // The keyboard is the dialog's whenever the page has it.
  const focus = () => popupElement.querySelector("canvas")?.focus();
  window.addEventListener("focus", focus);
  await popup.adopt(editor);
  focus();
  setStatus("ready", `${editor.property} of ${editor.componentId}`);
}

/** Paints a frame of the open editor or of what it opened over itself, and acknowledges it. */
function paintEditorFrame(client: RpcClient, popup: EditorPopup, documentId: number, data: ArrayBuffer): void {
  const header = decodeFrame(data);
  const ofPopup = popup.paintPopup(data, header);
  if (ofPopup) {
    client.notify("frame/ack", { documentId: ofPopup.documentId, seq: ofPopup.frameSeq });
    return;
  }

  if (routeFrame(header, documentId, popup.documentId) === "editor") {
    const painted = popup.paint(data, header);
    if (painted) {
      client.notify("frame/ack", { documentId: painted.documentId, seq: painted.frameSeq });
    }
  }
}

/**
 * A panel alone in the page, attached to a document another page (or the IDE's editor) opened: an IDE's tool window.
 * The property grid opens editors here (their frames come to this page); the toolbox's choice goes to the designer
 * through the host (<c>send</c>), which passes it on.
 */
async function attachPanel(client: RpcClient, panel: Exclude<ViewPanel, "editor">, documentId: number, dpr: number, send: ((message: ToHost) => void) | null): Promise<void> {
  document.body.dataset["view"] = panel;
  const attached = await client.request("document/attach", { documentId });
  // A tool window's page says whether it is shown too: it has no surface, so its viewport says only that
  // (the window's size when shown), and the editor it shows gets its viewport again.
  const visibility = new PageVisibility(document, () => void client.request("viewport/set", hiddenViewport(documentId, dpr)).catch(() => undefined));
  visibility.onShown(
    () =>
      void client
        .request("viewport/set", { documentId, zoom: 1, dpr, scrollX: 0, scrollY: 0, width: Math.max(1, window.innerWidth), height: Math.max(1, window.innerHeight) })
        .catch(() => undefined),
  );
  visibility.start();
  const host = element(panel);
  host.hidden = false;
  // The document may be read-only already (its host's debug session); the view is told of each change after.
  const readOnly = new ReadOnlyState(client, documentId, attached.readOnlyReason ?? null);
  mountReadOnlyBanner(readOnly);
  if (panel === "outline") {
    const outline = new OutlinePanel(host, client, documentId);
    // The outline's context menu is the surface's: the command states come as the designer's change, the selection as
    // the outline shows it; the default event's handler opens in the host's editor.
    const states = { enabled: new Map<string, boolean>(), checked: new Map<string, boolean>() };
    client.on("commands/changed", (p) => {
      if (p.documentId === documentId) {
        for (const s of p.states) {
          states.enabled.set(s.id, s.enabled);
          states.checked.set(s.id, s.checked ?? false);
        }
      }
    });
    outline.onContextMenu = (x, y, id) => {
      const defaultAction = (): void =>
        void client.request("event/set", { documentId, componentId: id, eventName: "", handler: "" }).then((result) => {
          if (result.handler && result.path) {
            send?.(hostMessage.openFile(result.path, result.line));
          }
        }, (e: unknown) => notices.error(e, "event"));
      void showSurfaceMenu(client, documentId, states, id, attached.rootComponentId ?? "", x, y, defaultAction, [], false, {
        openCode: (path) => send?.(hostMessage.openFile(path)),
        showProperties: () => send?.(hostMessage.toolWindow("properties")),
      });
    };
    await outline.refresh(attached.selection);
    setStatus("ready", `Outline of ${attached.path}`);
    return;
  }

  if (panel === "toolbox") {
    const toolbox = new ToolboxPanel(host, (itemId) => send?.(hostMessage.tool(itemId)), (itemId) => send?.(hostMessage.addTool(itemId)));
    toolbox.armOnDrag = send !== null;
    // Rider passes no drag from one of its browsers to another: the toolbox gives its drags to the host, which
    // carries them to the designer under the pointer.
    const toHost = send;
    if (toHost !== null && document.body.dataset["host"] === "rider") {
      toolbox.hostDrag = (itemId, phase) => toHost(hostMessage.toolDrag(itemId, phase));
    }

    // VS Code passes no drag from one webview to another either: the toolbox says where on the screen its drag was let
    // go, and the host passes that to its designers.
    if (toHost !== null && document.body.dataset["host"] === "vscode") {
      toolbox.screenDrop = (itemId, screenX, screenY) => toHost(hostMessage.toolDrop(itemId, screenX, screenY));
    }
    readOnly.onChange((reason) => (toolbox.readOnly = reason !== null));
    // So is a toolbox while the form is shown in a language other than the default (language.ts).
    new LanguageState(client, documentId, attached.language ?? null).onChange((shown) => (toolbox.disabledReason = toolboxReason(shown)));
    toolbox.onRefresh = async () => {
      // The build is this page's own: the IDE's status bar offers Cancel for it, as for a build of the designer's page.
      await buildProject(client);
      toolbox.show((await client.request("toolbox/list", { documentId })).categories);
    };
    toolbox.show((await client.request("toolbox/list", { documentId })).categories);
    setStatus("ready", `Toolbox of ${attached.path}`);
    return;
  }

  // The editors' popup, out of the (hidden) design area; their frames are this page's only frames.
  const popupElement = element("editor-popup");
  document.body.append(popupElement);
  const popup = new EditorPopup(popupElement, client, documentId, dpr);
  popup.follow(visibility);
  // In an IDE's tool window, dialogs show in the designer's page.
  popup.dialogsInOwner = document.body.dataset["host"] !== undefined;
  popup.onNativeDialog = (handle) => send?.({ type: "nativeDialog", handle });
  popup.onNativeDialogClosed = (handle) => send?.({ type: "nativeDialogClosed", handle });
  client.onFrame = (data) => paintEditorFrame(client, popup, documentId, data);
  const grid = new PropertyPanel(host, client, documentId, popup);
  grid.onError = propertyError;
  grid.onShowCode = (result) => {
    if (result.handler && result.path) {
      send?.(hostMessage.openFile(result.path, result.line));
    }

    showCode(result);
  };
  readOnly.onChange((reason) => (grid.readOnly = reason !== null));
  await grid.show(attached.selection);
  setStatus("ready", `Properties of ${attached.path}`);
}

async function main(): Promise<void> {
  const dpr = window.devicePixelRatio || 1;
  applyTheme(resolveTheme(theme.choice, theme.auto()));
  fillToolIcons(document);
  installSplitters(document);
  sizeCanvases(dpr);
  paintChrome(dpr);
  fitToolbar();
  new ResizeObserver(fitToolbar).observe(element("toolbar"));
  wireOverflowMenu();

  const { token, host, open, view, hostTheme, panelsHidden, language, hostStatus, pointerDrags } = readPageParameters(location.href);
  if (pointerDrags) {
    usePointerDrags();
  }

  // The user interface in the IDE's language (else the browser's), and tooltips drawn by the page.
  setLanguage(languageOf(language ?? navigator.language));
  localizePage();
  installTooltips();
  if (host !== "standalone") {
    document.body.dataset["host"] = host;
    // VS Code's keys (F1, Ctrl+Shift+P, Ctrl+P...) from the designer and its views, which VS Code does not hear itself.
    // Not from an editor's dialog: its modal editor would take them for itself.
    if (host === "vscode" && window.parent !== window && view?.panel !== "editor") {
      forwardKeysToVsCode(window, window.parent);
    }


    // The IDE's status bar shows the selection's name and bounds, when the host says it shows the page's
    // status: the toolbar's own label is for a browser, and for a host that does not.
    element("selection-status").hidden = hostStatus;
    fitToolbar();
  }
  // In an IDE's webview, Auto follows the IDE's theme (passed in the URL).
  if (hostTheme !== null) {
    theme.auto = () => hostTheme;
  }

  // The IDE's look, as it was last sent for this theme (the host sends it again when the page is ready).
  hostLook.host = host;
  hostLook.variant = recallHostVariant(host);
  if (host !== "standalone" && hostTheme !== null) {
    hostLook.kind = hostTheme;
    hostLook.look = recallHostTheme(host, hostTheme);
  }

  applyTheme(resolveTheme(theme.choice, theme.auto()));
  // The IDE's theme and look from the page's start, before the session and the form: the page says it listens
  // (viewReady) and the host answers. One listener at a time: this one, until the designer's document is connected
  // to its host (connectHost follows the theme from then on); a tool window keeps it.
  /** Tells the server the theme the page shows, once there is a session to tell. */
  let followTheme: (() => void) | null = null;
  const toHost = host === "standalone" ? null : viewChannel(window, host);
  const stopEarlyTheme =
    host === "standalone"
      ? () => undefined
      : listenForViewTheme(window, host, (kind, look) => {
          theme.auto = () => kind;
          if (followTheme) {
            takeHostLook(kind, look);
            followTheme();
          } else {
            // No session yet: it is started in the theme the page shows by then.
            theme.current = resolveTheme(theme.choice, theme.auto());
            takeHostLook(kind, look);
          }
        }, () => builds?.cancelOwn());
  toHost?.(hostMessage.viewReady());
  // The host that shows the page's status itself (status=host): its notices are the IDE's own notifications, a
  // build's progress is in the IDE's status bar, and a lost connection is the host's to restart. Null alone in a
  // browser, and in a host that does not say so: the page then shows them itself.
  const statusHost = hostStatus ? toHost : null;
  notices.host = statusHost;
  // A page that is left (reloaded, closed) loses its connection too: that is not said.
  let leaving = false;
  window.addEventListener("pagehide", () => (leaving = true));
  window.addEventListener("beforeunload", () => (leaving = true));
  // Whether the server is there, before the page is loaded from it again: a reload of a page whose server is gone
  // leaves the browser's own error page, which says nothing of the designer.
  // Not waited for beyond a few seconds: a request made as the computer falls asleep may never be answered.
  const probe = () => fetch(`${location.origin}/`, { method: "HEAD", cache: "no-store", signal: AbortSignal.timeout(4000) }).then((r) => r.ok, () => false);
  const connectionLost = (heading: string, detail: string) => {
    if (leaving) {
      return;
    }

    // What is open over the page (a menu, a list) is closed: the message is alone.
    closeContextMenu();
    window.dispatchEvent(new Event("blur"));
    element("overflow-menu").hidden = true;
    showConnectionLost(
      element("connection-lost"),
      heading,
      detail,
      connectionLostAction(view !== null, statusHost ? () => statusHost(hostMessage.restart()) : null, probe, () => location.reload()),
    );
  };

  // A page the browser kept and shows again (its back/forward cache; a webview put back) has lost its connection
  // while it was away: what it shows is of a session that is gone (an open editor the server no longer has). It
  // starts anew when the server is there, as Reload does; else it says that there is no connection.
  window.addEventListener("pageshow", (e) => {
    if (!e.persisted) {
      return;
    }

    leaving = false;
    void probe().then((there) => {
      if (there) {
        location.reload();
      } else {
        connectionLost(t("The connection to the designer server was lost"), t("The designer server does not answer. Start it again, then reload."));
      }
    });
  });

  setStatus("connecting", "Connecting to the designer server…");
  /** The theme the session is started in: a host's theme that arrives while it starts is told to it afterwards. */
  const startedIn = theme.current;
  let session: Awaited<ReturnType<typeof startSession>>;
  try {
    session = await startSession({
      origin: location.origin,
      token,
      dpr,
      theme: theme.current,
      host,
      // Before the session is initialized: the server then says where a build that is running is.
      prepare: (client) => {
        builds = new BuildProgress(client);
        // The designer's page says where a build is: in the IDE's own status bar or progress, on its toolbar alone
        // in a browser. A tool window's page says nothing (its designer does), but in VS Code for the toolbox's own
        // build (its Refresh), which only it can cancel.
        if (view) {
          if (view.panel === "toolbox" && statusHost && host === "vscode") {
            relayBuildProgress(builds, statusHost, true);
          }

          return;
        }

        if (statusHost) {
          relayBuildProgress(builds, statusHost);
        } else {
          mountBuildProgress(builds, element("overflow"), fitToolbar);
        }
      },
    });
  } catch (error) {
    // No session: nothing of the page works, and it says why (a wrong or missing token, a server that is not there).
    setStatus("error", errorText(error));
    connectionLost(t("The designer could not connect to its server"), errorText(error));
    return;
  }

  // Whether the document is open: a failure before it is shows the error page over the design area, not a notice.
  let documentOpen = false;
  try {
    const sessionStarted = performance.now();
    session.client.onClose = (error) => {
      // No report will end a build that was shown: its line goes with the connection.
      builds?.reset();
      // The requests that waited fail with the connection: that is said once, over the page, not per request.
      notices.mute();
      setStatus("closed", error.message);
      if (leaving) {
        return;
      }

      const say = () => {
        delete document.body.dataset["reconnecting"];
        connectionLost(t("The connection to the designer server was lost"), error.message);
      };
      // The page comes back by itself when the server is still there, which it is after the usual loss:
      // the browser closes its sockets when the computer goes to sleep. Not a session that had only just begun,
      // and not again and again (mayRecover): the page then says so, with its button, as before.
      let store: Storage | null = null;
      try {
        store = window.sessionStorage;
      } catch {
        // No storage in this browser or webview.
      }

      if (!mayRecover(performance.now() - sessionStarted, Date.now(), store)) {
        say();
        return;
      }

      // For tests and tools, and the style sheet (the design area is dimmed while the page comes back).
      document.body.dataset["reconnecting"] = "true";
      const wait = (ms: number) => new Promise<void>((resolve) => setTimeout(resolve, ms));
      const startAnew = view
        ? // A tool window's page loads again once its document is there: its designer's page has not lost it, or
          // has come back already. While the designer starts anew its host replaces this page, which ends this.
          async () => {
            const fresh = await startSession({ origin: location.origin, token, dpr, theme: theme.current, host });
            const there = await fresh.client.request("document/attach", { documentId: view.documentId }).then(() => true, () => false);
            fresh.client.close();
            if (there) {
              location.reload();
            }

            return there;
          }
        : statusHost
          ? // The host starts the designer again on its own path: a new page, which gets the
            // editor's text. Asked again only after a while, if this page is still there by then.
            async () => {
              statusHost(hostMessage.restart());
              await wait(5000);
              return false;
            }
          : () => {
              location.reload();
              return true;
            };
      void recoverConnection({ probe, recover: startAnew, lost: say, wait, going: () => !leaving });
    };
    element("surface").style.background = session.info.surfaceBackground;
    setStatus("ready", `Connected · protocol v${session.info.protocolVersion} · server ${session.info.serverVersion}`);
    if (view) {
      // A tool window follows the IDE's theme changes too: its chrome, and the editors the server streams to it.
      let told = startedIn;
      followTheme = () => {
        const resolved = resolveTheme(theme.choice, theme.auto());
        if (resolved !== theme.current) {
          applyTheme(resolved);
        }

        if (resolved !== told) {
          told = resolved;
          void session.client.request("session/setTheme", { theme: resolved });
        }
      };
      // The host's theme arrived while the session started.
      followTheme();
      await (view.panel === "editor" ? attachEditor(session.client, view.documentId, dpr, toHost) : attachPanel(session.client, view.panel, view.documentId, dpr, toHost));
      return;
    }

    // The theme selector works from the start, also while the document opens (it is filled in when ready).
    let opened: Awaited<ReturnType<typeof openDocument>> | null = null;
    let background = session.info.surfaceBackground;

    // A theme change re-themes the chrome here and the surface on the server (session/setTheme).
    const changeTheme = async () => {
      const kind = resolveTheme(theme.choice, theme.auto());
      if (kind === theme.current) {
        return;
      }

      applyTheme(kind);
      opened?.editor?.setColors(glyphColorsFor(kind));
      paintChrome(dpr);
      const { surfaceBackground } = await session.client.request("session/setTheme", { theme: kind });
      background = surfaceBackground;
      element("surface").style.background = surfaceBackground;
      if (opened) {
        // The area around the form is the client's: refill it, then ask for a full frame (viewport/set) over it.
        opened.painter.setBackground(surfaceBackground);
        const frame = element<HTMLCanvasElement>("frame");
        const ctx = frame.getContext("2d", { alpha: false });
        if (ctx) {
          ctx.fillStyle = surfaceBackground;
          ctx.fillRect(0, 0, frame.width, frame.height);
        }

        await opened.repaintAll();
      }

      document.documentElement.dataset["themeApplied"] = kind;
    };
    window.matchMedia("(prefers-color-scheme: dark)").addEventListener("change", () => void changeTheme());
    // The host's theme, until the document is connected to its host. One that arrived while the session started is
    // not the theme the server was told: it is told now.
    followTheme = () => void changeTheme();
    if (theme.current !== startedIn) {
      theme.current = startedIn;
      void changeTheme();
    }
    const openedWith = background;
    const send = viewChannel(window, host);
    // A problem's place: in an IDE, the file opens there at the line; in a browser, the page shows the file.
    const showSourceAt = async (path: string, line?: number) => {
      try {
        const source = await session.client.request("project/readFile", { path });
        const name = source.path.split(/[\\/]/).pop() ?? source.path;
        element("code-path").textContent = line ? `${name}:${line}` : name;
        element("code-path").title = source.path;
        element("code-view").dataset["path"] = source.path;
        element("code-view").hidden = false;
        renderSource(element("code-text"), source.text, line);
      } catch (e) {
        notices.error(e);
      }
    };
    element("code-close").addEventListener("click", () => (element("code-view").hidden = true));
    openInHost = send ? (path, line, column) => send(hostMessage.openFile(path, line, column)) : (path, line) => void showSourceAt(path, line);
    try {
      // While the form opens (the first time, after the project's build), the design area says so.
      // Only until the form is open: the message covers the surface, and a press on it is not the editor's.
      const loading = open ? showLoading(open) : null;
      try {
        opened = open ? await openDocument(session.client, open, openedWith, dpr, () => loading?.remove()) : null;
      } finally {
        loading?.remove();
      }

      documentOpen = opened !== null;
    } catch (error) {
      // The form cannot be shown: why, by file and line, instead of an empty surface.
      const message = error instanceof Error ? error.message : String(error);
      setStatus("error", message);
      document.body.dataset["loadError"] = "open";
      // An IDE host is told too: no document, so no ready; the problems go with the form's path.
      send?.(hostMessage.openFailed(open!, errorDiagnostics(error)));
      showLoadError(element("load-error"), {
        path: open!,
        message,
        diagnostics: errorDiagnostics(error),
        open: openInHost,
        readSource: (file) => session.client.request("project/readFile", { path: file }).then((r) => r.text),
        onRetry: () => location.reload(),
        onRebuild: async () => {
          setStatus("connecting", "Building the project…");
          await buildProject(session.client).catch(() => undefined);
        },
      });
      return;
    }
    // In an IDE (VS Code's webview iframe, Rider's JCEF browser): the host owns the text.
    // The IDE's theme changed: Auto follows it.
    const followHostTheme = (kind: "light" | "dark", look: HostTheme) => {
      theme.auto = () => kind;
      takeHostLook(kind, look);
      void changeTheme();
    };
    // The page's connection, for the host's log with the timings (the status line said it; nothing shows it now).
    if (opened) {
      opened.hostStart.session = { protocolVersion: session.info.protocolVersion, serverVersion: session.info.serverVersion };
    }

    // From here on connectHost is the one listener of the host's theme: the early one is let go.
    stopEarlyTheme();
    followTheme = null;
    // A command of the host goes to an open text entry first (textentry.ts).
    const entryFirst = (channel: HostChannel): HostChannel => commandsFirst(channel, (commandId) => opened?.editor?.hostCommand(commandId) ?? false, () => opened?.editor?.commitEntry());
    if (opened && host === "vscode" && window.parent !== window) {
      // A drag from VS Code's toolbox view, let go at a point of the screen: dropped here when that is on the surface.
      const points = new ScreenPoints(window);
      const toolDrop = (itemId: string, screenX: number, screenY: number) => void points.pagePoint(screenX, screenY).then((at) => {
        // A drop the page's own drag and drop placed already (VS Code on Windows passes the drag too) is not placed twice.
        if (at !== null && !opened.editor?.droppedNatively(itemId)) {
          hostToolDrag(window, { itemId, phase: "drop", x: at.x, y: at.y });
        }
      });
      hostLink = connectHost(session.client, opened.documentId, entryFirst(parentWindowChannel(window, window.parent)), opened.chooseTool, opened.addTool, () => opened.editor?.onDefaultAction?.(), followHostTheme, opened.hostStart, () => builds?.cancelOwn(), undefined, toolDrop, (editorId, action) => hostDialogAction?.(editorId, action));
    } else if (opened && host === "rider") {
      hostLink = connectHost(session.client, opened.documentId, entryFirst(jcefChannel(window)), opened.chooseTool, opened.addTool, () => opened.editor?.onDefaultAction?.(), followHostTheme, opened.hostStart, () => builds?.cancelOwn(), (drag) => hostToolDrag(window, drag));
    } else if (opened && host === "vs") {
      hostLink = connectHost(session.client, opened.documentId, entryFirst(webView2Channel(window)), opened.chooseTool, opened.addTool, () => opened.editor?.onDefaultAction?.(), followHostTheme, opened.hostStart, () => builds?.cancelOwn());
    }

    // The host shows the toolbox, properties and outline as tool windows: the page's own start hidden (their toolbar
    // buttons still show them).
    if (opened?.editor && panelsHidden) {
      for (const [panelId, toggleId] of [["toolbox", "toolbox-toggle"], ["properties", "properties-toggle"], ["outline", "outline-toggle"]] as const) {
        element(panelId).hidden = true;
        element(toggleId).setAttribute("aria-pressed", "false");
      }

      // Their buttons show the host's tool windows.
      const link = hostLink;
      if (link) {
        hostPanels = (panel, toggle) => link.showToolWindow(panel, toggle);
      }
    }

    if (opened?.editor) {
      wireViewCode(session.client, opened.documentId);
      // F7 opens the form's code, as the menu's View Code does; Visual Studio's own F7 does the same there.
      const client = session.client;
      const documentId = opened.documentId;
      window.addEventListener("keydown", (e) => {
        const target = e.target as HTMLElement | null;
        if (e.key !== "F7" || e.ctrlKey || e.altKey || e.metaKey || e.shiftKey || target?.closest("input, textarea, select, [contenteditable]")) {
          return;
        }

        e.preventDefault();
        void client.request("document/source", { documentId }).then((source) => {
          const code = source.codePath ?? source.path;
          if (hostLink) {
            hostLink.openFile(code);
          } else {
            element("code-toggle").click();
          }
        });
      });
    }

    // Ctrl+S in the designer saves the IDE's documents of the form: the server writes nothing in an IDE.
    if (opened?.editor && hostLink) {
      const link = hostLink;
      opened.editor.onSaveRequest = () => link.requestSave();
      // An agent's winforms_save: the IDE saves the form's documents, as Ctrl+S here does.
      const documentId = opened.documentId;
      session.client.on("document/saveRequested", (p) => {
        if (p.documentId === documentId) {
          link.requestSave();
        }
      });
    }

    if (opened && background !== openedWith) {
      // The theme changed while the document opened: its design area takes the new background.
      opened.painter.setBackground(background);
      await opened.repaintAll();
    }
  } catch (error) {
    if (open && !view && !documentOpen) {
      // The designer could not start on its form: the error page says why, over the design area, as a form
      // that cannot be loaded does; no notice (in an IDE, a notification) that the page then hides.
      setStatus("error", errorText(error));
      document.body.dataset["loadError"] = "open";
      showLoadError(element("load-error"), {
        path: open,
        message: errorText(error),
        diagnostics: errorDiagnostics(error),
        open: openInHost,
        onRetry: () => location.reload(),
      });
      return;
    }

    notices.error(error);
  }
}

/** Visual Studio's Format menu as submenus of the surface's context menu. */
function formatMenu(command: (commandId: string, label: string) => MenuItem): MenuEntry[] {
  const submenu = (label: string, items: readonly MenuEntry[]): MenuItem => ({ label: t(label), items, enabled: items.some((i) => i !== "separator" && i.enabled !== false) });
  return [
    submenu("Align", [
      command("format.alignLefts", "Lefts"),
      command("format.alignCenters", "Centers"),
      command("format.alignRights", "Rights"),
      "separator",
      command("format.alignTops", "Tops"),
      command("format.alignMiddles", "Middles"),
      command("format.alignBottoms", "Bottoms"),
    ]),
    submenu("Make Same Size", [
      command("format.makeSameWidth", "Width"),
      command("format.makeSameHeight", "Height"),
      command("format.makeSameSize", "Both"),
      "separator",
      command("format.sizeToGrid", "Size to Grid"),
    ]),
    submenu("Horizontal Spacing", [
      command("format.horizontalSpacingEqual", "Make Equal"),
      command("format.horizontalSpacingIncrease", "Increase"),
      command("format.horizontalSpacingDecrease", "Decrease"),
      command("format.horizontalSpacingRemove", "Remove"),
    ]),
    submenu("Vertical Spacing", [
      command("format.verticalSpacingEqual", "Make Equal"),
      command("format.verticalSpacingIncrease", "Increase"),
      command("format.verticalSpacingDecrease", "Decrease"),
      command("format.verticalSpacingRemove", "Remove"),
    ]),
    submenu("Center in Form", [command("format.centerHorizontally", "Horizontally"), command("format.centerVertically", "Vertically")]),
  ];
}

void main();
