// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

import { expect, test } from "vitest";
import type { FontValue } from "../src/fonteditor";
import { changedParts } from "../src/fontproperty";

const font: FontValue = { family: "Segoe UI", size: 14.25, weight: 400, italic: false, underline: false, strike: false };

test("a change of the font editor writes only the parts it changes", () => {
  expect(changedParts(font, { ...font })).toEqual([]);
  expect(changedParts(font, { ...font, size: 24 })).toEqual([["Size", "24"]]);
  expect(changedParts(font, { ...font, weight: 700, underline: true })).toEqual([["Bold", true], ["Underline", true]]);
  expect(changedParts({ ...font, strike: true }, { ...font, family: "Arial" })).toEqual([["Name", "Arial"], ["Strikeout", false]]);
});
