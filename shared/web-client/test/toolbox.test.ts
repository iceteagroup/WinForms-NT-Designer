import { describe, expect, it } from "vitest";
import { droppedToolboxItem, storedView, toolboxDragText, toolboxDragType, unavailableItems } from "../src/toolbox";

const data = (entries: Record<string, string>) => ({ getData: (type: string) => entries[type] ?? "" });

describe("droppedToolboxItem", () => {
  it("reads the item from its own drag type, or from the text another view sends", () => {
    expect(droppedToolboxItem(data({ [toolboxDragType]: "System.Windows.Forms.Button" }))).toBe("System.Windows.Forms.Button");
    expect(droppedToolboxItem(data({ "text/plain": toolboxDragText("System.Windows.Forms.Label") }))).toBe("System.Windows.Forms.Label");
  });

  it("ignores other drops", () => {
    expect(droppedToolboxItem(data({ "text/plain": "hello" }))).toBeNull();
    expect(droppedToolboxItem(data({ "text/plain": toolboxDragText("") }))).toBeNull();
    expect(droppedToolboxItem(null)).toBeNull();
  });
});

describe("storedView", () => {
  it("reads the view the browser remembers; the full names of an earlier version are dropped", () => {
    expect(storedView('{"fullNames":true,"iconsOnly":true}')).toEqual({ iconsOnly: true });
    expect(storedView('{"fullNames":true}')).toEqual({ iconsOnly: false });
    expect(storedView('{"iconsOnly":true}')).toEqual({ iconsOnly: true });
    expect(storedView(null)).toEqual({ iconsOnly: false });
    expect(storedView("null")).toEqual({ iconsOnly: false });
    expect(storedView("{")).toEqual({ iconsOnly: false });
  });
});

describe("unavailableItems", () => {
  it("is the items the server lists disabled for the selection ([ToolboxItemFilter]), in every category", () => {
    const categories = [
      { name: "Common Controls", items: [{ id: "A.Button", displayName: "Button" }, { id: "A.Label", displayName: "Label", disabled: false }] },
      { name: "Vendor", items: [{ id: "V.Tick", displayName: "Tick", disabled: true }] },
    ];
    expect([...unavailableItems(categories)]).toEqual(["V.Tick"]);
    expect(unavailableItems([]).size).toBe(0);
  });
});
