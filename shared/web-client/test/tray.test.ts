import { describe, expect, it } from "vitest";
import { shortTypeName, trayClick } from "../src/tray";

describe("trayClick", () => {
  it("selects the item alone", () => {
    expect(trayClick(["button1", "timer1"], "toolTip1", false)).toEqual(["toolTip1"]);
  });

  it("adds or removes the item with Ctrl", () => {
    expect(trayClick(["timer1"], "toolTip1", true)).toEqual(["timer1", "toolTip1"]);
    expect(trayClick(["timer1", "toolTip1"], "timer1", true)).toEqual(["toolTip1"]);
  });
});

describe("shortTypeName", () => {
  it("keeps the type's own name", () => {
    expect(shortTypeName("System.Windows.Forms.Timer")).toBe("Timer");
    expect(shortTypeName("Vendor.Outer+Inner")).toBe("Inner");
    expect(shortTypeName("Vendor.List`1")).toBe("List");
  });
});
