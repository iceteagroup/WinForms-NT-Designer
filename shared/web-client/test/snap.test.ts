import { describe, expect, it } from "vitest";
import type { SnapLine } from "../../protocol-ts/src/protocol.generated";
import { boxBetween, canMeet, guideAt, guideSnapLines, lineSpan, percentile, priorityOf, resizeBox, snap, snapToGrid } from "../src/snap";

const v = (componentId: string, offset: number, type: SnapLine["type"], filter?: string): SnapLine =>
  filter === undefined ? { componentId, orientation: "vertical", offset, type } : { componentId, orientation: "vertical", offset, type, filter };
const h = (componentId: string, offset: number, type: SnapLine["type"], filter?: string): SnapLine =>
  filter === undefined ? { componentId, orientation: "horizontal", offset, type } : { componentId, orientation: "horizontal", offset, type, filter };

// The dragged button at x 100..175, y 50..73, baseline 66.
const own = [v("me", 100, "left"), v("me", 175, "right"), h("me", 50, "top"), h("me", 73, "bottom"), h("me", 66, "baseline")];

describe("canMeet", () => {
  it("pairs an edge with the same edge, and margin or padding lines made for that edge", () => {
    expect(canMeet(own[0]!, v("b", 0, "left"))).toBe(true);
    expect(canMeet(own[0]!, v("b", 0, "right"))).toBe(false);
    expect(canMeet(own[0]!, v("b", 0, "right", "margin.left"))).toBe(true);
    expect(canMeet(own[1]!, v("b", 0, "left", "margin.right"))).toBe(true);
    expect(canMeet(own[1]!, v("b", 0, "left", "margin.left"))).toBe(false);
    expect(canMeet(own[0]!, v("form", 0, "left", "padding.left"))).toBe(true);
  });

  it("pairs baselines only with baselines, and never across orientations", () => {
    expect(canMeet(own[4]!, h("b", 0, "baseline"))).toBe(true);
    expect(canMeet(own[4]!, h("b", 0, "top"))).toBe(false);
    expect(canMeet(own[2]!, h("b", 0, "baseline"))).toBe(false);
    expect(canMeet(own[0]!, h("b", 0, "left"))).toBe(false);
  });
});

describe("snap", () => {
  it("snaps an edge within the threshold and reports the line met", () => {
    const targets = [v("b", 110, "left")];
    const result = snap(own, targets, 6, 0, 8);
    expect(result.dx).toBe(10);
    expect(result.met).toEqual(targets);
  });

  it("leaves the delta alone beyond the threshold", () => {
    expect(snap(own, [v("b", 120, "left")], 6, 0, 8)).toEqual({ dx: 6, dy: 0, met: [] });
  });

  it("takes the nearest line per orientation, margins and baselines included", () => {
    const targets = [v("b", 181, "left", "margin.right"), v("c", 109, "left"), h("label", 70, "baseline")];
    const result = snap(own, targets, 4, 3, 8);
    expect(result.dx).toBe(6); // right edge 179 meets the margin line at 181 (2 away; the left line at 109 is 5 away)
    expect(result.dy).toBe(4); // baseline 69 meets 70
    expect(result.met.map((l) => l.componentId).sort()).toEqual(["b", "label"]);
  });

  it("moves only the dragged edges of a resize", () => {
    const result = snap(own, [v("b", 102, "left"), v("c", 180, "right")], 3, 0, 8, (l) => l.type === "right");
    expect(result.dx).toBe(5);
    expect(result.met).toEqual([v("c", 180, "right")]);
  });
});

describe("snap priorities", () => {
  const high = (line: SnapLine): SnapLine => ({ ...line, priority: "high" });
  const low = (line: SnapLine): SnapLine => ({ ...line, priority: "low" });

  it("takes the nearest line whatever the priorities", () => {
    // The left edge at 104: a sibling's left edge 1 away (medium), a margin line 5 away (high).
    const edge = v("c", 105, "left");
    const result = snap(own, [edge, high(v("b", 109, "right", "margin.left"))], 4, 0, 8);
    expect(result.dx).toBe(5);
    expect(result.met).toEqual([edge]);
  });

  it("lets the priority break a tie: lines within a unit of the nearest are as near", () => {
    // The left edge at 104: an edge 2 away, a margin line 3 away. The margin line wins.
    const margin = high(v("b", 107, "right", "margin.left"));
    expect(snap(own, [v("c", 106, "left"), margin], 4, 0, 8)).toEqual({ dx: 7, dy: 0, met: [margin] });
    // At the same distance on either side too.
    expect(snap(own, [v("c", 102, "left"), high(v("b", 106, "right", "margin.left"))], 4, 0, 8).dx).toBe(6);
    // A unit and a half farther is not a tie.
    expect(snap(own, [v("c", 106, "left"), high(v("b", 107.5, "right", "margin.left"))], 4, 0, 8).dx).toBe(6);
  });

  it("keeps a sibling's edge reachable beside the form's padding line", () => {
    // A sibling's left edge at 105 and the padding line at 109: wherever the pointer is nearer the edge, the edge wins.
    const targets = [v("c", 105, "left"), high(v("form", 109, "left", "padding.left"))];
    for (const dx of [0, 2, 4, 5, 5.5]) {
      expect(snap(own, targets, dx, 0, 8).dx).toBe(5);
    }

    // Nearer the padding line, or within a unit of the middle, the padding line.
    for (const dx of [6.5, 7, 8, 9, 12]) {
      expect(snap(own, targets, dx, 0, 8).dx).toBe(9);
    }
  });

  it("keeps a sibling's top reachable beside a baseline", () => {
    // The top at 52 is 1 from a sibling's top at 53, the baseline at 68 is 4 from a label's at 72: the top.
    const top = h("c", 53, "top");
    const baseline = high(h("label", 72, "baseline"));
    expect(snap(own, [top, baseline], 0, 2, 8)).toEqual({ dx: 0, dy: 3, met: [top] });
    // On the top exactly, a baseline two away does not pull the control off it.
    expect(snap(own, [h("c", 52, "top"), high(h("label", 70, "baseline"))], 0, 2, 8).dy).toBe(2);
    // Both a unit away, on either side: the baseline.
    expect(snap(own, [h("c", 51, "top"), high(h("label", 69, "baseline"))], 0, 2, 8).dy).toBe(3);
  });

  it("takes the nearer of equal priorities, also in a tie", () => {
    const near = high(v("b", 106, "right", "margin.left"));
    expect(snap(own, [high(v("c", 99, "left", "padding.left")), near], 4, 0, 8)).toEqual({ dx: 6, dy: 0, met: [near] });
    expect(snap(own, [high(v("c", 107, "left", "padding.left")), near], 4, 0, 8).dx).toBe(6);
  });

  it("reads an absent priority as medium", () => {
    const edge = v("c", 107, "left");
    expect(priorityOf(edge)).toBe(priorityOf({ ...edge, priority: "medium" }));
    // In a tie: over a low line, under a high one.
    expect(snap(own, [low(v("b", 106.5, "left")), edge], 4, 0, 8).dx).toBe(7);
    expect(snap(own, [high(v("b", 108, "left")), edge], 4, 0, 8).dx).toBe(8);
  });

  it("ignores a line beyond the threshold, and decides each orientation alone", () => {
    const result = snap(own, [high(v("b", 120, "right", "margin.left")), v("c", 105, "left"), high(h("d", 51.5, "top", "padding.top")), h("e", 51, "top")], 4, 0, 8);
    expect(result.dx).toBe(5);
    expect(result.dy).toBe(1.5);
    // A high line just out of reach is not in the tie of one just within it.
    expect(snap(own, [v("c", 112, "left"), high(v("b", 112.5, "left"))], 4, 0, 8).dx).toBe(12);
  });

  it("gives the form's snap lines a high priority, and lets every edge meet them", () => {
    const [guide] = guideSnapLines([{ orientation: "vertical", offset: 107 }]);
    expect(guide).toEqual({ componentId: "$guide", orientation: "vertical", offset: 107, type: "vertical", filter: "guide", priority: "high" });
    expect(priorityOf(guide!)).toBe(2);
    // In a tie with a sibling's edge the form's line wins.
    expect(snap(own, [v("c", 106, "left"), guide!], 4, 0, 8).dx).toBe(7);
  });
});

describe("resizeBox", () => {
  const start = { x: 10, y: 20, width: 75, height: 23 };

  it("moves the edges of the handle and keeps the opposite ones", () => {
    expect(resizeBox(start, "se", 10, 5)).toEqual({ x: 10, y: 20, width: 85, height: 28 });
    expect(resizeBox(start, "nw", 5, 3)).toEqual({ x: 15, y: 23, width: 70, height: 20 });
    expect(resizeBox(start, "e", 10, 99)).toEqual({ x: 10, y: 20, width: 85, height: 23 });
  });

  it("never goes below the minimum size", () => {
    expect(resizeBox(start, "w", 200, 0)).toEqual({ x: 84, y: 20, width: 1, height: 23 });
  });
});

describe("helpers", () => {
  it("normalizes a rubber band and takes percentiles", () => {
    expect(boxBetween({ x: 50, y: 10 }, { x: 20, y: 40 })).toEqual({ x: 20, y: 10, width: 30, height: 30 });
    expect(percentile([5, 1, 3, 2, 4], 50)).toBe(3);
    expect(percentile([5, 1, 3, 2, 4], 95)).toBe(5);
    expect(percentile([], 95)).toBe(0);
  });
});

describe("snap to grid", () => {
  const start = { x: 13, y: 21, width: 75, height: 23 };

  it("moves the box onto the container's grid", () => {
    expect(snapToGrid(start, null, 10, 5, { x: 0, y: 0 }, 8)).toEqual({ dx: 11, dy: 3 });
    // The grid starts at the container's client origin.
    expect(snapToGrid(start, null, 0, 0, { x: 4, y: 4 }, 8)).toEqual({ dx: -1, dy: -1 });
  });

  it("snaps only the edges a resize moves", () => {
    // The right edge (13 + 75 + 6 = 94) goes to 96; the top does not move.
    expect(snapToGrid(start, "e", 6, 3, { x: 0, y: 0 }, 8)).toEqual({ dx: 8, dy: 3 });
    // The top-left corner: both edges on the grid.
    expect(snapToGrid(start, "nw", -2, -2, { x: 0, y: 0 }, 8)).toEqual({ dx: -5, dy: -5 });
  });
});

describe("custom snap lines", () => {
  it("meet every edge of their orientation, and no baseline", async () => {
    const { canMeet, snap } = await import("../src/snap");
    const guide = { componentId: "$guide", orientation: "vertical" as const, offset: 100, type: "vertical" as const, filter: "guide" };
    const left = { componentId: "a", orientation: "vertical" as const, offset: 90, type: "left" as const };
    const right = { componentId: "a", orientation: "vertical" as const, offset: 150, type: "right" as const };
    const top = { componentId: "a", orientation: "horizontal" as const, offset: 10, type: "top" as const };
    expect(canMeet(left, guide)).toBe(true);
    expect(canMeet(right, guide)).toBe(true);
    expect(canMeet(top, guide)).toBe(false);
    expect(canMeet({ ...left, type: "baseline" }, guide)).toBe(false);
    // A left edge 7 units off the line, dragged 3 more toward it: snapped onto it.
    expect(snap([left], [guide], 3, 0, 8).dx).toBe(10);
  });
});

describe("lineSpan", () => {
  // A sibling at x 20..95, y 10..33.
  const sibling = [v("other", 20, "left"), v("other", 95, "right"), h("other", 10, "top"), h("other", 33, "bottom")];

  it("spans from the dragged boxes to the control the line belongs to", () => {
    expect(lineSpan(v("other", 20, "left"), sibling, [{ x: 20, y: 80, width: 75, height: 23 }])).toEqual({ from: 10, to: 103 });
    expect(lineSpan(h("other", 10, "top"), sibling, [{ x: 200, y: 10, width: 75, height: 23 }])).toEqual({ from: 20, to: 275 });
  });

  it("leaves a guide, and a line of a control without edges (a padding line), across the view", () => {
    expect(lineSpan(v("form", 9, "left", "guide"), sibling, [{ x: 9, y: 80, width: 75, height: 23 }])).toBeUndefined();
    expect(lineSpan(v("form", 9, "left", "padding.left"), sibling, [{ x: 9, y: 80, width: 75, height: 23 }])).toBeUndefined();
  });
});

describe("guideAt", () => {
  const lines = guideSnapLines([{ orientation: "vertical", offset: 100 }, { orientation: "horizontal", offset: 50 }]);

  it("takes the line within 3 screen pixels of the point, whatever the zoom", () => {
    expect(guideAt(lines, { x: 103, y: 0 }, 1)).toBe(lines[0]);
    expect(guideAt(lines, { x: 104, y: 0 }, 1)).toBeNull();
    expect(guideAt(lines, { x: 103, y: 0 }, 2)).toBeNull();
    expect(guideAt(lines, { x: 0, y: 44 }, 0.5)).toBe(lines[1]);
  });

  it("takes the nearer of two lines that cross there", () => {
    expect(guideAt(lines, { x: 102, y: 51 }, 1)).toBe(lines[1]);
    expect(guideAt(lines, { x: 101, y: 52 }, 1)).toBe(lines[0]);
  });
});
