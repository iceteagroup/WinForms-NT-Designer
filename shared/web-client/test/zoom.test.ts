import { describe, expect, it } from "vitest";
import { clampScroll, minThumb, scrollBar, scrollFromThumb, sliderValue, sliderZoom, stepZoom, zoomAbout, zoomLabel } from "../src/zoom";

describe("stepZoom", () => {
  it("goes to the next step and stays at the ends", () => {
    expect(stepZoom(1, 1)).toBe(1.5);
    expect(stepZoom(1, -1)).toBe(0.75);
    expect(stepZoom(8, 1)).toBe(8);
    expect(stepZoom(0.25, -1)).toBe(0.25);
    expect(stepZoom(1.2, 1)).toBe(1.5);
  });
});

describe("zoomAbout", () => {
  it("keeps the design point under the pointer in place", () => {
    const scroll = zoomAbout({ x: 10, y: 20 }, 1, 2, { x: 100, y: 50 });
    // Under the pointer at 100%: (110, 70); at 200% the pointer is 50 and 25 design units into the view.
    expect(scroll).toEqual({ x: 60, y: 45 });
  });
});

describe("clampScroll", () => {
  it("keeps the content in view, and does not scroll what fits", () => {
    expect(clampScroll({ x: -5, y: 500 }, { width: 400, height: 300 }, { width: 800, height: 400 }, 2)).toEqual({ x: 0, y: 164 });
    expect(clampScroll({ x: 30, y: 30 }, { width: 400, height: 300 }, { width: 800, height: 600 }, 1)).toEqual({ x: 0, y: 0 });
  });
});

describe("zoomLabel", () => {
  it("is a percentage", () => {
    expect(zoomLabel(0.25)).toBe("25%");
    expect(zoomLabel(8)).toBe("800%");
  });
});

describe("the zoom slider", () => {
  it("is logarithmic: 25% at -200, 100% at 0, 800% at 300", () => {
    expect(sliderValue(0.25)).toBe(-200);
    expect(sliderValue(1)).toBe(0);
    expect(sliderValue(8)).toBe(300);
    expect(sliderZoom(-200)).toBe(0.25);
    expect(sliderZoom(0)).toBe(1);
    expect(sliderZoom(300)).toBe(8);
  });

  it("gives whole percents between the steps and snaps to a step close by", () => {
    expect(sliderZoom(50)).toBe(1.41);
    expect(sliderZoom(2)).toBe(1);
    expect(sliderZoom(-1000)).toBe(0.25);
    expect(sliderZoom(1000)).toBe(8);
  });
});

describe("scrollBar", () => {
  it("hides the bar while the content fits the viewport", () => {
    expect(scrollBar(0, 300, 800, 1, 800).visible).toBe(false);
    // At 300% the same form no longer fits: the bar shows.
    expect(scrollBar(0, 300, 800, 3, 800).visible).toBe(true);
  });

  it("sizes the thumb as the visible share, and places it by the scroll", () => {
    // Content 1000 + 64 design units at 100% in an 532-pixel viewport and track: half is visible.
    const top = scrollBar(0, 1000, 532, 1, 532);
    expect(top.visible).toBe(true);
    expect(top.thumbLength).toBeCloseTo(266, 5);
    expect(top.thumbStart).toBe(0);
    const bottom = scrollBar(532, 1000, 532, 1, 532);
    expect(bottom.thumbStart).toBeCloseTo(266, 5);
  });

  it("keeps the thumb grabbable on a very long form", () => {
    expect(scrollBar(0, 100000, 500, 1, 500).thumbLength).toBe(minThumb);
  });

  it("turns a thumb position back into the scroll", () => {
    for (const scroll of [0, 100, 266, 532]) {
      const { thumbStart } = scrollBar(scroll, 1000, 532, 1, 532);
      expect(scrollFromThumb(thumbStart, 1000, 532, 1, 532)).toBeCloseTo(scroll, 5);
    }

    // Past the ends: clamped.
    expect(scrollFromThumb(-50, 1000, 532, 1, 532)).toBe(0);
    expect(scrollFromThumb(9999, 1000, 532, 1, 532)).toBeCloseTo(532, 5);
  });
});
