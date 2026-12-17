// Selection glyphs on the overlay canvas: where they are on screen, which one
// is under the pointer, how they are drawn, and how a click changes the selection. Pure functions, no DOM.

import type { ComponentBounds, DragCommitParams, Glyph } from "../../protocol-ts/src/protocol.generated";

/** Grab handles keep this size on screen, in CSS pixels, at every zoom. */
export const handleSize = 7;

export interface Box {
  x: number;
  y: number;
  width: number;
  height: number;
}

/** How design units map to the overlay's CSS pixels: zoom, then the scroll offset (in CSS pixels). */
export interface View {
  zoom: number;
  scrollX: number;
  scrollY: number;
}

export const identityView: View = { zoom: 1, scrollX: 0, scrollY: 0 };

/** The padlock of a locked or read-only inherited control keeps this size on screen (CSS pixels), as a grab handle. */
export const lockSize = { width: 9, height: 11 };

/** A glyph's box on the overlay, in CSS pixels. Grab handles are centered on their point, at a constant size. */
export function glyphBox(glyph: Glyph, view: View = identityView): Box {
  const x = glyph.rect.x * view.zoom - view.scrollX;
  const y = glyph.rect.y * view.zoom - view.scrollY;
  if (glyph.kind === "grabHandle") {
    return { x: x - handleSize / 2, y: y - handleSize / 2, width: handleSize, height: handleSize };
  }

  if (glyph.kind === "lock") {
    // Over the top-left corner, as Visual Studio's locked handle.
    return { x: x - lockSize.width / 2, y: y - lockSize.height / 2, width: lockSize.width, height: lockSize.height };
  }

  if (glyph.kind === "inherited") {
    // A constant 8x8 at the control's client top-left: the badge marks the control, it does not scale with it.
    return { x, y, width: 8, height: 8 };
  }

  return { x, y, width: glyph.rect.width * view.zoom, height: glyph.rect.height * view.zoom };
}

function contains(box: Box, x: number, y: number): boolean {
  return x >= box.x && x < box.x + box.width && y >= box.y && y < box.y + box.height;
}

/**
 * The interactive glyph under a point (CSS pixels): the primary selection's grab handles first, then container move
 * glyphs. Borders are not interactive: a click inside a control is a hit-test on the server.
 */
export function glyphAt(glyphs: readonly Glyph[], x: number, y: number, view: View = identityView): Glyph | null {
  const order = (g: Glyph) => (g.kind === "grabHandle" ? (g.isPrimary ? 0 : 1) : 2);
  const candidates = glyphs.filter((g) => g.kind === "grabHandle" || g.kind === "containerMove" || g.kind === "smartTag").sort((a, b) => order(a) - order(b));
  return candidates.find((g) => contains(glyphBox(g, view), x, y)) ?? null;
}

/**
 * The inheritance glyph under a point (CSS pixels), for its tooltip ("Inherited control"): the topmost one, as the
 * glyphs are painted in order. Not interactive otherwise.
 */
export function inheritedGlyphAt(glyphs: readonly Glyph[], x: number, y: number, view: View = identityView): Glyph | null {
  for (let i = glyphs.length - 1; i >= 0; i--) {
    const glyph = glyphs[i]!;
    if (glyph.kind === "inherited" && contains(glyphBox(glyph, view), x, y)) {
      return glyph;
    }
  }

  return null;
}

/**
 * The inheritance badge as markup (the outline's and the tray's mark): the same drawing as the surface's, a
 * small framed box with a dotted outline behind it, at 8x8 CSS pixels.
 */
export function inheritedGlyphMarkup(title: string): string {
  const text = title.replace(/&/g, "&amp;").replace(/</g, "&lt;").replace(/"/g, "&quot;");
  return `<svg class="inherited-glyph" viewBox="0 0 8 8" width="8" height="8" aria-label="${text}" role="img"><title>${text}</title>`
    + `<path d="M2 0.5h1M4 0.5h1M6 0.5h1.5M7.5 2v1M7.5 4v1" stroke="currentColor" stroke-width="1" fill="none"/>`
    + `<rect x="0.5" y="2.5" width="5" height="5" fill="#ffffff" stroke="currentColor" stroke-width="1"/>`
    + `<rect x="1.5" y="3.5" width="3" height="1" fill="currentColor"/></svg>`;
}

/** Colors of the glyphs, from the theme. */
export interface GlyphColors {
  border: string;
  handleFill: string;
  handleStroke: string;
}

export const lightGlyphColors: GlyphColors = { border: "#3c3c3c", handleFill: "#ffffff", handleStroke: "#1e1e1e" };

/** The subset of a 2D context the glyphs need (a fake in tests). */
export interface GlyphCanvas {
  setTransform(a: number, b: number, c: number, d: number, e: number, f: number): void;
  clearRect(x: number, y: number, w: number, h: number): void;
  strokeRect(x: number, y: number, w: number, h: number): void;
  fillRect(x: number, y: number, w: number, h: number): void;
  setLineDash(segments: number[]): void;
  strokeStyle: string | CanvasGradient | CanvasPattern;
  fillStyle: string | CanvasGradient | CanvasPattern;
  lineWidth: number;
  /** Text, for the tab order's badges (absent in tests that draw no text). */
  font?: string;
  fillText?(text: string, x: number, y: number): void;
  /** How a text is placed at its point (the adorners' buttons center theirs). */
  textAlign?: CanvasTextAlign;
  textBaseline?: CanvasTextBaseline;
  /** Images, for the dragged controls' pictures (absent in tests that draw none). */
  drawImage?(image: CanvasImageSource, sx: number, sy: number, sw: number, sh: number, dx: number, dy: number, dw: number, dh: number): void;
  globalAlpha?: number;
}

/**
 * Draws the glyphs on a cleared overlay of <c>width</c> x <c>height</c> device pixels. Lines are 1 device-independent
 * pixel, placed on pixel centers. A secondary selection's handles are filled with the stroke color (Visual Studio's
 * distinction between the primary selection and the others).
 */
export function paintGlyphs(ctx: GlyphCanvas, glyphs: readonly Glyph[], dpr: number, width: number, height: number, colors: GlyphColors = lightGlyphColors, view: View = identityView): void {
  ctx.setTransform(1, 0, 0, 1, 0, 0);
  ctx.clearRect(0, 0, width, height);
  ctx.setTransform(dpr, 0, 0, dpr, 0, 0);
  ctx.lineWidth = 1;
  for (const glyph of glyphs) {
    const box = glyphBox(glyph, view);
    switch (glyph.kind) {
      case "selectionBorder":
        ctx.setLineDash(glyph.isPrimary ? [] : [2, 2]);
        ctx.strokeStyle = colors.border;
        ctx.strokeRect(box.x - 0.5, box.y - 0.5, box.width + 1, box.height + 1);
        ctx.setLineDash([]);
        break;
      case "grabHandle":
        ctx.fillStyle = glyph.isPrimary ? colors.handleFill : colors.handleStroke;
        ctx.strokeStyle = glyph.isPrimary ? colors.handleStroke : colors.handleFill;
        ctx.fillRect(box.x, box.y, box.width, box.height);
        ctx.strokeRect(box.x + 0.5, box.y + 0.5, box.width - 1, box.height - 1);
        break;
      case "smartTag":
        // A small box with a right-pointing arrow (the smart tag's familiar look).
        ctx.fillStyle = colors.handleFill;
        ctx.strokeStyle = colors.handleStroke;
        ctx.fillRect(box.x, box.y, box.width, box.height);
        ctx.strokeRect(box.x + 0.5, box.y + 0.5, box.width - 1, box.height - 1);
        ctx.fillStyle = colors.handleStroke;
        for (let i = 0; i < 4; i++) {
          ctx.fillRect(box.x + 5 + i, box.y + 4 + i, 1, box.height - 8 - 2 * i);
        }

        break;
      case "tabOrder":
        // The tab order's badge (Visual Studio's): the index on blue, at the control's top-left corner.
        ctx.fillStyle = "#1e64c8";
        ctx.fillRect(box.x, box.y, box.width, box.height);
        if (ctx.fillText) {
          ctx.fillStyle = "#ffffff";
          ctx.font = "11px system-ui, sans-serif";
          ctx.fillText(glyph.label ?? "", box.x + 3, box.y + box.height - 3);
        }

        break;
      case "containerMove":
        // A box with a four-headed arrow, as Visual Studio's move glyph.
        ctx.fillStyle = colors.handleFill;
        ctx.strokeStyle = colors.handleStroke;
        ctx.fillRect(box.x, box.y, box.width, box.height);
        ctx.strokeRect(box.x + 0.5, box.y + 0.5, box.width - 1, box.height - 1);
        paintMoveArrows(ctx, box, colors.handleStroke);
        break;
      case "inherited":
        paintInherited(ctx, box, colors);
        break;
      case "designBorder":
        // A borderless container's outline and a table's cell lines: dashed mid-gray, readable on light and
        // dark forms.
        ctx.setLineDash([2, 2]);
        ctx.strokeStyle = "#808080";
        ctx.strokeRect(box.x + 0.5, box.y + 0.5, Math.max(0, box.width - 1), Math.max(0, box.height - 1));
        ctx.setLineDash([]);
        break;
      case "lock":
        paintLock(ctx, box, colors);
        break;
      default:
        break;
    }
  }
}

/** The four-headed arrow inside the container move glyph (1-pixel strokes, centered). */
function paintMoveArrows(ctx: GlyphCanvas, box: Box, color: string): void {
  const cx = Math.floor(box.x + box.width / 2);
  const cy = Math.floor(box.y + box.height / 2);
  const reach = Math.max(3, Math.floor(Math.min(box.width, box.height) / 2) - 3);
  ctx.fillStyle = color;
  ctx.fillRect(cx - reach, cy, 2 * reach + 1, 1);
  ctx.fillRect(cx, cy - reach, 1, 2 * reach + 1);
  for (let i = 1; i <= 2; i++) {
    // The arrow heads: two pixels wider at each step back from the tip.
    ctx.fillRect(cx - i, cy - reach + i, 2 * i + 1, 1);
    ctx.fillRect(cx - i, cy + reach - i, 2 * i + 1, 1);
    ctx.fillRect(cx - reach + i, cy - i, 1, 2 * i + 1);
    ctx.fillRect(cx + reach - i, cy - i, 1, 2 * i + 1);
  }
}

/**
 * The inheritance glyph: a framed box with a bar, a dotted outline offset behind it (the base's copy), in the
 * selection border's color over the handle fill. Drawn here, at 8x8 CSS pixels.
 */
function paintInherited(ctx: GlyphCanvas, box: Box, colors: GlyphColors): void {
  const x = Math.round(box.x);
  const y = Math.round(box.y);
  ctx.fillStyle = colors.border;
  for (const dx of [2, 4, 6, 7]) {
    ctx.fillRect(x + dx, y, 1, 1);
  }

  for (const dy of [2, 4]) {
    ctx.fillRect(x + 7, y + dy, 1, 1);
  }

  ctx.fillStyle = colors.handleFill;
  ctx.fillRect(x + 1, y + 3, 4, 4);
  ctx.strokeStyle = colors.border;
  ctx.strokeRect(x + 0.5, y + 2.5, 5, 5);
  ctx.fillStyle = colors.border;
  ctx.fillRect(x + 1, y + 3, 4, 1);
}

/** The padlock: a shackle over a filled body, in the handle's colors. */
function paintLock(ctx: GlyphCanvas, box: Box, colors: GlyphColors): void {
  const x = Math.round(box.x);
  const y = Math.round(box.y);
  ctx.fillStyle = colors.handleFill;
  ctx.fillRect(x, y + 4, box.width, box.height - 4);
  ctx.strokeStyle = colors.handleStroke;
  ctx.strokeRect(x + 0.5, y + 4.5, box.width - 1, box.height - 5);
  // The shackle: an arch of 1-pixel strokes over the body.
  ctx.strokeRect(x + 2.5, y + 0.5, box.width - 5, 4);
  ctx.fillStyle = colors.handleStroke;
  ctx.fillRect(x + Math.floor(box.width / 2), y + 6, 1, 3);
}

export interface Selection {
  ids: string[];
  primary: string | null;
}

/**
 * The selection after a click on <c>hit</c> (null: outside the root, nothing changes). A plain click selects the
 * component (or makes it primary when it is already selected); with <c>toggle</c> (Ctrl or Shift) it is added or
 * removed. The root is never part of a multi-selection.
 */
export function selectionAfterClick(current: Selection, hit: string | null, toggle: boolean, root: string): Selection {
  if (hit === null) {
    return current;
  }

  if (!toggle) {
    return current.ids.includes(hit) ? { ids: current.ids, primary: hit } : { ids: [hit], primary: hit };
  }

  if (hit === root) {
    return current;
  }

  const others = current.ids.filter((id) => id !== root);
  if (others.includes(hit)) {
    const ids = others.filter((id) => id !== hit);
    return ids.length === 0 ? { ids: [root], primary: root } : { ids, primary: current.primary === hit ? ids[0]! : current.primary };
  }

  return { ids: [...others, hit], primary: hit };
}

/** The modifier keys of a press or a release that matter to a drag. */
export interface DragModifiers {
  ctrlKey: boolean;
  metaKey: boolean;
  shiftKey: boolean;
}

/** Whether Ctrl (Cmd) is held without Shift: a drag then copies, and a press may become that drag. */
export function copyModifier(modifiers: DragModifiers): boolean {
  return (modifiers.ctrlKey || modifiers.metaKey) && !modifiers.shiftKey;
}

/**
 * What a press on a control (<c>hit</c>, not the root) does. A plain press selects it and may drag the selection.
 * Shift toggles it at once and drags nothing. Ctrl (Cmd) on a control that is not selected adds it at once and may
 * drag the selection, as a copy; on a selected one the selection waits: a drag copies it, a release without a drag
 * takes the control out (<c>toggleOnClick</c>), so a Ctrl+click still toggles.
 */
export function pressOnControl(current: Selection, hit: string, modifiers: DragModifiers, root: string): { selection: Selection; mayDrag: boolean; toggleOnClick: boolean } {
  const toggle = modifiers.ctrlKey || modifiers.metaKey || modifiers.shiftKey;
  if (!toggle) {
    return { selection: selectionAfterClick(current, hit, false, root), mayDrag: true, toggleOnClick: false };
  }

  if (copyModifier(modifiers) && hit !== root && current.ids.includes(hit)) {
    return { selection: current, mayDrag: true, toggleOnClick: true };
  }

  const selection = selectionAfterClick(current, hit, true, root);
  return { selection, mayDrag: copyModifier(modifiers) && selection.ids.includes(hit), toggleOnClick: false };
}

/**
 * The parameters of <c>drag/commit</c>: the bounds, the new parent when there is one, and <c>copy</c> when Ctrl (Cmd)
 * is down at the release of a move (protocol 19; a resize never copies, and a move without it sends no flag).
 */
export function dragCommitParams(sessionId: string, bounds: ComponentBounds[], target: string | null, isMove: boolean, release: DragModifiers): DragCommitParams {
  const params: DragCommitParams = { sessionId, bounds };
  if (target !== null) {
    params.targetParentId = target;
  }

  if (isMove && copyModifier(release)) {
    params.copy = true;
  }

  return params;
}

export interface KeyLike {
  key: string;
  ctrlKey: boolean;
  metaKey: boolean;
  shiftKey: boolean;
  altKey: boolean;
}

/**
 * Whether a key event matches a shortcut such as <c>Ctrl+Z</c>, <c>Ctrl+Shift+Z</c> or <c>Delete</c>. Ctrl also
 * matches the Command key (macOS); letters match in either case.
 */
export function matchesShortcut(event: KeyLike, shortcut: string): boolean {
  const parts = shortcut.split("+");
  const key = parts.pop()!;
  const ctrl = parts.includes("Ctrl");
  const shift = parts.includes("Shift");
  const alt = parts.includes("Alt");
  return (event.ctrlKey || event.metaKey) === ctrl && event.shiftKey === shift && event.altKey === alt && event.key.toLowerCase() === key.toLowerCase();
}

/** Snapline colors: Visual Studio's blue for edges, margins and padding, magenta for text baselines. */
export const snapLineColors = { edge: "#0078d4", baseline: "#c239b3" };

export interface DrawnLine {
  orientation: "horizontal" | "vertical";
  offset: number;
  baseline: boolean;
  /** Where the line starts and ends along its orientation, in design units: absent, across the whole overlay. */
  from?: number;
  to?: number;
}

/** A dragged control's picture: the frame's pixels of its box at the start, drawn at its box now. */
export interface DragImage {
  source: CanvasImageSource;
  from: Box;
  to: Box;
  /** Drawn as it is, not see-through: a copy drag's controls, which stay where they are. */
  opaque?: boolean;
}

/** Whether <c>box</c> lies wholly within <c>outer</c> (design units). */
export function boxInside(box: Box, outer: Box): boolean {
  return box.x >= outer.x && box.y >= outer.y && box.x + box.width <= outer.x + outer.width && box.y + box.height <= outer.y + outer.height;
}

/**
 * Draws a drag in progress: the dragged controls' outlines at their new place (or the rubber band), and the snaplines
 * met, across the whole overlay.
 */
export function paintDrag(ctx: GlyphCanvas, outlines: readonly Box[], lines: readonly DrawnLine[], dpr: number, width: number, height: number, colors: GlyphColors = lightGlyphColors, view: View = identityView, images: readonly DragImage[] = [], designBorders: readonly Box[] = []): void {
  ctx.setTransform(1, 0, 0, 1, 0, 0);
  ctx.clearRect(0, 0, width, height);
  // The borderless containers' design borders stay shown under the drag, as the glyphs show them.
  if (designBorders.length > 0) {
    ctx.setTransform(dpr, 0, 0, dpr, 0, 0);
    ctx.lineWidth = 1;
    ctx.setLineDash([2, 2]);
    ctx.strokeStyle = "#808080";
    for (const b of designBorders) {
      ctx.strokeRect(b.x * view.zoom - view.scrollX + 0.5, b.y * view.zoom - view.scrollY + 0.5, Math.max(0, b.width * view.zoom - 1), Math.max(0, b.height * view.zoom - 1));
    }

    ctx.setLineDash([]);
    ctx.setTransform(1, 0, 0, 1, 0, 0);
  }

  // The controls' pictures move with the pointer, a little transparent, under their outlines. The frame canvas
  // is in device pixels of the same view as the overlay: the source box is the start's, placed as the overlay places it.
  if (ctx.drawImage && images.length > 0) {
    const alpha = ctx.globalAlpha ?? 1;
    ctx.globalAlpha = 0.75;
    for (const image of images) {
      ctx.globalAlpha = image.opaque ? alpha : 0.75;
      const place = (b: Box) => ({ x: (b.x * view.zoom - view.scrollX) * dpr, y: (b.y * view.zoom - view.scrollY) * dpr, width: b.width * view.zoom * dpr, height: b.height * view.zoom * dpr });
      const from = place(image.from);
      const to = place(image.to);
      if (from.width > 0 && from.height > 0) {
        ctx.drawImage(image.source, from.x, from.y, from.width, from.height, to.x, to.y, from.width, from.height);
      }
    }

    ctx.globalAlpha = alpha;
  }

  ctx.setTransform(dpr, 0, 0, dpr, 0, 0);
  ctx.lineWidth = 1;
  ctx.setLineDash([3, 2]);
  ctx.strokeStyle = colors.border;
  for (const box of outlines) {
    ctx.strokeRect(box.x * view.zoom - view.scrollX + 0.5, box.y * view.zoom - view.scrollY + 0.5, Math.max(0, box.width * view.zoom - 1), Math.max(0, box.height * view.zoom - 1));
  }

  ctx.setLineDash([]);
  paintSnapLines(ctx, lines, dpr, width, height, view);
}

/**
 * Draws a toolbox item's outline over what is there: the new control's box at its default size, dashed as a
 * move's outline, and the lines it meets.
 */
export function paintCreatePreview(ctx: GlyphCanvas, box: Box, lines: readonly DrawnLine[], dpr: number, colors: GlyphColors = lightGlyphColors, view: View = identityView): void {
  ctx.setTransform(dpr, 0, 0, dpr, 0, 0);
  ctx.lineWidth = 1;
  ctx.setLineDash([3, 2]);
  ctx.strokeStyle = colors.border;
  ctx.strokeRect(box.x * view.zoom - view.scrollX + 0.5, box.y * view.zoom - view.scrollY + 0.5, Math.max(0, box.width * view.zoom - 1), Math.max(0, box.height * view.zoom - 1));
  ctx.setLineDash([]);
  for (const line of lines) {
    ctx.fillStyle = line.baseline ? snapLineColors.baseline : snapLineColors.edge;
    if (line.orientation === "vertical") {
      const top = Math.round((line.from ?? box.y) * view.zoom - view.scrollY);
      const bottom = Math.round((line.to ?? box.y + box.height) * view.zoom - view.scrollY);
      ctx.fillRect(Math.round(line.offset * view.zoom - view.scrollX), top, 1, Math.max(1, bottom - top));
    } else {
      const left = Math.round((line.from ?? box.x) * view.zoom - view.scrollX);
      const right = Math.round((line.to ?? box.x + box.width) * view.zoom - view.scrollX);
      ctx.fillRect(left, Math.round(line.offset * view.zoom - view.scrollY), Math.max(1, right - left), 1);
    }
  }
}

/** Draws snaplines over what is there: those a drag meets (between the controls they align), or those flashed after a keyboard move. */
export function paintSnapLines(ctx: GlyphCanvas, lines: readonly DrawnLine[], dpr: number, width: number, height: number, view: View = identityView): void {
  ctx.setTransform(dpr, 0, 0, dpr, 0, 0);
  for (const line of lines) {
    ctx.fillStyle = line.baseline ? snapLineColors.baseline : snapLineColors.edge;
    // A segment between the controls it aligns, or across the overlay (a guide, a keyboard move's flash).
    if (line.orientation === "vertical") {
      const top = line.from === undefined ? 0 : Math.round(line.from * view.zoom - view.scrollY);
      const bottom = line.to === undefined ? height / dpr : Math.round(line.to * view.zoom - view.scrollY);
      ctx.fillRect(Math.round(line.offset * view.zoom - view.scrollX), top, 1, Math.max(1, bottom - top));
    } else {
      const left = line.from === undefined ? 0 : Math.round(line.from * view.zoom - view.scrollX);
      const right = line.to === undefined ? width / dpr : Math.round(line.to * view.zoom - view.scrollX);
      ctx.fillRect(left, Math.round(line.offset * view.zoom - view.scrollY), Math.max(1, right - left), 1);
    }
  }
}
