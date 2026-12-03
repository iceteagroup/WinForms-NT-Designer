import { describe, expect, it } from "vitest";
import { menuKeyAction, nextMenuItem } from "../src/contextmenu";

describe("the context menu's keyboard", () => {
  it("opens a submenu with Enter and the right arrow, on an item that has one", () => {
    expect(menuKeyAction("Enter", true, 0)).toBe("open");
    expect(menuKeyAction("ArrowRight", true, 1)).toBe("open");
    // On a plain item Enter is the button's own click, and the right arrow does nothing.
    expect(menuKeyAction("Enter", false, 0)).toBeNull();
    expect(menuKeyAction("ArrowRight", false, 0)).toBeNull();
  });

  it("closes a submenu with the left arrow, and not the menu itself", () => {
    expect(menuKeyAction("ArrowLeft", false, 1)).toBe("back");
    expect(menuKeyAction("ArrowLeft", true, 2)).toBe("back");
    expect(menuKeyAction("ArrowLeft", false, 0)).toBeNull();
  });

  it("moves with the up and down arrows, closes with Escape, and leaves other keys alone", () => {
    expect(menuKeyAction("ArrowDown", false, 0)).toBe("next");
    expect(menuKeyAction("ArrowUp", true, 1)).toBe("previous");
    expect(menuKeyAction("Escape", true, 1)).toBe("close");
    expect(menuKeyAction("a", true, 0)).toBeNull();
    expect(menuKeyAction("Tab", false, 0)).toBeNull();
  });

  it("moves the focus among the enabled items, around the ends", () => {
    const enabled = [true, false, true, true];
    expect(nextMenuItem(enabled, 0, 1)).toBe(2);
    expect(nextMenuItem(enabled, 3, 1)).toBe(0);
    expect(nextMenuItem(enabled, 0, -1)).toBe(3);
    expect(nextMenuItem(enabled, 2, -1)).toBe(0);
    // Nothing focused yet: down starts at the first, up at the last.
    expect(nextMenuItem(enabled, -1, 1)).toBe(0);
    expect(nextMenuItem(enabled, -1, -1)).toBe(3);
    expect(nextMenuItem([false, true], -1, 1)).toBe(1);
    expect(nextMenuItem([false, false], 0, 1)).toBe(-1);
    expect(nextMenuItem([], -1, 1)).toBe(-1);
  });
});
