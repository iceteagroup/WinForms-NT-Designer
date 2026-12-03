import { describe, expect, it } from "vitest";
import { filterItems, nextStandardValue } from "../src/properties";
import type { PropertyItem } from "../../protocol-ts/src/protocol.generated";

describe("nextStandardValue", () => {
  it("cycles the standard values on a double click", () => {
    const base = { isReadOnly: false, isFlags: false, isMixed: false };
    expect(nextStandardValue({ ...base, standardValues: ["False", "True"], valueText: "False" })).toBe("True");
    expect(nextStandardValue({ ...base, standardValues: ["False", "True"], valueText: "True" })).toBe("False");
    expect(nextStandardValue({ ...base, standardValues: ["None", "Top", "Fill"], valueText: "Fill" })).toBe("None");
    expect(nextStandardValue({ ...base, isMixed: true, standardValues: ["False", "True"], valueText: "" })).toBe("False");
    expect(nextStandardValue({ ...base, isReadOnly: true, standardValues: ["False", "True"], valueText: "True" })).toBeNull();
    expect(nextStandardValue({ ...base, isFlags: true, standardValues: ["Top", "Left"], valueText: "Top" })).toBeNull();
    expect(nextStandardValue({ ...base, valueText: "x" })).toBeNull();
  });
});

describe("filterItems", () => {
  const item = (name: string, displayName = name, children?: PropertyItem[]): PropertyItem =>
    ({ name, displayName, category: "Misc", typeName: "System.String", valueText: "", isReadOnly: false, isDefault: true, editor: "none", isMixed: false, isFlags: false, isLocalizable: false, ...(children ? { children } : {}) }) as PropertyItem;

  it("keeps the rows whose name has the text, any case, and all of them for none", () => {
    const items = [item("BackColor"), item("ForeColor"), item("Text"), item("Name", "(Name)")];
    expect(filterItems(items, "").map((i) => i.name)).toEqual(["BackColor", "ForeColor", "Text", "Name"]);
    expect(filterItems(items, "  color ").map((i) => i.name)).toEqual(["BackColor", "ForeColor"]);
    expect(filterItems(items, "name").map((i) => i.name)).toEqual(["Name"]);
    expect(filterItems(items, "nothing")).toEqual([]);
  });

  it("keeps a row for a sub-property that has the text, with that sub-property alone", () => {
    const font = item("Font", "Font", [item("Font.Size", "Size"), item("Font.Bold", "Bold")]);
    const found = filterItems([font, item("Text")], "bold");
    expect(found.map((i) => i.name)).toEqual(["Font"]);
    expect(found[0]!.children!.map((c) => c.name)).toEqual(["Font.Bold"]);
  });
});
