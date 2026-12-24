// Property editors (Phase 6.3): a vendor's editor is a winforms-nt control the server streams as a surface of
// its own, shown in a popup; it is the only kind of surface that takes input (input/pointer, input/key). The designed
// surface's glyph layer (server-painted adorners) is routed here too. What an editor's controls open over it (the list
// of a combo box, a calendar, a menu) comes as popup surfaces of the editor ("surface/popups" with the editor's id):
// canvases of their own over the editor's (popups.ts), which take the pointer as the editor's canvas does.
// The page adds no frame of its own: a dialog editor is a form with its own caption, buttons and border, and
// the parts of that caption that move a window come as drag adorners of the editor ("glyphs/update" with the editor's
// id); a drop-down editor has a thin border and nothing else, as a drop-down of a property grid has.

import type { Frame } from "../../protocol-ts/src/frames";
import { lz4DecompressBlock } from "../../protocol-ts/src/lz4";
import { FrameCompression, FrameFlags, type DesignRect, type InputAdornerInfo, type Modifiers, type PointerEventKind } from "../../protocol-ts/src/protocol.generated";
import { inputPopups, PopupSurfaces } from "./popups";
import type { RpcClient } from "./rpc";
import type { PageVisibility } from "./visibility";
import { FramePainter, snapToDevicePixels, type Paintable } from "./surface";

/** Where a frame goes: the designed surface, its glyph layer, the open editor, or nowhere (a document not shown). */
export type FrameRoute = "surface" | "layer" | "editor" | "ignore";

export function routeFrame(frame: Pick<Frame, "flags" | "documentId">, documentId: number, editorId: number | null): FrameRoute {
  if (frame.flags & FrameFlags.dragPreview) {
    return "ignore";
  }

  if (frame.documentId === documentId) {
    return frame.flags & FrameFlags.glyphLayer ? "layer" : "surface";
  }

  return editorId !== null && frame.documentId === editorId && !(frame.flags & FrameFlags.glyphLayer) ? "editor" : "ignore";
}

/** The modifiers of a DOM event, in protocol form. */
/** Where a popup of <c>size</c> asked at <c>at</c> goes so that it stays in the window (a 4 px margin), moved left or up. */
export function fitPopup(at: { x: number; y: number }, size: { width: number; height: number }, window: { width: number; height: number }): { x: number; y: number } {
  const margin = 4;
  return {
    x: Math.max(0, Math.min(at.x, window.width - size.width - margin)),
    y: Math.max(0, Math.min(at.y, window.height - size.height - margin)),
  };
}

/** How an editor is shown: a dialog (a form with its own caption and border), or a drop-down under its row. */
export type EditorShape = "dialog" | "dropDown";

/**
 * The shape an editor is first shown with, from the kind the property grid says (a modal editor shows a dialog,
 * every other a drop-down): a guess that spares most editors a change of shape. The server has the last word
 * (serverShape): the kind is the editor's own claim, and an editor may say DropDown and show a dialog.
 */
export function editorShape(kind: "dropDown" | "modal" | "none"): EditorShape {
  return kind === "modal" ? "dialog" : "dropDown";
}

/**
 * The shape of a shown editor as the server has it: a dialog when the server said what moves it
 * ("glyphs/update" with the editor's id, sent for every form an editor shows as a dialog, with no adorners when
 * nothing moves it) before it answered the viewport; a drop-down when it said nothing.
 */
export function serverShape(toldAsDialog: boolean): EditorShape {
  return toldAsDialog ? "dialog" : "dropDown";
}

/** What assistive technology is told an editor's popup is: a dialog, or for a drop-down a group of controls. */
export function editorRole(shape: EditorShape): "dialog" | "group" {
  return shape === "dialog" ? "dialog" : "group";
}

/** The accessible name of an editor's popup and of its canvas: the property it edits ("Font editor"). */
export function editorLabel(property: string | null): string {
  return property ? `${property} editor` : "Property editor";
}

/**
 * What the page draws around an editor's canvas, in CSS pixels a side (styles.css): a line around a drop-down, and
 * nothing around a dialog, which has its own border. Neither has a header of the page's.
 */
export function editorBorder(shape: EditorShape): number {
  return shape === "dialog" ? 0 : 1;
}

/** The size of an editor's popup in the page: its surface and the page's border around it. */
export function editorOuterSize(size: { width: number; height: number }, shape: EditorShape): { width: number; height: number } {
  const border = 2 * editorBorder(shape);
  return { width: size.width + border, height: size.height + border };
}

/**
 * The place of an editor's popup that puts the corner of its canvas (inside the page's border, if any) on a whole
 * device pixel: a canvas that starts between device pixels is resampled, and the editor would be blurred (a dialog
 * of an odd width centered in the page, any place at a fractional pixel ratio).
 */
export function snappedPlace(place: { x: number; y: number }, shape: EditorShape, dpr: number): { x: number; y: number } {
  const border = editorBorder(shape);
  const { dx, dy } = snapToDevicePixels(place.x + border, place.y + border, dpr);
  return { x: place.x + dx, y: place.y + dy };
}

/**
 * The parts of an editor's surface a press moves the editor by (a dialog's own caption, without its buttons), in the
 * surface's design units: the server tells them as drag adorners that move freely ("glyphs/update" with the editor's
 * id). Other adorners are not an editor's.
 */
export function moveRegions(adorners: readonly Pick<InputAdornerInfo, "kind" | "rect" | "drag">[] | null | undefined): DesignRect[] {
  return (adorners ?? []).filter((a) => a.kind === "drag" && a.drag?.axis === "both").map((a) => a.rect);
}

/** Whether a point of the editor's surface is on a part that moves it. */
export function movesEditor(regions: readonly DesignRect[], point: { x: number; y: number }): boolean {
  return regions.some((r) => point.x >= r.x && point.y >= r.y && point.x < r.x + r.width && point.y < r.y + r.height);
}

/**
 * Where an editor dragged by its caption is: where it was when pressed, moved as the pointer has moved since, and
 * kept in the window (fitPopup).
 */
export function draggedPlace(
  start: { x: number; y: number },
  down: { clientX: number; clientY: number },
  now: { clientX: number; clientY: number },
  size: { width: number; height: number },
  window: { width: number; height: number },
  regions: readonly DesignRect[] = [],
): { x: number; y: number } {
  const asked = { x: start.x + now.clientX - down.clientX, y: start.y + now.clientY - down.clientY };
  const inside = fitPopup(asked, size, window);
  const grip = gripOf(regions);
  if (!grip) {
    return inside;
  }

  // An editor that fits the window stays in it. One that is wider or higher than the window (a dialog in a narrow
  // page) could then never show its far side, with its close button or its OK and Cancel: along that axis it goes
  // as far out as the pointer takes it, as a window does on a screen, while part of what moves it stays in the
  // window, so it can always be taken hold of again.
  const keep = Math.min(gripKeep, grip.width);
  return {
    x: size.width + 4 <= window.width ? inside.x : Math.max(keep - (grip.x + grip.width), Math.min(asked.x, window.width - grip.x - keep)),
    y: size.height + 4 <= window.height ? inside.y : Math.max(-grip.y, Math.min(asked.y, window.height - grip.y - grip.height)),
  };
}

/** How much of what moves an editor stays in the window when the editor is dragged out of it, in CSS pixels. */
export const gripKeep = 48;

/** What an editor is taken hold of by, as one rectangle: its largest part that moves it (a caption beside its icon). */
export function gripOf(regions: readonly DesignRect[]): DesignRect | null {
  return regions.reduce<DesignRect | null>((a, b) => (a && a.width * a.height >= b.width * b.height ? a : b), null);
}

/**
 * Whether an editor of <c>size</c> has the size the server gives a maximized dialog: the design area's, in whole
 * CSS pixels.
 */
export function fillsArea(size: { width: number; height: number }, area: { width: number; height: number }): boolean {
  return size.width === Math.floor(area.width) && size.height === Math.floor(area.height);
}

/** A CSS length in pixels as a number ("120.5px"); 0 when it is not one. */
export function pixels(length: string): number {
  const value = Number.parseFloat(length);
  return Number.isFinite(value) ? value : 0;
}

/**
 * The part of the page that can show an editor and what it opens over it (protocol version 22, "viewport/set"): the
 * window, in the units of the editor's surface from the corner of its canvas (an editor is shown at 100%). The server
 * places the editor's drop-downs and tooltips in it as on a screen: a list with no room below opens upwards.
 */
export function visibleAreaOf(canvas: { left: number; top: number }, window: { width: number; height: number }): { x: number; y: number; width: number; height: number } {
  // No negative zero on the wire.
  return { x: -canvas.left + 0, y: -canvas.top + 0, width: window.width, height: window.height };
}

export function modifiersOf(e: { shiftKey: boolean; ctrlKey: boolean; altKey: boolean; metaKey: boolean }): Modifiers {
  return { shift: e.shiftKey, ctrl: e.ctrlKey, alt: e.altKey, meta: e.metaKey };
}

/**
 * Whether a key closes the editor without asking the server: Escape, unless a popup of the editor is open (the list of
 * a combo box): that Escape is the server's, which closes the list and leaves the editor open.
 */
export function escapeCancels(key: string, popupsOpen: boolean): boolean {
  return key === "Escape" && !popupsOpen;
}

/**
 * Whether an open editor ends, without a value, when the user turns to something else: a drop-down
 * does, as the drop-down of a property grid: a press on anything that is not the editor, Escape wherever the keyboard
 * is in the page, the window losing the focus (another pane of the IDE, another application), and a selection that
 * is no longer the component it edits. A dialog stays until it is closed: only the lists of its controls close.
 */
export function closesWhenLeft(shape: EditorShape): boolean {
  return shape === "dropDown";
}

/**
 * Whether an editor asked for is the one <c>editor</c> names (the one open, or the one a press just closed): the same
 * property of the same component. Asking for the open drop-down again closes it: its button is a toggle.
 */
export function sameEditor(editor: { component: string | null; property: string | null } | null, component: string, property: string): boolean {
  return editor !== null && editor.component === component && editor.property === property;
}

/**
 * Whether the window's lost focus ends the drop-down that was open when it was lost, looked at a task later: the
 * same editor is still open, and the page has not the focus. A blur that is not one (the page tells its own
 * listeners of one to close its menus; the focus on its way between two frames of the page) ends nothing.
 */
export function blurEnds(openThen: number, openNow: number | null, pageHasFocus: boolean): boolean {
  return openNow === openThen && !pageHasFocus;
}

/** How long an editor the page closed is waited for to have ended at the server before the next is asked for, in milliseconds. */
export const endWait = 500;

/** Whether the selection is still what an open editor edits: its component alone. */
export function editsSelection(component: string | null, selected: readonly string[]): boolean {
  return component !== null && selected.length === 1 && selected[0] === component;
}

/**
 * A point of the page as a point of the editor's surface (design units: an editor is shown at 100%), from the corner
 * of the editor's canvas. A popup's canvas lies over or beside that canvas and uses the same corner, so a point in a
 * list that reaches below the editor is simply lower than the editor is high.
 */
export function editorPoint(e: { clientX: number; clientY: number }, canvas: { left: number; top: number }): { x: number; y: number } {
  return { x: e.clientX - canvas.left, y: e.clientY - canvas.top };
}

/**
 * A press that is not on the editor at all (elsewhere in the page while a popup of the editor is open): a point no
 * surface of the editor covers. The server gives it to the editor's window, where it closes the popups as a press
 * elsewhere does at run time.
 */
export const outsideEditor: { readonly x: number; readonly y: number } = { x: -10000, y: -10000 };

/**
 * A point of the page over a popup's canvas as a point of the editor's surface, from the canvas' own place and the
 * popup's bounds: always inside those bounds, also on the canvas' last device pixel at a fractional pixel ratio
 * (where the canvas is a fraction of a pixel wider than its bounds, and the point from the editor's corner would fall
 * just beyond the popup, on what is under it). Null when the point is not over the canvas (the pointer is kept by a
 * canvas it has left: a scroll bar dragged beyond the list).
 */
export function popupPoint(
  e: { clientX: number; clientY: number },
  canvas: { left: number; top: number; width: number; height: number },
  bounds: { x: number; y: number; width: number; height: number },
): { x: number; y: number } | null {
  const dx = e.clientX - canvas.left;
  const dy = e.clientY - canvas.top;
  if (dx < 0 || dy < 0 || dx > canvas.width || dy > canvas.height || canvas.width <= 0 || canvas.height <= 0) {
    return null;
  }

  // The server takes whole units, rounded down: the last one of the popup is just under its far edge.
  const inside = (v: number, size: number, extent: number) => Math.min(Math.max(0, (v * size) / extent), Math.max(0, size - 0.01));
  return { x: bounds.x + inside(dx, bounds.width, canvas.width), y: bounds.y + inside(dy, bounds.height, canvas.height) };
}

/**
 * Whether the pointer leaving one of an editor's canvases has left the editor: not while a button is down (the canvas
 * pressed keeps the pointer, and its release says where it is), and not when it goes to another canvas of the editor
 * (from the dialog onto its open list).
 */
export function leavesEditor(pressed: boolean, toOwnCanvas: boolean): boolean {
  return !pressed && !toOwnCanvas;
}

/** What the server takes for one line of a list (winforms-nt scrolls three lines for a notch of 120). */
export const wheelLine = 40;

/**
 * The wheel as the server takes it: 120 a notch, positive down and right. winforms-nt's lists scroll at least one line
 * for any delta that is not zero, and a closed combo box takes another entry for each, so the many small events of a
 * touchpad are not passed on as they come: they are summed per axis, whole lines are sent, and what is left is kept
 * for the next event. A mouse's notch (100 pixels, or 3 lines) is 120 at once. A turn the other way starts anew.
 */
export class WheelSteps {
  private restX = 0;
  private restY = 0;

  /** The deltas to send for this event, or null when it does not make up a line yet. */
  take(e: { deltaX: number; deltaY: number; deltaMode: number }): { deltaX: number; deltaY: number } | null {
    // The browser's unit: pixels (a notch is 100), lines (a notch is 3) or pages (three notches).
    const unit = e.deltaMode === 1 ? wheelLine : e.deltaMode === 2 ? 360 : 1.2;
    const step = (rest: number, delta: number): [number, number] => {
      const sum = (Math.sign(delta) === -Math.sign(rest) ? 0 : rest) + delta * unit;
      // A hair under a whole line counts as one (100 pixels times 1.2 is not exactly 120 in floating point).
      const whole = Math.trunc((sum + Math.sign(sum) * 1e-6) / wheelLine) * wheelLine;
      return [whole, sum - whole];
    };
    let deltaX: number;
    let deltaY: number;
    [deltaX, this.restX] = step(this.restX, e.deltaX);
    [deltaY, this.restY] = step(this.restY, e.deltaY);
    return deltaX === 0 && deltaY === 0 ? null : { deltaX: deltaX + 0, deltaY: deltaY + 0 };
  }

  /** Forgets what was left (another editor, a list closed). */
  reset(): void {
    this.restX = 0;
    this.restY = 0;
  }
}

/**
 * The requests of an editor's input that have not been answered. The server tells of a popup that an input opened or
 * closed before it answers that input, so once none is left the page knows what is open.
 */
export class InputsInFlight {
  private readonly unanswered = new Set<Promise<void>>();

  /** How many are not answered yet. */
  get pending(): number {
    return this.unanswered.size;
  }

  /** Follows a request until it is answered or fails; returns it. */
  track<T>(request: Promise<T>): Promise<T> {
    const done: Promise<void> = request.then(
      () => undefined,
      () => undefined,
    );
    this.unanswered.add(done);
    void done.then(() => this.unanswered.delete(done));
    return request;
  }

  /**
   * Resolves when every request in flight now is answered or has failed; at once when there is none. Requests begun
   * afterwards are not waited for: the pointer moving over the editor sends one after the other, and a key that
   * waited for those too might never get its turn.
   */
  settled(): Promise<void> {
    return this.unanswered.size === 0 ? Promise.resolve() : Promise.all([...this.unanswered]).then(() => undefined);
  }
}

/**
 * Which change of an editor's popups the page has applied: the number of the last "surface/popups" of the editor
 * (0: none yet). It goes with each pointer event (protocol version 22): the server gives a press to what the page
 * showed under it, so a press on a list the page still drew when the server had closed it is not a click on what the
 * list covered, and one made after the page took the list away is a click at once.
 */
export class PopupsApplied {
  private applied = 0;

  get version(): number {
    return this.applied;
  }

  /** A "surface/popups" of the editor was applied (its canvases are in place before the next event is handled). */
  apply(version: number | undefined): void {
    if (version !== undefined) {
      this.applied = version;
    }
  }

  /** Another editor: none of its changes is applied yet. */
  reset(): void {
    this.applied = 0;
  }

  /** A pointer event's parameters, with the change it was made on. */
  stamp<T extends object>(pointer: T): T & { popupsVersion: number } {
    return { ...pointer, popupsVersion: this.applied };
  }
}

/** Paints the glyph layer: the frame replaces the layer (transparent where no adorner paints; no rectangles clears it). */
export function paintLayer(context: Paintable & { clearRect(x: number, y: number, w: number, h: number): void }, frame: Frame, width: number, height: number, makeImageData = (p: Uint8ClampedArray<ArrayBuffer>, w: number, h: number) => new ImageData(p, w, h), scroll = { x: 0, y: 0 }): void {
  context.clearRect(0, 0, width, height);
  for (const rect of frame.rects) {
    const pixels = new Uint8ClampedArray(rect.width * rect.height * 4);
    if (frame.compression === FrameCompression.lz4) {
      lz4DecompressBlock(rect.payload, new Uint8Array(pixels.buffer));
    } else {
      pixels.set(rect.payload);
    }

    // The layer covers the whole root at the surface's scale; the scroll (device pixels) moves it with the frames.
    context.putImageData(makeImageData(pixels, rect.width, rect.height), rect.x - frame.viewportX - scroll.x, rect.y - frame.viewportY - scroll.y);
  }
}

/** The popup that shows one editor surface at a time, and forwards input to it. */
export class EditorPopup {
  /** The open editor's document id, or null. */
  documentId: number | null = null;

  /** Called when the editor closes (committed or not). */
  onClosed: ((committed: boolean) => void) | null = null;

  /** Called when an editor's dialog opened as a window of the system, with its handle: the IDE owns it. */
  onNativeDialog: ((handle: number) => void) | null = null;

  /** Called when such a dialog has ended: an IDE that blocked its own window lets it go. */
  onNativeDialogClosed: ((handle: number) => void) | null = null;

  /**
   * Set where the host shows the dialogs (a modal editor of VS Code's): called with each one instead of showing it
   * here. The host's page attaches to the editor; <see cref="showHere"/> takes back one the host could not show.
   */
  onHostDialog: ((dialog: { editorId: number; width: number; height: number; component: string; property: string; resizable: boolean }) => void) | null = null;

  /** Called when a dialog the host shows has ended, however it did. */
  onHostDialogClosed: ((editorId: number) => void) | null = null;

  /** Whether the open editor is shown by the host. */
  private atHost = false;

  /**
   * A page that shows one dialog and nothing else (a host's modal editor, which has a caption): the dialog is shown
   * without its own caption and border, in the middle of the page, which has its color (styles.css).
   */
  alone = false;
  /** The part of the open editor's surface that is shown when it is alone: its form's client area. */
  private content: DesignRect | null = null;
  /** The size of the open editor without its caption and border, for a host that shows it in a frame of its own. */
  private contentSize: { width: number; height: number } | null = null;
  private resizable = false;

  /**
   * Called when what the open editor shows over itself (a dialog of its own, a list) begins or ends to need more room
   * than the page has.
   */
  onNeedsRoom: ((needed: boolean) => void) | null = null;
  private needsRoom = false;

  private painter: FramePainter | null = null;
  private readonly canvas: HTMLCanvasElement;
  /** The open editor's popups (a combo box's list): canvases in the popup's element, over the editor's canvas. */
  private readonly surfaces: PopupSurfaces;
  /** Which change of the open editor's popups is on the page (sent with each pointer event). */
  private readonly applied = new PopupsApplied();
  /** The input sent to the open editor that the server has not answered. */
  private readonly inFlight = new InputsInFlight();
  /** The keys, one after the other: an Escape waits for the input before it, and the keys after it wait for it. */
  private keys: Promise<void> = Promise.resolve();
  private readonly wheelSteps = new WheelSteps();
  /** The press the server has and whose release it has not: the canvas pressed, and the last point sent. */
  private pressed: { button: "left" | "middle" | "right"; position: { x: number; y: number }; modifiers: Modifiers } | null = null;
  /** What <see cref="dispose"/> undoes: the page's listeners and the client's handlers. */
  private readonly subscriptions: (() => void)[] = [];
  /** Whether the page is shown; null: nobody says, so it is. */
  private visibility: PageVisibility | null = null;

  /**
   * The editor's viewport follows the page's visibility: none is set while the page is hidden (a viewport
   * with a size tells the server that the page is shown), and the open editor's is set when the page is shown again,
   * which brings its full frame.
   */
  follow(visibility: PageVisibility): void {
    this.visibility = visibility;
    visibility.onShown(() => {
      const shown = this.documentId;
      if (shown !== null) {
        void this.setViewport(shown, this.size).then(
          () => {
            if (this.documentId === shown) {
              this.shapeKnown(serverShape(this.toldAsDialog));
            }
          },
          () => undefined,
        );
      }
    });
  }

  /** viewport/set for the open editor; false when the page is hidden (it is set when the page is shown). */
  private async setViewport(editorDocumentId: number, size: { width: number; height: number }): Promise<boolean> {
    if (this.visibility?.hidden) {
      return false;
    }

    await this.client.request("viewport/set", { documentId: editorDocumentId, zoom: 1, dpr: this.dpr, scrollX: 0, scrollY: 0, width: size.width, height: size.height, visibleArea: this.visibleArea(), ...(this.alone ? { fill: true } : {}) });
    return true;
  }

  constructor(
    private readonly element: HTMLElement,
    private readonly client: RpcClient,
    private readonly designedId: number,
    private readonly dpr: number,
  ) {
    this.canvas = document.createElement("canvas");
    this.canvas.tabIndex = 0;
    this.canvas.setAttribute("aria-label", editorLabel(null));
    // Nothing of the page's around the canvas: no title bar, no close button.
    element.replaceChildren(this.canvas);
    this.takesPointer(this.canvas);
    this.canvas.addEventListener("keydown", (e) => this.key(e, "down"));
    this.canvas.addEventListener("keyup", (e) => this.key(e, "up"));
    this.surfaces = new PopupSurfaces(
      () => {
        const canvas = document.createElement("canvas");
        canvas.setAttribute("aria-hidden", "true");
        this.takesPointer(canvas);
        // A press on a list leaves the keyboard with the editor's canvas (the keys choose in the open list).
        canvas.addEventListener("mousedown", (e) => e.preventDefault());
        element.append(canvas);
        return canvas;
      },
      dpr,
      undefined,
      () => {
        // Placed from the editor's canvas, in the element they are children of.
        const box = this.canvas.getBoundingClientRect();
        const host = element.getBoundingClientRect();
        return { x: box.left, y: box.top, dx: box.left - host.left - element.clientLeft, dy: box.top - host.top - element.clientTop };
      },
    );
    this.subscriptions.push(
      this.client.on("surface/popups", (p) => {
        if (p.documentId === this.documentId) {
          this.surfaces.set(p.popups);
          // Applied: from here on a press is made on these popups (the canvases are in place before the next event).
          this.applied.apply(p.version);
          this.wheelSteps.reset();
          // For tests and tools: the editor's popups as the server sent them.
          element.dataset["popups"] = JSON.stringify(p.popups);
          this.measureRoom(p.popups.map((popup) => popup.bounds));
        }
      }),
      // The parts of the open editor's surface that move it (a dialog's caption), told once it is shown.
      this.client.on("glyphs/update", (p) => {
        if (p.documentId === this.documentId) {
          // The server says so for a dialog only (also one nothing moves): the shape is its word.
          this.toldAsDialog = true;
          this.setShape(serverShape(true));
          // Alone in a host's frame, that frame is what moves it.
          this.moves = this.alone ? [] : moveRegions(p.adorners);
          // For tests and tools: where the editor is dragged by.
          element.dataset["moves"] = JSON.stringify(this.moves);
        }
      }),
      // The open editor's window has another size (its own maximize or restore button): the canvas follows, the
      // server is told what is shown, and the popup is kept in the window.
      this.client.on("surface/sizeChanged", (p) => {
        if (p.documentId === this.documentId) {
          void this.resize(p.documentId, { width: p.width, height: p.height });
        }
      }),
    );
    // A press elsewhere in the page while a list is open closes it, as a press elsewhere on the screen does: the
    // server is told of a press that is on nothing of the editor. The press itself does what it does in the page.
    // The window losing the focus (another application, another pane of the IDE) closes it the same way.
    // A drop-down editor itself closes for either as the drop-down of a property grid does: the editor keeps
    // what was set in it (Anchor, Border Sides, Shortcut Keys) and one that takes a value by a click alone (Dock,
    // Color) keeps the value it had; only Escape cancels. In the designer's page and in a tool window alike.
    const pressElsewhere = (e: PointerEvent) => {
      // A new press: what the last one closed is no longer "just closed".
      this.pressedShut = null;
      if (e.target instanceof Node && this.ownsCanvas(e.target)) {
        return;
      }

      // The press may be on the button that opened the drop-down: its click then asks for the editor this press
      // closed, and must not open it again (see open).
      const open = { component: this.component, property: this.property };
      if (this.left()) {
        this.pressedShut = open;
      } else {
        this.pressOutside(modifiersOf(e));
      }
    };
    const blurred = () => {
      const id = this.documentId;
      if (id === null) {
        return;
      }

      if (!closesWhenLeft(this.shape)) {
        this.pressOutside({ shift: false, ctrl: false, alt: false, meta: false });
        return;
      }

      // Looked at a task later, when the focus is where it went: see blurEnds.
      window.setTimeout(() => {
        if (blurEnds(id, this.documentId, document.hasFocus())) {
          void this.closeKeeping();
        }
      }, 0);
    };
    // Escape with the keyboard elsewhere in the page (a row of the grid, the design) is the open drop-down's, as it
    // is on its canvas: it closes the editor's open list, or the editor. Nothing else of the page hears it, nor its
    // release, which the server gets when it got the press. An Escape that ends an input method's composition is
    // not one.
    let escapeHeld = false;
    const escapeElsewhere = (e: KeyboardEvent) => {
      // Any key ends "just closed by a press" (the button's own key opens the editor).
      this.pressedShut = null;
      if (e.key !== "Escape" || e.isComposing || this.documentId === null || !closesWhenLeft(this.shape) || (e.target instanceof Node && this.ownsCanvas(e.target))) {
        return;
      }

      escapeHeld = true;
      e.stopImmediatePropagation();
      this.key(e, "down");
    };
    const escapeReleasedElsewhere = (e: KeyboardEvent) => {
      if (e.key !== "Escape" || !escapeHeld) {
        return;
      }

      escapeHeld = false;
      e.preventDefault();
      e.stopImmediatePropagation();
      // Behind its press in the keys' order: sent if the editor is still open then (the press closed its list).
      this.key(e, "up");
    };
    // The button let go somewhere that is none of the editor's canvases, with the pointer no longer kept by the
    // canvas pressed (the browser gave it up without saying so): the server still gets its release.
    const releasedElsewhere = (e: PointerEvent) => {
      if (this.pressed && !(e.target instanceof Node && this.ownsCanvas(e.target))) {
        this.release();
      }
    };
    const resized = () => {
      if (this.alone && this.documentId !== null) {
        this.center();
      }

      void this.sendViewport();
    };
    document.addEventListener("pointerdown", pressElsewhere, true);
    document.addEventListener("pointerup", releasedElsewhere, true);
    document.addEventListener("keydown", escapeElsewhere, true);
    document.addEventListener("keyup", escapeReleasedElsewhere, true);
    window.addEventListener("blur", blurred);
    window.addEventListener("resize", resized);
    this.subscriptions.push(
      () => window.removeEventListener("resize", resized),
      () => document.removeEventListener("pointerdown", pressElsewhere, true),
      () => document.removeEventListener("pointerup", releasedElsewhere, true),
      () => document.removeEventListener("keydown", escapeElsewhere, true),
      () => document.removeEventListener("keyup", escapeReleasedElsewhere, true),
      () => window.removeEventListener("blur", blurred),
      // Another component is selected (in the design, the outline, another view): the drop-down was of the last one.
      this.client.on("selection/changed", (p) => {
        if (p.documentId !== this.designedId) {
          return;
        }

        // An editor asked for and not shown yet is of the last selection too: it will not be shown (see open).
        if (this.pending && !editsSelection(this.pending.component, p.componentIds)) {
          this.pending.left = true;
        }

        if (this.documentId !== null && closesWhenLeft(this.shape) && !editsSelection(this.component, p.componentIds)) {
          void this.cancel();
        }
      }),
      // The connection is gone, and with it the server's editor: nothing of it stays drawn in the page.
      this.client.whenClosed(() => {
        this.forget();
        this.nativeEditors.clear();
        this.hide();
      }),
      this.client.on("editor/closed", (p) => {
        if (p.documentId !== this.designedId) {
          return;
        }

        if (this.nativeEditors.has(p.editorDocumentId)) {
          // A dialog shown by the system: nothing of it was drawn here; its value is written, or it was cancelled.
          const handle = this.nativeEditors.get(p.editorDocumentId);
          this.nativeEditors.delete(p.editorDocumentId);
          if (handle !== undefined && handle !== null) {
            this.onNativeDialogClosed?.(handle);
          }

          this.forget(p.editorDocumentId);
          this.onClosed?.(p.committed);
        } else if (p.editorDocumentId === this.documentId) {
          this.hide();
          this.onClosed?.(p.committed);
        } else if (this.forget(p.editorDocumentId)) {
          // An editor the page closed itself (Escape, a press elsewhere): it has ended, as one that closed itself.
          this.onClosed?.(p.committed);
        }
      }),
    );
  }

  get isOpen(): boolean {
    return this.documentId !== null;
  }

  /** Ends the popup: the open editor is cancelled, and nothing of the page or the client calls it any more. */
  dispose(): void {
    void this.cancel();
    this.subscriptions.splice(0).forEach((undo) => undo());
  }

  /**
   * The open editor is a drop-down and the user turned to something else: it closes as a property grid's does,
   * keeping what was set in it. False for a dialog, and when none is open.
   */
  private left(): boolean {
    if (this.documentId === null || !closesWhenLeft(this.shape)) {
      return false;
    }

    void this.closeKeeping();
    return true;
  }

  /** Closes the open drop-down as a property grid does when the user turns to something else (editor/closeDropDown). */
  private async closeKeeping(): Promise<void> {
    const id = this.documentId;
    if (id === null) {
      return;
    }

    this.hide();
    this.cancelling.add(id);
    await this.client.request("editor/closeDropDown", { documentId: id }).catch(() => void this.forget(id));
  }

  /** A request of the open editor's input: followed until it is answered (see <see cref="inFlight"/>); a failure is the editor's end, not an error here. */
  private send(method: "input/pointer" | "input/key", parameters: Parameters<RpcClient["request"]>[1]): void {
    const sent = method === "input/pointer" ? this.applied.stamp(parameters as object) : parameters;
    void this.inFlight.track(this.client.request(method, sent as never)).catch(() => undefined);
  }

  /** While a popup of the editor is open: tells the server of a press that is on nothing of the editor, which closes it. */
  private pressOutside(modifiers: Modifiers): void {
    const id = this.documentId;
    if (id === null || this.openPopups === 0) {
      return;
    }

    for (const kind of ["down", "up"] as const) {
      this.send("input/pointer", { documentId: id, kind, position: outsideEditor, button: "left", modifiers, clickCount: 1, deltaX: 0, deltaY: 0 });
    }
  }

  /** How many popups of the open editor take input (a list, a menu; not a tooltip): what a press elsewhere and Escape close. */
  private get openPopups(): number {
    return inputPopups(this.surfaces.popups).length;
  }

  /** The editor's canvas and its popups' take the pointer: every event is the editor's, at a point of its surface. */
  private takesPointer(canvas: HTMLCanvasElement): void {
    canvas.addEventListener("pointerdown", (e) => this.pointer(e, "down"));
    canvas.addEventListener("pointerup", (e) => this.pointer(e, "up"));
    canvas.addEventListener("pointermove", (e) => this.pointer(e, "move"));
    // The pointer left the editor and what is open over it (not for another of its canvases): the server ends what
    // follows the pointer there (a tooltip, a button's highlight).
    canvas.addEventListener("pointerleave", (e) => {
      if (leavesEditor(this.pressed !== null, e.relatedTarget instanceof Node && this.ownsCanvas(e.relatedTarget))) {
        this.pointer(e, "leave");
      }
    });
    // The press ended without a release (the browser took the pointer, the canvas pressed is gone): the server is
    // told of the release, or it would wait for one with the button down.
    canvas.addEventListener("pointercancel", () => this.release());
    canvas.addEventListener("lostpointercapture", () => this.release());
    // A move by the caption ends with the pointer too.
    canvas.addEventListener("pointercancel", () => (this.moving = null));
    canvas.addEventListener("lostpointercapture", () => (this.moving = null));
    canvas.addEventListener("wheel", (e) => this.wheel(e), { passive: false });
  }

  /** The point of an event on one of the editor's canvases, on the editor's surface. */
  private pointOf(e: { clientX: number; clientY: number; currentTarget: EventTarget | null }): { x: number; y: number } {
    const target = e.currentTarget;
    if (target instanceof HTMLCanvasElement && target !== this.canvas) {
      const popup = this.surfaces.popups.find((p) => String(p.surfaceId) === target.dataset["surface"]);
      const point = popup ? popupPoint(e, target.getBoundingClientRect(), popup.bounds) : null;
      if (point) {
        return point;
      }
    }

    return editorPoint(e, this.canvas.getBoundingClientRect());
  }

  /** Sends the release of a press that will get none (see <see cref="takesPointer"/>). */
  private release(): void {
    const id = this.documentId;
    const pressed = this.pressed;
    this.pressed = null;
    if (id !== null && pressed) {
      this.send("input/pointer", { documentId: id, kind: "up", position: pressed.position, button: pressed.button, modifiers: pressed.modifiers, clickCount: 1, deltaX: 0, deltaY: 0 });
    }
  }

  /** Whether an element is the editor's canvas or the canvas of one of its popups. */
  private ownsCanvas(target: Node): boolean {
    return target === this.canvas || (target instanceof HTMLCanvasElement && target.parentElement === this.element && target.dataset["surface"] !== undefined);
  }

  /** The parts of the open editor's surface that move it (a dialog's own caption); none for a drop-down. */
  private moves: DesignRect[] = [];
  /** The editor being moved by its caption: where it was and where the pointer was when pressed. */
  private moving: { pointerId: number; start: { x: number; y: number }; down: { clientX: number; clientY: number } } | null = null;
  /** The component whose property the open editor edits. */
  private component: string | null = null;
  /** The property the open editor edits. */
  private property: string | null = null;
  /** The drop-down the press that is going on closed (its button's click must not open it again); null after it. */
  private pressedShut: { component: string | null; property: string | null } | null = null;
  /** The editors asked for, one after the other (see open). */
  private opens: Promise<void> = Promise.resolve();
  /** Counts the editors asked for: one whose answer comes after a later one was asked for is not shown. */
  private opening = 0;
  /** The editor asked for and not shown yet: its component, and whether the selection has left it meanwhile. */
  private pending: { component: string; left: boolean } | null = null;
  /** The editors this page closed and the server has not said closed yet (editor/closed). */
  private readonly cancelling = new Set<number>();
  /** Editors whose dialog the system shows as a window of its own: open until editor/closed, with the window's handle. */
  private readonly nativeEditors = new Map<number, number | null>();
  /** What waits for those to have ended (see ended). */
  private readonly endWaiters = new Set<() => void>();

  /** An editor the page closed has ended (or all, without an id): true when it was one; who waited for the last is told. */
  private forget(id?: number): boolean {
    const was = id === undefined ? this.cancelling.size > 0 : this.cancelling.delete(id);
    if (id === undefined) {
      this.cancelling.clear();
    }

    if (this.cancelling.size === 0) {
      [...this.endWaiters].forEach((told) => told());
    }

    return was;
  }

  /** Closes an editor at the server; it has ended when the server says so (editor/closed), or cannot be asked. */
  private async close(id: number): Promise<void> {
    this.cancelling.add(id);
    await this.client.request("document/close", { documentId: id }).catch(() => void this.forget(id));
  }

  /**
   * Resolves when the editors this page closed have ended at the server. A drop-down runs a loop of its own there,
   * which ends a moment after its close is answered: one opened in that moment would run inside it, and the outer
   * could not end before the inner. The server says nothing of an editor without a loop: not waited for beyond
   * <see cref="endWait"/>.
   */
  private ended(): Promise<void> {
    if (this.cancelling.size === 0) {
      return Promise.resolve();
    }

    return new Promise((resolve) => {
      const finish = () => {
        window.clearTimeout(timer);
        this.endWaiters.delete(finish);
        resolve();
      };
      const timer = window.setTimeout(() => this.forget(), endWait);
      this.endWaiters.add(finish);
    });
  }
  /** The open editor's shape (what the page draws around it). */
  private shape: EditorShape = "dropDown";
  /** Whether the server has said that the open editor is a dialog (see serverShape). */
  private toldAsDialog = false;
  /** The open editor's size, in CSS pixels. */
  private size = { width: 0, height: 0 };
  /** Where a maximized dialog was before, to put it back when it is restored. */
  private restoreTo: { x: number; y: number } | null = null;

  /**
   * A tool window's popup: its dialogs (modal editors) show in the designer's page, where they fit; the
   * drop-downs show here.
   */
  dialogsInOwner = false;

  /** The designer's page: it shows the dialogs its tool windows open (editor/shown). */
  showsOwnedDialogs(): void {
    this.subscriptions.push(
      this.client.on("editor/shown", (p) => {
        if (p.documentId === this.designedId && p.editorDocumentId !== this.documentId) {
          void this.cancel().then(() => this.show(p.editorDocumentId, p.size, p.componentId, p.property, null, "dialog", false, p.content, p.resizable));
        }
      }),
    );
  }

  /** Opens the editor of a component's property at <c>at</c> (CSS pixels in the window: the popup is fixed). */
  async open(componentId: string, property: string, at: { x: number; y: number }, kind: "dropDown" | "modal" | "none" = "dropDown", dropDownWidth?: number, componentIds: readonly string[] = [componentId]): Promise<void> {
    // The button of a drop-down is a toggle: asked for while it is open, or by the click of the press that has just
    // closed it (a press anywhere outside it does), the drop-down is closed and stays closed.
    const shut = this.pressedShut;
    this.pressedShut = null;
    if (sameEditor(shut, componentId, property)) {
      return;
    }

    if (this.documentId !== null && closesWhenLeft(this.shape) && sameEditor({ component: this.component, property: this.property }, componentId, property)) {
      await this.cancel();
      return;
    }

    // Asked for again before the server answered (a double click), or the selection gone to another component
    // meanwhile: the editor that comes back is nobody's. It is closed and never shown. One at a time: the next is
    // asked for when the one before is answered and, if nobody's, closed, so the server never opens a drop-down
    // inside another (each runs a loop of its own there, and the outer could not end before the inner).
    const generation = ++this.opening;
    const pending = (this.pending = { component: componentId, left: false });
    const superseded = () => generation !== this.opening || pending.left;
    const opened = this.opens.then(async () => {
      try {
        await this.cancel();
        // A dialog the system shows is modal at the server: another editor would open inside its loop.
        for (const id of [...this.nativeEditors.keys()]) {
          await this.close(id);
        }

        await this.ended();
        if (superseded()) {
          return;
        }

        if (kind === "modal" && this.dialogsInOwner) {
          const owned = await this.client.request("property/openEditor", { documentId: this.designedId, componentIds: [...componentIds], name: property, inOwner: true });
          if (owned.native) {
            this.nativeEditors.set(owned.editorDocumentId, owned.nativeHandle ?? null);
            if (owned.nativeHandle !== undefined && owned.nativeHandle !== null) {
              this.onNativeDialog?.(owned.nativeHandle);
            }
          }

          return;
        }

        const { editorDocumentId, size, content, resizable, native, nativeHandle } = await this.client.request("property/openEditor", {
          documentId: this.designedId,
          componentIds: [...componentIds],
          name: property,
          inOwner: false,
          // As wide as the grid's value column, as a property grid makes a drop-down.
          ...(dropDownWidth === undefined ? {} : { dropDownWidth: Math.round(dropDownWidth) }),
        });
        if (native) {
          // Shown by the system as a window of its own: nothing to show here; it ends with editor/closed. The IDE owns
          // the window and is blocked while it is open.
          this.nativeEditors.set(editorDocumentId, nativeHandle ?? null);
          if (nativeHandle !== undefined && nativeHandle !== null) {
            this.onNativeDialog?.(nativeHandle);
          }

          if (superseded()) {
            await this.close(editorDocumentId);
          }

          return;
        }

        if (superseded()) {
          await this.close(editorDocumentId);
          return;
        }

        await this.show(editorDocumentId, size, componentId, property, at, editorShape(kind), false, content, resizable);
      } finally {
        if (this.pending === pending) {
          this.pending = null;
        }
      }
    });
    this.opens = opened.catch(() => undefined);
    await opened;
  }

  /** Shows an editor another page opened (the page of a host's modal editor), attached to already. */
  async adopt(editor: { editorDocumentId: number; size: { width: number; height: number }; componentId: string; property: string; content?: DesignRect }): Promise<void> {
    if (this.alone) {
      this.content = editor.content ?? null;
    }

    await this.show(editor.editorDocumentId, editor.size, editor.componentId, editor.property, null, "dialog", true);
  }

  /** Takes back a dialog the host could not show: it is shown here. */
  async showHere(editorId: number): Promise<void> {
    if (this.documentId !== editorId || !this.atHost) {
      return;
    }

    const { editor } = await this.client.request("document/attach", { documentId: editorId });
    if (editor && this.documentId === editorId) {
      this.atHost = false;
      await this.adopt(editor);
    }
  }

  /** The host's own frame around the dialog was closed (its X, a click outside it): the dialog is cancelled. */
  async cancelAtHost(editorId: number): Promise<void> {
    if (this.documentId === editorId && this.atHost) {
      await this.cancel();
    }
  }

  /** Whether popups at <c>bounds</c> (on the editor's surface) have room in the page; tells when that changes. */
  private measureRoom(bounds: readonly { x: number; y: number; width: number; height: number }[]): void {
    if (this.onNeedsRoom === null) {
      return;
    }

    // Once there is more room it is kept while anything is open: what fits only in the larger page would not here.
    const area = this.visibleArea();
    const needed = bounds.length > 0
      && (this.needsRoom || bounds.some((b) => b.x < area.x || b.y < area.y || b.x + b.width > area.x + area.width || b.y + b.height > area.y + area.height));
    if (needed !== this.needsRoom) {
      this.needsRoom = needed;
      this.onNeedsRoom(needed);
    }
  }

  /** Puts the open editor in the middle of the page (its top left corner in it when it is larger). A dialog is cut to its
   *  client area, with the bottom corners round: its window's line around it is round there, inside that area. */
  private center(): void {
    const shown = this.content ?? { x: 0, y: 0, ...this.size };
    this.canvas.style.clipPath = this.content
      ? `inset(${shown.y}px ${this.size.width - shown.x - shown.width}px ${this.size.height - shown.y - shown.height}px ${shown.x}px round 0 0 10px 10px)`
      : "";
    this.place({ x: Math.max(0, (window.innerWidth - shown.width) / 2) - shown.x, y: Math.max(0, (window.innerHeight - shown.height) / 2) - shown.y });
  }

  /** What the editor is, by the server's word: a dialog goes to the host that shows them, anything else shows here. */
  private shapeKnown(shape: EditorShape): void {
    this.setShape(shape);
    if (this.documentId === null || this.element.style.visibility !== "hidden") {
      return;
    }

    if (shape === "dialog" && this.onHostDialog) {
      this.atHost = true;
      this.element.hidden = true;
      this.element.style.visibility = "";
      this.onHostDialog({ editorId: this.documentId, width: Math.ceil((this.contentSize ?? this.size).width), height: Math.ceil((this.contentSize ?? this.size).height), component: this.component ?? "", property: this.property ?? "", resizable: this.resizable });
    } else {
      this.element.style.visibility = "";
      this.canvas.focus();
    }
  }

  /** Shows an open editor: at <c>at</c>, or centered (null). <c>shape</c>: what it is taken for until the server says. */
  private async show(editorDocumentId: number, size: { width: number; height: number }, componentId: string, property: string, at: { x: number; y: number } | null, shape: EditorShape, here = false, content?: DesignRect, resizable = false): Promise<void> {
    this.contentSize = content ?? null;
    this.resizable = resizable;
    this.documentId = editorDocumentId;
    this.applied.reset();
    this.component = componentId;
    this.property = property;
    this.moves = [];
    this.moving = null;
    this.toldAsDialog = false;
    this.restoreTo = null;
    delete this.element.dataset["moves"];
    delete this.element.dataset["paintedSeq"];
    this.sizeCanvas(size);
    const context = this.canvas.getContext("2d");
    this.painter = context ? new FramePainter(context, "#ffffff") : null;
    this.setShape(shape);
    // The page's border around a drop-down counts too (styles.css); a dialog has none of the page's.
    const outer = editorOuterSize(size, shape);
    this.place(fitPopup(at ?? { x: (window.innerWidth - outer.width) / 2, y: (window.innerHeight - outer.height) / 2 }, outer, { width: window.innerWidth, height: window.innerHeight }));
    if (this.alone) {
      this.center();
    }

    this.element.dataset["documentId"] = String(editorDocumentId);
    this.element.dataset["component"] = componentId;
    this.element.dataset["property"] = property;
    // The name assistive technology reads: the property, on the popup and on the canvas that has the keyboard.
    this.element.setAttribute("aria-label", editorLabel(property));
    this.canvas.setAttribute("aria-label", editorLabel(property));
    this.element.hidden = false;
    // Not seen until it is known to be shown here: a dialog may go to the host.
    this.element.style.visibility = this.onHostDialog && !here ? "hidden" : "";
    // The keyboard is the editor's from the moment it shows: what is typed while the viewport is set is not lost.
    this.canvas.focus();
    // The server tells a dialog before it answers: an editor it said nothing of is a drop-down, whatever its kind.
    if (await this.setViewport(editorDocumentId, size)) {
      if (this.documentId === editorDocumentId) {
        this.shapeKnown(serverShape(this.toldAsDialog));
      }
    } else if (shape === "dialog" && this.documentId === editorDocumentId) {
      // The page is hidden (a tool window opened the dialog): the host shows it all the same.
      this.shapeKnown(shape);
    }
  }

  /** The canvas for an editor of <c>size</c>: whole device pixels (a new size clears it). */
  private sizeCanvas(size: { width: number; height: number }): void {
    this.size = { width: size.width, height: size.height };
    this.canvas.width = Math.ceil(size.width * this.dpr);
    this.canvas.height = Math.ceil(size.height * this.dpr);
    this.canvas.style.width = `${size.width}px`;
    this.canvas.style.height = `${size.height}px`;
  }

  /** Puts the popup at a place of the window, its canvas on whole device pixels. */
  private place(at: { x: number; y: number }): void {
    const place = snappedPlace(at, this.shape, this.dpr);
    this.element.style.left = `${place.x}px`;
    this.element.style.top = `${place.y}px`;
  }

  /**
   * Tells the server what is shown of the open editor: all of it, at 100%, and where the page ends around it (when
   * the editor opens, when it was moved, when the window was resized).
   */
  private async sendViewport(): Promise<void> {
    const id = this.documentId;
    if (id === null) {
      return;
    }

    // Not while the page is hidden: it is set when the page is shown.
    await this.setViewport(id, this.size).catch(() => undefined);
  }

  /** The window around the open editor's canvas, in the editor's units from the canvas' corner. */
  private visibleArea(): { x: number; y: number; width: number; height: number } {
    return visibleAreaOf(this.canvas.getBoundingClientRect(), { width: window.innerWidth, height: window.innerHeight });
  }

  /**
   * Gives the open editor its shape: what the page draws around it (styles.css), what it is to assistive technology,
   * and what is behind its frames (a dialog's keep their transparency, the rounded corners of its border). The
   * canvas stays where it is on the screen when the page's line around it comes or goes.
   */
  private setShape(shape: EditorShape): void {
    if (shape === this.shape && this.element.dataset["shape"] === shape) {
      return;
    }

    const shift = this.element.dataset["shape"] === undefined ? 0 : editorBorder(this.shape) - editorBorder(shape);
    this.shape = shape;
    this.element.dataset["shape"] = shape;
    this.element.setAttribute("role", editorRole(shape));
    this.painter?.setBackground(shape === "dialog" ? "rgba(0, 0, 0, 0)" : "#ffffff");
    if (shift !== 0) {
      this.place({ x: pixels(this.element.style.left) + shift, y: pixels(this.element.style.top) + shift });
    }
  }

  /** The open editor's window has another size: see the "surface/sizeChanged" handler. */
  private async resize(editorDocumentId: number, size: { width: number; height: number }): Promise<void> {
    if (size.width === this.size.width && size.height === this.size.height) {
      return;
    }

    this.moving = null;
    if (this.alone) {
      if (this.content) {
        // The caption and border keep their sizes: the client area takes the difference.
        this.content = { ...this.content, width: this.content.width + size.width - this.size.width, height: this.content.height + size.height - this.size.height };
      }

      this.sizeCanvas(size);
      this.center();
      await this.setViewport(editorDocumentId, size).catch(() => undefined);
      return;
    }

    const was = { x: pixels(this.element.style.left), y: pixels(this.element.style.top) };
    this.sizeCanvas(size);
    // A dialog that now has the design area's size was maximized (the server gives it that size): it covers that
    // area, and goes back to where it was when it is restored. Any other new size stays where the dialog is.
    const area = document.getElementById("surface")?.getBoundingClientRect();
    const fills = area !== undefined && fillsArea(size, area);
    const at = fills ? { x: area.left, y: area.top } : (this.restoreTo ?? was);
    this.restoreTo = fills ? (this.restoreTo ?? was) : null;
    this.place(fitPopup(at, editorOuterSize(size, this.shape), { width: window.innerWidth, height: window.innerHeight }));
    // For tests and tools: the size shown.
    this.element.dataset["size"] = `${size.width}x${size.height}`;
    await this.setViewport(editorDocumentId, size).catch(() => undefined);
  }

  /** Paints a frame of one of the open editor's popups; returns it for the acknowledgement, or null when it is not one's. */
  paintPopup(data: ArrayBuffer, header?: Frame): Frame | null {
    return this.documentId === null ? null : this.surfaces.paint(data, header);
  }

  /** Paints a frame of the editor (routed here by documentId); returns what to acknowledge. */
  paint(data: ArrayBuffer, header?: Frame): Frame | null {
    if (!this.painter) {
      return null;
    }

    const frame = this.painter.paint(data, this.canvas.width, this.canvas.height, header);
    this.element.dataset["paintedSeq"] = String(frame.frameSeq);
    return frame;
  }

  /** Closes the editor without a value (Escape, a click elsewhere). */
  async cancel(): Promise<void> {
    const id = this.documentId;
    if (id === null) {
      return;
    }

    this.hide();
    // The server says when it has ended (editor/closed): onClosed is called then, as for an editor that closed itself.
    await this.close(id);
  }

  /**
   * A press on a part of the editor that moves it (a dialog's own caption): the page moves the editor with the
   * pointer, kept in the window, and the server hears nothing of the press but that it was not on a list that is open
   * (which closes it, as a press on a caption does).
   */
  private startsMove(e: PointerEvent): boolean {
    if (e.button !== 0 || e.currentTarget !== this.canvas || !movesEditor(this.moves, editorPoint(e, this.canvas.getBoundingClientRect()))) {
      return false;
    }

    this.pressOutside(modifiersOf(e));
    this.canvas.setPointerCapture?.(e.pointerId);
    // From the place the popup was given (a fraction of a pixel at some pixel ratios), not a rounded one.
    this.moving = { pointerId: e.pointerId, start: { x: pixels(this.element.style.left), y: pixels(this.element.style.top) }, down: { clientX: e.clientX, clientY: e.clientY } };
    return true;
  }

  /** The editor follows the pointer that moves it. */
  private move(e: PointerEvent): void {
    const moving = this.moving;
    if (!moving) {
      return;
    }

    this.place(draggedPlace(moving.start, moving.down, e, editorOuterSize(this.size, this.shape), { width: window.innerWidth, height: window.innerHeight }, this.moves));
  }

  private hide(): void {
    const atHost = this.atHost ? this.documentId : null;
    this.atHost = false;
    this.needsRoom = false;
    this.element.style.visibility = "";
    this.documentId = null;
    if (atHost !== null) {
      this.onHostDialogClosed?.(atHost);
    }

    this.component = null;
    this.property = null;
    this.painter = null;
    this.element.hidden = true;
    // Nothing of the editor that was open is left on the popup: the next one starts from nothing.
    for (const name of ["documentId", "paintedSeq", "property", "component", "shape", "size"]) {
      delete this.element.dataset[name];
    }

    this.element.setAttribute("aria-label", editorLabel(null));
    this.canvas.setAttribute("aria-label", editorLabel(null));
    this.toldAsDialog = false;
    // Its popups went with it (the server closes their windows with the editor's).
    this.surfaces.set([]);
    delete this.element.dataset["popups"];
    this.pressed = null;
    this.moves = [];
    this.moving = null;
    delete this.element.dataset["moves"];
    this.wheelSteps.reset();
  }

  private pointer(e: PointerEvent, kind: PointerEventKind): void {
    const id = this.documentId;
    if (id === null) {
      return;
    }

    // The dialog moved by its own caption: the pointer is the page's from the press to the release.
    if (this.moving ? this.moving.pointerId === e.pointerId : kind === "down" && this.startsMove(e)) {
      if (kind === "up" || (kind === "move" && e.buttons === 0)) {
        // Let go; also outside the window, where the release was not seen: the next move comes with no button.
        this.moving = null;
        // The page ends elsewhere around the editor now.
        void this.sendViewport();
      } else if (kind === "move") {
        this.move(e);
      }

      e.preventDefault();
      e.stopPropagation();
      return;
    }

    if (kind === "down") {
      // The canvas pressed keeps the pointer (the editor's, or a popup's: a list's scroll bar dragged beyond it).
      (e.currentTarget as Element | null)?.setPointerCapture?.(e.pointerId);
    }

    const button = e.button === 2 ? "right" : e.button === 1 ? "middle" : "left";
    const position = this.pointOf(e);
    if (kind === "down") {
      this.pressed = { button, position, modifiers: modifiersOf(e) };
    } else if (kind === "up") {
      this.pressed = null;
    } else if (this.pressed) {
      this.pressed.position = position;
    }

    this.send("input/pointer", { documentId: id, kind, position, button: kind === "move" || kind === "leave" ? "none" : button, modifiers: modifiersOf(e), clickCount: e.detail, deltaX: 0, deltaY: 0 });
    e.preventDefault();
    e.stopPropagation();
  }

  /** The wheel over the editor or one of its popups scrolls what is under it there (a list), never the page. */
  private wheel(e: WheelEvent): void {
    const id = this.documentId;
    if (id === null) {
      return;
    }

    e.preventDefault();
    e.stopPropagation();
    // Whole lines only (see WheelSteps): a touchpad's small steps are summed until they make one.
    const deltas = this.wheelSteps.take(e);
    if (deltas) {
      this.send("input/pointer", { documentId: id, kind: "wheel", position: this.pointOf(e), button: "none", modifiers: modifiersOf(e), clickCount: 0, ...deltas });
    }
  }

  private key(e: KeyboardEvent, kind: "down" | "up"): void {
    const id = this.documentId;
    if (id === null) {
      return;
    }

    e.preventDefault();
    e.stopPropagation();
    const key = { documentId: id, kind, key: e.key, code: e.code, modifiers: modifiersOf(e) };
    const escape = e.key === "Escape" && kind === "down";
    if (escape && e.repeat) {
      // A key held down: one Escape closes one thing (the list, then by another press the editor).
      return;
    }

    // In the order typed: an Escape decides only when the server has answered the input that was on its way when it
    // was pressed (the click that opens a list is answered after the list was announced), so an Escape pressed right
    // after that click closes the list, not the editor. Input sent after the Escape is not waited for. The keys
    // after it wait their turn behind it.
    const before = escape ? this.inFlight.settled() : null;
    this.keys = this.keys.then(async () => {
      if (before) {
        await before;
      }

      if (this.documentId !== id) {
        // The editor closed meanwhile (the Escape before this key).
        return;
      }

      // Escape closes the editor here, without a value; with a list open it is the server's, and closes the list.
      if (escape && escapeCancels(key.key, this.openPopups > 0)) {
        await this.cancel();
        return;
      }

      this.send("input/key", key);
    });
  }
}
