import { describe, expect, it } from "vitest";
import type { AdornerMenuEntry, Glyph, InputAdornerInfo } from "../../protocol-ts/src/protocol.generated";
import {
  AdornerPress,
  adornerAt,
  adornerBox,
  adornerCursor,
  adornerFontSize,
  adornerMenu,
  clampDelta,
  clickDistance,
  dragUnder,
  hiddenLayerBoxes,
  hitBox,
  isClick,
  layerBox,
  minHitSize,
  opensMenu,
  paintAdornerDrag,
  paintAdorners,
  sameForPress,
} from "../src/adorners";
import type { MenuItem } from "../src/contextmenu";
import type { GlyphCanvas } from "../src/glyphs";

const adorner = (id: string, rect: [number, number, number, number], more: Partial<InputAdornerInfo> = {}): InputAdornerInfo => ({
  id,
  componentId: "c",
  kind: "click",
  rect: { x: rect[0], y: rect[1], width: rect[2], height: rect[3] },
  cursor: "default",
  look: "none",
  hasMenu: false,
  click: { icon: "none" },
  ...more,
});

const line = adorner("c:line", [100, 0, 1, 200], { kind: "drag", look: "line", cursor: "sizeHorizontal", drag: { axis: "horizontal", min: -40, max: 60 } });
const zone = adorner("c:zone", [0, 0, 300, 200], { hasMenu: true });

/** A canvas that records what is drawn, with the style in use. */
function fakeCanvas(): { ctx: GlyphCanvas; calls: string[] } {
  const calls: string[] = [];
  const ctx: GlyphCanvas = {
    setTransform: (a, _b, _c, d) => calls.push(`transform ${a},${d}`),
    clearRect: (x, y, w, h) => calls.push(`clear ${x},${y},${w},${h}`),
    strokeRect: (x, y, w, h) => calls.push(`stroke ${x},${y},${w},${h} ${String(ctx.strokeStyle)}`),
    fillRect: (x, y, w, h) => calls.push(`fill ${x},${y},${w},${h} ${String(ctx.fillStyle)}`),
    setLineDash: (segments) => calls.push(`dash ${segments.join(",")}`),
    fillText: (text, x, y) => calls.push(`text ${text} ${x},${y} ${String(ctx.textAlign)}`),
    strokeStyle: "",
    fillStyle: "",
    lineWidth: 0,
  };
  return { ctx, calls };
}

const colors = { border: "B", handleFill: "F", handleStroke: "S" };

describe("adornerBox and hitBox", () => {
  it("places an adorner by zoom and scroll, and grows a thin side to the minimum around its middle", () => {
    expect(adornerBox(line, { zoom: 2, scrollX: 10, scrollY: 4 })).toEqual({ x: 190, y: -4, width: 2, height: 400 });
    expect(hitBox({ x: 100, y: 0, width: 1, height: 200 })).toEqual({ x: 97.5, y: 0, width: minHitSize, height: 200 });
    expect(hitBox({ x: 10, y: 10, width: 20, height: 2 })).toEqual({ x: 10, y: 8, width: 20, height: minHitSize });
    expect(hitBox({ x: 10, y: 10, width: 20, height: 30 })).toEqual({ x: 10, y: 10, width: 20, height: 30 });
  });
});

describe("adornerAt", () => {
  it("finds the adorner under the point, the smallest hit area first, then the one declared last", () => {
    expect(adornerAt([zone, line], 50, 50)?.id).toBe("c:zone");
    // On the line: it wins over the zone it crosses, whatever the order.
    expect(adornerAt([zone, line], 100, 50)?.id).toBe("c:line");
    expect(adornerAt([line, zone], 100, 50)?.id).toBe("c:line");
    expect(adornerAt([zone, line], 400, 50)).toBeNull();

    const twin = adorner("c:twin", [0, 0, 300, 200]);
    expect(adornerAt([zone, twin], 50, 50)?.id).toBe("c:twin");
  });

  it("looks only at the adorners accepted", () => {
    expect(adornerAt([zone, line], 100, 50, undefined, (a) => a.hasMenu)?.id).toBe("c:zone");
    expect(adornerAt([line], 100, 50, undefined, (a) => a.kind !== "drag")).toBeNull();
  });

  it("keeps a thin adorner grabbable at 25% and at 800%", () => {
    // At 25% the line is a quarter of a pixel wide at x = 25: hit within 3 pixels of its middle.
    const small = { zoom: 0.25, scrollX: 0, scrollY: 0 };
    expect(adornerAt([line], 25 + 0.125 + 2.9, 10, small)?.id).toBe("c:line");
    expect(adornerAt([line], 25 + 0.125 - 2.9, 10, small)?.id).toBe("c:line");
    expect(adornerAt([line], 25 + 0.125 + 3.1, 10, small)).toBeNull();

    // At 800% it is 8 pixels wide, from x = 800: its own box is enough, and nothing is added.
    const large = { zoom: 8, scrollX: 0, scrollY: 0 };
    expect(adornerAt([line], 800, 10, large)?.id).toBe("c:line");
    expect(adornerAt([line], 807.9, 10, large)?.id).toBe("c:line");
    expect(adornerAt([line], 799.9, 10, large)).toBeNull();
    expect(adornerAt([line], 808, 10, large)).toBeNull();
  });
});

describe("clampDelta", () => {
  it("keeps the delta on the axis and within the limits", () => {
    expect(clampDelta({ axis: "horizontal", min: -40, max: 60 }, 25, 9)).toEqual({ x: 25, y: 0 });
    expect(clampDelta({ axis: "horizontal", min: -40, max: 60 }, 100, 9)).toEqual({ x: 60, y: 0 });
    expect(clampDelta({ axis: "horizontal", min: -40, max: 60 }, -100, 9)).toEqual({ x: -40, y: 0 });
    expect(clampDelta({ axis: "vertical", max: 5 }, 7, -1000)).toEqual({ x: 0, y: -1000 });
    expect(clampDelta({ axis: "vertical", max: 5 }, 7, 9)).toEqual({ x: 0, y: 5 });
    expect(clampDelta({ axis: "both", min: -2, max: 3 }, 7, -9)).toEqual({ x: 3, y: -2 });
    expect(clampDelta({ axis: "both" }, 7, -9)).toEqual({ x: 7, y: -9 });
  });

  it("gives whole design units, as the designer gets them", () => {
    expect(clampDelta({ axis: "both" }, 7.4, -9.6)).toEqual({ x: 7, y: -10 });
    expect(clampDelta({ axis: "horizontal", max: 5 }, 5.4, 3)).toEqual({ x: 5, y: 0 });
    expect(clampDelta({ axis: "both" }, -0.2, 0.2)).toEqual({ x: 0, y: 0 });
  });
});

describe("sameForPress", () => {
  it("tells whether an adorner sent again is where and what the press began on", () => {
    expect(sameForPress(line, { ...line, toolTip: "other", hasMenu: true })).toBe(true);
    expect(sameForPress(line, { ...line, rect: { ...line.rect, x: 101 } })).toBe(false);
    expect(sameForPress(line, { ...line, rect: { ...line.rect, height: 150 } })).toBe(false);
    expect(sameForPress(line, { ...line, drag: { axis: "horizontal", min: -40, max: 50 } })).toBe(false);
    expect(sameForPress(line, { ...line, drag: { axis: "vertical", min: -40, max: 60 } })).toBe(false);
    expect(sameForPress(zone, { ...zone, kind: "text" })).toBe(false);
    expect(sameForPress(zone, { ...zone })).toBe(true);
  });
});

describe("adornerFontSize", () => {
  it("follows the zoom between a readable minimum and a maximum", () => {
    expect([0.25, 0.5, 1, 1.5, 2, 8].map(adornerFontSize)).toEqual([8, 8, 11, 17, 22, 22]);
  });
});

describe("AdornerPress", () => {
  it("is a click until the pointer moved the click distance on screen", () => {
    expect(isClick({ x: 0, y: 0 }, { x: clickDistance - 0.1, y: 0 }, 1)).toBe(true);
    expect(isClick({ x: 0, y: 0 }, { x: clickDistance, y: 0 }, 1)).toBe(false);
    // Design units count by the zoom: one unit at 400% is four pixels, eleven at 25% are under three.
    expect(isClick({ x: 0, y: 0 }, { x: 1, y: 0 }, 4)).toBe(false);
    expect(isClick({ x: 0, y: 0 }, { x: 11, y: 0 }, 0.25)).toBe(true);
  });

  it("leaves a drag adorner that did not move to the surface, as an ordinary click", () => {
    const press = new AdornerPress(line, { x: 100, y: 50 });
    press.move({ x: 101, y: 51 }, 1);
    expect(press.dragging).toBe(false);
    expect(press.release({ x: 101, y: 51 })).toEqual({ kind: "surface" });
  });

  it("drops a dragged adorner at its clamped distance, once", () => {
    const press = new AdornerPress(line, { x: 100, y: 50 });
    press.move({ x: 130, y: 90 }, 1);
    expect(press.dragging).toBe(true);
    expect(press.delta).toEqual({ x: 30, y: 0 });
    press.move({ x: 400, y: 90 }, 1);
    expect(press.delta).toEqual({ x: 60, y: 0 });
    expect(press.release({ x: 20, y: 90 })).toEqual({ kind: "drag", adornerId: "c:line", delta: { x: -40, y: 0 } });
  });

  it("stays a drag once it moved, and sends nothing when it is dropped where it was", () => {
    const press = new AdornerPress(line, { x: 100, y: 50 });
    press.move({ x: 130, y: 50 }, 1);
    // Back near the start: still a drag, of one unit.
    expect(press.release({ x: 101, y: 50 })).toEqual({ kind: "drag", adornerId: "c:line", delta: { x: 1, y: 0 } });

    const back = new AdornerPress(line, { x: 100, y: 50 });
    back.move({ x: 130, y: 50 }, 1);
    // Only across the axis: the clamped distance is zero.
    expect(back.release({ x: 100, y: 80 })).toEqual({ kind: "none" });
  });

  it("clicks a click adorner when the pointer is released over it, at any zoom and scroll", () => {
    const button = adorner("c:button", [10, 10, 20, 20]);
    expect(new AdornerPress(button, { x: 15, y: 15 }).release({ x: 16, y: 17 })).toEqual({ kind: "click", adornerId: "c:button" });
    // A press that slid on the button is still a click; one released beside it is not.
    expect(new AdornerPress(button, { x: 11, y: 11 }).release({ x: 29, y: 29 })).toEqual({ kind: "click", adornerId: "c:button" });
    expect(new AdornerPress(button, { x: 15, y: 15 }).release({ x: 40, y: 15 })).toEqual({ kind: "none" });
    expect(new AdornerPress(button, { x: 15, y: 15 }).release({ x: 29.9, y: 15 }, { zoom: 4, scrollX: 33, scrollY: 7 })).toEqual({ kind: "click", adornerId: "c:button" });
    expect(new AdornerPress(button, { x: 15, y: 15 }).delta).toEqual({ x: 0, y: 0 });
  });
});

describe("a press on a click region that draws nothing", () => {
  it("is left to the surface once the pointer moved, and stays the adorner's click until then", () => {
    const region = adorner("c:region", [10, 10, 20, 20], { look: "none" });
    const press = new AdornerPress(region, { x: 15, y: 15 });
    press.move({ x: 16, y: 16 }, 1);
    expect(press.leftToSurface).toBe(false);
    expect(press.release({ x: 16, y: 16 })).toEqual({ kind: "click", adornerId: "c:region" });

    const moved = new AdornerPress(region, { x: 15, y: 15 });
    moved.move({ x: 15 + clickDistance, y: 15 }, 1);
    expect(moved.leftToSurface).toBe(true);
  });

  it("is not for a button that is drawn, nor for a drag adorner", () => {
    const button = new AdornerPress(adorner("c:button", [10, 10, 20, 20], { look: "button" }), { x: 15, y: 15 });
    button.move({ x: 25, y: 15 }, 1);
    expect(button.leftToSurface).toBe(false);
    const dragged = new AdornerPress({ ...line, look: "none" }, { x: 100, y: 50 });
    dragged.move({ x: 130, y: 50 }, 1);
    expect(dragged.leftToSurface).toBe(false);
  });
});

describe("a caption over something that is dragged", () => {
  const caption = adorner("c:text", [10, 10, 40, 20], { kind: "text", text: { value: "File", activation: ["clickWhenSelected", "typing"] } });
  const move = adorner("c:move", [10, 10, 40, 20], { kind: "drag", drag: { axis: "both" } });

  it("hands a press that moved to the drag adorner under where it began, of the same component", () => {
    const press = new AdornerPress(caption, { x: 20, y: 15 });
    press.move({ x: 20 + clickDistance, y: 15 }, 1);
    expect(press.leftToSurface).toBe(true);
    expect(dragUnder([move, caption], press)).toBe(move);
    // At another zoom and scroll the press is still found where it began (design units).
    expect(dragUnder([move, caption], press, { zoom: 2, scrollX: 15, scrollY: 5 })).toBe(move);
    // Not another component's, not one that lies elsewhere, and never for a press that began on something else.
    expect(dragUnder([{ ...move, componentId: "other" }, caption], press)).toBeNull();
    expect(dragUnder([adorner("c:move", [100, 10, 40, 20], { kind: "drag", drag: { axis: "both" } }), caption], press)).toBeNull();
    expect(dragUnder([move], new AdornerPress(adorner("c:region", [10, 10, 40, 20]), { x: 20, y: 15 }))).toBeNull();
  });
});

describe("opensMenu", () => {
  it("is for a drawn button with the drop-down icon and a menu, and for nothing else", () => {
    const button = adorner("c:kind", [0, 0, 16, 20], { look: "button", hasMenu: true, click: { icon: "dropDown" } });
    expect(opensMenu(button)).toBe(true);
    expect(opensMenu({ ...button, hasMenu: false })).toBe(false);
    expect(opensMenu({ ...button, click: { icon: "add" } })).toBe(false);
    expect(opensMenu({ ...button, look: "none" })).toBe(false);
    expect(opensMenu(zone)).toBe(false);
    expect(opensMenu({ ...line, hasMenu: true })).toBe(false);
  });
});

describe("paintAdorners", () => {
  it("draws each adorner by its look, in the theme's colors, and nothing for none", () => {
    const { ctx, calls } = fakeCanvas();
    paintAdorners(
      ctx,
      [
        zone,
        line,
        adorner("c:row", [0, 40, 80, 1], { look: "line" }),
        adorner("c:box", [10, 10, 8, 8], { look: "box" }),
        adorner("c:text", [20, 60, 60, 20], { kind: "text", look: "placeholder", text: { value: "", placeholder: "Type Here", activation: ["click"] } }),
      ],
      2,
      colors,
    );
    expect(calls).toEqual([
      "transform 2,2",
      "dash ",
      // A line along the longer side, through the middle.
      "fill 100,0,1,200 B",
      "fill 0,40,80,1 B",
      "fill 10,10,8,8 F",
      "stroke 10.5,10.5,7,7 S",
      // A placeholder is filled, then outlined with dashes.
      "fill 20,60,60,20 F",
      "dash 2,2",
      "stroke 20.5,60.5,59,19 B",
      "dash ",
      "text Type Here 50,70 center",
    ]);
  });

  it("draws a button with its text, its icon, or both", () => {
    const { ctx, calls } = fakeCanvas();
    paintAdorners(ctx, [adorner("c:t", [0, 0, 40, 18], { look: "button", click: { icon: "none", text: "50" } })], 1, colors);
    expect(calls.slice(2)).toEqual(["fill 0,0,40,18 F", "stroke 0.5,0.5,39,17 S", "text 50 20,9 center"]);

    calls.length = 0;
    paintAdorners(ctx, [adorner("c:i", [0, 0, 18, 18], { look: "button", click: { icon: "add" } })], 1, colors);
    expect(calls.slice(2)).toEqual(["fill 0,0,18,18 F", "stroke 0.5,0.5,17,17 S", "fill 5,9,9,1 S", "fill 9,5,1,9 S"]);

    calls.length = 0;
    paintAdorners(ctx, [adorner("c:b", [0, 0, 60, 18], { look: "button", click: { icon: "collapse", text: "Less" } })], 1, colors);
    expect(calls.slice(4)).toEqual(["stroke 4.5,4.5,10,10 S", "fill 7,9,5,1 S", "text Less 36,9 center"]);

    // Expand has the bar across too; a drop-down arrow narrows downwards.
    calls.length = 0;
    paintAdorners(ctx, [adorner("c:e", [0, 0, 18, 18], { look: "button", click: { icon: "expand" } }), adorner("c:d", [20, 0, 18, 18], { look: "button", click: { icon: "dropDown" } })], 1, colors);
    expect(calls).toContain("fill 9,7,1,5 S");
    expect(calls.slice(-4)).toEqual(["fill 26,8,7,1 S", "fill 27,9,5,1 S", "fill 28,10,3,1 S", "fill 29,11,1,1 S"]);
  });

  it("follows the zoom and the scroll", () => {
    const { ctx, calls } = fakeCanvas();
    paintAdorners(ctx, [adorner("c:box", [10, 10, 8, 8], { look: "box" })], 1, colors, { zoom: 2, scrollX: 5, scrollY: 1 });
    expect(calls.slice(2)).toEqual(["fill 15,19,16,16 F", "stroke 15.5,19.5,15,15 S"]);
  });
});

describe("paintAdornerDrag", () => {
  it("draws a line adorner as a line where it is dragged to", () => {
    const { ctx, calls } = fakeCanvas();
    paintAdornerDrag(ctx, line, { x: 30, y: 0 }, 1, { zoom: 2, scrollX: 0, scrollY: 0 });
    expect(calls).toEqual(["transform 1,1", "fill 261,0,1,400 #0078d4"]);
  });

  it("draws anything else as a dashed box where it is dragged to", () => {
    const { ctx, calls } = fakeCanvas();
    paintAdornerDrag(ctx, adorner("c:knob", [50, 20, 10, 10], { kind: "drag", look: "box", drag: { axis: "both" } }), { x: -28, y: 28 }, 1);
    expect(calls).toEqual(["transform 1,1", "dash 3,2", "stroke 22.5,48.5,9,9 #0078d4", "dash "]);
  });
});

describe("adornerMenu", () => {
  const entries: AdornerMenuEntry[] = [
    { id: "0", label: "Empty", enabled: false, checked: false, separator: false },
    { id: "1", label: "Full", enabled: true, checked: true, separator: false },
    { id: "2", label: "", enabled: false, checked: false, separator: true },
    { id: "3", label: "Select", enabled: true, checked: false, separator: false, items: [{ id: "3.0", label: "Container", enabled: true, checked: false, separator: false }] },
  ];

  it("maps entries to the page's menu, and runs an item by its id", () => {
    const ran: string[] = [];
    const menu = adornerMenu(entries, (id) => ran.push(id));
    expect(menu[2]).toBe("separator");
    const [empty, full, , select] = menu as MenuItem[];
    expect([empty!.label, empty!.enabled, empty!.checked]).toEqual(["Empty", false, undefined]);
    expect([full!.label, full!.enabled, full!.checked]).toEqual(["Full", true, true]);
    expect(select!.run).toBeUndefined();
    full!.run!();
    (select!.items![0] as MenuItem).run!();
    expect(ran).toEqual(["1", "3.0"]);
  });
});

describe("the glyph layer during a drag", () => {
  const painted = (id: string, componentId: string, x: number, y: number): Glyph => ({ id, kind: "adorner", rect: { x, y, width: 28, height: 16 }, cursor: "default", componentId, isPrimary: false });

  it("hides the painted adorners of the dragged components and of what lies in them", () => {
    const glyphs: Glyph[] = [
      painted("dial1:adorner0", "dial1", 48, 60),
      painted("dial2:adorner0", "dial2", 248, 60),
      painted("inner:adorner0", "inner", 120, 120),
      { id: "dial1:border", kind: "selectionBorder", rect: { x: 12, y: 12, width: 64, height: 64 }, cursor: "move", componentId: "dial1", isPrimary: true },
    ];
    const dragged = new Map([
      ["dial1", { x: 12, y: 12, width: 64, height: 64 }],
      ["panel1", { x: 100, y: 100, width: 100, height: 100 }],
    ]);
    expect(hiddenLayerBoxes(glyphs, dragged)).toEqual([
      { x: 48, y: 60, width: 28, height: 16 },
      { x: 120, y: 120, width: 28, height: 16 },
    ]);
    expect(hiddenLayerBoxes(glyphs, new Map())).toEqual([]);
  });

  it("gives a box in the layer's device pixels, grown to whole pixels", () => {
    expect(layerBox({ x: 48, y: 60, width: 28, height: 16 }, 1, { x: 0, y: 0 })).toEqual({ x: 48, y: 60, width: 28, height: 16 });
    expect(layerBox({ x: 48, y: 60, width: 28, height: 16 }, 1.5, { x: 10, y: 4 })).toEqual({ x: 62, y: 86, width: 42, height: 24 });
    expect(layerBox({ x: 1, y: 1, width: 1, height: 1 }, 1.25, { x: 0, y: 0 })).toEqual({ x: 1, y: 1, width: 2, height: 2 });
  });
});

describe("adornerCursor", () => {
  it("names the CSS cursor", () => {
    expect((["default", "pointer", "sizeHorizontal", "sizeVertical", "move", "text"] as const).map(adornerCursor)).toEqual(["default", "pointer", "ew-resize", "ns-resize", "move", "text"]);
  });
});
