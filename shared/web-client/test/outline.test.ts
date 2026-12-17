import { describe, expect, it } from "vitest";
import { clickSelection, treeKey, type TreeRow } from "../src/outline";

// Form1 > panel1 (open) > button1, label1; group1 (folded, has children); then the tray's timer1.
const rows: TreeRow[] = [
  { id: "Form1", depth: 0, hasChildren: true, open: true },
  { id: "panel1", depth: 1, hasChildren: true, open: true },
  { id: "button1", depth: 2, hasChildren: false, open: true },
  { id: "label1", depth: 2, hasChildren: false, open: true },
  { id: "group1", depth: 1, hasChildren: true, open: false },
  { id: "timer1", depth: 1, hasChildren: false, open: true },
];

describe("treeKey (the Document Outline's keyboard)", () => {
  it("moves up and down through the rows shown, and to the first and last", () => {
    expect(treeKey(rows, "panel1", "ArrowDown")).toEqual({ active: "button1" });
    expect(treeKey(rows, "panel1", "ArrowUp")).toEqual({ active: "Form1" });
    expect(treeKey(rows, "label1", "ArrowDown")).toEqual({ active: "group1" });
    expect(treeKey(rows, "label1", "Home")).toEqual({ active: "Form1" });
    expect(treeKey(rows, "label1", "End")).toEqual({ active: "timer1" });
    // At an end nothing changes.
    expect(treeKey(rows, "Form1", "ArrowUp")).toBeNull();
    expect(treeKey(rows, "timer1", "ArrowDown")).toBeNull();
    expect(treeKey(rows, "Form1", "Home")).toBeNull();
    expect(treeKey(rows, "timer1", "End")).toBeNull();
  });

  it("Right unfolds a folded row and enters an open one; Left folds an open row and goes to the parent of another", () => {
    expect(treeKey(rows, "group1", "ArrowRight")).toEqual({ toggle: "group1" });
    expect(treeKey(rows, "panel1", "ArrowRight")).toEqual({ active: "button1" });
    expect(treeKey(rows, "button1", "ArrowRight")).toBeNull();
    expect(treeKey(rows, "panel1", "ArrowLeft")).toEqual({ toggle: "panel1" });
    expect(treeKey(rows, "label1", "ArrowLeft")).toEqual({ active: "panel1" });
    expect(treeKey(rows, "group1", "ArrowLeft")).toEqual({ active: "Form1" });
    expect(treeKey(rows, "timer1", "ArrowLeft")).toEqual({ active: "Form1" });
    expect(treeKey(rows, "Form1", "ArrowLeft")).toEqual({ toggle: "Form1" });
    expect(treeKey([{ id: "Form1", depth: 0, hasChildren: true, open: false }], "Form1", "ArrowLeft")).toBeNull();
  });

  it("Enter and Space select the active row", () => {
    expect(treeKey(rows, "label1", "Enter")).toEqual({ select: "label1" });
    expect(treeKey(rows, "label1", " ")).toEqual({ select: "label1" });
  });

  it("starts at the first row without an active one (End: at the last), and selects nothing then", () => {
    expect(treeKey(rows, null, "ArrowDown")).toEqual({ active: "Form1" });
    expect(treeKey(rows, "gone", "ArrowUp")).toEqual({ active: "Form1" });
    expect(treeKey(rows, null, "End")).toEqual({ active: "timer1" });
    expect(treeKey(rows, null, "Enter")).toBeNull();
  });

  it("leaves every other key alone, and an empty tree", () => {
    for (const key of ["Delete", "F2", "a", "Tab", "Escape", "PageDown"]) {
      expect(treeKey(rows, "label1", key), key).toBeNull();
    }

    expect(treeKey([], null, "ArrowDown")).toBeNull();
  });
});

describe("clickSelection", () => {
  const ids = ["form", "panel", "button1", "button2", "label1"];

  it("selects the row alone, toggles it with Ctrl, and the rows from the anchor with Shift", () => {
    expect(clickSelection(ids, ["panel"], "panel", "label1", false, false)).toEqual(["label1"]);
    expect(clickSelection(ids, ["panel"], "panel", "label1", true, false)).toEqual(["panel", "label1"]);
    expect(clickSelection(ids, ["panel", "label1"], "panel", "label1", true, false)).toEqual(["panel"]);
    expect(clickSelection(ids, ["panel"], "panel", "button2", false, true)).toEqual(["panel", "button1", "button2"]);
    // Upwards from the anchor too, in the order shown.
    expect(clickSelection(ids, ["label1"], "label1", "button1", false, true)).toEqual(["button1", "button2", "label1"]);
    // Ctrl+Shift adds the range to the selection.
    expect(clickSelection(ids, ["form"], "button1", "button2", true, true)).toEqual(["form", "button1", "button2"]);
    // No anchor shown: Shift is a plain click.
    expect(clickSelection(ids, [], null, "button1", false, true)).toEqual(["button1"]);
  });
});
