// Copyright (c) Ice Tea Group LLC. Licensed under the MIT license.

import { describe, expect, it } from "vitest";
import { anchorHint, anchorSides, anchorText, numbersText, readNumbers, separatorOf } from "../src/layout";
import { ALIGNMENTS, ANCHOR_PRESETS, spacingMode, spacingWrite } from "../src/layoutpopups";

describe("the Layout block's values", () => {
  it("reads and writes Location, Size and Padding as their converters do", () => {
    expect(readNumbers("164, 104", 2)).toEqual([164, 104]);
    expect(readNumbers("3, 3, 3, 3", 4)).toEqual([3, 3, 3, 3]);
    expect(readNumbers("-5; 7", 2)).toEqual([-5, 7]);
    // One number is all of them (Padding's All).
    expect(readNumbers("4", 4)).toEqual([4, 4, 4, 4]);
    expect(readNumbers("1, 2, 3", 4)).toBeUndefined();
    expect(readNumbers("1.5, 2", 2)).toBeUndefined();
    expect(readNumbers(undefined, 2)).toBeUndefined();
    expect(separatorOf("164, 104")).toBe(", ");
    expect(separatorOf("164; 104")).toBe("; ");
    expect(numbersText([10, 8, 10, 8], separatorOf("3; 3; 3; 3"))).toBe("10; 8; 10; 8");
  });

  it("writes Anchor's sides in the order AnchorStyles' converter does", () => {
    expect([...anchorSides("Bottom, Right")]).toEqual(["Bottom", "Right"]);
    expect(anchorSides("None").size).toBe(0);
    expect(anchorText(new Set(["Right", "Top", "Left", "Bottom"]))).toBe("Top, Bottom, Left, Right");
    expect(anchorText(new Set())).toBe("None");
    for (const [, value] of ANCHOR_PRESETS) {
      expect(anchorText(anchorSides(value))).toBe(value);
    }
  });

  it("says what a docked or stretching control does", () => {
    expect(anchorHint(anchorSides("Top, Left"), true)).toMatch(/Dock/);
    expect(anchorHint(anchorSides("Top, Left, Right"), false)).toBe("Stretches with the width.");
    expect(anchorHint(anchorSides("Top, Bottom, Left, Right"), false)).toBe("Stretches both ways.");
    expect(anchorHint(anchorSides("Bottom, Right"), false)).toBe("");
  });

  it("offers ContentAlignment's nine values", () => {
    expect(ALIGNMENTS).toHaveLength(9);
    expect(new Set(ALIGNMENTS).size).toBe(9);
  });

  it("moves a Padding's sides together as its mode says", () => {
    expect(spacingMode([3, 3, 3, 3])).toBe("all");
    expect(spacingMode([12, 6, 12, 6])).toBe("pairs");
    expect(spacingMode([1, 2, 3, 4])).toBe("each");
    expect(spacingMode(undefined)).toBe("all");
    expect(spacingWrite([3, 3, 3, 3], "all", 1, 8)).toEqual([8, 8, 8, 8]);
    expect(spacingWrite([12, 6, 12, 6], "pairs", 0, 10)).toEqual([10, 6, 10, 6]);
    expect(spacingWrite([12, 6, 12, 6], "pairs", 3, 2)).toEqual([12, 2, 12, 2]);
    expect(spacingWrite([1, 2, 3, 4], "each", 2, 9)).toEqual([1, 2, 9, 4]);
  });
});
