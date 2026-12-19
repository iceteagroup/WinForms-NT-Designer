// Copyright (c) Ice Tea Group LLC. Licensed under the MIT license.

import { describe, expect, it } from "vitest";
import { anchorHint, anchorSides, anchorText, numbersText, readNumbers, separatorOf } from "../src/layout";
import { ALIGNMENTS, ANCHOR_PRESETS } from "../src/layoutpopups";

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
});
