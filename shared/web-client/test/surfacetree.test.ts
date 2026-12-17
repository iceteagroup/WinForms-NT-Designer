// The surface tree for a screen reader.
import { describe, expect, it } from "vitest";
import { activeItem, shortTypeName, surfaceItemId, surfaceTreeItems } from "../src/surfacetree";
import type { OutlineNode } from "../../protocol-ts/src/protocol.generated";

const node = (id: string, typeName: string, children: OutlineNode[] = [], inheritance?: string): OutlineNode => ({ id, typeName, children, acceptsChildren: children.length > 0, ...(inheritance ? { inheritance } : {}) });

describe("surface tree", () => {
  it("names a type by its last segment without a generic arity", () => {
    expect(shortTypeName("System.Windows.Forms.Button")).toBe("Button");
    expect(shortTypeName("Acme.Grid`1")).toBe("Grid");
    expect(shortTypeName("Gauge")).toBe("Gauge");
  });

  it("lists the controls depth first with their level and place among their siblings", () => {
    const root = node("MainForm", "System.Windows.Forms.Form", [
      node("panel1", "System.Windows.Forms.Panel", [node("okButton", "System.Windows.Forms.Button")]),
      node("label1", "System.Windows.Forms.Label", [], "InheritedReadOnly"),
    ]);
    const items = surfaceTreeItems(root, [node("timer1", "System.Windows.Forms.Timer")]);
    expect(items.map((i) => [i.id, i.level, i.posInSet, i.setSize, i.parentId])).toEqual([
      ["MainForm", 1, 1, 2, null],
      ["panel1", 2, 1, 2, "MainForm"],
      ["okButton", 3, 1, 1, "panel1"],
      ["label1", 2, 2, 2, "MainForm"],
      ["timer1", 1, 2, 2, null],
    ]);
    expect(items[2]!.label).toBe("okButton, Button");
    expect(items[3]!.label).toBe("label1, Label, inherited");
    expect(items[4]!.label).toBe("timer1, Timer, component tray");
    expect(items[2]!.typeName).toBe("Button");
  });

  it("gives each control an element id from its name", () => {
    expect(surfaceItemId("okButton")).toBe("surface-item-okButton");
  });

  it("lists a strip that is in the tree and in the tray once, in the tree", () => {
    const root = node("MainForm", "System.Windows.Forms.Form", [node("menuStrip1", "System.Windows.Forms.MenuStrip")]);
    const items = surfaceTreeItems(root, [node("menuStrip1", "System.Windows.Forms.MenuStrip"), node("timer1", "System.Windows.Forms.Timer")]);
    expect(items.map((i) => [i.id, i.level, i.posInSet, i.setSize])).toEqual([
      ["MainForm", 1, 1, 2],
      ["menuStrip1", 2, 1, 1],
      ["timer1", 1, 2, 2],
    ]);
  });

  it("points at the primary selection, else the first selected, when the tree lists it", () => {
    const listed = new Set(["MainForm", "a", "b"]);
    expect(activeItem(["a", "b"], "b", listed)).toBe("b");
    expect(activeItem(["a", "b"], null, listed)).toBe("a");
    expect(activeItem(["a", "b"], "gone", listed)).toBe("a");
    expect(activeItem(["x"], null, listed)).toBeNull();
    expect(activeItem([], null, listed)).toBeNull();
  });
});
