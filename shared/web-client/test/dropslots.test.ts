import { describe, expect, it } from "vitest";
import type { DragPackage, DropTarget } from "../../protocol-ts/src/protocol.generated";
import { CreateDrag, createPreview, newItemId, barSize, dropSlotAt, isBar, markText, offersSlots, paintDropMark, sameMark, slotAt, targetAt, withSlot } from "../src/dropslots";
import { snapLineColors, type GlyphCanvas } from "../src/glyphs";

const rect = (x: number, y: number, width: number, height: number) => ({ x, y, width, height });

/** A form with a row of three places (bars before each, and one after the last) and a grid of two cells. */
const targets: DropTarget[] = [
  { componentId: "form", bounds: rect(0, 0, 400, 300), acceptsChildren: true },
  {
    componentId: "row",
    bounds: rect(10, 10, 300, 40),
    acceptsChildren: true,
    slots: [
      // Two areas of one place are two slots: the first that holds the point wins.
      { index: 0, area: rect(10, 10, 300, 5), mark: rect(14, 15, 2, 30) },
      { index: 1, area: rect(10, 15, 50, 30), mark: rect(14, 15, 2, 30) },
      { index: 2, area: rect(10, 15, 150, 30), mark: rect(104, 15, 2, 30) },
      { index: 3, area: rect(10, 10, 300, 40), mark: rect(204, 15, 2, 30) },
    ],
  },
  {
    componentId: "grid",
    bounds: rect(10, 100, 200, 100),
    acceptsChildren: true,
    slots: [
      { index: 0, area: rect(10, 100, 100, 100), mark: rect(10, 100, 100, 100) },
      { index: 1, area: rect(110, 100, 100, 100), mark: rect(110, 100, 100, 100) },
    ],
  },
  { componentId: "label", bounds: rect(20, 220, 50, 20), acceptsChildren: false },
];

function fakeCanvas(): { ctx: GlyphCanvas; calls: string[] } {
  const calls: string[] = [];
  const ctx: GlyphCanvas = {
    setTransform: (a, _b, _c, d) => calls.push(`transform ${a},${d}`),
    clearRect: (x, y, w, h) => calls.push(`clear ${x},${y},${w},${h}`),
    strokeRect: (x, y, w, h) => calls.push(`stroke ${x},${y},${w},${h} ${String(ctx.strokeStyle)} ${ctx.lineWidth}`),
    fillRect: (x, y, w, h) => calls.push(`fill ${x},${y},${w},${h} ${String(ctx.fillStyle)}`),
    setLineDash: (segments) => calls.push(`dash ${segments.join(",")}`),
    strokeStyle: "",
    fillStyle: "",
    lineWidth: 0,
  };
  return { ctx, calls };
}

describe("the slot under the pointer", () => {
  it("is looked for in the deepest target that accepts children", () => {
    expect(targetAt(targets, { x: 20, y: 20 })?.componentId).toBe("row");
    expect(targetAt(targets, { x: 350, y: 20 })?.componentId).toBe("form");
    // A target that takes no children is passed over, and its edges are half open like every rectangle here.
    expect(targetAt(targets, { x: 30, y: 230 })?.componentId).toBe("form");
    expect(targetAt(targets, { x: 310, y: 20 })?.componentId).toBe("form");
    expect(targetAt(targets, { x: 500, y: 20 })).toBeNull();
    // A container that fills its parent's client area is as large as it: the later one (the child) is the target.
    const filled: DropTarget[] = [targets[0]!, { componentId: "fill", bounds: rect(0, 0, 400, 300), acceptsChildren: true }];
    expect(targetAt(filled, { x: 20, y: 20 })?.componentId).toBe("fill");
    // Two pages of the same size on each other, listed back to front, each with something inside: the one on top
    // takes the drop, and what is inside it before it; what is inside the page below is not reached by its size
    // alone (it is smaller, so it is listed, and found, only where it is).
    const pages: DropTarget[] = [
      targets[0]!,
      { componentId: "below", bounds: rect(50, 50, 200, 100), acceptsChildren: true },
      { componentId: "onTop", bounds: rect(50, 50, 200, 100), acceptsChildren: true },
      { componentId: "insideTop", bounds: rect(60, 60, 50, 50), acceptsChildren: true },
    ];
    expect(targetAt(pages, { x: 200, y: 100 })?.componentId).toBe("onTop");
    expect(targetAt(pages, { x: 70, y: 70 })?.componentId).toBe("insideTop");
    expect(targetAt(pages, { x: 20, y: 20 })?.componentId).toBe("form");
  });

  it("is the first whose area holds the point, in the order sent", () => {
    const row = targets[1]!;
    expect(slotAt(row, { x: 200, y: 12 })?.index).toBe(0);
    expect(slotAt(row, { x: 30, y: 20 })?.index).toBe(1);
    expect(slotAt(row, { x: 60, y: 20 })?.index).toBe(2);
    expect(slotAt(row, { x: 200, y: 20 })?.index).toBe(3);
    expect(slotAt(row, { x: 5, y: 20 })).toBeNull();
    expect(slotAt(targets[0], { x: 5, y: 20 })).toBeNull();
    expect(slotAt(null, { x: 5, y: 20 })).toBeNull();
  });

  it("names its target, its index and its mark", () => {
    expect(dropSlotAt(targets, "grid", { x: 150, y: 150 })).toEqual({ targetId: "grid", index: 1, mark: rect(110, 100, 100, 100) });
    expect(dropSlotAt(targets, "form", { x: 150, y: 150 })).toBeNull();
    expect(dropSlotAt(targets, null, { x: 150, y: 150 })).toBeNull();
    expect(dropSlotAt(targets, "gone", { x: 150, y: 150 })).toBeNull();
  });

  it("is the only place a target that offers slots takes a drop", () => {
    expect(offersSlots(targets, "grid")).toBe(true);
    expect(offersSlots(targets, "form")).toBe(false);
    expect(offersSlots(targets, null)).toBe(false);
    expect(offersSlots(targets, "gone")).toBe(false);
    expect(offersSlots([{ componentId: "full", bounds: rect(0, 0, 9, 9), acceptsChildren: true, slots: [] }], "full")).toBe(false);
  });

  it("goes into the commit, beside a copy", () => {
    const commit = { sessionId: "s", bounds: [], targetParentId: "row", copy: true };
    expect(withSlot(commit, null)).toBe(commit);
    expect(withSlot(commit, { targetId: "row", index: 2, mark: rect(0, 0, 2, 9) })).toEqual({ ...commit, slot: { targetId: "row", index: 2 } });
  });
});

describe("the mark", () => {
  it("is a bar when it is thin, a box otherwise", () => {
    expect(isBar(rect(0, 0, 2, 30))).toBe(true);
    expect(isBar(rect(0, 0, 30, barSize))).toBe(true);
    expect(isBar(rect(0, 0, 30, barSize + 1))).toBe(false);
    // A place as small as a bar is thin is a box: a bar is longer than it is thin.
    expect(isBar(rect(0, 0, 4, 4))).toBe(false);
    expect(isBar(rect(0, 0, 4, 8))).toBe(true);
    expect(markText(rect(104, 15, 2, 30))).toBe("104,15,2,30");
    expect(sameMark(null, null)).toBe(true);
    expect(sameMark(rect(1, 2, 3, 4), rect(1, 2, 3, 4))).toBe(true);
    expect(sameMark(rect(1, 2, 3, 4), null)).toBe(false);
    expect(sameMark(rect(1, 2, 3, 4), rect(1, 2, 3, 5))).toBe(false);
  });

  it("is drawn as a line with caps, at least two pixels thick at every zoom", () => {
    const { ctx, calls } = fakeCanvas();
    const blue = snapLineColors.edge;
    paintDropMark(ctx, rect(104, 15, 2, 30), 2);
    expect(calls).toEqual(["transform 2,2", "dash ", `fill 104,15,2,30 ${blue}`, `fill 102,15,6,1 ${blue}`, `fill 102,44,6,1 ${blue}`]);

    // Zoomed out to a quarter the bar would be half a pixel: it stays two, around its middle; scrolled with the view.
    calls.length = 0;
    paintDropMark(ctx, rect(104, 16, 2, 32), 1, { zoom: 0.25, scrollX: 6, scrollY: 0 });
    expect(calls.slice(2)).toEqual([`fill 20,4,2,8 ${blue}`, `fill 18,4,6,1 ${blue}`, `fill 18,11,6,1 ${blue}`]);

    // A bar across (a flow that runs top down).
    calls.length = 0;
    paintDropMark(ctx, rect(10, 50, 80, 2), 1);
    expect(calls.slice(2)).toEqual([`fill 10,50,80,2 ${blue}`, `fill 10,48,1,6 ${blue}`, `fill 89,48,1,6 ${blue}`]);
  });

  it("is drawn as a frame around a place", () => {
    const { ctx, calls } = fakeCanvas();
    paintDropMark(ctx, rect(110, 100, 100, 100), 1, { zoom: 2, scrollX: 0, scrollY: 50 });
    expect(calls).toEqual(["transform 1,1", "dash ", `stroke 221,151,198,198 ${snapLineColors.edge} 2`]);
    // The canvas is left as it was, also after a bar.
    expect([ctx.lineWidth, ctx.strokeStyle, ctx.fillStyle]).toEqual([0, "", ""]);
    paintDropMark(ctx, rect(0, 0, 2, 30), 1);
    expect([ctx.lineWidth, ctx.strokeStyle, ctx.fillStyle]).toEqual([0, "", ""]);
  });
});

describe("an item dragged in from outside", () => {
  const pkg: DragPackage = { sessionId: "", snapLines: [], grid: { size: 8, snapToGrid: false }, dropTargets: targets, constraints: { minSize: { width: 1, height: 1 }, locked: false, resizeHandles: [] } };

  it("asks for the targets once per drag and shows no mark until they arrive", async () => {
    const asked: string[] = [];
    let ready = 0;
    const drag = new CreateDrag((itemId) => {
      asked.push(itemId);
      return Promise.resolve(pkg);
    });

    expect(drag.over("Button", { x: 60, y: 20 }, () => ready++)).toBeNull();
    await Promise.resolve();
    await Promise.resolve();
    expect(ready).toBe(1);
    expect(drag.over("Button", { x: 60, y: 20 }, () => ready++)).toEqual(rect(104, 15, 2, 30));
    expect(drag.over("Button", { x: 150, y: 150 }, () => ready++)).toEqual(rect(110, 100, 100, 100));
    expect(drag.over("Button", { x: 350, y: 250 }, () => ready++)).toBeNull();
    expect(asked).toEqual(["Button"]);

    // The next drag asks again: the design may have changed.
    drag.end();
    expect(drag.over("Button", { x: 60, y: 20 }, () => ready++)).toBeNull();
    expect(asked).toEqual(["Button", "Button"]);
  });

  it("drops the answer of a drag that ended, and shows nothing when the server refuses", async () => {
    let resolve: (p: DragPackage) => void = () => undefined;
    let ready = 0;
    const drag = new CreateDrag(() => new Promise<DragPackage>((r) => (resolve = r)));
    drag.over("Button", { x: 60, y: 20 }, () => ready++);
    drag.end();
    resolve(pkg);
    await Promise.resolve();
    await Promise.resolve();
    expect(ready).toBe(0);

    const refused = new CreateDrag(() => Promise.reject(new Error("no")));
    expect(refused.over("Button", { x: 60, y: 20 }, () => ready++)).toBeNull();
    await Promise.resolve();
    await Promise.resolve();
    expect(refused.over("Button", { x: 60, y: 20 }, () => ready++)).toBeNull();
    expect(ready).toBe(0);
  });
});

describe("createPreview", () => {
  // A panel at 10,10 (client 200 x 100) with a label at 20..95, 20..43 in it; the form takes nothing here.
  const label = [
    { componentId: "label1", orientation: "vertical" as const, offset: 20, type: "left" as const },
    { componentId: "label1", orientation: "vertical" as const, offset: 95, type: "right" as const },
    { componentId: "label1", orientation: "horizontal" as const, offset: 20, type: "top" as const },
    { componentId: "label1", orientation: "horizontal" as const, offset: 43, type: "bottom" as const },
    { componentId: "label1", orientation: "horizontal" as const, offset: 49, type: "bottom" as const, filter: "margin.top" },
  ];
  const free: DropTarget[] = [
    { componentId: "form", bounds: rect(0, 0, 400, 300), acceptsChildren: true, snapLines: [] },
    { componentId: "panel1", bounds: rect(10, 10, 200, 100), acceptsChildren: true, snapLines: label },
  ];
  const size = { width: 75, height: 23 };
  const off = { size: 8, snapToGrid: false };

  it("puts the new control's corner at the pointer, at its default size, snapped to a line within the threshold", () => {
    const p = createPreview(free, size, off, { x: 22, y: 70 }, 8)!;
    expect(p.box).toEqual({ x: 20, y: 70, width: 75, height: 23 });
    expect(p.targetId).toBe("panel1");
    expect(p.met.map((l) => `${l.componentId}:${l.type}`)).toEqual(["label1:left", "label1:right"]);
    expect(p.lines).toBe(label);
  });

  it("snaps below a control at the margins' distance, and not at all with Alt", () => {
    expect(createPreview(free, size, off, { x: 150, y: 52 }, 8)!.box).toEqual({ x: 150, y: 49, width: 75, height: 23 });
    expect(createPreview(free, size, off, { x: 150, y: 52 }, 8, true)!.box).toEqual({ x: 150, y: 52, width: 75, height: 23 });
  });

  it("with Snap to Grid, goes to the target's grid where no line is met", () => {
    expect(createPreview(free, size, { size: 8, snapToGrid: true }, { x: 150, y: 75 }, 2)!.box).toEqual({ x: 154, y: 74, width: 75, height: 23 });
  });

  it("is nothing over a target that shows slots, or that gives no lines", () => {
    expect(createPreview(targets, size, off, { x: 5, y: 5 }, 8)).toBeNull();
    expect(newItemId).toBe("$new");
  });
});
