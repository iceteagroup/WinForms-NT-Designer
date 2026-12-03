// Drop slots (protocol version 19, "drag/begin"): the places a drop target offers what is dragged over it, each with
// the area that selects it and the mark drawn while it does (a bar between two neighbours, a box around a place).
// The server says where they are; this module finds the slot under the pointer, draws its mark, and names the slot in
// the commit. It knows slots and marks, not what they stand for. No DOM.

import type { DesignRect, DesignSize, DragCommitParams, DragPackage, DropSlotInfo, DropTarget, GridSettings, SnapLine } from "../../protocol-ts/src/protocol.generated";
import { snap, snapToGrid } from "./snap";
import { identityView, snapLineColors, type GlyphCanvas, type View } from "./glyphs";

export interface Point {
  x: number;
  y: number;
}

/** The slot a drop would land in: its target, its index there, and the mark to draw. */
export interface DropSlotHit {
  targetId: string;
  index: number;
  mark: DesignRect;
}

/** A mark whose shorter side is at most this (design units), and at most half its longer side, is a bar: an insertion mark between two neighbours. */
export const barSize = 4;

/** A bar is drawn at least this thick (CSS pixels), at every zoom. */
export const minBarThickness = 2;

function holds(rect: DesignRect, point: Point): boolean {
  return point.x >= rect.x && point.x < rect.x + rect.width && point.y >= rect.y && point.y < rect.y + rect.height;
}

/**
 * The drop target under a point: the smallest one that accepts children and contains it. Of several of that size (a
 * container that fills its parent, containers stacked on each other) it is the last: the server lists a target after
 * the ones it is on top of (a parent before what is inside it, siblings back to front).
 */
export function targetAt(targets: readonly DropTarget[], point: Point): DropTarget | null {
  let found: DropTarget | null = null;
  let area = Infinity;
  for (const target of targets) {
    const b = target.bounds;
    if (target.acceptsChildren && holds(b, point) && b.width * b.height <= area) {
      area = b.width * b.height;
      found = target;
    }
  }

  return found;
}

/** The slot of a target under a point: the first, in the order sent, whose area holds it (areas may overlap). */
export function slotAt(target: DropTarget | null | undefined, point: Point): DropSlotInfo | null {
  return target?.slots?.find((slot) => holds(slot.area, point)) ?? null;
}

/** The slot a drop at <c>point</c> into the target <c>targetId</c> lands in, or null (no target, or it offers none there). */
export function dropSlotAt(targets: readonly DropTarget[], targetId: string | null, point: Point): DropSlotHit | null {
  if (targetId === null) {
    return null;
  }

  const slot = slotAt(targets.find((t) => t.componentId === targetId), point);
  return slot === null ? null : { targetId, index: slot.index, mark: slot.mark };
}

/**
 * Whether a target showed this drag where a drop may go: it then takes a drop in one of its slots only (a drop
 * where no mark was shown would land somewhere the user was not shown).
 */
export function offersSlots(targets: readonly DropTarget[], targetId: string | null): boolean {
  return targetId !== null && (targets.find((t) => t.componentId === targetId)?.slots?.length ?? 0) > 0;
}

/** The parameters of <c>drag/commit</c> with the slot the drop landed in, when there is one. */
export function withSlot(params: DragCommitParams, slot: DropSlotHit | null): DragCommitParams {
  return slot === null ? params : { ...params, slot: { targetId: slot.targetId, index: slot.index } };
}

/** Whether a mark is a bar rather than a box: thin, and at least twice as long as it is thin (a small place is a box). */
export function isBar(mark: DesignRect): boolean {
  const thin = Math.min(mark.width, mark.height);
  return thin <= barSize && Math.max(mark.width, mark.height) >= 2 * thin;
}

/** A mark as text (<c>x,y,width,height</c>, design units), for the overlay's <c>data-mark</c>. */
export function markText(mark: DesignRect): string {
  return `${mark.x},${mark.y},${mark.width},${mark.height}`;
}

/** Whether two marks (or none) are the same. */
export function sameMark(a: DesignRect | null, b: DesignRect | null): boolean {
  return a === b || (a !== null && b !== null && a.x === b.x && a.y === b.y && a.width === b.width && a.height === b.height);
}

/**
 * Draws a slot's mark over what is there, in the snaplines' color: a bar as a filled line with a cap at each end (at
 * least {@link minBarThickness} CSS pixels thick), a box as a frame two pixels wide. The canvas' colors and line
 * width are left as they were.
 */
export function paintDropMark(ctx: GlyphCanvas, mark: DesignRect, dpr: number, view: View = identityView): void {
  const x = Math.round(mark.x * view.zoom - view.scrollX);
  const y = Math.round(mark.y * view.zoom - view.scrollY);
  const width = Math.round(mark.width * view.zoom);
  const height = Math.round(mark.height * view.zoom);
  const before = { stroke: ctx.strokeStyle, fill: ctx.fillStyle, lineWidth: ctx.lineWidth };
  ctx.setTransform(dpr, 0, 0, dpr, 0, 0);
  ctx.setLineDash([]);
  if (!isBar(mark)) {
    ctx.strokeStyle = snapLineColors.edge;
    ctx.lineWidth = 2;
    ctx.strokeRect(x + 1, y + 1, Math.max(0, width - 2), Math.max(0, height - 2));
    ctx.strokeStyle = before.stroke;
    ctx.lineWidth = before.lineWidth;
    return;
  }

  ctx.fillStyle = snapLineColors.edge;
  const cap = 2;
  if (mark.width <= mark.height) {
    const thick = Math.max(minBarThickness, width);
    const left = x + Math.round((width - thick) / 2);
    ctx.fillRect(left, y, thick, height);
    ctx.fillRect(left - cap, y, thick + 2 * cap, 1);
    ctx.fillRect(left - cap, y + height - 1, thick + 2 * cap, 1);
  } else {
    const thick = Math.max(minBarThickness, height);
    const top = y + Math.round((height - thick) / 2);
    ctx.fillRect(x, top, width, thick);
    ctx.fillRect(x, top - cap, 1, thick + 2 * cap);
    ctx.fillRect(x + width - 1, top - cap, 1, thick + 2 * cap);
  }

  ctx.fillStyle = before.fill;
}

/**
 * The marks of an item dragged in from outside the surface (a toolbox item: nothing of the design moves, and the drop
 * is an add, not a commit). The drop targets and their slots are asked once per drag (<c>drag/begin</c> with
 * <c>create</c>); until they arrive there is no mark.
 */
/** A toolbox item's outline over a container that places it where it is dropped: snapped, with the lines met. */
export interface CreatePreview {
  box: { x: number; y: number; width: number; height: number };
  met: SnapLine[];
  targetId: string;
  /** The target's lines: what the met lines' spans are read from. */
  lines: readonly SnapLine[];
}

/** The id the new control's own lines carry (it has none yet). */
export const newItemId = "$new";

/**
 * The outline of a new control of <c>size</c> whose top-left corner is dragged at <c>point</c> over <c>targets</c>, or
 * null over a target that shows slots or gives no lines (the mark is the preview there). Its edges snap to the
 * target's lines within <c>threshold</c> design units; with Snap to Grid its corner goes to the target's grid, a line
 * met winning in its orientation (as a move does). <c>free</c>: Alt held, nothing snaps.
 */
export function createPreview(targets: readonly DropTarget[], size: DesignSize, grid: GridSettings, point: Point, threshold: number, free = false): CreatePreview | null {
  const target = targetAt(targets, point);
  if (target === null || target.slots !== undefined || target.snapLines === undefined) {
    return null;
  }

  const box = { x: Math.round(point.x), y: Math.round(point.y), width: size.width, height: size.height };
  if (free) {
    return { box, met: [], targetId: target.componentId, lines: target.snapLines };
  }

  const own: SnapLine[] = [
    { componentId: newItemId, orientation: "vertical", offset: box.x, type: "left" },
    { componentId: newItemId, orientation: "vertical", offset: box.x + box.width, type: "right" },
    { componentId: newItemId, orientation: "horizontal", offset: box.y, type: "top" },
    { componentId: newItemId, orientation: "horizontal", offset: box.y + box.height, type: "bottom" },
  ];
  const snapped = snap(own, target.snapLines, 0, 0, threshold);
  let { dx, dy } = snapped;
  if (grid.snapToGrid) {
    const onGrid = snapToGrid(box, null, 0, 0, { x: target.bounds.x, y: target.bounds.y }, grid.size);
    dx = snapped.met.some((l) => l.orientation === "vertical") ? dx : onGrid.dx;
    dy = snapped.met.some((l) => l.orientation === "horizontal") ? dy : onGrid.dy;
  }

  return { box: { ...box, x: box.x + dx, y: box.y + dy }, met: snapped.met, targetId: target.componentId, lines: target.snapLines };
}

export class CreateDrag {
  private item: string | null = null;
  private targets: readonly DropTarget[] | null = null;
  private size: DesignSize | null = null;
  private grid: GridSettings | null = null;
  private serial = 0;

  constructor(private readonly begin: (itemId: string) => Promise<DragPackage>) {}

  /**
   * The mark for <c>itemId</c> dragged at <c>point</c> (design units), or null. <c>onReady</c> is called when the
   * targets of a drag that just began have arrived: ask again then.
   */
  over(itemId: string, point: Point, onReady: () => void): DesignRect | null {
    if (this.item !== itemId) {
      this.item = itemId;
      this.targets = null;
      const serial = ++this.serial;
      void this.begin(itemId)
        .then((pkg) => {
          if (serial === this.serial) {
            this.targets = pkg.dropTargets;
            this.size = pkg.itemSize ?? null;
            this.grid = pkg.grid;
            onReady();
          }
        })
        // A server that does not answer drags of new items: no mark.
        .catch(() => undefined);
    }

    if (this.targets === null) {
      return null;
    }

    return dropSlotAt(this.targets, targetAt(this.targets, point)?.componentId ?? null, point)?.mark ?? null;
  }

  /** The outline at <c>point</c> of the item being dragged (after <c>over</c>), or null (see <c>createPreview</c>). */
  preview(point: Point, threshold: number, free = false): CreatePreview | null {
    return this.targets === null || this.size === null || this.grid === null ? null : createPreview(this.targets, this.size, this.grid, point, threshold, free);
  }

  /** The drag ended (dropped, left or cancelled): the next one asks again. */
  end(): void {
    this.item = null;
    this.targets = null;
    this.size = null;
    this.grid = null;
    this.serial++;
  }
}
