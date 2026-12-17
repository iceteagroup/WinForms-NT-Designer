import { describe, expect, it } from "vitest";
import type { Glyph } from "../../protocol-ts/src/protocol.generated";
import { copyModifier, dragCommitParams, glyphAt, glyphBox, handleSize, inheritedGlyphAt, inheritedGlyphMarkup, lockSize, matchesShortcut, paintCreatePreview, paintDrag, paintGlyphs, paintSnapLines, pressOnControl, selectionAfterClick, snapLineColors, type GlyphCanvas, type KeyLike } from "../src/glyphs";

const border: Glyph = { id: "b:border", kind: "selectionBorder", rect: { x: 10, y: 20, width: 75, height: 23 }, cursor: "move", componentId: "b", isPrimary: true };
const handle = (name: string, x: number, y: number, isPrimary = true): Glyph => ({ id: `b:${name}`, kind: "grabHandle", rect: { x, y, width: 0, height: 0 }, cursor: "nwse-resize", componentId: "b", isPrimary, handle: name });

describe("glyphBox", () => {
  it("keeps borders in design units and centers handles at a constant size", () => {
    expect(glyphBox(border)).toEqual({ x: 10, y: 20, width: 75, height: 23 });
    expect(glyphBox(handle("se", 85, 43))).toEqual({ x: 85 - handleSize / 2, y: 43 - handleSize / 2, width: handleSize, height: handleSize });
  });

  it("applies zoom and scrolling, but not to the handle size", () => {
    const view = { zoom: 2, scrollX: 5, scrollY: 10 };
    expect(glyphBox(border, view)).toEqual({ x: 15, y: 30, width: 150, height: 46 });
    expect(glyphBox(handle("nw", 10, 20), view).width).toBe(handleSize);
  });
});

describe("inheritance and lock glyphs", () => {
  const inherited: Glyph = { id: "b:inherited", kind: "inherited", rect: { x: 12, y: 22, width: 8, height: 8 }, cursor: "default", componentId: "b", isPrimary: false, label: "Inherited control" };
  const lock: Glyph = { id: "b:lock", kind: "lock", rect: { x: 10, y: 20, width: 0, height: 0 }, cursor: "default", componentId: "b", isPrimary: true };

  it("keeps the badge 8x8 at the client top-left at every zoom, the padlock centered on the corner", () => {
    expect(glyphBox(inherited, { zoom: 2, scrollX: 4, scrollY: 0 })).toEqual({ x: 20, y: 44, width: 8, height: 8 });
    expect(glyphBox(lock)).toEqual({ x: 10 - lockSize.width / 2, y: 20 - lockSize.height / 2, width: lockSize.width, height: lockSize.height });
  });

  it("finds the badge under the pointer for its tooltip, and never as an interactive glyph", () => {
    expect(inheritedGlyphAt([border, inherited], 14, 24)?.label).toBe("Inherited control");
    expect(inheritedGlyphAt([border, inherited], 40, 40)).toBeNull();
    expect(glyphAt([inherited, lock], 14, 24)).toBeNull();
    expect(glyphAt([inherited, lock], 10, 20)).toBeNull();
  });

  it("paints both", () => {
    const calls: string[] = [];
    const ctx = new Proxy({} as GlyphCanvas, {
      get: (_, name) => (name === "setTransform" || name === "clearRect" || name === "setLineDash" ? () => undefined : (..._args: unknown[]) => calls.push(String(name))),
      set: () => true,
    });
    paintGlyphs(ctx, [inherited, lock], 1, 100, 100);
    expect(calls.filter((c) => c === "fillRect").length).toBeGreaterThan(6);
    expect(calls).toContain("strokeRect");
  });

  it("gives the outline and the tray the same badge, its words escaped", () => {
    expect(inheritedGlyphMarkup("Inherited <control>")).toContain("<title>Inherited &lt;control></title>");
  });
});

describe("glyphAt", () => {
  it("finds handles but not borders, the primary selection's first", () => {
    const glyphs = [border, handle("se", 85, 43, false), handle("se", 85, 43, true)];
    expect(glyphAt(glyphs, 85, 43)?.isPrimary).toBe(true);
    expect(glyphAt(glyphs, 40, 30)).toBeNull();
  });
});

describe("selectionAfterClick", () => {
  const start = { ids: ["Form1"], primary: "Form1" };

  it("selects the clicked component, and leaves the selection outside the root", () => {
    expect(selectionAfterClick(start, "button1", false, "Form1")).toEqual({ ids: ["button1"], primary: "button1" });
    expect(selectionAfterClick(start, null, false, "Form1")).toBe(start);
  });

  it("adds and removes with the toggle, never mixing in the root", () => {
    const one = selectionAfterClick(start, "a", true, "Form1");
    expect(one).toEqual({ ids: ["a"], primary: "a" });
    const two = selectionAfterClick(one, "b", true, "Form1");
    expect(two).toEqual({ ids: ["a", "b"], primary: "b" });
    expect(selectionAfterClick(two, "Form1", true, "Form1")).toBe(two);
    expect(selectionAfterClick(two, "b", true, "Form1")).toEqual({ ids: ["a"], primary: "a" });
    expect(selectionAfterClick({ ids: ["a"], primary: "a" }, "a", true, "Form1")).toEqual({ ids: ["Form1"], primary: "Form1" });
  });

  it("makes an already selected component primary on a plain click", () => {
    expect(selectionAfterClick({ ids: ["a", "b"], primary: "b" }, "a", false, "Form1")).toEqual({ ids: ["a", "b"], primary: "a" });
  });
});

describe("matchesShortcut", () => {
  const key = (k: string, mods: Partial<KeyLike> = {}): KeyLike => ({ key: k, ctrlKey: false, metaKey: false, shiftKey: false, altKey: false, ...mods });

  it("matches modifiers exactly, Ctrl or Command, letters in either case", () => {
    expect(matchesShortcut(key("z", { ctrlKey: true }), "Ctrl+Z")).toBe(true);
    expect(matchesShortcut(key("z", { metaKey: true }), "Ctrl+Z")).toBe(true);
    expect(matchesShortcut(key("Z", { ctrlKey: true, shiftKey: true }), "Ctrl+Z")).toBe(false);
    expect(matchesShortcut(key("Z", { ctrlKey: true, shiftKey: true }), "Ctrl+Shift+Z")).toBe(true);
    expect(matchesShortcut(key("Delete"), "Delete")).toBe(true);
    expect(matchesShortcut(key("Delete", { ctrlKey: true }), "Delete")).toBe(false);
  });
});

describe("paintGlyphs", () => {
  it("clears, scales to device pixels and draws borders and handles", () => {
    const calls: string[] = [];
    const ctx: GlyphCanvas = {
      setTransform: (a, _b, _c, d) => calls.push(`transform ${a},${d}`),
      clearRect: (x, y, w, h) => calls.push(`clear ${x},${y},${w},${h}`),
      strokeRect: (x, y, w, h) => calls.push(`stroke ${x},${y},${w},${h}`),
      fillRect: (x, y, w, h) => calls.push(`fill ${x},${y},${w},${h}`),
      setLineDash: () => undefined,
      strokeStyle: "",
      fillStyle: "",
      lineWidth: 0,
    };

    paintGlyphs(ctx, [border, handle("se", 85, 43)], 2, 400, 300);

    expect(calls).toEqual(["transform 1,1", "clear 0,0,400,300", "transform 2,2", "stroke 9.5,19.5,76,24", "fill 81.5,39.5,7,7", "stroke 82,40,6,6"]);
  });
});

describe("paintSnapLines", () => {
  it("draws each line across the overlay, over what is there, in the view's zoom and scroll", () => {
    const calls: string[] = [];
    const ctx = {
      setTransform: (a: number, _b: number, _c: number, d: number) => calls.push(`transform ${a},${d}`),
      clearRect: () => calls.push("clear"),
      strokeRect: () => calls.push("stroke"),
      fillRect(x: number, y: number, w: number, h: number) {
        calls.push(`fill ${this.fillStyle} ${x},${y},${w},${h}`);
      },
      setLineDash: () => undefined,
      strokeStyle: "",
      fillStyle: "",
      lineWidth: 1,
    } as GlyphCanvas;
    paintSnapLines(
      ctx,
      [
        { orientation: "vertical", offset: 100, baseline: false },
        { orientation: "horizontal", offset: 50, baseline: true },
      ],
      2,
      800,
      600,
      { zoom: 2, scrollX: 10, scrollY: 20 },
    );
    expect(calls).toEqual(["transform 2,2", `fill ${snapLineColors.edge} 190,0,1,300`, `fill ${snapLineColors.baseline} 0,80,400,1`]);

    // Nothing to draw: nothing is cleared or filled.
    calls.length = 0;
    paintSnapLines(ctx, [], 1, 800, 600);
    expect(calls).toEqual(["transform 1,1"]);
  });
});

// Ctrl-drag copy (protocol 19).
describe("a drag that copies", () => {
  const none = { ctrlKey: false, metaKey: false, shiftKey: false };
  const ctrl = { ...none, ctrlKey: true };
  const cmd = { ...none, metaKey: true };
  const shift = { ...none, shiftKey: true };
  const bounds = [{ componentId: "a", bounds: { x: 1, y: 2, width: 3, height: 4 } }];

  it("sends copy when Ctrl or Command is down at the release of a move, and only then", () => {
    expect(dragCommitParams("s", bounds, null, true, none)).toEqual({ sessionId: "s", bounds });
    expect(dragCommitParams("s", bounds, "panel1", true, none)).toEqual({ sessionId: "s", bounds, targetParentId: "panel1" });
    expect(dragCommitParams("s", bounds, null, true, ctrl)).toEqual({ sessionId: "s", bounds, copy: true });
    expect(dragCommitParams("s", bounds, "panel1", true, cmd)).toEqual({ sessionId: "s", bounds, targetParentId: "panel1", copy: true });
    // Shift alone, or with Ctrl, is not the copy modifier; a resize never copies.
    expect(dragCommitParams("s", bounds, null, true, shift)).toEqual({ sessionId: "s", bounds });
    expect(dragCommitParams("s", bounds, null, true, { ...ctrl, shiftKey: true })).toEqual({ sessionId: "s", bounds });
    expect(dragCommitParams("s", bounds, null, false, ctrl)).toEqual({ sessionId: "s", bounds });
    expect(copyModifier(ctrl)).toBe(true);
    expect(copyModifier(none)).toBe(false);
  });

  it("lets a Ctrl press drag the selection, and keeps a Ctrl+click a toggle", () => {
    const two = { ids: ["a", "b"], primary: "b" };
    // A plain press: the control is selected (or made primary) and may be dragged.
    expect(pressOnControl(two, "c", none, "Form1")).toEqual({ selection: { ids: ["c"], primary: "c" }, mayDrag: true, toggleOnClick: false });
    // Ctrl on a selected control: the selection waits for the release (a drag copies it, a click takes the control out).
    const held = pressOnControl(two, "a", ctrl, "Form1");
    expect(held.selection).toBe(two);
    expect(held).toMatchObject({ mayDrag: true, toggleOnClick: true });
    // Ctrl on another control: added at once, and the whole selection may be dragged as a copy.
    expect(pressOnControl(two, "c", cmd, "Form1")).toEqual({ selection: { ids: ["a", "b", "c"], primary: "c" }, mayDrag: true, toggleOnClick: false });
    // Shift toggles at once and drags nothing; nor does a press that mixes in the root.
    expect(pressOnControl(two, "a", shift, "Form1")).toEqual({ selection: { ids: ["b"], primary: "b" }, mayDrag: false, toggleOnClick: false });
    expect(pressOnControl(two, "c", shift, "Form1")).toMatchObject({ mayDrag: false, toggleOnClick: false });
    expect(pressOnControl(two, "Form1", ctrl, "Form1")).toMatchObject({ selection: two, mayDrag: false, toggleOnClick: false });
  });
});

describe("drag feedback", () => {
  const recorder = () => {
    const calls: string[] = [];
    const ctx: GlyphCanvas = {
      setTransform: () => undefined,
      clearRect: () => calls.push("clear"),
      strokeRect: (x: number, y: number, w: number, h: number) => calls.push(`stroke ${x},${y},${w},${h}`),
      fillRect(x: number, y: number, w: number, h: number) {
        calls.push(`fill ${x},${y},${w},${h}`);
      },
      setLineDash: () => undefined,
      strokeStyle: "",
      fillStyle: "",
      lineWidth: 1,
      globalAlpha: 1,
      drawImage(_image: CanvasImageSource, sx: number, sy: number, sw: number, sh: number, dx: number, dy: number, dw: number, dh: number) {
        calls.push(`image ${sx},${sy},${sw},${sh} -> ${dx},${dy},${dw},${dh} alpha ${this.globalAlpha}`);
      },
    };
    return { calls, ctx };
  };

  it("draws a move's pictures of the controls at their new place, from the frame's pixels of their start, under the outlines", () => {
    const { calls, ctx } = recorder();
    const source = {} as CanvasImageSource;
    paintDrag(ctx, [{ x: 30, y: 40, width: 75, height: 23 }], [], 2, 800, 600, undefined, { zoom: 1, scrollX: 10, scrollY: 0 }, [{ source, from: { x: 10, y: 20, width: 75, height: 23 }, to: { x: 30, y: 40, width: 75, height: 23 } }]);
    expect(calls[0]).toBe("clear");
    expect(calls[1]).toBe("image 0,40,150,46 -> 40,80,150,46 alpha 0.75");
    expect(calls[2]).toMatch(/^stroke /);
    expect(ctx.globalAlpha).toBe(1);
  });

  it("keeps the design borders shown under a move, and draws a copy's controls in place, opaque", () => {
    const { calls, ctx } = recorder();
    const source = {} as CanvasImageSource;
    const from = { x: 10, y: 20, width: 75, height: 23 };
    const to = { x: 30, y: 40, width: 75, height: 23 };
    paintDrag(ctx, [to], [], 1, 800, 600, undefined, undefined, [{ source, from, to: from, opaque: true }, { source, from, to }], [{ x: 0, y: 100, width: 200, height: 50 }]);
    expect(calls[0]).toBe("clear");
    expect(calls[1]).toBe("stroke 0.5,100.5,199,49");
    expect(calls[2]).toBe("image 10,20,75,23 -> 10,20,75,23 alpha 1");
    expect(calls[3]).toBe("image 10,20,75,23 -> 30,40,75,23 alpha 0.75");
    expect(ctx.globalAlpha).toBe(1);
  });

  it("draws a snapline between the controls it aligns when its span is known, across the overlay otherwise", () => {
    const { calls, ctx } = recorder();
    paintSnapLines(ctx, [{ orientation: "vertical", offset: 100, baseline: false, from: 20, to: 90 }, { orientation: "horizontal", offset: 50, baseline: false }], 1, 800, 600);
    expect(calls).toEqual(["fill 100,20,1,70", "fill 0,50,800,1"]);
  });

  it("draws a toolbox item's outline and the lines it meets, a line without a span along the outline", () => {
    const { calls, ctx } = recorder();
    paintCreatePreview(ctx, { x: 12, y: 30, width: 75, height: 23 }, [{ orientation: "vertical", offset: 12, baseline: false, from: 12, to: 120 }, { orientation: "horizontal", offset: 30, baseline: false }], 1);
    expect(calls).toEqual(["stroke 12.5,30.5,74,22", "fill 12,12,1,108", "fill 12,30,75,1"]);
  });
});
