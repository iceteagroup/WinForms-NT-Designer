import { describe, expect, it } from "vitest";
import { placeList } from "../src/selectpopup";

describe("placeList", () => {
  const viewport = { width: 800, height: 600 };

  it("opens below the box when the list fits there", () => {
    expect(placeList({ top: 100, bottom: 120, left: 50, width: 80 }, 200, 80, viewport)).toEqual({ top: 120, left: 50, maxHeight: 476 });
  });

  it("opens above a box at the bottom of the page, ending at the box", () => {
    const place = placeList({ top: 560, bottom: 580, left: 50, width: 80 }, 90, 80, viewport);
    expect(place.top).toBe(470);
    expect(place.top + 90).toBe(560);
  });

  it("scrolls in the larger room when the list fits on neither side", () => {
    const place = placeList({ top: 400, bottom: 420, left: 50, width: 80 }, 1000, 80, viewport);
    expect(place).toEqual({ top: 4, left: 50, maxHeight: 396 });
  });

  it("stays inside the page on the right", () => {
    expect(placeList({ top: 100, bottom: 120, left: 760, width: 30 }, 50, 120, viewport).left).toBe(676);
  });
});
