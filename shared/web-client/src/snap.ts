// Snapping during a drag (Phase 5.2). The server sends the lines with the drag package: the dragged control's
// own lines (its id) and the lines they may snap to. The client moves the own lines with the pointer and snaps when one
// comes within the threshold of a line it may meet. Pure functions, no DOM.

import type { SnapLine } from "../../protocol-ts/src/protocol.generated";
import type { Box } from "./glyphs";

/** Snapping distance in screen pixels; divide by the zoom for design units. */
export const snapThresholdPx = 8;

type Edge = "left" | "right" | "top" | "bottom";

/**
 * Whether a dragged control's own line may snap to a target line: an edge to the same edge of another control, an edge
 * to a margin or padding line made for that edge (filter <c>margin.left</c>: the dragged left edge), a baseline to a
 * baseline.
 */
export function canMeet(own: SnapLine, target: SnapLine): boolean {
  if (own.orientation !== target.orientation) {
    return false;
  }

  // A custom snap line of the form meets every edge of its orientation.
  if (target.filter === "guide") {
    return own.type !== "baseline";
  }

  if (own.type === "baseline") {
    return target.type === "baseline";
  }

  const edge = own.type as Edge;
  return target.filter === undefined ? target.type === edge : target.filter === `margin.${edge}` || target.filter === `padding.${edge}`;
}

export interface SnapResult {
  /** The pointer delta after snapping, in design units. */
  dx: number;
  dy: number;
  /** The target lines met after snapping (drawn on the overlay). */
  met: SnapLine[];
}

const priorityRank = { low: 0, medium: 1, high: 2 } as const;

/** A line's priority as a number (low 0, medium 1, high 2); a line without one is medium. */
export function priorityOf(line: SnapLine): number {
  return priorityRank[line.priority ?? "medium"];
}

/** Lines no farther than this (design units) beyond the nearest one are as near: the priority chooses among them. */
export const snapTieDistance = 1;

/** The form's custom snap lines as lines a drag snaps to: every edge meets them, and they are of high priority. */
export function guideSnapLines(lines: readonly { orientation: "vertical" | "horizontal"; offset: number }[]): SnapLine[] {
  return lines.map((l) => ({ componentId: "$guide", orientation: l.orientation, offset: l.offset, type: l.orientation, filter: "guide", priority: "high" }));
}

/** How near a custom snap line on the surface a press must be to take it (CSS pixels). */
const guideGrabPx = 3;

/** The custom snap line under a point (design units), or null: of two that cross there, the nearer. */
export function guideAt(lines: readonly SnapLine[], at: { x: number; y: number }, zoom: number): SnapLine | null {
  let found: SnapLine | null = null;
  let nearest = guideGrabPx / zoom;
  for (const line of lines) {
    const distance = Math.abs(line.offset - (line.orientation === "vertical" ? at.x : at.y));
    if (distance < nearest || (found === null && distance === nearest)) {
      found = line;
      nearest = distance;
    }
  }

  return found;
}

/**
 * Snaps a drag delta. <c>own</c> are the dragged control's lines at the start, <c>moves</c> says which of them follow
 * the pointer (all for a move; the dragged edges for a resize). Each orientation snaps to one line within
 * <c>threshold</c> design units: the nearest. The priority only breaks ties: among the lines no more than
 * <c>snapTieDistance</c> farther than the nearest, the highest priority is taken, then the nearer. (A higher priority
 * taken before the distance would make an edge beside a margin, padding or baseline line unreachable.)
 */
export function snap(own: readonly SnapLine[], targets: readonly SnapLine[], dx: number, dy: number, threshold: number, moves: (line: SnapLine) => boolean = () => true): SnapResult {
  const best = { vertical: Infinity, horizontal: Infinity };
  const candidates: { orientation: "vertical" | "horizontal"; distance: number; priority: number }[] = [];
  for (const line of own) {
    if (!moves(line)) {
      continue;
    }

    const shift = line.orientation === "vertical" ? dx : dy;
    for (const target of targets) {
      if (!canMeet(line, target)) {
        continue;
      }

      const distance = target.offset - (line.offset + shift);
      if (Math.abs(distance) > threshold) {
        continue;
      }

      candidates.push({ orientation: line.orientation, distance, priority: priorityOf(target) });
    }
  }

  for (const orientation of ["vertical", "horizontal"] as const) {
    const near = candidates.filter((c) => c.orientation === orientation);
    const nearest = Math.min(...near.map((c) => Math.abs(c.distance)));
    let rank = -1;
    for (const c of near) {
      if (Math.abs(c.distance) > nearest + snapTieDistance) {
        continue;
      }

      if (c.priority > rank || (c.priority === rank && Math.abs(c.distance) < Math.abs(best[orientation]))) {
        best[orientation] = c.distance;
        rank = c.priority;
      }
    }
  }

  const sdx = dx + (Number.isFinite(best.vertical) ? best.vertical : 0);
  const sdy = dy + (Number.isFinite(best.horizontal) ? best.horizontal : 0);
  const met = targets.filter((target) =>
    own.some((line) => moves(line) && canMeet(line, target) && Math.abs(target.offset - (line.offset + (line.orientation === "vertical" ? sdx : sdy))) < 0.5),
  );
  return { dx: sdx, dy: sdy, met };
}

/** The edges a resize handle moves (n, ne, e, se, s, sw, w, nw). */
export function handleEdges(handle: string): Set<Edge> {
  const edges = new Set<Edge>();
  if (handle.includes("n")) edges.add("top");
  if (handle.includes("s")) edges.add("bottom");
  if (handle.includes("w")) edges.add("left");
  if (handle.includes("e")) edges.add("right");
  return edges;
}

/** A box resized by a handle and a delta, at least <c>min</c> wide and high (the opposite edges stay). */
export function resizeBox(start: Box, handle: string, dx: number, dy: number, minWidth = 1, minHeight = 1): Box {
  const edges = handleEdges(handle);
  let { x, y, width, height } = start;
  if (edges.has("right")) width = Math.max(minWidth, start.width + dx);
  if (edges.has("bottom")) height = Math.max(minHeight, start.height + dy);
  if (edges.has("left")) {
    width = Math.max(minWidth, start.width - dx);
    x = start.x + start.width - width;
  }

  if (edges.has("top")) {
    height = Math.max(minHeight, start.height - dy);
    y = start.y + start.height - height;
  }

  return { x, y, width, height };
}

/** The rectangle between two points, whatever the direction of the drag. */
export function boxBetween(a: { x: number; y: number }, b: { x: number; y: number }): Box {
  return { x: Math.min(a.x, b.x), y: Math.min(a.y, b.y), width: Math.abs(a.x - b.x), height: Math.abs(a.y - b.y) };
}

/** The p-th percentile (0 to 100) of the samples, nearest rank; 0 for none. */
export function percentile(samples: readonly number[], p: number): number {
  if (samples.length === 0) {
    return 0;
  }

  const sorted = [...samples].sort((a, b) => a - b);
  return sorted[Math.min(sorted.length - 1, Math.max(0, Math.ceil((p / 100) * sorted.length) - 1))]!;
}

/**
 * Snap to Grid (Phase 7.3): the move, or the moved edges of a resize, land on the grid of the container (its client
 * area's origin, every <c>size</c> design units). Returns the snapped offsets.
 */
export function snapToGrid(start: Box, handle: string | null, dx: number, dy: number, origin: { x: number; y: number }, size: number): { dx: number; dy: number } {
  const round = (value: number, o: number) => o + Math.round((value - o) / size) * size;
  if (handle === null) {
    return { dx: round(start.x + dx, origin.x) - start.x, dy: round(start.y + dy, origin.y) - start.y };
  }

  const edges = handleEdges(handle);
  let x = dx;
  let y = dy;
  if (edges.has("left")) {
    x = round(start.x + dx, origin.x) - start.x;
  } else if (edges.has("right")) {
    x = round(start.x + start.width + dx, origin.x) - (start.x + start.width);
  }

  if (edges.has("top")) {
    y = round(start.y + dy, origin.y) - start.y;
  } else if (edges.has("bottom")) {
    y = round(start.y + start.height + dy, origin.y) - (start.y + start.height);
  }

  return { dx: x, dy: y };
}

/**
 * The span of a met line along its orientation: from the dragged boxes to the control it belongs to, as
 * Visual Studio draws a snapline between the controls it aligns. The control's extent is read from its own edge lines
 * (a vertical line spans its top to its bottom). A guide, or a line of a control without edge lines (the root's
 * padding), spans nothing: undefined, drawn across the view.
 */
export function lineSpan(line: SnapLine, all: readonly SnapLine[], dragged: readonly Box[]): { from: number; to: number } | undefined {
  if (line.filter === "guide" || dragged.length === 0) {
    return undefined;
  }

  const across = line.orientation === "vertical" ? ["top", "bottom"] : ["left", "right"];
  const edges = all.filter((l) => l.componentId === line.componentId && l.filter === undefined && across.includes(l.type)).map((l) => l.offset);
  if (edges.length < 2) {
    return undefined;
  }

  const starts = dragged.map((b) => (line.orientation === "vertical" ? b.y : b.x));
  const ends = dragged.map((b) => (line.orientation === "vertical" ? b.y + b.height : b.x + b.width));
  return { from: Math.min(...edges, ...starts), to: Math.max(...edges, ...ends) };
}
