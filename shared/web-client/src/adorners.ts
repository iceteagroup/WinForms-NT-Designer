// Input adorners on the overlay canvas (protocol version 19, "glyphs/update"): regions a designer declared over the
// surface that are dragged, clicked, typed into (the entry itself is textentry.ts) or open a menu. The server says where each one is, how it looks and how it is run;
// this module finds the one under the pointer, draws them, runs a press on one locally (no round trip while dragging)
// and says which request ends it. It knows the kinds of adorner, not what they stand for. No DOM.

import type { AdornerMenuEntry, Glyph, InputAdornerCursor, InputAdornerDrag, InputAdornerIcon, InputAdornerInfo } from "../../protocol-ts/src/protocol.generated";
import type { MenuEntry } from "./contextmenu";
import { identityView, lightGlyphColors, snapLineColors, type Box, type GlyphCanvas, type GlyphColors, type View } from "./glyphs";

/** An adorner is hit within at least this many CSS pixels a side, at every zoom: a line one design unit thick can be grabbed. */
export const minHitSize = 6;

/** A press on an adorner that moved less than this (CSS pixels) is a click, as on the surface. */
export const clickDistance = 3;

export interface Point {
  x: number;
  y: number;
}

/** An adorner's box on the overlay, in CSS pixels. */
export function adornerBox(adorner: InputAdornerInfo, view: View = identityView): Box {
  return { x: adorner.rect.x * view.zoom - view.scrollX, y: adorner.rect.y * view.zoom - view.scrollY, width: adorner.rect.width * view.zoom, height: adorner.rect.height * view.zoom };
}

/** Where an adorner is hit: its box, with a side shorter than the minimum grown to it around its middle. */
export function hitBox(box: Box): Box {
  const width = Math.max(box.width, minHitSize);
  const height = Math.max(box.height, minHitSize);
  return { x: box.x - (width - box.width) / 2, y: box.y - (height - box.height) / 2, width, height };
}

function contains(box: Box, x: number, y: number): boolean {
  return x >= box.x && x < box.x + box.width && y >= box.y && y < box.y + box.height;
}

/**
 * The adorner under a point (CSS pixels) among those <c>accepts</c> allows. Where several overlap, the one with the
 * smallest hit area wins (a line over the zone it crosses), then the one declared last (it is drawn above).
 */
export function adornerAt(adorners: readonly InputAdornerInfo[], x: number, y: number, view: View = identityView, accepts: (adorner: InputAdornerInfo) => boolean = () => true): InputAdornerInfo | null {
  let found: InputAdornerInfo | null = null;
  let area = Infinity;
  for (const adorner of adorners) {
    const box = hitBox(adornerBox(adorner, view));
    if (accepts(adorner) && contains(box, x, y) && box.width * box.height <= area) {
      found = adorner;
      area = box.width * box.height;
    }
  }

  return found;
}

/**
 * Whether a click on an adorner opens its menu instead of being sent: a button drawn with the drop-down icon that has
 * a menu (a list of choices to pick from). Its menu is also the one a right click shows.
 */
export function opensMenu(adorner: InputAdornerInfo): boolean {
  return adorner.kind === "click" && adorner.hasMenu && adorner.look === "button" && adorner.click?.icon === "dropDown";
}

/**
 * The drag adorner that takes over a press which began on a text adorner and moved: one lying under where the press
 * began that stands for the same component (a caption typed over something that is also dragged). Null: the press is
 * the surface's.
 */
export function dragUnder(adorners: readonly InputAdornerInfo[], press: AdornerPress, view: View = identityView): InputAdornerInfo | null {
  if (press.adorner.kind !== "text") {
    return null;
  }

  return adornerAt(adorners, press.start.x * view.zoom - view.scrollX, press.start.y * view.zoom - view.scrollY, view, (a) => a.kind === "drag" && a.componentId === press.adorner.componentId);
}

/** The CSS cursor over an adorner. */
export function adornerCursor(cursor: InputAdornerCursor): string {
  switch (cursor) {
    case "pointer":
      return "pointer";
    case "sizeHorizontal":
      return "ew-resize";
    case "sizeVertical":
      return "ns-resize";
    case "move":
      return "move";
    case "text":
      return "text";
    default:
      return "default";
  }
}

/**
 * The distance a drag adorner may be dragged for a pointer that moved (dx, dy): whole design units (what the designer
 * gets), on its axis only, within its limits.
 */
export function clampDelta(drag: InputAdornerDrag, dx: number, dy: number): Point {
  // Adding zero turns a rounded -0 into 0.
  const limit = (value: number) => Math.min(drag.max ?? Infinity, Math.max(drag.min ?? -Infinity, Math.round(value))) + 0;
  return { x: drag.axis === "vertical" ? 0 : limit(dx), y: drag.axis === "horizontal" ? 0 : limit(dy) };
}

/** Whether a press that went from <c>start</c> to <c>current</c> (design units) is still a click at this zoom. */
export function isClick(start: Point, current: Point, zoom: number): boolean {
  return Math.hypot(current.x - start.x, current.y - start.y) * zoom < clickDistance;
}

/**
 * Whether an adorner sent again is still the one a press began on: in the same place, run the same way. A press on
 * one that moved or whose limits changed under the pointer would end with a distance measured from the wrong place.
 */
export function sameForPress(pressed: InputAdornerInfo, now: InputAdornerInfo): boolean {
  const [a, b] = [pressed.rect, now.rect];
  return (
    pressed.kind === now.kind &&
    a.x === b.x &&
    a.y === b.y &&
    a.width === b.width &&
    a.height === b.height &&
    pressed.drag?.axis === now.drag?.axis &&
    pressed.drag?.min === now.drag?.min &&
    pressed.drag?.max === now.drag?.max
  );
}

/** How a press on an adorner ended, and so what is sent. */
export type AdornerOutcome =
  | { kind: "drag"; adornerId: string; delta: Point }
  | { kind: "click"; adornerId: string }
  /** A text adorner was clicked: its entry opens (textentry.ts). */
  | { kind: "text"; adornerId: string }
  /** An ordinary click on the surface: a drag adorner that was pressed without being dragged. */
  | { kind: "surface" }
  | { kind: "none" };

/** One press on an adorner, from pointer down to pointer up. Points are in design units. */
export class AdornerPress {
  current: Point;
  /** Whether the pointer went further than a click allows: from then on a drag adorner follows it. */
  moved = false;

  constructor(
    readonly adorner: InputAdornerInfo,
    readonly start: Point,
  ) {
    this.current = start;
  }

  move(point: Point, zoom: number): void {
    this.current = point;
    this.moved ||= !isClick(this.start, point, zoom);
  }

  /** Whether the adorner is being dragged (its feedback is drawn). */
  get dragging(): boolean {
    return this.moved && this.adorner.drag !== undefined;
  }

  /**
   * Whether the press is no longer the adorner's: a click adorner that draws nothing (a region over its control: a
   * tree's expand button) was pressed and the pointer moved on. The press is then a press on the surface where it
   * began, so the control under it is dragged as anywhere else on it. A button that is drawn keeps its press. A
   * text adorner never keeps one that moves: its entry opens with a click, and a caption's lies over its control.
   */
  get leftToSurface(): boolean {
    return this.moved && (this.adorner.kind === "text" || (this.adorner.kind === "click" && this.adorner.look === "none"));
  }

  /** The distance dragged so far, clamped (zero for an adorner that is not dragged). */
  get delta(): Point {
    return this.adorner.drag ? clampDelta(this.adorner.drag, this.current.x - this.start.x, this.current.y - this.start.y) : { x: 0, y: 0 };
  }

  /**
   * The pointer went up at <c>point</c>. A drag adorner that moved is dropped at its clamped distance (nothing when
   * that is zero); one that did not move was only clicked, which the surface handles. A click adorner is clicked,
   * and a text adorner's entry opens, when the pointer is released over it.
   */
  release(point: Point, view: View = identityView): AdornerOutcome {
    this.move(point, view.zoom);
    if (this.adorner.drag) {
      if (!this.moved) {
        return { kind: "surface" };
      }

      const delta = this.delta;
      return delta.x === 0 && delta.y === 0 ? { kind: "none" } : { kind: "drag", adornerId: this.adorner.id, delta };
    }

    const over = contains(hitBox(adornerBox(this.adorner, view)), point.x * view.zoom - view.scrollX, point.y * view.zoom - view.scrollY);
    return over && (this.adorner.kind === "click" || this.adorner.kind === "text") ? { kind: this.adorner.kind, adornerId: this.adorner.id } : { kind: "none" };
  }
}

/** The size of the adorners' texts in CSS pixels: 11 at 100%, following the zoom as their boxes do, kept readable and inside small boxes. */
export function adornerFontSize(zoom: number): number {
  return Math.min(22, Math.max(8, Math.round(11 * zoom)));
}

/** An icon of a button, from rectangles only, centered at (cx, cy). */
function paintIcon(ctx: GlyphCanvas, icon: InputAdornerIcon, cx: number, cy: number): void {
  const x = Math.round(cx);
  const y = Math.round(cy);
  switch (icon) {
    case "add":
      ctx.fillRect(x - 4, y, 9, 1);
      ctx.fillRect(x, y - 4, 1, 9);
      break;
    case "expand":
    case "collapse":
      // A tree's marks: a small box with a plus (expand) or a minus (collapse).
      ctx.strokeRect(x - 4.5, y - 4.5, 10, 10);
      ctx.fillRect(x - 2, y, 5, 1);
      if (icon === "expand") {
        ctx.fillRect(x, y - 2, 1, 5);
      }

      break;
    case "dropDown":
      // A triangle pointing down.
      for (let i = 0; i < 4; i++) {
        ctx.fillRect(x - 3 + i, y - 1 + i, 7 - 2 * i, 1);
      }

      break;
    default:
      break;
  }
}

function paintText(ctx: GlyphCanvas, text: string, cx: number, cy: number, zoom: number): void {
  if (!ctx.fillText || text.length === 0) {
    return;
  }

  ctx.font = `${adornerFontSize(zoom)}px system-ui, sans-serif`;
  ctx.textAlign = "center";
  ctx.textBaseline = "middle";
  ctx.fillText(text, cx, cy);
  ctx.textAlign = "start";
  ctx.textBaseline = "alphabetic";
}

/**
 * Draws the adorners over the glyphs already on the overlay (nothing is cleared), each by its look, in the glyphs'
 * theme colors: a line along the longer side, an outlined box, a button with its icon or text, a filled dashed box
 * with its placeholder. An adorner without a look is the designer's own painting (the glyph layer), or invisible.
 */
export function paintAdorners(ctx: GlyphCanvas, adorners: readonly InputAdornerInfo[], dpr: number, colors: GlyphColors = lightGlyphColors, view: View = identityView): void {
  ctx.setTransform(dpr, 0, 0, dpr, 0, 0);
  ctx.lineWidth = 1;
  ctx.setLineDash([]);
  for (const adorner of adorners) {
    const box = adornerBox(adorner, view);
    const cx = box.x + box.width / 2;
    const cy = box.y + box.height / 2;
    switch (adorner.look) {
      case "line":
        ctx.fillStyle = colors.border;
        if (box.width >= box.height) {
          ctx.fillRect(box.x, Math.floor(cy), box.width, 1);
        } else {
          ctx.fillRect(Math.floor(cx), box.y, 1, box.height);
        }

        break;
      case "box":
        ctx.fillStyle = colors.handleFill;
        ctx.strokeStyle = colors.handleStroke;
        ctx.fillRect(box.x, box.y, box.width, box.height);
        ctx.strokeRect(box.x + 0.5, box.y + 0.5, box.width - 1, box.height - 1);
        break;
      case "button": {
        ctx.fillStyle = colors.handleFill;
        ctx.strokeStyle = colors.handleStroke;
        ctx.fillRect(box.x, box.y, box.width, box.height);
        ctx.strokeRect(box.x + 0.5, box.y + 0.5, box.width - 1, box.height - 1);
        ctx.fillStyle = colors.handleStroke;
        const icon = adorner.click?.icon ?? "none";
        const text = adorner.click?.text ?? "";
        // An icon beside a text sits at the left; alone, each is centered.
        if (icon !== "none") {
          paintIcon(ctx, icon, text.length > 0 ? box.x + 9 : cx, cy);
        }

        paintText(ctx, text, icon !== "none" ? cx + 6 : cx, cy, view.zoom);
        break;
      }
      case "placeholder":
        // Filled: it may lie over the form's own content, and is read as a field to type in.
        ctx.fillStyle = colors.handleFill;
        ctx.fillRect(box.x, box.y, box.width, box.height);
        ctx.strokeStyle = colors.border;
        ctx.setLineDash([2, 2]);
        ctx.strokeRect(box.x + 0.5, box.y + 0.5, box.width - 1, box.height - 1);
        ctx.setLineDash([]);
        ctx.fillStyle = colors.border;
        paintText(ctx, adorner.text?.placeholder ?? "", cx, cy, view.zoom);
        break;
      default:
        break;
    }
  }
}

/**
 * Draws a drag adorner where it is dragged to, over what is on the overlay: a line (the adorner's own look, or a box
 * thinner than a grab) along its longer side, else a dashed box. <c>delta</c> is the clamped distance, in design units.
 */
export function paintAdornerDrag(ctx: GlyphCanvas, adorner: InputAdornerInfo, delta: Point, dpr: number, view: View = identityView): void {
  const at = adornerBox(adorner, view);
  const box = { ...at, x: at.x + delta.x * view.zoom, y: at.y + delta.y * view.zoom };
  ctx.setTransform(dpr, 0, 0, dpr, 0, 0);
  ctx.lineWidth = 1;
  if (adorner.look === "line" || Math.min(box.width, box.height) < minHitSize) {
    ctx.fillStyle = snapLineColors.edge;
    if (box.width >= box.height) {
      ctx.fillRect(box.x, Math.floor(box.y + box.height / 2), box.width, 1);
    } else {
      ctx.fillRect(Math.floor(box.x + box.width / 2), box.y, 1, box.height);
    }

    return;
  }

  ctx.strokeStyle = snapLineColors.edge;
  ctx.setLineDash([3, 2]);
  ctx.strokeRect(box.x + 0.5, box.y + 0.5, Math.max(0, box.width - 1), Math.max(0, box.height - 1));
  ctx.setLineDash([]);
}

/** An adorner's menu as the page's context menu shows it; <c>run</c> gets the id of the item chosen. */
export function adornerMenu(entries: readonly AdornerMenuEntry[], run: (itemId: string) => void): MenuEntry[] {
  return entries.map((entry): MenuEntry => {
    if (entry.separator) {
      return "separator";
    }

    return {
      label: entry.label,
      enabled: entry.enabled,
      ...(entry.checked ? { checked: true } : {}),
      ...(entry.items && entry.items.length > 0 ? { items: adornerMenu(entry.items, run) } : { run: () => run(entry.id) }),
    };
  });
}

/**
 * The painted adorners (the glyph layer's rectangles, design units) to hide while components are dragged: those of
 * the dragged components, and those lying inside one of them (its children's). <c>dragged</c> holds each dragged
 * component's bounds when the drag began.
 */
export function hiddenLayerBoxes(glyphs: readonly Glyph[], dragged: ReadonlyMap<string, Box>): Box[] {
  const starts = [...dragged.values()];
  return glyphs
    .filter((g) => g.kind === "adorner" && (dragged.has(g.componentId) || starts.some((s) => contains(s, g.rect.x + g.rect.width / 2, g.rect.y + g.rect.height / 2))))
    .map((g) => ({ ...g.rect }));
}

/**
 * A design-unit box in the glyph layer's device pixels (the layer is rendered at <c>scale</c> from the surface's
 * origin and moved by <c>scroll</c> device pixels), grown to whole pixels so that nothing of it is left.
 */
export function layerBox(box: Box, scale: number, scroll: Point): Box {
  const left = Math.floor(box.x * scale - scroll.x);
  const top = Math.floor(box.y * scale - scroll.y);
  return { x: left, y: top, width: Math.ceil((box.x + box.width) * scale - scroll.x) - left, height: Math.ceil((box.y + box.height) * scale - scroll.y) - top };
}
