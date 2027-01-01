// Editing a document on the overlay canvas (Phases 5.1 and 5.2): glyphs, click and rubber-band selection, drags (move,
// resize) run locally with snaplines, and the command shortcuts. The server owns the selection, the commands and the
// source; this view draws, runs drags and forwards.

import type { AdornerDragParams, AdornerMenuInvokeParams, AdornerRef, AdornerTextResult, CommandInfo, CommandState, DesignRect, DragPackage, Glyph, InputAdornerInfo, SnapLine } from "../../protocol-ts/src/protocol.generated";
import type { RpcClient } from "./rpc";
import { AdornerPress, adornerAt, adornerBox, adornerCursor, adornerMenu, dragUnder, hiddenLayerBoxes, opensMenu, paintAdornerDrag, paintAdorners, sameForPress } from "./adorners";
import type { MenuEntry } from "./contextmenu";
import { CreateDrag, type CreatePreview, dropSlotAt, markText, offersSlots, paintDropMark, sameMark, targetAt, withSlot } from "./dropslots";
import { copyModifier, dragCommitParams, glyphAt, glyphBox, identityView, inheritedGlyphAt, lightGlyphColors, matchesShortcut, paintCreatePreview, paintDrag, paintGlyphs, paintSnapLines, pressOnControl, boxInside, selectionAfterClick, type Box, type DragImage, type DragModifiers, type DrawnLine, type GlyphColors, type Selection, type View } from "./glyphs";
import { unionOf } from "./chrome";
import type { SmartTagPanel } from "./smarttag";
import { boxBetween, guideAt, guideSnapLines, handleEdges, lineSpan, percentile, resizeBox, snap, snapThresholdPx, snapToGrid } from "./snap";
import { draggedToolboxItem, droppedToolboxItem, toolboxDragEnd, toolboxDragType, toolboxPointerDrop, toolboxPointerMove } from "./toolbox";
import { TextEntryBox, doubleClickIsDefaultAction, opensByPress, queuedKey, typedCharacter, typingAdorner, type EntryResult, type QueuedKey } from "./textentry";
import { regionTooltip } from "./tooltip";
import { ignoreReadOnly } from "./readonly";

/** Shortcuts the client adds to the server's: Ctrl+Shift+Z also redoes; Ctrl+S saves (document/save). */
/** The second click of a double click comes within this long of the first (milliseconds; the usual setting). */
const doubleClickMs = 500;

const extraShortcuts: readonly { shortcut: string; command: string }[] = [{ shortcut: "Ctrl+Shift+Z", command: "edit.redo" }];

/** A press becomes a drag once the pointer moved this far (CSS pixels): a click may move a little. */
const dragStartDistance = 3;

/** The same with Ctrl (Cmd) down at the press: a Ctrl+click is a toggle, so a hand that slips must not copy. */
const copyDragStartDistance = 5;

interface Point {
  x: number;
  y: number;
}

interface Drag {
  kind: "drag";
  start: Point;
  current: Point;
  /** The components dragged, the one that snaps first. */
  ids: string[];
  /** The resize handle, or null for a move. */
  handle: string | null;
  starts: Map<string, Box>;
  package: Promise<DragPackage> | null;
  ready: DragPackage | null;
  /** Alt held: no snapping. */
  free: boolean;
  /** Whether the dragged components' painted adorners were hidden in the glyph layer (once the drag shows). */
  layerHidden: boolean;
  /** Ctrl (Cmd) held during a move: the drop copies (protocol 19); the overlay shows the copy cursor. */
  copy: boolean;
  /** The cursor the overlay had when the drag began: shown again when Ctrl is released. */
  cursor: string;
  /** A Ctrl press on a selected control: released without a drag, it leaves the selection (a Ctrl+click toggles). */
  toggleOnClick: string | null;
  /** How far the pointer must move before the drag begins (CSS pixels). */
  threshold: number;
  /**
   * A move's copy of the frame as the drag began: the server stops painting the moved controls where they were, so
   * their pictures are taken from it.
   */
  image?: CanvasImageSource | null;
}

/** A press on an input adorner (adorners.ts); toggle: Ctrl or Shift was held, should it end as a click on the surface. */
interface AdornerGesture {
  kind: "adorner";
  press: AdornerPress;
  toggle: boolean;
  /** The modifiers of the press: a press that ends on the surface is that press (a Ctrl press may drag a copy). */
  modifiers: DragModifiers;
}

/** A press on a custom snap line: released in place it is a click on what is there, moved it drags the line. */
interface GuideGesture {
  kind: "guide";
  line: SnapLine;
  start: Point;
  /** Where the line is dragged to (surface design units), or null until the pointer moved far enough. */
  to: number | null;
  modifiers: DragModifiers;
}

/** What a press on the overlay started. A press waits for the hit-test before it knows. */
type Gesture =
  | { kind: "none" }
  | { kind: "pressing"; start: Point; current: Point; released: boolean }
  | { kind: "band"; start: Point; current: Point; toggle: boolean; active: boolean; container?: string }
  | { kind: "place"; item: string; start: Point; current: Point }
  | AdornerGesture
  | GuideGesture
  | Drag;

export class DocumentEditor {
  private glyphs: Glyph[] = [];
  /** The designers' input adorners (protocol 19), replaced with the glyphs. */
  private adorners: InputAdornerInfo[] = [];
  /** The glyphs and adorners last written to the overlay's data attributes. */
  private shownGlyphs: Glyph[] | null = null;
  private shownAdorners: InputAdornerInfo[] | null = null;
  /** Whether the last press began on an input adorner: a double click there is the adorner's, not the control's. */
  private pressedAdorner = false;
  /** The text entry of a text adorner (textentry.ts): while it is open, the keyboard is its own. */
  private readonly entry: TextEntryBox;
  /**
   * The text adorner whose entry opens once it arrives (the server named it in answer to the last entry), or null,
   * and until when it is waited for (the server sends the adorners before its answer, so it is here at once; a
   * server that sends them after gets this long).
   */
  private nextEntry: string | null = null;
  private nextEntryUntil = 0;
  /** Entries ended with a key whose answer has not come yet: until it has, the keys typed are kept for the next entry. */
  private awaitingText = 0;
  /** The keys typed since an entry ended with a key: the next entry starts with them (or they are dropped with it). */
  private queuedKeys: QueuedKey[] = [];
  /**
   * Counts what the user began on the surface (a press, typing, an entry opened): an answer that names a next entry
   * is honored only when nothing was begun since its entry ended.
   */
  private entryGeneration = 0;
  private selection: Selection;
  private commands: CommandInfo[] = [];
  /** The commands' states for showing them (the toolbar, 5.4); shortcuts do not wait for them. */
  readonly enabled = new Map<string, boolean>();
  /** The checked commands (Lock Controls, Snap to Grid...), for menus. */
  readonly checked = new Map<string, boolean>();
  private readonly unsubscribe: (() => void)[] = [];
  private gesture: Gesture = { kind: "none" };
  /** Presses are handled one after another, in click order, however fast they come (each waits for its hit-test). */
  private presses: Promise<unknown> = Promise.resolve();
  /** The toolbox item to place with the next click or dragged rectangle, or null. */
  private tool: string | null = null;
  /** A toolbox item dragged over the surface: the drop targets' slots, asked once per drag (drop slots, protocol 19). */
  private readonly createDrag = new CreateDrag((itemId) =>
    this.client.request("drag/begin", { documentId: this.documentId, kind: "create", componentIds: [], pointer: { x: 0, y: 0 }, toolboxItemId: itemId }),
  );
  /** Where the dragged toolbox item was last seen over the surface (design units), or null. */
  private createAt: Point | null = null;
  /** The mark of the slot a dragged toolbox item would be dropped in, or null. */
  private createMark: DesignRect | null = null;
  /** The outline of a dragged toolbox item over a container that places it where it is dropped, or null. */
  private createPreview: CreatePreview | null = null;
  /** The mark shown now (a move's or a toolbox item's), as the overlay's <c>data-mark</c> says it. */
  private shownMark: DesignRect | null = null;
  /** Called when a placement ends or is cancelled (the toolbox clears its choice). */
  onPlaced: (() => void) | null = null;
  private locked = false;

  /**
   * The host holds the document read-only (readonly.ts): no toolbox item is armed or added, the smart-tag panel is
   * closed, and a key runs no command the server says is disabled (every one that would edit). The server sends no
   * handles and refuses the drags and the edits itself.
   */
  set readOnly(value: boolean) {
    this.locked = value;
    this.overlay.dataset["readOnly"] = String(value);
    if (this.smartTags) {
      this.smartTags.readOnly = value;
    }

    if (value && this.tool !== null) {
      this.setTool(null);
      this.onPlaced?.();
    }

    if (value && this.gesture.kind === "guide") {
      this.endGuideDrag(this.gesture);
    }

    // An open text entry would be refused: it closes without a request, and none waits for typing (the server sends
    // no input adorners for a read-only document).
    if (value) {
      this.nextEntry = null;
      this.queuedKeys = [];
      this.entry.cancel();
      this.entry.disarm();
    }
  }

  /** The selected components' ids. */
  get selectionIds(): readonly string[] {
    return this.selection.ids;
  }

  /** The primary selection (the component a double click acts on). */
  get primaryId(): string | null {
    return this.selection.primary;
  }

  /** The selection's ids and bounds on the surface (for the rulers and the status), also live during a drag. */
  onBounds: ((ids: readonly string[], bounds: Box | null) => void) | null = null;
  private colors: GlyphColors = lightGlyphColors;
  /** The smart-tag panel, when the page has one. */
  smartTags: SmartTagPanel | null = null;
  private framePending = false;
  /**
   * Per drag, for the 60 fps check: each frame's work (snapping and painting), and the latency from the first pointer
   * event a frame shows to the end of that frame. Holding 60 fps means every move is on screen within one frame.
   */
  private frameWork: number[] = [];
  private frameLatency: number[] = [];
  private pendingInput = 0;

  /** The frame canvas: a move draws the dragged controls' pictures from it. */
  private frameSource: CanvasImageSource | null = null;

  /** Sets the canvas the surface's frames are painted on (same size and view as the overlay). */
  setFrameSource(source: CanvasImageSource | null): void {
    this.frameSource = source;
  }

  constructor(
    private readonly client: RpcClient,
    private readonly documentId: number,
    private readonly root: string,
    private readonly overlay: HTMLCanvasElement,
    private readonly dpr: number,
  ) {
    this.selection = { ids: [root], primary: root };
    this.entry = new TextEntryBox(
      overlay.parentElement ?? overlay.ownerDocument.body,
      (result) => this.sendText(result),
      (adornerId) => {
        // For tests and tools: the adorner whose entry is open.
        if (adornerId === null) {
          delete this.overlay.dataset["textEntry"];
          // The keyboard is the design's again: where typing opens an entry, the next character is waited for.
          this.armEntry();
        } else {
          this.entryGeneration++;
          this.overlay.dataset["textEntry"] = adornerId;
        }
      },
    );
  }

  async start(): Promise<void> {
    const id = this.documentId;
    this.unsubscribe.push(
      this.client.on("glyphs/update", (p) => {
        if (p.documentId === id) {
          this.glyphs = p.glyphs;
          this.adorners = p.adorners ?? [];
          // A press on an adorner that is gone, moved or run otherwise now (the design changed under it) ends
          // without a request.
          const g = this.gesture;
          if (g.kind === "adorner") {
            const now = this.adorners.find((a) => a.id === g.press.adorner.id);
            if (!now || !sameForPress(g.press.adorner, now)) {
              this.endAdornerPress();
            }
          }

          this.followEntry();

          this.repaint();
          this.reportBounds();
          this.showPendingActions();
        }
      }),
      this.client.on("selection/changed", (p) => {
        if (p.documentId === id) {
          // The lines flashed were the last selection's (a move's own selection/changed comes before its flash).
          this.endFlash();
          this.selection = { ids: p.componentIds, primary: p.primaryId ?? null };
          this.overlay.dataset["selection"] = p.componentIds.join(",");
          this.overlay.dataset["primary"] = p.primaryId ?? "";
          // A smart-tag panel belongs to a selected component: it closes (or is not opened) when its component
          // leaves the selection.
          const shown = this.smartTags?.componentId ?? null;
          if (shown !== null && !p.componentIds.includes(shown)) {
            this.smartTags?.close();
          }

          if (this.pendingActions !== null && !p.componentIds.includes(this.pendingActions)) {
            this.pendingActions = null;
          }
        }
      }),
      this.client.on("commands/changed", (p) => {
        if (p.documentId === id) {
          this.setStates(p.states);
        }
      }),
      this.client.on("document/dirtyChanged", (p) => {
        if (p.documentId === id) {
          this.overlay.dataset["dirty"] = String(p.isDirty);
        }
      }),
      this.client.on("snapLines/flash", (p) => {
        if (p.documentId === id) {
          this.flash(p.lines);
        }
      }),
    );

    this.overlay.addEventListener("pointerdown", this.onPointerDown);
    // A toolbox item dragged onto the surface is placed at its default size where it is dropped.
    this.overlay.addEventListener("dragover", (e) => {
      const types = e.dataTransfer?.types ?? [];
      if (types.includes(toolboxDragType) || types.includes("text/plain")) {
        e.preventDefault();
        if (e.dataTransfer) {
          e.dataTransfer.dropEffect = "copy";
        }

        // The item is known while the toolbox of this page drags it (a drop's data cannot be read before the drop).
        this.overToolboxItem(draggedToolboxItem(), this.point(e));
      }
    });
    this.overlay.addEventListener("dragleave", () => this.overToolboxItem(null, null));
    this.overlay.addEventListener("drop", (e) => {
      const item = droppedToolboxItem(e.dataTransfer);
      if (item === null) {
        return;
      }

      e.preventDefault();
      const at = this.createPreview === null ? this.point(e) : { x: this.createPreview.box.x, y: this.createPreview.box.y };
      this.overToolboxItem(null, null);
      this.nativeDrop = { itemId: item, time: performance.now() };
      this.place(item, at, at);
    });
    // The same, dragged with the pointer (where the browser runs no HTML drag and drop).
    this.overlay.addEventListener(toolboxPointerDrop, (e) => {
      const { itemId, clientX, clientY } = (e as CustomEvent<{ itemId: string; clientX: number; clientY: number }>).detail;
      const at = this.createPreview === null ? this.point({ clientX, clientY }) : { x: this.createPreview.box.x, y: this.createPreview.box.y };
      this.place(itemId, at, at);
    });
    this.overlay.addEventListener("pointermove", this.onPointerMove);
    this.overlay.addEventListener("pointerup", this.onPointerUp);
    this.overlay.addEventListener("pointercancel", this.onPointerLost);
    this.overlay.addEventListener("lostpointercapture", this.onPointerLost);
    this.overlay.addEventListener("dblclick", this.onDoubleClick);
    this.overlay.parentElement?.addEventListener("dblclick", this.onEntryDoubleClick, true);
    this.overlay.addEventListener("contextmenu", this.onContextMenuEvent);
    window.addEventListener("keydown", this.onKeyDown);
    window.addEventListener("keydown", this.onModifierKey);
    window.addEventListener("keyup", this.onModifierKey);
    window.addEventListener(toolboxPointerMove, this.onToolboxMove);
    window.addEventListener(toolboxDragEnd, this.onToolboxEnd);

    this.commands = (await this.client.request("command/list", { documentId: id })).commands;
    this.setStates((await this.client.request("command/status", { documentId: id })).states);
    await this.client.request("selection/set", { documentId: id, componentIds: [this.root] });
  }

  dispose(): void {
    this.entry.cancel();
    this.entry.disarm();
    this.endFlash();
    this.unsubscribe.forEach((u) => u());
    this.overlay.removeEventListener("pointerdown", this.onPointerDown);
    this.overlay.removeEventListener("pointermove", this.onPointerMove);
    this.overlay.removeEventListener("pointerup", this.onPointerUp);
    this.overlay.removeEventListener("pointercancel", this.onPointerLost);
    this.overlay.removeEventListener("lostpointercapture", this.onPointerLost);
    this.overlay.removeEventListener("dblclick", this.onDoubleClick);
    this.overlay.parentElement?.removeEventListener("dblclick", this.onEntryDoubleClick, true);
    this.overlay.removeEventListener("contextmenu", this.onContextMenuEvent);
    window.removeEventListener("keydown", this.onKeyDown);
    window.removeEventListener("keydown", this.onModifierKey);
    window.removeEventListener("keyup", this.onModifierKey);
    window.removeEventListener(toolboxPointerMove, this.onToolboxMove);
    window.removeEventListener(toolboxDragEnd, this.onToolboxEnd);
  }

  /** The glyphs' colors for the theme. */
  setColors(colors: GlyphColors): void {
    this.colors = colors;
    this.repaint();
  }

  /** The selection's bounds from its borders (the root's when it is selected). */
  private reportBounds(): void {
    const borders = this.glyphs.filter((g) => g.kind === "selectionBorder" && this.selection.ids.includes(g.componentId)).map((g) => g.rect);
    this.onBounds?.(this.selection.ids, unionOf(borders));
  }

  /** How design units map to the overlay (Phase 9): the zoom, and the scroll offset in CSS pixels. */
  private view: View = identityView;

  /** Sets the zoom and scroll; the glyphs are drawn again (handles keep their size on screen). */
  setView(view: View): void {
    this.view = view;
    this.overlay.dataset["zoom"] = String(view.zoom);
    this.overlay.dataset["scroll"] = `${view.scrollX},${view.scrollY}`;
    this.followEntry();
    this.repaint();
  }

  /** Redraws the glyphs (after a resize of the overlay too). */
  /** The form's custom snap lines, in surface design units: drawn, and snapped to. */
  private guideLines: SnapLine[] = [];

  /** A snap line is dragged on the surface: where it is now, or null when the drag ended without a move. */
  onGuideDrag: ((line: SnapLine, to: number | null) => void) | null = null;
  /** A snap line was dropped at its new place. */
  onGuideDrop: ((line: SnapLine, to: number) => void) | null = null;

  /** The snap line a press would drag: none with a modifier (the press is the control's) or in a read-only document. */
  private guideUnder(at: Point, event: MouseEvent): SnapLine | null {
    return this.locked || event.altKey || event.ctrlKey || event.metaKey || event.shiftKey ? null : guideAt(this.guideLines, at, this.view.zoom);
  }

  /** Ends a press on a snap line without moving it (Escape, the capture lost, the document now read-only). */
  private endGuideDrag(g: GuideGesture): void {
    this.gesture = { kind: "none" };
    if (g.to !== null) {
      this.onGuideDrag?.(g.line, null);
    }
  }

  /** Shows the form's snap lines (surface design units) and snaps to them. */
  setGuides(lines: readonly { orientation: "vertical" | "horizontal"; offset: number }[]): void {
    this.guideLines = guideSnapLines(lines);
    this.overlay.dataset["guides"] = this.guideLines.map((l) => `${l.orientation[0]}${l.offset}`).join(",");
    this.repaint();
  }

  /** The lines a keyboard move or resize ended on, while they are shown; the timer that ends them. */
  private flashLines: SnapLine[] = [];
  private flashTimer: ReturnType<typeof setTimeout> | null = null;

  /**
   * Shows the lines a keyboard move or resize ended on for a moment (the server's snapLines/flash), over the glyphs. A
   * new flash replaces the one shown; a change of the selection, the start of a gesture and dispose end it.
   */
  private flash(lines: readonly SnapLine[]): void {
    this.endFlash();
    if (lines.length === 0) {
      return;
    }

    this.flashLines = [...lines];
    // For tests and tools: the lines flashed now, as a drag's data-met (a custom snap line is "guide").
    this.overlay.dataset["flash"] = metText(lines);
    this.flashTimer = setTimeout(() => {
      this.endFlash();
      this.repaint();
    }, snapFlashMs);
    this.repaint();
  }

  private endFlash(): void {
    if (this.flashTimer !== null) {
      clearTimeout(this.flashTimer);
      this.flashTimer = null;
    }

    this.flashLines = [];
    delete this.overlay.dataset["flash"];
  }

  repaint(): void {
    // While a drag of controls shows, the overlay is the drag's (outlines and snaplines): glyphs and adorners that
    // arrive meanwhile are drawn when it ends.
    if (this.gesture.kind === "drag" && this.gesture.ready) {
      this.endFlash();
      this.scheduleFrame();
      return;
    }

    const ctx = this.overlay.getContext("2d");
    if (ctx) {
      paintGlyphs(ctx, this.glyphs, this.dpr, this.overlay.width, this.overlay.height, this.colors, this.view);
      paintAdorners(ctx, this.adorners, this.dpr, this.colors, this.view);
      paintSnapLines(ctx, this.flashLines.map(drawnLine), this.dpr, this.overlay.width, this.overlay.height, this.view);
      this.paintGuides(ctx);
      if (this.createMark !== null) {
        paintDropMark(ctx, this.createMark, this.dpr, this.view);
      }

      if (this.createPreview !== null) {
        const { box, met, lines } = this.createPreview;
        paintCreatePreview(ctx, box, met.map((l) => ({ ...drawnLine(l), ...lineSpan(l, lines, [box]) })), this.dpr, this.colors, this.view);
      }
    }

    // For tests and tools: the glyphs and the input adorners as the client has them (written when they changed, not
    // with every repaint: a drag repaints each frame).
    if (this.shownGlyphs !== this.glyphs) {
      this.shownGlyphs = this.glyphs;
      this.overlay.dataset["glyphs"] = JSON.stringify(this.glyphs);
    }

    if (this.shownAdorners !== this.adorners) {
      this.shownAdorners = this.adorners;
      this.overlay.dataset["adorners"] = JSON.stringify(this.adorners);
    }
  }

  /** The form's snap lines: dashed, across the whole area (over the glyphs, and over a drag in progress). */
  private paintGuides(ctx: CanvasRenderingContext2D): void {
    ctx.setTransform(this.dpr, 0, 0, this.dpr, 0, 0);
    ctx.fillStyle = "rgba(214, 64, 214, 0.75)";
    const width = this.overlay.width / this.dpr;
    const height = this.overlay.height / this.dpr;
    for (const line of this.guideLines) {
      const at = Math.round(line.offset * this.view.zoom - (line.orientation === "vertical" ? this.view.scrollX : this.view.scrollY));
      for (let d = 0; d < (line.orientation === "vertical" ? height : width); d += 6) {
        if (line.orientation === "vertical") {
          ctx.fillRect(at, d, 1, 3);
        } else {
          ctx.fillRect(d, at, 3, 1);
        }
      }
    }
  }

  private setStates(states: readonly CommandState[]): void {
    for (const s of states) {
      this.enabled.set(s.id, s.enabled);
      this.checked.set(s.id, s.checked ?? false);
      if (s.id === "view.tabOrder") {
        this.tabOrder = s.checked;
        this.overlay.dataset["tabOrder"] = String(s.checked);
      }
    }
  }

  /**
   * The surface's context menu, shown by the page at a window point once the right-clicked control is selected.
   * <c>first</c> holds the items of the input adorner under the pointer, which go above the menu's own.
   * <c>byKeyboard</c>: the menu was asked for by the keyboard; its focus then starts on the menu's own first item, not
   * on the adorners' (they are every adorner's that stands for the selection, not one the user pointed at).
   */
  onContextMenu: ((x: number, y: number, componentId: string, first: readonly MenuEntry[], byKeyboard: boolean) => void) | null = null;

  /**
   * A right click selects the control under the pointer (unless it is selected already), then shows the menu. Over an
   * input adorner with a menu, the component that adorner stands for is the one selected, and its menu's items come
   * first.
   */
  private readonly onContextMenuEvent = (event: MouseEvent): void => {
    event.preventDefault();
    const start = this.point(event);
    const [x, y] = [event.clientX, event.clientY];
    const at = this.screen(event);
    const adorner = this.tabOrder ? null : adornerAt(this.adorners, at.x, at.y, this.view, (a) => a.hasMenu);
    this.presses = this.presses.then(async () => {
      try {
        const id = adorner ? adorner.componentId : ((await this.client.request("selection/hitTest", { documentId: this.documentId, position: start })).componentId ?? this.root);
        if (!this.selection.ids.includes(id)) {
          await this.select({ ids: [id], primary: id });
        }

        // The selection may have brought the adorner with the menu of what was clicked (one offered while its
        // component is selected).
        const under = adorner ?? (this.tabOrder ? null : adornerAt(this.adorners, at.x, at.y, this.view, (a) => a.hasMenu && a.componentId === id));
        this.onContextMenu?.(x, y, id, under ? await this.adornerEntries([under]) : [], false);
      } catch {
        // The menu is not shown.
      }
    });
  };

  /**
   * The menus of adorners as entries of the page's menu, one after the other with a separator between. An adorner
   * that went stale meanwhile has no items: the surface's menu is then shown without them.
   */
  private async adornerEntries(adorners: readonly InputAdornerInfo[]): Promise<MenuEntry[]> {
    const entries: MenuEntry[] = [];
    for (const adorner of adorners) {
      const menu = await this.client.request("adorner/menu", { documentId: this.documentId, adornerId: adorner.id }).catch(() => null);
      if (menu && menu.items.length > 0) {
        entries.push(...(entries.length > 0 ? ["separator" as const] : []), ...adornerMenu(menu.items, (itemId) => this.adornerRequest("adorner/menuInvoke", { documentId: this.documentId, adornerId: adorner.id, itemId })));
      }
    }

    return entries;
  }

  /**
   * The context menu asked for by the keyboard (Shift+F10, the menu key): the primary selection's, at its corner, with
   * the menus of every input adorner that stands for it first.
   */
  private keyboardMenu(): void {
    const id = this.selection.primary ?? this.root;
    const border = this.glyphs.find((g) => g.kind === "selectionBorder" && g.componentId === id);
    const corner = border ? glyphBox(border, this.view) : { x: 0, y: 0 };
    const box = this.overlay.getBoundingClientRect();
    const x = box.left + Math.min(Math.max(0, corner.x), box.width) + 8;
    const y = box.top + Math.min(Math.max(0, corner.y), box.height) + 8;
    const withMenus = this.tabOrder ? [] : this.adorners.filter((a) => a.hasMenu && a.componentId === id);
    this.presses = this.presses.then(async () => this.onContextMenu?.(x, y, id, await this.adornerEntries(withMenus), true)).catch(() => undefined);
  }

  /** The menu of an adorner that opens it by a click (adorners.ts, opensMenu), shown by the page at a window point: its items only. */
  onAdornerMenu: ((x: number, y: number, entries: readonly MenuEntry[]) => void) | null = null;

  /** Shows the menu of an adorner under it, as a drop-down button shows its list. */
  private showAdornerMenu(adorner: InputAdornerInfo): void {
    const overlay = this.overlay.getBoundingClientRect();
    const box = adornerBox(adorner, this.view);
    this.presses = this.presses
      .then(async () => {
        const entries = await this.adornerEntries([adorner]);
        if (entries.length > 0) {
          this.onAdornerMenu?.(overlay.left + box.x, overlay.top + box.y + box.height, entries);
        }
      })
      .catch(() => undefined);
  }

  /** Something an adorner's request or a drop was refused for, shown by the page. */
  onError: ((message: string) => void) | null = null;

  /**
   * A double click is the control's default action, unless the clicks were on an input adorner (they were its own),
   * or lie over a text adorner that a click always opens: there a double click is for the text (its entry). Over a
   * text adorner that opens by a click on the selected component (a caption over the component itself), a double
   * click is the default action all the same: its second click is not a click on the selected component,
   * and the entry that click may have opened closes without a request. That is asked once the two presses are done
   * with (the first one's selection brings the adorners), so it does not depend on how fast the clicks came.
   */
  private readonly onDoubleClick = (event: MouseEvent): void => {
    const at = this.screen(event);
    const pressedAdorner = this.pressedAdorner;
    this.presses = this.presses
      .then(() => {
        const text = this.tabOrder ? null : adornerAt(this.adorners, at.x, at.y, this.view, (a) => a.kind === "text" && (a.text?.activation.length ?? 0) > 0);
        if (text && doubleClickIsDefaultAction(text)) {
          if (this.entry.adornerId === text.id) {
            this.entry.cancel();
          }

          this.onDefaultAction?.();
        } else if (text) {
          if (!this.entry.isOpen && this.gesture.kind === "none" && opensByPress(text, this.selection.ids, false)) {
            this.entry.open(text, this.view);
          }
        } else if (!pressedAdorner) {
          this.onDefaultAction?.();
        }
      })
      .catch(() => undefined);
  };

  /** When a click last opened an entry, and whose: the second click of a double click then lands on the entry itself. */
  private entryClicked: { adornerId: string; at: number } | null = null;

  /**
   * A double click whose second click fell on the entry the first one opened (the component was selected already):
   * over a caption it is the default action (onDoubleClick), so the entry closes without a request. Later double
   * clicks in the entry are the input's own (they select a word).
   */
  private readonly onEntryDoubleClick = (event: MouseEvent): void => {
    const target = event.target as Element | null;
    const clicked = this.entryClicked;
    const adorner = clicked ? this.adorners.find((a) => a.id === clicked.adornerId) : undefined;
    if (!target?.classList?.contains("text-entry") || !clicked || !adorner || this.entry.adornerId !== clicked.adornerId || performance.now() - clicked.at > doubleClickMs || !doubleClickIsDefaultAction(adorner)) {
      return;
    }

    event.preventDefault();
    this.entryClicked = null;
    this.entry.cancel();
    this.armEntry();
    this.onDefaultAction?.();
  };

  /** The pointer is gone without going up (the browser took it, or the capture ended): a press on an adorner ends without a request. */
  private readonly onPointerLost = (): void => {
    if (this.gesture.kind === "adorner") {
      this.endAdornerPress();
      this.repaint();
    } else if (this.gesture.kind === "guide") {
      this.endGuideDrag(this.gesture);
    }
  };

  /** The painted adorners to hide in the glyph layer while their components are dragged (design units), or null to show all again. */
  onLayerHidden: ((boxes: readonly Box[] | null) => void) | null = null;

  /** Sends the request that ends an adorner's gesture. The server answers with new glyphs and adorners. */
  private adornerRequest(method: "adorner/drag", params: AdornerDragParams): void;
  private adornerRequest(method: "adorner/click", params: AdornerRef): void;
  private adornerRequest(method: "adorner/menuInvoke", params: AdornerMenuInvokeParams): void;
  private adornerRequest(method: "adorner/drag" | "adorner/click" | "adorner/menuInvoke", params: AdornerDragParams | AdornerRef | AdornerMenuInvokeParams): void {
    void this.client
      .request(method, params as never)
      .catch((e: unknown) => this.onError?.(e instanceof Error ? e.message : String(e)))
      .finally(() => {
        // For tests and tools: how many adorner requests were answered.
        this.overlay.dataset["adornerRequests"] = String(Number(this.overlay.dataset["adornerRequests"] ?? "0") + 1);
        this.repaint();
      });
  }

  /**
   * A text entry ended with something to send. The server answers after the glyphs and adorners of the change, and
   * may name the text adorner whose entry opens next. Until the answer to an entry that a key ended is here (and the
   * entry it names is open), the keys typed are not the design's: the selection they would act on is about to
   * change. They are kept, and typed into the next entry (awaitingKeys, openNext).
   */
  private sendText(result: EntryResult): void {
    const generation = this.entryGeneration;
    const keyed = result.key !== "none";
    this.nextEntry = null;
    if (keyed) {
      this.awaitingText++;
    } else {
      this.queuedKeys = [];
    }

    void this.client
      .request("adorner/text", { documentId: this.documentId, ...result })
      .then((answer: AdornerTextResult | null) => {
        this.awaitingText -= keyed ? 1 : 0;
        // Only the entry a key ended goes on to another, and only when the user began nothing else meanwhile.
        const next = keyed && generation === this.entryGeneration ? (answer?.editNext ?? null) : null;
        if (next === null) {
          this.queuedKeys = keyed && this.awaitingText > 0 ? this.queuedKeys : [];
        } else {
          this.nextEntry = next;
          this.nextEntryUntil = performance.now() + nextEntryWaitMs;
          setTimeout(() => this.followEntry(), nextEntryWaitMs + 20);
        }

        this.followEntry();
      })
      .catch((e: unknown) => {
        this.awaitingText -= keyed ? 1 : 0;
        this.queuedKeys = [];
        this.onError?.(e instanceof Error ? e.message : String(e));
      })
      .finally(() => {
        this.overlay.dataset["adornerRequests"] = String(Number(this.overlay.dataset["adornerRequests"] ?? "0") + 1);
        this.armEntry();
        this.repaint();
      });
  }

  /** Whether keys typed now wait for the entry that follows the one just ended (sendText). */
  private get awaitingKeys(): boolean {
    return this.awaitingText > 0 || this.nextEntry !== null;
  }

  /**
   * Keeps the entry with the adorners as they are now: the open one stays over its adorner (the view or the design
   * changed) and ends without a request when its adorner is gone; the entry the server asked for opens once its
   * adorner is here, unless the user began something else meanwhile (a press, another entry) or it did not come.
   */
  private followEntry(): void {
    const open = this.entry.adornerId;
    if (open !== null) {
      const now = this.adorners.find((a) => a.id === open && a.kind === "text");
      if (now) {
        this.entry.place(now, this.view);
      } else {
        this.entry.cancel();
      }
    }

    if (this.nextEntry !== null) {
      const next = this.adorners.find((a) => a.id === this.nextEntry && a.kind === "text");
      if (this.entry.isOpen || this.gesture.kind !== "none" || performance.now() > this.nextEntryUntil) {
        this.nextEntry = null;
        this.queuedKeys = [];
      } else if (next) {
        this.nextEntry = null;
        this.openNext(next);
      }
    }

    this.armEntry();
  }

  /**
   * Opens the entry the server named, with what was typed ahead: the characters are its text; a key that ends an
   * entry ends this one at once (its answer is awaited in turn, with the keys after it), Escape cancels it.
   */
  private openNext(adorner: InputAdornerInfo): void {
    const keys = this.queuedKeys;
    this.queuedKeys = [];
    let text = "";
    let i = 0;
    for (; i < keys.length && typeof keys[i] === "string"; i++) {
      text += keys[i] as string;
    }

    this.entry.open(adorner, this.view, text.length > 0 ? text : undefined);
    const end = keys[i];
    if (end !== undefined && typeof end !== "string") {
      if (end.kind === "cancel") {
        this.entry.cancel();
      } else {
        this.queuedKeys = keys.slice(i + 1);
        this.entry.commit(end.key);
      }
    }
  }

  /**
   * Whether the keyboard is the design's: nothing has the focus but the page itself (the surface's canvases take
   * none), or the input that waits for typing there. A panel, a toolbar button, a popup over the surface or anything
   * else that can have the focus keeps its keys.
   */
  private surfaceHasFocus(): boolean {
    const active = this.overlay.ownerDocument.activeElement;
    // The surface itself can have the focus (Tab reaches it, a screen reader names it).
    return active === null || active === this.overlay.ownerDocument.body || active === this.overlay || active.classList.contains("text-entry-armed");
  }

  /**
   * Where a character typed opens an entry (a text adorner that opens by typing stands for the one selected
   * component, and the keyboard is the design's), an input waits for it unseen, so that the character is the
   * browser's text input (an input method, a dead key); anywhere else none does.
   */
  private armEntry(): void {
    const typing = this.tabOrder || this.gesture.kind !== "none" || this.entry.isOpen || this.awaitingKeys || this.tool !== null ? null : typingAdorner(this.adorners, this.selection.ids);
    if (typing && (this.entry.isArmed || this.surfaceHasFocus())) {
      this.entry.arm(typing, this.view);
    } else {
      this.entry.disarm();
    }
  }

  /** Ends an open text entry as losing the focus does (the host is about to save, or to change the design). */
  commitEntry(): void {
    this.entry.commit("none");
  }

  /**
   * A command the host sent (a key or a menu item the IDE took before the page saw it): true when an open text
   * entry took it, so it must not reach the design (Delete deletes a character, not the selected control).
   */
  hostCommand(commandId: string): boolean {
    if (this.entry.command(commandId)) {
      return true;
    }

    // The host's Enter (Visual Studio sends the key as this command) does what the key does in the page
    //: on the one selected component whose text is typed in place it opens that entry; otherwise the default
    // action runs, through the bridge.
    return commandId === "edit.defaultAction" && this.openTypedEntry();
  }

  /**
   * Enter and F2 on the one selected component whose text is typed in place (a text adorner that opens by typing
   * stands for it): its entry opens, with its text selected. Whether one opened.
   */
  private openTypedEntry(): boolean {
    if (this.gesture.kind !== "none" || this.tabOrder || this.entry.isOpen) {
      return false;
    }

    const edited = typingAdorner(this.adorners, this.selection.ids);
    if (!edited) {
      return false;
    }

    this.nextEntry = null;
    this.entryGeneration++;
    this.entry.open(edited, this.view);
    return true;
  }

  /** Ends a press on an adorner without a request (Escape, or the adorner is gone). */
  private endAdornerPress(): void {
    delete this.overlay.dataset["adornerDrag"];
    this.gesture = { kind: "none" };
  }

  /** The default action (Enter, or a host's command): the primary selection's default event handler. */
  onDefaultAction: (() => void) | null = null;

  /** Ctrl+S in an IDE: the host saves its documents. Null in a browser: the server writes the files. */
  onSaveRequest: (() => void) | null = null;

  /** Whether the tab order is shown (View > Tab Order): clicks number the controls. */
  private tabOrder = false;

  /** A click while the tab order is shown: the control under it (its badge, or the server's hit-test) gets the next index. */
  private tabOrderClick(start: Point): void {
    const badge = this.glyphs.find((g) => g.kind === "tabOrder" && start.x >= g.rect.x && start.x < g.rect.x + g.rect.width && start.y >= g.rect.y && start.y < g.rect.y + g.rect.height);
    const id = this.documentId;
    const target = badge
      ? Promise.resolve<string | null>(badge.componentId)
      : this.client.request("selection/hitTest", { documentId: id, position: start }).then((r) => r.componentId ?? null);
    void target.then((componentId) => {
      if (componentId && componentId !== this.root) {
        return this.client.request("tabOrder/set", { documentId: id, componentId });
      }

      return null;
    });
  }

  /** The pointer in design units: the overlay's CSS pixels, plus the scroll, divided by the zoom. */
  private point(event: { clientX: number; clientY: number }): Point {
    const box = this.overlay.getBoundingClientRect();
    return { x: (event.clientX - box.left + this.view.scrollX) / this.view.zoom, y: (event.clientY - box.top + this.view.scrollY) / this.view.zoom };
  }

  /** The pointer in the overlay's CSS pixels (glyphs are hit there: handles keep their size on screen). */
  private screen(event: MouseEvent): Point {
    const box = this.overlay.getBoundingClientRect();
    return { x: event.clientX - box.left, y: event.clientY - box.top };
  }

  /** A component's bounds at the start of a drag: its selection border. */
  private borderOf(id: string): Box | undefined {
    const border = this.glyphs.find((g) => g.kind === "selectionBorder" && g.componentId === id);
    return border ? { ...border.rect } : undefined;
  }

  private drag(start: Point, current: Point, ids: string[], handle: string | null): Drag | null {
    const starts = new Map<string, Box>();
    for (const id of ids) {
      const box = this.borderOf(id);
      if (box) {
        starts.set(id, box);
      }
    }

    return starts.size === 0
      ? null
      : { kind: "drag", start, current, ids: [...starts.keys()], handle, starts, package: null, ready: null, free: false, layerHidden: false, copy: false, cursor: this.overlay.style.cursor, toggleOnClick: null, threshold: dragStartDistance };
  }

  /** Arms (or with null, disarms) placing a toolbox item. */
  setTool(itemId: string | null): void {
    if (this.locked) {
      itemId = null;
    }

    this.tool = itemId;
    this.overlay.style.cursor = itemId === null ? "default" : "crosshair";
    this.overlay.dataset["tool"] = itemId ?? "";
  }

  private readonly onPointerDown = (event: PointerEvent): void => {
    // A press on the surface ends an open text entry as losing the focus does, before anything the press sends;
    // an entry the server asked for is no longer waited for.
    this.entry.commit("none");
    this.nextEntry = null;
    this.queuedKeys = [];
    this.entryGeneration++;
    if (event.button !== 0 || this.gesture.kind !== "none") {
      return;
    }

    // A gesture starts: the lines flashed after a keyboard move are not part of it.
    if (this.flashLines.length > 0) {
      this.endFlash();
      this.repaint();
    }

    this.overlay.setPointerCapture?.(event.pointerId);
    this.pressedAdorner = false;
    // A press ends the wait for the smart tag of a component just added, also of an add still on its way.
    this.pendingActions = null;
    this.adds++;
    const start = this.point(event);
    if (this.tool !== null) {
      this.gesture = { kind: "place", item: this.tool, start, current: start };
      return;
    }

    if (this.tabOrder) {
      this.tabOrderClick(start);
      return;
    }

    const at = this.screen(event);
    const glyph = glyphAt(this.glyphs, at.x, at.y, this.view);
    if (glyph?.kind === "grabHandle" && glyph.handle) {
      this.gesture = this.drag(start, start, [glyph.componentId], glyph.handle) ?? { kind: "none" };
      return;
    }

    if (glyph?.kind === "smartTag") {
      void this.smartTags?.open(glyph.componentId, glyphBox(glyph, this.view));
      return;
    }

    this.smartTags?.close();
    if (glyph?.kind === "containerMove") {
      this.gesture = this.drag(start, start, [glyph.componentId, ...this.selection.ids.filter((id) => id !== glyph.componentId && id !== this.root)], null) ?? { kind: "none" };
      return;
    }

    const toggle = event.ctrlKey || event.metaKey || event.shiftKey;
    const modifiers: DragModifiers = { ctrlKey: event.ctrlKey, metaKey: event.metaKey, shiftKey: event.shiftKey };
    // An input adorner, after the glyphs and before the surface. A text adorner takes the press when a click opens
    // its entry now (always, or because its component is the selection); otherwise the press is the surface's.
    const adorner = adornerAt(this.adorners, at.x, at.y, this.view, (a) => a.kind !== "text" || opensByPress(a, this.selection.ids, toggle));
    if (adorner) {
      regionTooltip(this.overlay, null, 0, 0);
      this.pressedAdorner = true;
      this.gesture = { kind: "adorner", press: new AdornerPress(adorner, start), toggle, modifiers };
      return;
    }

    const line = this.guideUnder(start, event);
    if (line) {
      regionTooltip(this.overlay, null, 0, 0);
      this.gesture = { kind: "guide", line, start, to: null, modifiers };
      return;
    }

    this.surfacePress(start, toggle, false, modifiers);
  };

  /**
   * A press on the surface: the server says what is under it, the selection follows, and a press on a selected
   * control becomes a drag. <c>released</c>: the pointer is up already (a click that an adorner left to the surface).
   */
  private surfacePress(start: Point, toggle: boolean, released: boolean, modifiers: DragModifiers): void {
    const pressing: Extract<Gesture, { kind: "pressing" }> = { kind: "pressing", start, current: start, released };
    if (!released) {
      this.gesture = pressing;
    }

    // A gesture only follows its press while that press is still the current one (a later click replaces it).
    const follow = (next: Gesture) => {
      if (this.gesture === pressing) {
        this.gesture = next;
      }
    };

    this.presses = this.presses.then(async () => {
      try {
        const hit = await this.client.request("selection/hitTest", { documentId: this.documentId, position: start });
        const id = hit.componentId ?? null;
        if (id === this.root) {
          // The root's empty area: a rubber band (a click selects the root).
          if (!toggle) {
            await this.select({ ids: [this.root], primary: this.root });
          }

          follow(pressing.released ? { kind: "none" } : { kind: "band", start, current: pressing.current, toggle, active: false });
          this.scheduleFrame();
          return;
        }

        // The empty client area of a container: a click selects it, a drag draws a band among its children,
        // as Visual Studio's; the container moves by its edge or its move glyph.
        if (id !== null && hit.bandsInside && !toggle) {
          if (!this.selection.ids.includes(id) || this.selection.primary !== id) {
            await this.select(selectionAfterClick(this.selection, id, false, this.root));
          }

          follow(pressing.released ? { kind: "none" } : { kind: "band", start, current: pressing.current, toggle: false, active: false, container: id });
          this.scheduleFrame();
          return;
        }

        // A Ctrl press on a selected control waits for the release: a drag copies the selection, a click toggles.
        const press = id === null || pressing.released ? null : pressOnControl(this.selection, id, modifiers, this.root);
        const next = press?.selection ?? selectionAfterClick(this.selection, id, toggle, this.root);
        if (next !== this.selection) {
          await this.select(next);
        }

        // A press on a selected control drags the selection; the pressed control is the one that snaps.
        const drag = press?.mayDrag && id !== null && !pressing.released && this.selection.ids.includes(id) ? this.drag(start, pressing.current, [id, ...this.selection.ids.filter((s) => s !== id && s !== this.root)], null) : null;
        if (drag && (modifiers.ctrlKey || modifiers.metaKey)) {
          drag.threshold = copyDragStartDistance;
        }

        if (press?.toggleOnClick && id !== null) {
          if (drag !== null && this.gesture === pressing && !pressing.released) {
            drag.toggleOnClick = id;
          } else {
            // No drag can follow (released meanwhile, or nothing to drag): the click toggles now.
            await this.select(selectionAfterClick(this.selection, id, true, this.root));
          }
        }

        follow(drag ?? { kind: "none" });
        if (drag && this.gesture === drag) {
          this.maybeBegin(drag);
        }
      } catch {
        follow({ kind: "none" });
      }
    });
  }

  private select(next: Selection): Promise<unknown> {
    return this.client.request(
      "selection/set",
      next.primary === null ? { documentId: this.documentId, componentIds: next.ids } : { documentId: this.documentId, componentIds: next.ids, primaryId: next.primary },
    );
  }

  /** Starts the drag session once the pointer moved far enough. */
  private maybeBegin(g: Drag): void {
    if (g.package !== null || Math.hypot(g.current.x - g.start.x, g.current.y - g.start.y) * this.view.zoom < g.threshold) {
      return;
    }

    this.frameWork = [];
    this.frameLatency = [];
    this.pendingInput = 0;
    if (g.handle === null) {
      g.image = this.frameCopy();
    }

    g.package = this.client.request(
      "drag/begin",
      g.handle === null
        ? { documentId: this.documentId, kind: "move", componentIds: g.ids, pointer: g.start }
        : { documentId: this.documentId, kind: "resize", componentIds: g.ids, pointer: g.start, handle: g.handle },
    );
    g.package.then(
      (pkg) => {
        g.ready = pkg;
        this.scheduleFrame();
      },
      () => {
        // Refused (a locked control, one that cannot be moved): the drag is over. Its copy cursor goes, and a Ctrl
        // press that waited for the release toggles the selection, as a Ctrl+click.
        if (this.gesture === g) {
          this.gesture = { kind: "none" };
          this.endCopyCursor(g);
          if (g.toggleOnClick !== null) {
            void this.select(selectionAfterClick(this.selection, g.toggleOnClick, true, this.root));
          }
        }
      },
    );
  }

  /**
   * A copy of the frame canvas as it is now (the frame itself, where it cannot be copied): what a move's pictures are
   * taken from once the server no longer paints the moved controls in their places.
   */
  private frameCopy(): CanvasImageSource | null {
    const source = this.frameSource;
    if (typeof HTMLCanvasElement === "undefined" || !(source instanceof HTMLCanvasElement) || source.width === 0 || source.height === 0) {
      return source;
    }

    const copy = document.createElement("canvas");
    copy.width = source.width;
    copy.height = source.height;
    const ctx = copy.getContext("2d");
    if (!ctx) {
      return source;
    }

    ctx.drawImage(source, 0, 0);
    return copy;
  }

  /** A drag is over: the overlay has the cursor it had before, and no longer says that the drop would copy. */
  private endCopyCursor(g: Drag): void {
    g.copy = false;
    this.overlay.style.cursor = g.cursor;
    delete this.overlay.dataset["dragCopy"];
  }

  private readonly onPointerMove = (event: PointerEvent): void => {
    const p = this.point(event);
    const g = this.gesture;
    switch (g.kind) {
      case "none":
        {
          const at = this.screen(event);
          const glyph = glyphAt(this.glyphs, at.x, at.y, this.view);
          // A text adorner a press would not open (its component is not the selection) is not shown as one.
          const adorner = glyph || this.tool !== null || this.tabOrder ? null : adornerAt(this.adorners, at.x, at.y, this.view, (a) => a.kind !== "text" || opensByPress(a, this.selection.ids, false));
          const line = this.tabOrder ? null : this.guideUnder(p, event);
          this.overlay.style.cursor = this.tool !== null ? "crosshair" : (glyph?.cursor ?? (adorner ? adornerCursor(adorner.cursor) : line ? (line.orientation === "vertical" ? "col-resize" : "row-resize") : "default"));
          // An inheritance glyph's tooltip, as Visual Studio's ("Inherited control").
          const inherited = adorner ? null : inheritedGlyphAt(this.glyphs, at.x, at.y, this.view);
          regionTooltip(this.overlay, adorner?.toolTip ?? inherited?.label ?? null, event.clientX, event.clientY);
        }
        return;
      case "adorner":
        g.press.move(p, this.view.zoom);
        if (g.press.leftToSurface) {
          // A caption over something that is also dragged: the press is the drag adorner's, from where it began.
          const drag = dragUnder(this.adorners, g.press, this.view);
          if (drag) {
            g.press = new AdornerPress(drag, g.press.start);
            g.press.move(p, this.view.zoom);
            break;
          }

          // An invisible click region does not keep a press that moves: it is the surface's, from where it began.
          this.surfacePress(g.press.start, g.toggle, false, g.modifiers);
          if (this.gesture.kind === "pressing") {
            this.gesture.current = p;
          }

          return;
        }

        break;
      case "guide": {
        // The line keeps its distance from the pointer, on whole units.
        const along = g.line.orientation === "vertical" ? p.x - g.start.x : p.y - g.start.y;
        if (g.to !== null || Math.abs(along) * this.view.zoom >= dragStartDistance) {
          g.to = g.line.offset + Math.round(along);
          this.onGuideDrag?.(g.line, g.to);
        }

        return;
      }

      case "pressing":
        g.current = p;
        return;
      case "band":
        g.current = p;
        g.active ||= Math.hypot(p.x - g.start.x, p.y - g.start.y) * this.view.zoom >= dragStartDistance;
        break;
      case "place":
        g.current = p;
        break;
      case "drag":
        g.current = p;
        g.free = event.altKey;
        this.maybeBegin(g);
        this.showCopy(g, event);
        if (g.ready && this.pendingInput === 0) {
          this.pendingInput = event.timeStamp;
        }

        break;
    }

    this.scheduleFrame();
  };

  private readonly onPointerUp = (event: PointerEvent): void => {
    const g = this.gesture;
    this.overlay.releasePointerCapture?.(event.pointerId);
    if (g.kind === "pressing") {
      // Released before the hit-test answered: a click. The next press can start at once.
      g.released = true;
      this.gesture = { kind: "none" };
      return;
    }

    this.gesture = { kind: "none" };
    if (g.kind === "place") {
      this.place(g.item, g.start, this.point(event));
      return;
    }

    if (g.kind === "guide") {
      if (g.to === null) {
        this.surfacePress(g.start, false, true, g.modifiers);
      } else if (g.to === g.line.offset) {
        this.onGuideDrag?.(g.line, null);
      } else {
        this.onGuideDrop?.(g.line, g.to);
      }

      return;
    }

    if (g.kind === "adorner") {
      delete this.overlay.dataset["adornerDrag"];
      const outcome = g.press.release(this.point(event), this.view);
      if (outcome.kind === "drag") {
        this.adornerRequest("adorner/drag", { documentId: this.documentId, adornerId: outcome.adornerId, delta: outcome.delta });
      } else if (outcome.kind === "click" && opensMenu(g.press.adorner)) {
        this.showAdornerMenu(g.press.adorner);
      } else if (outcome.kind === "click") {
        this.adornerRequest("adorner/click", { documentId: this.documentId, adornerId: outcome.adornerId });
      } else if (outcome.kind === "text") {
        this.entryClicked = { adornerId: g.press.adorner.id, at: performance.now() };
        this.entry.open(g.press.adorner, this.view);
      } else if (outcome.kind === "surface") {
        this.surfacePress(g.press.start, g.toggle, true, g.modifiers);
      }

      this.armEntry();
      this.repaint();
      return;
    }

    if (g.kind === "band") {
      if (g.active) {
        void this.client.request("selection/selectRect", { documentId: this.documentId, rect: boxBetween(g.start, this.point(event)), toggle: g.toggle, ...(g.container ? { containerId: g.container } : {}) });
      }

      this.repaint();
      return;
    }

    if (g.kind === "drag") {
      this.endCopyCursor(g);
    }

    if (g.kind !== "drag" || g.package === null) {
      if (g.kind === "drag" && g.toggleOnClick !== null) {
        // A Ctrl+click on a selected control (no drag began): it leaves the selection.
        void this.select(selectionAfterClick(this.selection, g.toggleOnClick, true, this.root));
      }

      return;
    }

    g.current = this.point(event);
    g.free = event.altKey;
    const release: DragModifiers = { ctrlKey: event.ctrlKey, metaKey: event.metaKey, shiftKey: event.shiftKey };
    // What the release does decides what it snaps to (the originals of a copy stay: their edges are lines too).
    g.copy = g.handle === null && copyModifier(release);
    void g.package
      .then((pkg) => {
        const { boxes, target } = this.dragResult(g, pkg);
        const bounds = [...boxes].map(([componentId, box]) => ({ componentId, bounds: box }));
        // For the 60 fps check: frames drawn, the 95th percentile of their work, the median time between them.
        this.overlay.dataset["dragFrames"] = String(this.frameWork.length);
        this.overlay.dataset["dragFrameP95"] = percentile(this.frameWork, 95).toFixed(2);
        this.overlay.dataset["dragLatencyP95"] = percentile(this.frameLatency, 95).toFixed(2);
        this.overlay.dataset["drags"] = String(Number(this.overlay.dataset["drags"] ?? "0") + 1);
        // Ctrl (Cmd) down at the release of a move: the server leaves the dragged components and adds copies there.
        // Dropped in a slot of its target (where the mark was), the commit names it: the server places it there.
        const slot = g.handle === null ? dropSlotAt(pkg.dropTargets, target, g.current) : null;
        if (g.handle === null && slot === null && offersSlots(pkg.dropTargets, target)) {
          // The target showed where a drop may go, and the pointer is at none of those places (no mark was shown):
          // nothing is dropped, rather than somewhere the user was not shown.
          this.overlay.dataset["dragRefused"] = String(Number(this.overlay.dataset["dragRefused"] ?? "0") + 1);
          this.onError?.("Nothing can be dropped there: the place is taken.");
          return this.client.request("drag/cancel", { sessionId: pkg.sessionId });
        }

        const commit = withSlot(dragCommitParams(pkg.sessionId, bounds, target, g.handle === null, release), slot);
        this.overlay.dataset["dragCopies"] = String(Number(this.overlay.dataset["dragCopies"] ?? "0") + (commit.copy ? 1 : 0));
        // A drop the server refuses (a taken cell, a container that takes no children) is said, not lost in silence.
        return this.client.request("drag/commit", commit).catch((e: unknown) => this.onError?.(e instanceof Error ? e.message : String(e)));
      })
      .catch(() => undefined)
      .finally(() => {
        this.showLayer(g);
        this.repaint();
      });
  };

  /**
   * A move with Ctrl (Cmd) held will copy: the overlay shows the copy cursor while it is down (and says so in
   * <c>data-drag-copy</c>, for tests), the cursor it had before otherwise.
   */
  private showCopy(g: Drag, modifiers: DragModifiers): void {
    const copy = g.handle === null && g.package !== null && copyModifier(modifiers);
    if (copy === g.copy) {
      return;
    }

    g.copy = copy;
    this.overlay.style.cursor = copy ? "copy" : g.cursor;
    if (copy) {
      this.overlay.dataset["dragCopy"] = "true";
    } else {
      delete this.overlay.dataset["dragCopy"];
    }
  }

  /** Ctrl (Cmd) pressed or released during a drag, without a pointer move: the copy cursor follows. */
  private readonly onModifierKey = (event: KeyboardEvent): void => {
    if (this.gesture.kind === "drag" && (event.key === "Control" || event.key === "Meta")) {
      this.showCopy(this.gesture, event);
    }
  };

  /** A drag ended (dropped, cancelled or refused): the painted adorners hidden for it are shown again, and its mark goes. */
  private showLayer(g: Drag): void {
    this.showMark(this.createMark);
    if (g.layerHidden) {
      g.layerHidden = false;
      this.onLayerHidden?.(null);
    }
  }

  /** For tests and tools: the mark of the slot a drop would land in now, as <c>data-mark</c> (written when it changed). */
  private showMark(mark: DesignRect | null): void {
    if (sameMark(mark, this.shownMark)) {
      return;
    }

    this.shownMark = mark;
    if (mark === null) {
      delete this.overlay.dataset["mark"];
    } else {
      this.overlay.dataset["mark"] = markText(mark);
    }
  }

  /**
   * A toolbox item dragged over the surface at <c>at</c> (design units), or no longer (null): the mark of the slot it
   * would be dropped in is drawn over the glyphs. The item is added where it is dropped, as before.
   */
  private overToolboxItem(item: string | null, at: Point | null): void {
    if (item === null || at === null || this.locked) {
      this.createDrag.end();
    }

    // The targets of a drag arrive after it began: the mark is then the one for where the item is by then.
    this.createAt = at;
    const mark = item === null || at === null || this.locked ? null : this.createDrag.over(item, at, () => this.overToolboxItem(draggedToolboxItem() === item ? item : null, this.createAt));
    // Over a container that places it where it is dropped: the new control's outline at its default size, snapped,
    // with the lines it meets; the drop lands where the outline is.
    const preview = item === null || at === null || this.locked || mark !== null ? null : this.createDrag.preview(at, snapThresholdPx / this.view.zoom);
    const previewText = preview === null ? "" : `${preview.box.x},${preview.box.y},${preview.box.width},${preview.box.height}`;
    if (sameMark(mark, this.createMark) && previewText === (this.overlay.dataset["createPreview"] ?? "")) {
      return;
    }

    this.createPreview = preview;
    // For tests and tools: the outline a drop would give the new control now.
    if (preview === null) {
      delete this.overlay.dataset["createPreview"];
    } else {
      this.overlay.dataset["createPreview"] = previewText;
    }

    this.createMark = mark;
    this.showMark(mark);
    this.repaint();
  }

  /** A toolbox item dragged with the pointer (no HTML drag and drop): over the surface it shows its mark. */
  private readonly onToolboxMove = (event: Event): void => {
    const { itemId, clientX, clientY, over } = (event as CustomEvent<{ itemId: string; clientX: number; clientY: number; over: Element | null }>).detail;
    this.overToolboxItem(over === this.overlay ? itemId : null, over === this.overlay ? this.point({ clientX, clientY }) : null);
  };

  /** A drag of a toolbox item ended, wherever: its mark goes. */
  private readonly onToolboxEnd = (): void => this.overToolboxItem(null, null);

  /**
   * Adds a toolbox item: a click places it at its default size, a dragged rectangle gives its bounds; it goes into the
   * container under the start point (the server finds the nearest one).
   */
  /** How many items were added by a double click (each one 8 pixels further, as Visual Studio cascades them). */
  private added = 0;

  /** Adds a toolbox item to the form at once (a double click in the toolbox): near the form's top-left corner. */
  addDefault(item: string): void {
    if (this.locked) {
      return;
    }

    const step = (this.added++ % 10) * 8;
    const at = { x: 24 + step, y: 56 + step };
    // A selected container takes the item, at its top left, as Visual Studio's double click does; a selection
    // that is not a container (the server refuses it) leaves it to the form.
    const primary = this.selection.primary;
    const border = primary === null || primary === this.root ? undefined : this.glyphs.find((g) => g.kind === "selectionBorder" && g.componentId === primary);
    if (primary !== null && border) {
      const inside = { x: border.rect.x + 8 + step, y: border.rect.y + 8 + step };
      this.setTool(null);
      this.onPlaced?.();
      this.smartTags?.close();
      this.pendingActions = null;
      const add = ++this.adds;
      void this.client
        .request("component/add", { documentId: this.documentId, toolboxItemId: item, bounds: { ...inside, width: 0, height: 0 }, parentId: primary })
        .then(
          (added) => this.onAdded(added, add),
          () => this.place(item, at, at),
        )
        .finally(() => this.repaint());
      return;
    }

    this.place(item, at, at);
  }

  /** The component just added whose smart tag opens as soon as its glyph is there, or null. */
  private pendingActions: string | null = null;

  /** Counts the adds and the presses: only the answer of the last add, with no press since, opens a smart tag. */
  private adds = 0;
  /**
   * The toolbox item the browser's own drop last placed, and when. VS Code passes a drag from its Toolbox view to the
   * designer's webview on some systems (Windows), and the view also reports where that drag ended (toolDrop): the
   * report of a drop placed here a moment ago is the same drop, not a second one.
   */
  private nativeDrop: { itemId: string; time: number } | null = null;

  /** Whether the browser's drop placed this toolbox item in the last <c>within</c> milliseconds. */
  droppedNatively(itemId: string, within = 2000): boolean {
    return this.nativeDrop !== null && this.nativeDrop.itemId === itemId && performance.now() - this.nativeDrop.time <= within;
  }

  /** Opens the smart tag of the component just added, once the glyphs of its selection have arrived. */
  private showPendingActions(): void {
    const id = this.pendingActions;
    const glyph = id === null ? undefined : this.glyphs.find((g) => g.kind === "smartTag" && g.componentId === id);
    if (id === null || !glyph || !this.smartTags) {
      return;
    }

    this.pendingActions = null;
    void this.smartTags.open(id, glyphBox(glyph, this.view));
  }

  /** A toolbox item was added (the <c>add</c>-th add): its smart tag opens at once (protocol 19: showActions). */
  private onAdded(result: { componentId: string; showActions?: boolean }, add: number): void {
    this.overlay.dataset["added"] = result.componentId;
    if (add === this.adds) {
      this.pendingActions = result.showActions && this.selection.ids.includes(result.componentId) ? result.componentId : null;
      this.showPendingActions();
    }
  }

  private place(item: string, start: Point, end: Point): void {
    const box = boxBetween(start, end);
    const dragged = box.width * this.view.zoom >= dragStartDistance && box.height * this.view.zoom >= dragStartDistance;
    const bounds = dragged ? box : { x: start.x, y: start.y, width: 0, height: 0 };
    this.setTool(null);
    this.onPlaced?.();
    // A panel left open belongs to the selection before the add.
    this.smartTags?.close();
    this.pendingActions = null;
    const add = ++this.adds;
    void this.client
      .request("selection/hitTest", { documentId: this.documentId, position: start })
      .then((hit) => {
        const parent = hit.componentId ?? this.root;
        return this.client.request("component/add", { documentId: this.documentId, toolboxItemId: item, bounds, parentId: parent });
      })
      .then((added) => this.onAdded(added, add))
      .finally(() => this.repaint());
  }

  /** Where the dragged components end up for the current pointer: snapped (unless Alt is held), and the drop target. */
  private dragResult(g: Drag, pkg: DragPackage): { boxes: Map<string, Box>; target: string | null; met: SnapLine[] } {
    const primary = g.ids[0]!;
    const isOwn = (l: SnapLine) => l.componentId === primary && l.filter === undefined;
    let dx = g.current.x - g.start.x;
    let dy = g.current.y - g.start.y;
    let met: SnapLine[] = [];
    if (!g.free && pkg.grid.snapToGrid) {
      // Snap to Grid: the grid of the container under the pointer (a move) or around the component (a resize).
      const start = g.starts.get(primary)!;
      const at = g.handle === null ? g.current : { x: start.x + start.width / 2, y: start.y + start.height / 2 };
      const under = targetAt(pkg.dropTargets, at);
      const origin = under === null ? { x: 0, y: 0 } : { x: under.bounds.x, y: under.bounds.y };

      // The form's custom snap lines win over the grid in their orientation when an edge comes near one.
      const toGuides = snap(pkg.snapLines.filter(isOwn), this.guideLines, dx, dy, snapThresholdPx / this.view.zoom, movingEdges(g.handle));
      const grid = snapToGrid(start, g.handle, dx, dy, origin, pkg.grid.size);
      met = toGuides.met;
      dx = met.some((l) => l.orientation === "vertical") ? toGuides.dx : grid.dx;
      dy = met.some((l) => l.orientation === "horizontal") ? toGuides.dy : grid.dy;
    } else if (!g.free) {
      const moves = movingEdges(g.handle);
      // A copy leaves the dragged control where it is: its own edges, at their start, are lines the copy snaps to.
      const originals = g.copy ? pkg.snapLines.filter(isOwn) : [];
      ({ dx, dy, met } = snap(pkg.snapLines.filter(isOwn), [...pkg.snapLines.filter((l) => !isOwn(l)), ...originals, ...this.guideLines], dx, dy, snapThresholdPx / this.view.zoom, moves));
    }

    const boxes = new Map<string, Box>();
    for (const [id, box] of g.starts) {
      boxes.set(id, g.handle === null ? { ...box, x: box.x + dx, y: box.y + dy } : resizeBox(box, g.handle, dx, dy, pkg.constraints.minSize.width, pkg.constraints.minSize.height));
    }

    // The drop target under the pointer: the smallest that contains it, the one on top among equals (dropslots.ts).
    const target = g.handle === null ? (targetAt(pkg.dropTargets, g.current)?.componentId ?? null) : null;

    return { boxes, target, met };
  }

  /** Draws the band or the drag on the next animation frame (at most one per frame). */
  private scheduleFrame(): void {
    if (this.framePending) {
      return;
    }

    this.framePending = true;
    requestAnimationFrame(() => {
      this.framePending = false;
      const begin = performance.now();
      const ctx = this.overlay.getContext("2d");
      const g = this.gesture;
      if (!ctx) {
        return;
      }

      if ((g.kind === "band" && g.active) || g.kind === "place") {
        paintDrag(ctx, [boxBetween(g.start, g.current)], [], this.dpr, this.overlay.width, this.overlay.height, this.colors, this.view);
        this.paintGuides(ctx);
      } else if (g.kind === "adorner" && g.press.dragging) {
        // A drag adorner follows the pointer, over the glyphs and the adorners as they are.
        const delta = g.press.delta;
        this.repaint();
        paintAdornerDrag(ctx, g.press.adorner, delta, this.dpr, this.view);
        // For tests and tools: the clamped distance dragged so far (written when it changed).
        const dragged = `${delta.x},${delta.y}`;
        if (this.overlay.dataset["adornerDrag"] !== dragged) {
          this.overlay.dataset["adornerDrag"] = dragged;
        }
      } else if (g.kind === "drag" && g.ready) {
        // The glyphs and the input adorners are not drawn during a drag; the dragged components' painted adorners
        // (the glyph layer) are hidden with them until it ends.
        if (!g.layerHidden) {
          g.layerHidden = true;
          this.onLayerHidden?.(hiddenLayerBoxes(this.glyphs, g.starts));
        }

        const { boxes, met, target } = this.dragResult(g, g.ready);
        // The snaplines between the controls they align, and a move's pictures of the controls.
        const dragged = [...boxes.values()];
        const all = g.ready.snapLines;
        const lines = met.map((l) => ({ ...drawnLine(l), ...lineSpan(l, all, dragged) }));
        // The moved controls are not painted in their places during the drag: their pictures go where they are dragged,
        // and, while the drop copies them, stay where they are too (opaque, as the controls themselves).
        const source = g.image ?? this.frameSource;
        const images: DragImage[] = g.handle === null && source ? [...boxes].map(([id, to]) => ({ source, from: g.starts.get(id)!, to })) : [];
        if (g.copy && g.handle === null && source) {
          images.unshift(...[...g.starts.values()].map((from) => ({ source, from, to: from, opaque: true })));
        }

        // The design borders of borderless containers stay shown, but not those of the dragged ones (nor inside them).
        const starts = [...g.starts.values()];
        const borders = this.glyphs
          .filter((gl) => gl.kind === "designBorder" && !g.starts.has(gl.componentId) && !starts.some((b) => boxInside(gl.rect, b)))
          .map((gl) => gl.rect);
        paintDrag(ctx, dragged, lines, this.dpr, this.overlay.width, this.overlay.height, this.colors, this.view, images, borders);
        this.overlay.dataset["dragImages"] = String(images.length);
        this.paintGuides(ctx);
        // The slot the drop would land in (a position in a flow, a cell): its mark, over the outlines.
        const slot = g.handle === null ? dropSlotAt(g.ready.dropTargets, target, g.current) : null;
        if (slot !== null) {
          paintDropMark(ctx, slot.mark, this.dpr, this.view);
        }

        this.showMark(slot?.mark ?? null);
        // For tests and tools: the lines the drag meets now (a custom snap line is "guide").
        this.overlay.dataset["met"] = metText(met);
        this.onBounds?.(g.ids, unionOf([...boxes.values()]));
        const end = performance.now();
        this.frameWork.push(end - begin);
        if (this.pendingInput !== 0) {
          this.frameLatency.push(end - this.pendingInput);
          this.pendingInput = 0;
        }
      }
    });
  }

  private readonly onKeyDown = (event: KeyboardEvent): void => {
    // While a text entry is open the keyboard is its own (textentry.ts): no shortcut of the designer runs. Ctrl+S
    // still saves, after the entry ended as when it loses the focus.
    if (this.entry.isOpen) {
      if (matchesShortcut(event, "Ctrl+S")) {
        event.preventDefault();
        this.entry.commit("none");
        void this.client.request("document/save", { documentId: this.documentId }).then(() => (this.overlay.dataset["saved"] = String(Date.now())));
      }

      return;
    }

    // The answer to an entry that a key ended is on its way: what is typed now is for the entry that follows (or for
    // nothing), never for the selection as it still is.
    if (this.awaitingKeys && this.surfaceHasFocus()) {
      const queued = queuedKey(event);
      if (queued !== null) {
        this.queuedKeys.push(queued);
      }

      if (!["Shift", "Control", "Alt", "Meta"].includes(event.key)) {
        event.preventDefault();
      }

      return;
    }

    // Escape ends the tab order (as Visual Studio's toggle does).
    if (event.key === "Escape" && this.tabOrder) {
      void this.client.request("command/invoke", { documentId: this.documentId, commandId: "view.tabOrder" });
      return;
    }

    if (event.key === "Escape" && this.smartTags?.isOpen) {
      this.smartTags.close();
      return;
    }

    if (event.key === "Escape" && this.tool !== null) {
      this.setTool(null);
      this.onPlaced?.();
      return;
    }

    if (event.key === "Escape" && this.gesture.kind === "drag" && this.gesture.ready) {
      void this.client.request("drag/cancel", { sessionId: this.gesture.ready.sessionId });
      this.showLayer(this.gesture);
      this.endCopyCursor(this.gesture);
      this.gesture = { kind: "none" };
      this.repaint();
      return;
    }

    // Escape puts a dragged snap line back.
    if (event.key === "Escape" && this.gesture.kind === "guide") {
      this.endGuideDrag(this.gesture);
      return;
    }

    // Escape ends a press on an adorner without a request.
    if (event.key === "Escape" && this.gesture.kind === "adorner") {
      this.endAdornerPress();
      this.repaint();
      return;
    }

    if (matchesShortcut(event, "Ctrl+S")) {
      event.preventDefault();
      if (this.onSaveRequest) {
        // In an IDE the IDE's documents are saved: the server's save only learns of it.
        this.onSaveRequest();
        this.overlay.dataset["saved"] = String(Date.now());
        return;
      }

      void this.client.request("document/save", { documentId: this.documentId }).then(() => (this.overlay.dataset["saved"] = String(Date.now())));
      return;
    }

    // The designer's keys are not a field's, a popup's or a menu's; in a panel, its navigation keys (Tab, Enter,
    // Escape, the arrows) stay the panel's, the others (Ctrl+A, Delete, the clipboard) act on the design.
    // (The input that waits unseen for a character typed on the selection is not a field: its keys are the design's.)
    const target = event.target instanceof Element ? event.target : null;
    if (target?.closest("input:not(.text-entry-armed), textarea, select, [contenteditable], #editor-popup, #smart-tag, .select-popup, .context-menu, dialog")) {
      return;
    }

    if (target?.closest("#properties, #toolbox, #outline") && ["Tab", "Enter", "Escape", "ArrowUp", "ArrowDown", "ArrowLeft", "ArrowRight"].includes(event.key)) {
      return;
    }

    // A character typed while the one selected component has a text adorner that opens by typing: its entry opens
    // with the character (an input method's key opens it empty: the text it composes goes into the entry).
    // Only while the keyboard is the design's (the page itself or the surface has the focus: not a panel, a button
    // or anything else that can have it). Where the input that waits for typing has the focus, the character is its.
    const typed = this.gesture.kind === "none" && !this.tabOrder && !this.entry.isArmed && this.surfaceHasFocus() ? typedCharacter(event) : null;
    const typing = typed === null ? null : typingAdorner(this.adorners, this.selection.ids);
    if (typed !== null && typing) {
      if (typed !== "ime") {
        event.preventDefault();
      }

      this.nextEntry = null;
      this.entryGeneration++;
      this.entry.open(typing, this.view, typed);
      return;
    }

    // Shift+F10 or the menu key: the context menu of the primary selection.
    if (event.key === "ContextMenu" || (event.key === "F10" && event.shiftKey && !event.ctrlKey && !event.altKey && !event.metaKey)) {
      event.preventDefault();
      this.keyboardMenu();
      return;
    }

    // Enter and F2 on the one selected component whose text is typed in place open its entry. The code is a
    // double click away.
    if ((event.key === "Enter" || event.key === "F2") && !event.ctrlKey && !event.altKey && !event.shiftKey && !event.metaKey && this.openTypedEntry()) {
      event.preventDefault();
      return;
    }

    // Enter: the default action of the selected control (its default event's handler), as a double click.
    if (event.key === "Enter" && !event.ctrlKey && !event.altKey && !event.shiftKey && !event.metaKey) {
      event.preventDefault();
      this.onDefaultAction?.();
      return;
    }

    const command =
      this.commands.find((c) => c.shortcut && matchesShortcut(event, c.shortcut))?.id ?? extraShortcuts.find((s) => matchesShortcut(event, s.shortcut))?.command;
    if (command === undefined) {
      return;
    }

    // Invoked whatever the last known state: commands/changed may still be on its way after a selection change, and
    // the server decides (a command that cannot run does nothing). The states are for showing, in the toolbar.
    // Not in a read-only document: there the server refuses a disabled command, so it is not asked.
    if (this.locked && this.enabled.get(command) === false) {
      event.preventDefault();
      return;
    }

    event.preventDefault();
    // The document may have become read-only since its states were sent: that refusal is the banner's to explain.
    void this.client.request("command/invoke", { documentId: this.documentId, commandId: command }).catch(ignoreReadOnly);
  };
}

/** How long the entry a text entry's answer named is waited for when its adorner is not here yet, in milliseconds. */
const nextEntryWaitMs = 2000;

/** How long the lines a keyboard move ended on stay drawn, in milliseconds. */
export const snapFlashMs = 600;

/** A snapline as the overlay draws it. */
function drawnLine(line: SnapLine): DrawnLine {
  return { orientation: line.orientation, offset: line.offset, baseline: line.type === "baseline" };
}

/** Lines as the overlay's data attributes list them: "v100,h50", a custom snap line as "guide:h48". */
function metText(lines: readonly SnapLine[]): string {
  return lines.map((l) => (l.filter === "guide" ? "guide:" : "") + l.orientation[0] + l.offset).join(",");
}

/** The lines of the dragged control that follow the pointer: all for a move, the dragged edges for a resize. */
function movingEdges(handle: string | null): ((line: SnapLine) => boolean) | undefined {
  const edges = handle === null ? null : handleEdges(handle);
  return edges === null ? undefined : (l: SnapLine) => l.type !== "baseline" && edges.has(l.type as "left" | "right" | "top" | "bottom");
}
