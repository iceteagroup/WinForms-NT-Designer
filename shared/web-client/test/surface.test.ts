import { describe, expect, it } from "vitest";
import { encodeFrame } from "../../protocol-ts/src/frames";
import { FrameCompression, FrameFlags } from "../../protocol-ts/src/protocol.generated";
import { lz4FrameFixture } from "../../protocol-ts/test/fixtures.generated";
import { blurEnds, closesWhenLeft, draggedPlace, editsSelection, editorBorder, editorLabel, editorOuterSize, editorPoint, editorRole, editorShape, escapeCancels, fitPopup, fillsArea, gripKeep, gripOf, InputsInFlight, leavesEditor, moveRegions, movesEditor, outsideEditor, pixels, popupPoint, PopupsApplied, routeFrame, sameEditor, serverShape, snappedPlace, visibleAreaOf, WheelSteps, wheelLine } from "../src/propertyeditor";
import { FramePainter, snapToDevicePixels, viewportFor, type MakeImageData, type Paintable } from "../src/surface";

/** Records paint calls; ImageData is replaced by a plain object (node has no ImageData). */
class FakeContext implements Paintable {
  fillStyle: Paintable["fillStyle"] = "";
  readonly calls: string[] = [];
  readonly images: { x: number; y: number; width: number; height: number; pixels: number[] }[] = [];

  fillRect(x: number, y: number, w: number, h: number): void {
    this.calls.push(`fill ${String(this.fillStyle)} ${x},${y},${w},${h}`);
  }

  putImageData(data: ImageData, x: number, y: number): void {
    this.calls.push(`put ${x},${y} ${data.width}x${data.height}`);
    this.images.push({ x, y, width: data.width, height: data.height, pixels: [...data.data] });
  }
}

const makeImageData: MakeImageData = (pixels, width, height) => ({ data: pixels, width, height, colorSpace: "srgb" }) as unknown as ImageData;

function frameBytes(flags: number, rects: { x: number; y: number; width: number; height: number; payload: Uint8Array }[], viewportX = 0, viewportY = 0) {
  const bytes = encodeFrame({ flags, documentId: 1, frameSeq: 9, scale: 1, viewportX, viewportY, viewportWidth: 100, viewportHeight: 50, compression: FrameCompression.none, rects });
  return bytes.buffer.slice(bytes.byteOffset, bytes.byteOffset + bytes.byteLength) as ArrayBuffer;
}

describe("FramePainter", () => {
  it("clears with the background on a full frame, then paints each rectangle relative to the viewport", () => {
    const context = new FakeContext();
    const painter = new FramePainter(context, "#f0f0f0", makeImageData);
    const red = Uint8Array.of(255, 0, 0, 255);

    const frame = painter.paint(frameBytes(FrameFlags.fullFrame, [{ x: 30, y: 20, width: 1, height: 1, payload: red }], 10, 5), 100, 50);

    expect(context.calls).toEqual(["fill #f0f0f0 0,0,100,50", "put 20,15 1x1"]);
    expect(context.images[0]!.pixels).toEqual([255, 0, 0, 255]);
    expect(frame.frameSeq).toBe(9);
    expect(painter.lastSeq).toBe(9);
  });

  it("paints partial frames without clearing", () => {
    const context = new FakeContext();
    new FramePainter(context, "#000", makeImageData).paint(frameBytes(FrameFlags.none, [{ x: 0, y: 0, width: 2, height: 1, payload: new Uint8Array(8) }]), 100, 50);

    expect(context.calls).toEqual(["put 0,0 2x1"]);
  });

  it("decompresses LZ4 frames (the .NET fixture)", () => {
    const context = new FakeContext();
    const bin = Uint8Array.from(Buffer.from(lz4FrameFixture.rects[0]!.payloadHex, "hex"));
    const bytes = encodeFrame({ ...lz4FrameFixture, rects: [{ x: 0, y: 0, width: 16, height: 4, payload: bin }] });

    new FramePainter(context, "#000", makeImageData).paint(bytes.buffer as ArrayBuffer, 16, 4);

    expect(Buffer.from(context.images[0]!.pixels).toString("hex")).toBe(lz4FrameFixture.pixelsHex);
  });
});

describe("snapToDevicePixels", () => {
  it("shifts a box onto whole device pixels", () => {
    expect(snapToDevicePixels(0, 31.1875, 2)).toEqual({ dx: 0, dy: -0.1875 });
    expect(snapToDevicePixels(10, 32, 1.5)).toEqual({ dx: 0, dy: 0 });
    const { dy } = snapToDevicePixels(0, 31.1875, 2);
    expect((31.1875 + dy) * 2 % 1).toBe(0);
  });
});

describe("viewportFor", () => {
  it("maps CSS pixels to whole device pixels and back exactly", () => {
    expect(viewportFor(800.5, 600, 1)).toEqual({ deviceWidth: 800, deviceHeight: 600, width: 800, height: 600 });
    expect(viewportFor(801, 601, 2)).toEqual({ deviceWidth: 1602, deviceHeight: 1202, width: 801, height: 601 });
    expect(viewportFor(100, 100, 1.5)).toEqual({ deviceWidth: 150, deviceHeight: 150, width: 100, height: 100 });
  });
});

describe("routeFrame", () => {
  it("sends the designed document's frames to the surface and its glyph layer to the layer", () => {
    expect(routeFrame({ flags: FrameFlags.fullFrame, documentId: 3 }, 3, null)).toBe("surface");
    expect(routeFrame({ flags: FrameFlags.glyphLayer, documentId: 3 }, 3, 7)).toBe("layer");
  });

  it("sends the open editor's frames to the editor, and ignores others", () => {
    expect(routeFrame({ flags: 0, documentId: 7 }, 3, 7)).toBe("editor");
    expect(routeFrame({ flags: 0, documentId: 7 }, 3, null)).toBe("ignore");
    expect(routeFrame({ flags: 0, documentId: 9 }, 3, 7)).toBe("ignore");
    expect(routeFrame({ flags: FrameFlags.dragPreview, documentId: 3 }, 3, null)).toBe("ignore");
  });
});

describe("PopupsApplied (protocol 22)", () => {
  it("stamps a pointer event with the last change of the popups that was applied", () => {
    const applied = new PopupsApplied();
    const press = { documentId: 7, kind: "down" };
    expect(applied.stamp(press)).toEqual({ documentId: 7, kind: "down", popupsVersion: 0 });
    applied.apply(3);
    expect(applied.stamp(press)).toEqual({ documentId: 7, kind: "down", popupsVersion: 3 });
    // A notification without a number (none known) leaves what was applied.
    applied.apply(undefined);
    expect(applied.version).toBe(3);
    applied.apply(5);
    expect(applied.stamp(press).popupsVersion).toBe(5);
    // The parameters themselves are not changed.
    expect(press).toEqual({ documentId: 7, kind: "down" });
  });

  it("starts anew with another editor", () => {
    const applied = new PopupsApplied();
    applied.apply(9);
    applied.reset();
    expect(applied.stamp({}).popupsVersion).toBe(0);
  });
});

describe("visibleAreaOf (protocol 22)", () => {
  it("is the window in the units of the editor's surface, from the corner of its canvas", () => {
    expect(visibleAreaOf({ left: 720, top: 298 }, { width: 1280, height: 720 })).toEqual({ x: -720, y: -298, width: 1280, height: 720 });
    // An editor in the page's corner: no negative zero.
    const corner = visibleAreaOf({ left: 0, top: 0 }, { width: 400, height: 300 });
    expect(Object.is(corner.x, 0) && Object.is(corner.y, 0)).toBe(true);
    // The room under a point of the surface is what is left of the window below it.
    const area = visibleAreaOf({ left: 720, top: 298 }, { width: 1280, height: 720 });
    expect(area.y + area.height - 240).toBe(182);
  });
});

describe("leavesEditor", () => {
  it("is the pointer going from an editor's canvas to something that is not the editor's", () => {
    expect(leavesEditor(false, false)).toBe(true);
    // From the dialog onto its open list, or back.
    expect(leavesEditor(false, true)).toBe(false);
    // A button is down: the canvas pressed keeps the pointer (a scroll bar dragged beyond its list).
    expect(leavesEditor(true, false)).toBe(false);
  });
});

describe("fitPopup", () => {
  it("keeps a popup that fits where it was asked", () => {
    expect(fitPopup({ x: 100, y: 50 }, { width: 200, height: 100 }, { width: 1280, height: 720 })).toEqual({ x: 100, y: 50 });
  });

  it("moves a popup past the right or bottom edge back into the window", () => {
    expect(fitPopup({ x: 1100, y: 380 }, { width: 380, height: 300 }, { width: 1280, height: 720 })).toEqual({ x: 896, y: 380 });
    expect(fitPopup({ x: 100, y: 600 }, { width: 200, height: 300 }, { width: 1280, height: 720 })).toEqual({ x: 100, y: 416 });
  });

  it("puts a popup larger than the window at its top left corner", () => {
    expect(fitPopup({ x: 300, y: 300 }, { width: 2000, height: 1000 }, { width: 1280, height: 720 })).toEqual({ x: 0, y: 0 });
  });
});

describe("an editor's own frame: the page draws none", () => {
  // The Font dialog's caption as the server tells it: the band between the border and the close button.
  const caption = { id: "caption:0", componentId: "okButton", kind: "drag", rect: { x: 9, y: 9, width: 398, height: 30 }, cursor: "default", look: "none", hasMenu: false, drag: { axis: "both" } } as const;

  it("a modal editor is a dialog, every other a drop-down", () => {
    expect(editorShape("modal")).toBe("dialog");
    expect(editorShape("dropDown")).toBe("dropDown");
    expect(editorShape("none")).toBe("dropDown");
  });

  it("the server has the last word on the shape: a dialog when it told what moves the editor, a drop-down when it said nothing", () => {
    // An editor whose kind is DropDown and that shows a dialog; a kind of Modal that shows a drop-down control.
    expect(serverShape(true)).toBe("dialog");
    expect(serverShape(false)).toBe("dropDown");
    // A dialog nothing moves is told with no adorners, and is a dialog all the same.
    expect(moveRegions([])).toEqual([]);
  });

  it("a dialog is a dialog to assistive technology, a drop-down a group; both are named after the property", () => {
    expect(editorRole("dialog")).toBe("dialog");
    expect(editorRole("dropDown")).toBe("group");
    expect(editorLabel("Font")).toBe("Font editor");
    expect(editorLabel("BackColor")).toBe("BackColor editor");
    expect(editorLabel(null)).toBe("Property editor");
    expect(editorLabel("")).toBe("Property editor");
  });

  it("a dialog of the design area's size, in whole pixels, was maximized", () => {
    expect(fillsArea({ width: 900, height: 600 }, { width: 900.5, height: 600 })).toBe(true);
    expect(fillsArea({ width: 900, height: 600 }, { width: 900, height: 600.9 })).toBe(true);
    expect(fillsArea({ width: 556, height: 419 }, { width: 900.5, height: 600 })).toBe(false);
    expect(fillsArea({ width: 900, height: 599 }, { width: 900.5, height: 600 })).toBe(false);
  });

  it("a place is read back from the style it was given, fractions of a pixel too", () => {
    expect(pixels("120.5px")).toBe(120.5);
    expect(pixels("100.33333333333333px")).toBeCloseTo(100.33333333333333, 12);
    expect(pixels("-12px")).toBe(-12);
    expect(pixels("")).toBe(0);
    expect(pixels("auto")).toBe(0);
  });

  it("a dialog has nothing of the page's around it; a drop-down has a line, and neither has a header", () => {
    expect(editorBorder("dialog")).toBe(0);
    expect(editorBorder("dropDown")).toBe(1);
    expect(editorOuterSize({ width: 452, height: 361 }, "dialog")).toEqual({ width: 452, height: 361 });
    expect(editorOuterSize({ width: 194, height: 220 }, "dropDown")).toEqual({ width: 196, height: 222 });
  });

  it("the parts that move an editor are the drag adorners that move freely", () => {
    expect(moveRegions([caption])).toEqual([{ x: 9, y: 9, width: 398, height: 30 }]);
    expect(
      moveRegions([
        caption,
        { ...caption, drag: { axis: "horizontal" } },
        { kind: "drag", rect: caption.rect },
        { kind: "click", rect: { x: 0, y: 0, width: 10, height: 10 }, click: { icon: "add" } } as never,
        { kind: "text", rect: { x: 0, y: 0, width: 10, height: 10 } } as never,
      ]),
    ).toEqual([caption.rect]);
    expect(moveRegions([])).toEqual([]);
    expect(moveRegions(undefined)).toEqual([]);
    expect(moveRegions(null)).toEqual([]);
  });

  it("a press moves the editor on its caption only: not on its close button, its border or its controls", () => {
    const regions = moveRegions([caption]);
    expect(movesEditor(regions, { x: 9, y: 9 })).toBe(true);
    expect(movesEditor(regions, { x: 200, y: 24 })).toBe(true);
    expect(movesEditor(regions, { x: 406.9, y: 38.9 })).toBe(true);
    // The far edges are not the region's (the close button begins there).
    expect(movesEditor(regions, { x: 407, y: 24 })).toBe(false);
    expect(movesEditor(regions, { x: 200, y: 39 })).toBe(false);
    expect(movesEditor(regions, { x: 8.9, y: 24 })).toBe(false);
    expect(movesEditor(regions, { x: 200, y: 8.9 })).toBe(false);
    expect(movesEditor(regions, { x: 425, y: 24 })).toBe(false);
    expect(movesEditor(regions, { x: 200, y: 200 })).toBe(false);
    // A drop-down has no caption: nothing moves it.
    expect(movesEditor([], { x: 20, y: 10 })).toBe(false);
  });

  it("a caption of several parts moves the editor on each", () => {
    const regions = [
      { x: 30, y: 0, width: 100, height: 4 },
      { x: 9, y: 4, width: 300, height: 26 },
    ];
    expect(movesEditor(regions, { x: 40, y: 2 })).toBe(true);
    expect(movesEditor(regions, { x: 10, y: 2 })).toBe(false);
    expect(movesEditor(regions, { x: 10, y: 10 })).toBe(true);
  });

  it("a dragged editor follows the pointer from where it was", () => {
    const window = { width: 1280, height: 720 };
    const size = { width: 452, height: 361 };
    const start = { x: 414, y: 180 };
    const down = { clientX: 500, clientY: 200 };
    expect(draggedPlace(start, down, down, size, window)).toEqual(start);
    expect(draggedPlace(start, down, { clientX: 400, clientY: 240 }, size, window)).toEqual({ x: 314, y: 220 });
    expect(draggedPlace(start, down, { clientX: 620.5, clientY: 150 }, size, window)).toEqual({ x: 534.5, y: 130 });
  });

  it("an editor's canvas starts on a whole device pixel, so its frames are not resampled", () => {
    // A dialog of an odd width, centered: half a pixel off at a pixel ratio of 1.
    expect(snappedPlace({ x: 413.5, y: 179.5 }, "dialog", 1)).toEqual({ x: 414, y: 180 });
    expect(snappedPlace({ x: 414, y: 180 }, "dialog", 1)).toEqual({ x: 414, y: 180 });
    // At 1.5 a whole CSS pixel may be half a device pixel: the dialog's corner goes to the nearest device pixel.
    const dialog = snappedPlace({ x: 101, y: 33 }, "dialog", 1.5);
    expect(dialog.x * 1.5).toBeCloseTo(152, 9);
    expect(dialog.y * 1.5).toBeCloseTo(50, 9);
    expect(snappedPlace({ x: 100, y: 34 }, "dialog", 1.5)).toEqual({ x: 100, y: 34 });
    // A drop-down's canvas is inside the page's line of one CSS pixel: that corner is the one on a device pixel.
    const dropDown = snappedPlace({ x: 100, y: 34 }, "dropDown", 1.5);
    expect((dropDown.x + 1) * 1.5).toBeCloseTo(152, 9);
    expect((dropDown.y + 1) * 1.5).toBeCloseTo(53, 9);
    expect(snappedPlace({ x: 100, y: 34 }, "dropDown", 1)).toEqual({ x: 100, y: 34 });
    expect(snappedPlace({ x: 100, y: 34 }, "dropDown", 2)).toEqual({ x: 100, y: 34 });
    // Never more than half a device pixel away from where it was asked.
    for (const dpr of [1, 1.25, 1.5, 1.75, 2, 3]) {
      for (const x of [0, 0.3, 7, 101, 413.5]) {
        expect(Math.abs(snappedPlace({ x, y: x }, "dialog", dpr).x - x) * dpr).toBeLessThanOrEqual(0.5 + 1e-9);
      }
    }
  });

  it("an editor is taken hold of by the largest part that moves it", () => {
    expect(gripOf([])).toBeNull();
    expect(gripOf([caption.rect])).toEqual(caption.rect);
    // A caption around its icon: the edge above, the piece left of the icon, the long piece right of it.
    const parts = [
      { x: 9, y: 9, width: 400, height: 3 },
      { x: 9, y: 12, width: 8, height: 16 },
      { x: 33, y: 12, width: 376, height: 16 },
    ];
    expect(gripOf(parts)).toEqual(parts[2]);
  });

  it("a dialog larger than the window goes out of it along that axis, while part of its caption stays in the window", () => {
    // A narrow page (a tool window's width): the Font dialog is wider than it, and as high as fits.
    const window = { width: 300, height: 600 };
    const size = { width: 452, height: 361 };
    const regions = [{ x: 9, y: 9, width: 398, height: 30 }];
    const start = { x: 0, y: 100 };
    const down = { clientX: 100, clientY: 120 };
    // To the left until its close button, right of the caption, is in the window: 452 - 300 = 152 and more.
    expect(draggedPlace(start, down, { clientX: -60, clientY: 120 }, size, window, regions)).toEqual({ x: -160, y: 100 });
    // No further than the caption's last pixels (gripKeep of them stay in the window).
    expect(draggedPlace(start, down, { clientX: -900, clientY: 120 }, size, window, regions)).toEqual({ x: gripKeep - (9 + 398), y: 100 });
    // To the right as far as the caption's first pixels.
    expect(draggedPlace(start, down, { clientX: 900, clientY: 120 }, size, window, regions)).toEqual({ x: 300 - 9 - gripKeep, y: 100 });
    // It fits in the height: it stays in the window that way, as before.
    expect(draggedPlace(start, down, { clientX: 100, clientY: -900 }, size, window, regions)).toEqual({ x: 0, y: 0 });
    expect(draggedPlace(start, down, { clientX: 100, clientY: 2000 }, size, window, regions)).toEqual({ x: 0, y: 600 - 361 - 4 });

    // Higher than the window: down until the caption is at the window's lower edge, never up beyond its upper edge.
    const low = { width: 1280, height: 300 };
    expect(draggedPlace(start, down, { clientX: 100, clientY: 2000 }, size, low, regions)).toEqual({ x: 0, y: 300 - 9 - 30 });
    expect(draggedPlace(start, down, { clientX: 100, clientY: -2000 }, size, low, regions)).toEqual({ x: 0, y: -9 });
    expect(draggedPlace(start, down, { clientX: 2000, clientY: 120 }, size, low, regions)).toEqual({ x: 1280 - 452 - 4, y: 100 });
  });

  it("a caption narrower than what is kept in the window stays in it whole", () => {
    const place = draggedPlace({ x: 0, y: 0 }, { clientX: 0, clientY: 0 }, { clientX: -5000, clientY: 0 }, { width: 400, height: 100 }, { width: 300, height: 600 }, [{ x: 10, y: 4, width: 20, height: 16 }]);
    expect(place).toEqual({ x: -10, y: 0 });
  });

  it("an editor nothing moves is not dragged out of the window", () => {
    expect(draggedPlace({ x: 0, y: 0 }, { clientX: 0, clientY: 0 }, { clientX: -500, clientY: -500 }, { width: 452, height: 361 }, { width: 300, height: 300 })).toEqual({ x: 0, y: 0 });
  });

  it("a dragged editor stays in the window", () => {
    const window = { width: 1280, height: 720 };
    const size = { width: 452, height: 361 };
    const start = { x: 414, y: 180 };
    const down = { clientX: 500, clientY: 200 };
    expect(draggedPlace(start, down, { clientX: -400, clientY: -300 }, size, window)).toEqual({ x: 0, y: 0 });
    expect(draggedPlace(start, down, { clientX: 2000, clientY: 1500 }, size, window)).toEqual({ x: 1280 - 452 - 4, y: 720 - 361 - 4 });
  });
});

describe("an editor's popups (the list of a combo box of a streamed dialog)", () => {
  it("Escape closes the editor, unless a popup of it is open: then the key is the server's, which closes the popup", () => {
    expect(escapeCancels("Escape", false)).toBe(true);
    expect(escapeCancels("Escape", true)).toBe(false);
    expect(escapeCancels("Enter", false)).toBe(false);
    expect(escapeCancels("ArrowDown", true)).toBe(false);
  });

  it("a drop-down editor closes when the user turns to something else; a dialog stays until it is closed", () => {
    expect(closesWhenLeft("dropDown")).toBe(true);
    expect(closesWhenLeft("dialog")).toBe(false);
    // What the server says is the shape: an editor that calls itself a drop-down and shows a dialog stays.
    expect(closesWhenLeft(serverShape(true))).toBe(false);
    expect(closesWhenLeft(serverShape(false))).toBe(true);
  });

  it("a drop-down's button is a toggle: the editor asked for is the one open, or the one a press just closed", () => {
    const open = { component: "grid1", property: "BackColor" };
    expect(sameEditor(open, "grid1", "BackColor")).toBe(true);
    expect(sameEditor(open, "grid1", "ForeColor")).toBe(false);
    expect(sameEditor(open, "button1", "BackColor")).toBe(false);
    expect(sameEditor(null, "grid1", "BackColor")).toBe(false);
    // Nothing was open when the press came.
    expect(sameEditor({ component: null, property: null }, "grid1", "BackColor")).toBe(false);
  });

  it("a lost focus ends the drop-down that was open then, if it is still open a task later and the page has not the focus", () => {
    expect(blurEnds(7, 7, false)).toBe(true);
    // The page tells its listeners of a blur that is none (to close its menus), or the focus came back at once.
    expect(blurEnds(7, 7, true)).toBe(false);
    // Closed meanwhile, or another editor is open by now.
    expect(blurEnds(7, null, false)).toBe(false);
    expect(blurEnds(7, 8, false)).toBe(false);
  });

  it("an open editor is of the selection while its component alone is selected", () => {
    expect(editsSelection("grid1", ["grid1"])).toBe(true);
    expect(editsSelection("grid1", ["Form1"])).toBe(false);
    expect(editsSelection("grid1", ["grid1", "button1"])).toBe(false);
    expect(editsSelection("grid1", [])).toBe(false);
    expect(editsSelection(null, ["grid1"])).toBe(false);
  });

  it("a point of the page is a point of the editor's surface from its canvas' corner, also beyond the canvas", () => {
    const canvas = { left: 300, top: 144 };
    expect(editorPoint({ clientX: 455, clientY: 164 }, canvas)).toEqual({ x: 155, y: 20 });
    // In a list that reaches below a dialog 414 high, and left of one: the same corner.
    expect(editorPoint({ clientX: 700, clientY: 600 }, canvas)).toEqual({ x: 400, y: 456 });
    expect(editorPoint({ clientX: 290.5, clientY: 100 }, canvas)).toEqual({ x: -9.5, y: -44 });
  });

  it("a press elsewhere in the page is sent as one that no surface of the editor covers", () => {
    expect(outsideEditor.x).toBeLessThan(-8192);
    expect(outsideEditor.y).toBeLessThan(-8192);
  });

  it("a mouse's notch is sent as 120 at once, down and right positive, whatever unit the browser uses", () => {
    const wheel = new WheelSteps();
    expect(wheel.take({ deltaX: 0, deltaY: 100, deltaMode: 0 })).toEqual({ deltaX: 0, deltaY: 120 });
    expect(wheel.take({ deltaX: 0, deltaY: -100, deltaMode: 0 })).toEqual({ deltaX: 0, deltaY: -120 });
    expect(wheel.take({ deltaX: 100, deltaY: 0, deltaMode: 0 })).toEqual({ deltaX: 120, deltaY: 0 });
    expect(wheel.take({ deltaX: 0, deltaY: 3, deltaMode: 1 })).toEqual({ deltaX: 0, deltaY: 120 });
    expect(wheel.take({ deltaX: 0, deltaY: 1, deltaMode: 2 })).toEqual({ deltaX: 0, deltaY: 360 });
    // Ten notches in a row lose nothing to rounding.
    let sum = 0;
    for (let i = 0; i < 10; i++) {
      sum += wheel.take({ deltaX: 0, deltaY: 100, deltaMode: 0 })?.deltaY ?? 0;
    }

    expect(sum).toBe(1200);
  });

  it("a touchpad's small steps are summed and sent as whole lines only: a list does not scroll a line for each event", () => {
    // winforms-nt scrolls at least one line for any delta that is not zero, so sixty events of 4 pixels (240 pixels
    // of travel: 2.4 notches, 7.2 lines) must not become sixty lines.
    const wheel = new WheelSteps();
    const sent: number[] = [];
    for (let i = 0; i < 60; i++) {
      const deltas = wheel.take({ deltaX: 0, deltaY: 4, deltaMode: 0 });
      if (deltas) {
        expect(deltas.deltaX).toBe(0);
        sent.push(deltas.deltaY);
      }
    }

    expect(sent).toEqual([40, 40, 40, 40, 40, 40, 40]);
    expect(wheelLine).toBe(40);

    // What is left (0.2 of a line) counts towards the next line, the same way on.
    for (let i = 0; i < 6; i++) {
      expect(wheel.take({ deltaX: 0, deltaY: 4, deltaMode: 0 })).toBeNull();
    }

    expect(wheel.take({ deltaX: 0, deltaY: 4, deltaMode: 0 })).toEqual({ deltaX: 0, deltaY: 40 });
  });

  it("a turn the other way starts anew, each axis on its own; reset forgets what was left", () => {
    const wheel = new WheelSteps();
    expect(wheel.take({ deltaX: 0, deltaY: 30, deltaMode: 0 })).toBeNull(); // 36 of 40 down
    // Up: the 36 down are dropped, not paid back first; 30 pixels up are 36, no line yet.
    expect(wheel.take({ deltaX: 0, deltaY: -30, deltaMode: 0 })).toBeNull();
    expect(wheel.take({ deltaX: 0, deltaY: -5, deltaMode: 0 })).toEqual({ deltaX: 0, deltaY: -40 });

    // The axes do not share what is left.
    expect(wheel.take({ deltaX: 30, deltaY: 0, deltaMode: 0 })).toBeNull();
    expect(wheel.take({ deltaX: 5, deltaY: 30, deltaMode: 0 })).toEqual({ deltaX: 40, deltaY: 0 });
    expect(wheel.take({ deltaX: 0, deltaY: 5, deltaMode: 0 })).toEqual({ deltaX: 0, deltaY: 40 });

    expect(wheel.take({ deltaX: 0, deltaY: 30, deltaMode: 0 })).toBeNull();
    wheel.reset();
    expect(wheel.take({ deltaX: 0, deltaY: 30, deltaMode: 0 })).toBeNull();
    expect(wheel.take({ deltaX: 0, deltaY: 0, deltaMode: 0 })).toBeNull();
  });

  it("a point over a popup's canvas is inside the popup's bounds, also on the canvas' last device pixel", () => {
    // At a pixel ratio of 1.5 a list 275 by 32 is 413 by 48 device pixels: its canvas is 275.33 CSS pixels wide.
    const bounds = { x: 55, y: 79, width: 275, height: 32 };
    const canvas = { left: 355, top: 223, width: 413 / 1.5, height: 32 };
    expect(popupPoint({ clientX: 365, clientY: 233 }, canvas, bounds)).toEqual({ x: 55 + (10 * 275) / (413 / 1.5), y: 89 });
    const last = popupPoint({ clientX: 355 + 275.2, clientY: 223 + 32 }, canvas, bounds)!;
    expect(Math.floor(last.x)).toBe(55 + 274);
    expect(Math.floor(last.y)).toBe(79 + 31);
    expect(popupPoint({ clientX: 355, clientY: 223 }, canvas, bounds)).toEqual({ x: 55, y: 79 });

    // Not over the canvas (it keeps the pointer of a scroll bar dragged beyond it): the editor's corner counts.
    expect(popupPoint({ clientX: 700, clientY: 233 }, canvas, bounds)).toBeNull();
    expect(popupPoint({ clientX: 365, clientY: 200 }, canvas, bounds)).toBeNull();
    expect(popupPoint({ clientX: 365, clientY: 233 }, { ...canvas, width: 0 }, bounds)).toBeNull();
  });

  it("the input in flight is settled when every request sent so far is answered or has failed; later ones are not waited for", async () => {
    const inputs = new InputsInFlight();
    await inputs.settled(); // none: at once
    const answers: (() => void)[] = [];
    const request = () => new Promise<void>((resolve) => answers.push(resolve));
    void inputs.track(request());
    void inputs.track(request());
    const failing = inputs.track(Promise.reject(new Error("closed")));
    failing.catch(() => undefined);
    expect(inputs.pending).toBe(3);
    let settled = false;
    const waiting = inputs.settled().then(() => (settled = true));
    answers[0]!();
    await new Promise((resolve) => setTimeout(resolve, 0));
    expect(settled).toBe(false);
    expect(inputs.pending).toBe(1); // the failed one counts as answered

    // A request begun while waiting (the pointer moved on) does not hold the wait up.
    void inputs.track(request());
    answers[1]!();
    await waiting;
    expect(settled).toBe(true);
    expect(inputs.pending).toBe(1);
    answers[2]!();
    await new Promise((resolve) => setTimeout(resolve, 0));
    expect(inputs.pending).toBe(0);
  });

  it("an Escape pressed right after the click that opens a list closes the list: it is decided when the click is answered", async () => {
    // The order of the page's key handler (EditorPopup.key): wait for the input in flight, then ask what is open.
    const inputs = new InputsInFlight();
    let popupsOpen = false;
    let answer!: () => void;
    // The click: the server announces the list before it answers.
    void inputs.track(new Promise<void>((resolve) => (answer = resolve)));
    const decided = inputs.settled().then(() => escapeCancels("Escape", popupsOpen));
    popupsOpen = true; // surface/popups arrives
    answer();
    expect(await decided).toBe(false);

    // Decided at once, as before the fix, it would have closed the editor.
    expect(escapeCancels("Escape", false)).toBe(true);
  });
});
