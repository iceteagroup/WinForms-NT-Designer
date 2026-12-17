import { describe, expect, it } from "vitest";
import { fittingItems, resolveTheme, rulerTicks, selectionAnnouncement, selectionStatus, unionOf } from "../src/chrome";
import { flagsOf, sections, toggleFlag } from "../src/properties";
import { dropPosition, dropTarget } from "../src/outline";
import type { OutlineNode } from "../../protocol-ts/src/protocol.generated";

describe("themes", () => {
  it("resolves Auto to what it follows, and keeps an explicit choice", () => {
    expect(resolveTheme("auto", "dark")).toBe("dark");
    expect(resolveTheme("light", "dark")).toBe("light");
  });
});

describe("fittingItems", () => {
  it("keeps every item when they fit, without the overflow button", () => {
    expect(fittingItems([100, 80, 120], 300, 30)).toBe(3);
  });

  it("moves the items that do not fit to the overflow menu, from the end", () => {
    expect(fittingItems([100, 80, 120], 299, 30)).toBe(2);
    expect(fittingItems([100, 80, 120], 150, 30)).toBe(1);
    expect(fittingItems([100, 80, 120], 50, 30)).toBe(0);
  });
});

describe("selection status", () => {
  it("shows the name, location and size, or the count", () => {
    expect(selectionStatus(["okButton"], { x: 167, y: 135, width: 75, height: 23 }, "Button")).toBe("okButton (Button) X 167 Y 135 W 75 H 23");
    expect(selectionStatus(["okButton"], { x: 167, y: 135, width: 75, height: 23 })).toBe("okButton X 167 Y 135 W 75 H 23");
    expect(selectionStatus(["a", "b", "c"], { x: 0, y: 0, width: 1, height: 1 })).toBe("3 controls selected");
    expect(selectionStatus([], null)).toBe("");
  });

  it("announces the selection to a screen reader without its bounds", () => {
    expect(selectionAnnouncement(["okButton"])).toBe("okButton selected");
    expect(selectionAnnouncement(["a", "b"])).toBe("2 controls selected");
    expect(selectionAnnouncement([])).toBe("Nothing selected");
  });

  it("unites the bounds of a multi-selection", () => {
    expect(unionOf([{ x: 10, y: 20, width: 30, height: 40 }, { x: 5, y: 50, width: 10, height: 20 }])).toEqual({ x: 5, y: 20, width: 35, height: 50 });
    expect(unionOf([])).toBeNull();
  });
});

describe("rulerTicks", () => {
  it("ticks every 10 units, longer every 50, labeled every 100 at 100%", () => {
    const ticks = rulerTicks(200);
    expect(ticks.map((t) => t.at)).toEqual([0, 10, 20, 30, 40, 50, 60, 70, 80, 90, 100, 110, 120, 130, 140, 150, 160, 170, 180, 190, 200]);
    expect(ticks.filter((t) => t.label).map((t) => t.label)).toEqual(["0", "100", "200"]);
    expect(ticks.find((t) => t.at === 50)?.length).toBe(0.5);
  });

  it("keeps ticks at least 5 pixels apart when zoomed out, and follows the scroll", () => {
    const ticks = rulerTicks(100, 0.25);
    expect(ticks[1]!.at - ticks[0]!.at).toBeGreaterThanOrEqual(5);
    expect(rulerTicks(50, 1, 25)[0]).toEqual({ at: 5, length: 0.25 });
  });
});

describe("property grid helpers", () => {
  const item = (name: string, category: string) => ({ name, displayName: name, category, typeName: "System.String", valueText: "", isReadOnly: false, isDefault: true, editor: "none" as const, isMixed: false, isFlags: false, isLocalizable: false });

  it("groups by category in name order, or lists alphabetically", () => {
    const items = [item("Text", "Appearance"), item("Anchor", "Layout"), item("BackColor", "Appearance"), item("Tag", "")];
    expect(sections(items, "categorized").map((s) => [s.title, s.items.map((i) => i.name)])).toEqual([
      ["Appearance", ["BackColor", "Text"]],
      ["Layout", ["Anchor"]],
      ["Misc", ["Tag"]],
    ]);
    expect(sections(items, "alphabetical")[0]!.items.map((i) => i.name)).toEqual(["Anchor", "BackColor", "Tag", "Text"]);
  });

  it("switches one flag of a flags value, in the enumeration's order", () => {
    const all = ["Top", "Bottom", "Left", "Right"];
    expect(flagsOf("Top, Left")).toEqual(["Top", "Left"]);
    expect(flagsOf("None")).toEqual([]);
    expect(toggleFlag("Top, Left", "Right", all)).toBe("Top, Left, Right");
    expect(toggleFlag("Bottom, Right", "Top", all)).toBe("Top, Bottom, Right");
    expect(toggleFlag("Top", "Top", all)).toBe("None");
  });
});

describe("outline drops", () => {
  const node = (id: string, children: OutlineNode[] = [], acceptsChildren = false): OutlineNode => ({ id, typeName: "T", children, acceptsChildren });
  const tree = node("Form1", [node("panel1", [node("label1"), node("button1")], true), node("group1", [node("radio1")], true), node("text1")], true);

  it("puts a drop before, after or into a node, at the index among the other children", () => {
    expect(dropTarget(tree, ["text1"], "button1", "before")).toEqual({ parentId: "panel1", index: 1 });
    expect(dropTarget(tree, ["text1"], "button1", "after")).toEqual({ parentId: "panel1", index: 2 });
    expect(dropTarget(tree, ["text1"], "group1", "into")).toEqual({ parentId: "group1", index: 0 });
    // Reordering among siblings counts without the moved one.
    expect(dropTarget(tree, ["panel1"], "text1", "after")).toEqual({ parentId: "Form1", index: 2 });
  });

  it("refuses drops into a node that takes no children, into itself, or of the root", () => {
    expect(dropTarget(tree, ["text1"], "label1", "into")).toBeNull();
    expect(dropTarget(tree, ["panel1"], "label1", "before")).toBeNull();
    expect(dropTarget(tree, ["panel1"], "panel1", "into")).toBeNull();
    expect(dropTarget(tree, ["Form1"], "panel1", "before")).toBeNull();
  });

  it("reads the position from where the pointer is in the row", () => {
    expect(dropPosition(1, 20, true)).toBe("before");
    expect(dropPosition(19, 20, true)).toBe("after");
    expect(dropPosition(10, 20, true)).toBe("into");
    expect(dropPosition(8, 20, false)).toBe("before");
    expect(dropPosition(12, 20, false)).toBe("after");
  });
});
