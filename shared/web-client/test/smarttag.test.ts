import { describe, expect, it } from "vitest";
import type { ActionItem } from "../../protocol-ts/src/protocol.generated";
import { groupStarts } from "../src/smarttag";

function item(list: number, displayName: string, category = "", kind: ActionItem["kind"] = "property"): ActionItem {
  return { id: `${list}:${displayName}`, kind, displayName, category } as ActionItem;
}

describe("the lines between a smart tag's groups", () => {
  it("separates the categories and the action lists", () => {
    const items = [item(0, "Choose Data Source", "Data"), item(0, "Edit Columns", "Columns"), item(0, "Add Column", "Columns", "method"), item(1, "Dock", "", "method")];
    expect(groupStarts(items)).toEqual([false, true, false, true]);
  });

  it("keeps a header with the items after it, whether they name its category or none", () => {
    expect(groupStarts([item(0, "Edit Items"), item(0, "Data", "", "header"), item(0, "Data source"), item(0, "Display member")])).toEqual([false, true, false, false]);
    expect(groupStarts([item(0, "Data", "", "header"), item(0, "Source", "Data"), item(0, "Member", "Data")])).toEqual([false, false, false]);
  });

  it("draws no line in a list without categories", () => {
    expect(groupStarts([item(0, "Image size"), item(0, "Image bit depth")])).toEqual([false, false]);
  });
});
