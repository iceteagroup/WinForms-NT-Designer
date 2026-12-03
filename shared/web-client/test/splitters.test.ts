import { describe, expect, it } from "vitest";
import { draggedWidth, minPanelWidth } from "../src/splitters";

describe("draggedWidth", () => {
  it("widens a panel toward the design area, within its limits", () => {
    // The toolbox's and the outline's edge is on their right; the properties' on their left.
    expect(draggedWidth(180, 40, "right", 900)).toBe(220);
    expect(draggedWidth(260, 40, "left", 900)).toBe(220);
    expect(draggedWidth(260, -40, "left", 900)).toBe(300);
    expect(draggedWidth(180, -500, "right", 900)).toBe(minPanelWidth);
    expect(draggedWidth(180, 2000, "right", 600)).toBe(600);
  });
});
