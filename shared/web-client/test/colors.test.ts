// Copyright (c) Ice Tea Group LLC. Licensed under the MIT license.

import { describe, expect, it } from "vitest";
import { colorText, systemColors, webColors } from "../src/colors";

describe("the color picker's WinForms colors", () => {
  it("lists only the names the property's converter offers", () => {
    const standard = ["Transparent", "Tomato", "Control", "ControlText", "ButtonFace"];
    expect(webColors(standard).map((c) => c.name)).toEqual(["Tomato", "Transparent"]);
    expect(systemColors(standard).map((c) => [c.name, c.color, c.text])).toEqual([
      ["ButtonFace", "#F0F0F0", "ButtonFace"],
      ["Control", "#F0F0F0", "Control"],
      ["ControlText", "#000000", "ControlText"],
    ]);
    expect(webColors(undefined).length).toBe(142);
  });

  it("writes an unnamed color as Color's converter reads it", () => {
    expect(colorText([255, 255, 128, 0])).toBe("255, 128, 0");
    expect(colorText([128, 255, 128, 0])).toBe("128, 255, 128, 0");
  });
});
