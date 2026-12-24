// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

import { expect, test } from "vitest";
import type { PropertyItem } from "../../protocol-ts/src/protocol.generated";
import { fontSummary, type FontValue } from "../src/fonteditor";
import { changedParts, readFont } from "../src/fontproperty";

const font: FontValue = { family: "Segoe UI", size: 14.25, weight: 400, italic: false, underline: false, strike: false };

test("a change of the font editor writes only the parts it changes", () => {
  expect(changedParts(font, { ...font })).toEqual([]);
  expect(changedParts(font, { ...font, size: 24 })).toEqual([["Size", "24"]]);
  expect(changedParts(font, { ...font, weight: 700, underline: true })).toEqual([["Bold", true], ["Underline", true]]);
  expect(changedParts({ ...font, strike: true }, { ...font, family: "Arial" })).toEqual([["Name", "Arial"], ["Strikeout", false]]);
});

test("the weight, letter spacing and line height are written like the other parts, and unset with an empty text", () => {
  const plain: FontValue = { ...font, setWeight: 0, letterSpacing: 0, lineHeight: 0 };
  expect(changedParts(plain, { ...plain, setWeight: 600, letterSpacing: -0.25, lineHeight: 1.5 })).toEqual([["Weight", "600"], ["LetterSpacing", "-0.25"], ["LineHeight", "1.5"]]);
  expect(changedParts({ ...plain, setWeight: 600 }, { ...plain, weight: 700 })).toEqual([["Bold", true], ["Weight", ""]]);
  expect(fontSummary({ ...plain, setWeight: 600, letterSpacing: 0.5, lineHeight: 1.5 }, "pt")).toBe("Segoe UI · 14.25 pt · SemiBold · Spacing 0.5 · Line 1.5");
});

test("a font without these parts (an older winforms-nt) has none of them", () => {
  const item = (parts: Record<string, string>): PropertyItem => ({ name: "Font", children: Object.entries(parts).map(([name, valueText]) => ({ name: `Font.${name}`, valueText })) }) as unknown as PropertyItem;
  expect(readFont(item({ Name: "Arial", Size: "9", Unit: "Point" }))!.value).not.toHaveProperty("setWeight");
  expect(readFont(item({ Name: "Arial", Size: "9", Unit: "Point", Weight: "", LetterSpacing: "0.5", LineHeight: "" }))!.value).toMatchObject({ setWeight: 0, letterSpacing: 0.5, lineHeight: 0 });
});
