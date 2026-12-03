import { describe, expect, it } from "vitest";
import { encodeFrame } from "../../protocol-ts/src/frames";
import { FrameCompression, FrameFlags, type SurfacePopup } from "../../protocol-ts/src/protocol.generated";
import { PopupSurfaces, extentWithPopups, inputPopups, popupBox, popupClass, type PopupCanvas } from "../src/popups";
import type { Paintable } from "../src/surface";

const menu: SurfacePopup = { surfaceId: 7, bounds: { x: 14, y: 52, width: 152, height: 76 } };
const subMenu: SurfacePopup = { surfaceId: 8, bounds: { x: 165, y: 104, width: 117, height: 48 } };

/** A canvas that records what is put on it. */
class FakeCanvas implements PopupCanvas {
  private w = 300;
  private h = 150;
  className = "";
  removed = false;
  /** How often the canvas was sized (a canvas is cleared each time). */
  sized = 0;
  readonly style = { left: "", top: "", width: "", height: "" };
  readonly dataset: Record<string, string | undefined> = {};
  readonly puts: string[] = [];
  readonly fills: string[] = [];
  private readonly context: Paintable = {
    fillStyle: "",
    fillRect: (x, y, w, h) => void this.fills.push(`${x},${y},${w},${h} ${String(this.context.fillStyle)}`),
    putImageData: (data, x, y) => void this.puts.push(`${data.width}x${data.height}@${x},${y}`),
  };

  get width(): number {
    return this.w;
  }

  set width(value: number) {
    this.w = value;
    this.sized++;
  }

  get height(): number {
    return this.h;
  }

  set height(value: number) {
    this.h = value;
    this.sized++;
  }

  getContext(): Paintable {
    return this.context;
  }

  remove(): void {
    this.removed = true;
  }
}

function surfaces(dpr = 1): { popups: PopupSurfaces; canvases: FakeCanvas[] } {
  const canvases: FakeCanvas[] = [];
  const popups = new PopupSurfaces(
    () => {
      const canvas = new FakeCanvas();
      canvases.push(canvas);
      return canvas;
    },
    dpr,
    (pixels, width, height) => ({ data: pixels, width, height }) as unknown as ImageData,
  );
  return { popups, canvases };
}

/** A frame of a surface: one rectangle of opaque pixels per entry. */
function frame(surfaceId: number, seq: number, full: boolean, rects: [number, number, number, number][], scale = 1): ArrayBuffer {
  const encoded = encodeFrame({
    flags: full ? FrameFlags.fullFrame : 0,
    documentId: surfaceId,
    frameSeq: seq,
    scale,
    viewportX: 0,
    viewportY: 0,
    viewportWidth: 16384,
    viewportHeight: 16384,
    compression: FrameCompression.none,
    rects: rects.map(([x, y, width, height]) => ({ x, y, width, height, payload: new Uint8Array(width * height * 4).fill(255) })),
  });
  return encoded.buffer.slice(encoded.byteOffset, encoded.byteOffset + encoded.byteLength) as ArrayBuffer;
}

describe("popupBox", () => {
  it("places a popup by the view's zoom and scroll", () => {
    expect(popupBox(menu, { zoom: 1, scrollX: 0, scrollY: 0 }, 1)).toEqual({ x: 14, y: 52, width: 152, height: 76 });
    expect(popupBox(menu, { zoom: 2, scrollX: 10, scrollY: 4 }, 1)).toEqual({ x: 18, y: 100, width: 304, height: 152 });
    expect(popupBox(menu, { zoom: 0.25, scrollX: -10, scrollY: -10 }, 1)).toEqual({ x: 14, y: 23, width: 38, height: 19 });
    expect(popupBox(menu, { zoom: 8, scrollX: 100, scrollY: 400 }, 1)).toEqual({ x: 12, y: 16, width: 1216, height: 608 });
  });

  it("puts the corner on a whole device pixel, so that the frames stay pixel exact", () => {
    // 150%: 14 * 1.5 = 21 and 52 * 1.5 = 78 CSS pixels; a scroll of a third of a pixel is snapped away.
    const box = popupBox(menu, { zoom: 1.5, scrollX: 0.3, scrollY: 0.3 }, 1);
    expect([box.x, box.y]).toEqual([21, 78]);
    // At a device pixel ratio of 2, half CSS pixels are whole device pixels.
    const fine = popupBox(menu, { zoom: 1, scrollX: 0.4, scrollY: 0.6 }, 2);
    expect([fine.x, fine.y]).toEqual([13.5, 51.5]);
    // The overlay itself may start between device pixels of the window: the popup's corner is whole there.
    const shifted = popupBox(menu, { zoom: 1, scrollX: 0, scrollY: 0 }, 1.5, { x: 100.4, y: 30.2 });
    expect((100.4 + shifted.x) * 1.5).toBeCloseTo(Math.round((100.4 + shifted.x) * 1.5), 9);
    expect((30.2 + shifted.y) * 1.5).toBeCloseTo(Math.round((30.2 + shifted.y) * 1.5), 9);
    expect(Math.abs(shifted.x - 14)).toBeLessThan(0.5);
  });
});

describe("extentWithPopups", () => {
  it("is the form's size while no popup reaches beyond it", () => {
    expect(extentWithPopups(656, 459, [])).toEqual({ width: 656, height: 459 });
    expect(extentWithPopups(656, 459, [menu, subMenu])).toEqual({ width: 656, height: 459 });
  });

  it("includes a popup that reaches beyond the form: it can be scrolled to", () => {
    expect(extentWithPopups(200, 100, [menu, subMenu])).toEqual({ width: 282, height: 152 });
    expect(extentWithPopups(300, 100, [menu])).toEqual({ width: 300, height: 128 });
  });
});

describe("PopupSurfaces", () => {
  it("makes a canvas per popup, placed at the view, and nothing shows before its first frame", () => {
    const { popups, canvases } = surfaces();
    popups.setView({ zoom: 2, scrollX: 10, scrollY: 4 });
    popups.set([menu, subMenu]);
    expect(popups.popups).toEqual([menu, subMenu]);
    expect(canvases).toHaveLength(2);
    expect(canvases[0]!.className).toBe("popup-surface");
    expect(canvases[0]!.dataset["surface"]).toBe("7");
    expect(canvases[0]!.style).toEqual({ left: "18px", top: "100px", width: "304px", height: "152px" });
    expect(canvases[1]!.style).toEqual({ left: "320px", top: "204px", width: "234px", height: "96px" });
    expect([canvases[0]!.width, canvases[0]!.height]).toEqual([0, 0]);
    expect(popups.has(7)).toBe(true);
    expect(popups.has(9)).toBe(false);
  });

  it("follows the view", () => {
    const { popups, canvases } = surfaces();
    popups.set([menu]);
    expect(canvases[0]!.style).toEqual({ left: "14px", top: "52px", width: "152px", height: "76px" });
    popups.setView({ zoom: 0.5, scrollX: -20, scrollY: 0 });
    expect(canvases[0]!.style).toEqual({ left: "27px", top: "26px", width: "76px", height: "38px" });
  });

  it("keeps the canvas of a popup that stays, removes one that is gone, and moves one sent elsewhere", () => {
    const { popups, canvases } = surfaces();
    popups.set([menu, subMenu]);
    popups.set([{ ...menu, bounds: { ...menu.bounds, x: 40 } }]);
    expect(canvases).toHaveLength(2);
    expect(canvases[0]!.removed).toBe(false);
    expect(canvases[0]!.style.left).toBe("40px");
    expect(canvases[1]!.removed).toBe(true);
    expect(popups.has(8)).toBe(false);
    popups.set([]);
    expect(canvases[0]!.removed).toBe(true);
    expect(popups.popups).toEqual([]);
  });

  it("paints a popup's frames on its canvas, which takes a full frame's size, and gives them back for the acknowledgement", () => {
    const { popups, canvases } = surfaces();
    popups.set([menu, subMenu]);
    const painted = popups.paint(frame(7, 1, true, [[0, 0, 152, 76]]));
    expect(painted).toMatchObject({ documentId: 7, frameSeq: 1 });
    expect([canvases[0]!.width, canvases[0]!.height]).toEqual([152, 76]);
    expect(canvases[0]!.puts).toEqual(["152x76@0,0"]);
    expect(canvases[0]!.dataset["paintedSeq"]).toBe("1");
    // Nothing opaque is filled under the frame: the popup's own transparency shows the design under it.
    expect(canvases[0]!.fills).toEqual(["0,0,152,76 rgba(0, 0, 0, 0)"]);
    expect(canvases[1]!.puts).toEqual([]);

    // A partial frame paints its rectangles where they are, without sizing the canvas (that would clear it).
    const sized = canvases[0]!.sized;
    expect(popups.paint(frame(7, 2, false, [[4, 24, 140, 22]]))).toMatchObject({ frameSeq: 2 });
    expect(canvases[0]!.puts).toEqual(["152x76@0,0", "140x22@4,24"]);
    expect(canvases[0]!.sized).toBe(sized);

    // A full frame of the same size does not size it either; one at another zoom does.
    popups.paint(frame(7, 3, true, [[0, 0, 152, 76]]));
    expect(canvases[0]!.sized).toBe(sized);
    popups.paint(frame(7, 4, true, [[0, 0, 304, 152]], 2));
    expect([canvases[0]!.width, canvases[0]!.height]).toEqual([304, 152]);
  });

  it("shows a popup's pixels one device pixel each at a fractional pixel ratio, and stretches pixels of another scale", () => {
    // 150%: 151 by 75 design units are 226.5 by 112.5 device pixels; the server renders 227 by 113.
    const odd: SurfacePopup = { surfaceId: 9, bounds: { x: 10, y: 10, width: 151, height: 75 } };
    const { popups, canvases } = surfaces(1.5);
    popups.set([odd]);
    expect(canvases[0]!.style).toMatchObject({ width: "151px", height: "75px" });
    popups.paint(frame(9, 1, true, [[0, 0, 227, 113]], 1.5));
    expect(parseFloat(canvases[0]!.style.width) * 1.5).toBeCloseTo(227, 6);
    expect(parseFloat(canvases[0]!.style.height) * 1.5).toBeCloseTo(113, 6);

    // The view zooms: until a frame of the new scale is in, the old pixels are stretched to the popup's place.
    popups.setView({ zoom: 2, scrollX: 0, scrollY: 0 });
    expect(canvases[0]!.style).toMatchObject({ width: "302px", height: "150px" });
    popups.paint(frame(9, 2, true, [[0, 0, 453, 225]], 3));
    expect(canvases[0]!.style).toMatchObject({ width: "302px", height: "150px" });

    // A popup the server renders smaller than the view (a very large one) stays stretched.
    popups.paint(frame(9, 3, true, [[0, 0, 200, 100]], 1.3));
    expect(canvases[0]!.style).toMatchObject({ width: "302px", height: "150px" });
  });

  it("leaves the frames of other surfaces to the page", () => {
    const { popups, canvases } = surfaces();
    popups.set([menu]);
    expect(popups.paint(frame(1, 1, true, [[0, 0, 10, 10]]))).toBeNull();
    // A popup that is gone: its late frames are nobody's.
    popups.set([]);
    expect(popups.paint(frame(7, 5, true, [[0, 0, 152, 76]]))).toBeNull();
    expect(canvases[0]!.puts).toEqual([]);
  });

  it("places an editor's popups from the editor's canvas, in the element that holds them (a list under a box of a dialog)", () => {
    // The editor's popup: a border of 1 and a title bar of 22 above the canvas, whose corner is at (300.4, 122.2) in
    // the window. The list of a box at (55, 56), 275 wide, opens under it; another reaches below a dialog 414 high.
    const canvases: FakeCanvas[] = [];
    const corner = { x: 300.4, y: 122.2, dx: 0, dy: 22 };
    const popups = new PopupSurfaces(
      () => {
        const canvas = new FakeCanvas();
        canvases.push(canvas);
        return canvas;
      },
      1,
      (pixels, width, height) => ({ data: pixels, width, height }) as unknown as ImageData,
      () => corner,
    );
    const list: SurfacePopup = { surfaceId: 31, bounds: { x: 55, y: 79, width: 275, height: 32 } };
    const below: SurfacePopup = { surfaceId: 32, bounds: { x: 343, y: 350, width: 208, height: 122 } };
    popups.set([list, below]);

    // An editor is shown at 100%: a design unit is a CSS pixel; the corner is snapped to the window's device pixels.
    expect(parseFloat(canvases[0]!.style.left)).toBeCloseTo(54.6, 6);
    expect(parseFloat(canvases[0]!.style.top)).toBeCloseTo(78.8 + 22, 6);
    expect(canvases[0]!.style).toMatchObject({ width: "275px", height: "32px" });
    expect(parseFloat(canvases[1]!.style.top) + parseFloat(canvases[1]!.style.height)).toBeGreaterThan(22 + 414);

    // Its frames are its own; the editor's (another id) are not.
    expect(popups.paint(frame(31, 1, true, [[0, 0, 275, 32]]))).toMatchObject({ documentId: 31, frameSeq: 1 });
    expect(popups.paint(frame(30, 1, true, [[0, 0, 566, 414]]))).toBeNull();

    // The dialog was dragged by its title bar: the next placing is from where the canvas is now.
    corner.x = 100;
    corner.y = 50;
    popups.set([list]);
    expect(canvases[0]!.style).toMatchObject({ left: "55px", top: "101px" });
    expect(canvases[1]!.removed).toBe(true);

    // The editor closed: nothing is left.
    popups.set([]);
    expect(canvases[0]!.removed).toBe(true);
    expect(popups.popups).toEqual([]);
  });
});

describe("tooltips (protocol 22)", () => {
  const tip: SurfacePopup = { surfaceId: 9, bounds: { x: 480, y: 372, width: 150, height: 19 }, tooltip: true };

  it("gives a tooltip's canvas a class of its own, which takes no pointer", () => {
    expect(popupClass(menu)).toBe("popup-surface");
    expect(popupClass(tip)).toBe("popup-surface tip");
    const { popups, canvases } = surfaces();
    popups.set([menu, tip]);
    expect(canvases.map((c) => c.className)).toEqual(["popup-surface", "popup-surface tip"]);
    // Placed and painted like any popup.
    expect(canvases[1]!.style.left).toBe("480px");
    expect(canvases[1]!.style.top).toBe("372px");
    expect(popups.paint(frame(9, 1, true, [[0, 0, 150, 19]]))?.frameSeq).toBe(1);
    expect(canvases[1]!.puts).toEqual(["150x19@0,0"]);
  });

  it("does not count a tooltip among the popups that take input", () => {
    expect(inputPopups([menu, tip, subMenu])).toEqual([menu, subMenu]);
    expect(inputPopups([tip])).toEqual([]);
  });
});
