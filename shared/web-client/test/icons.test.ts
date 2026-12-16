import { describe, expect, it } from "vitest";
import { iconKey, iconMarkup } from "../src/icons";
import { itemTooltip, matchesFilter } from "../src/toolbox";

describe("iconKey", () => {
  it("has its own icon for the standard controls and components", () => {
    expect(iconKey("System.Windows.Forms.Button")).toBe("Button");
    expect(iconKey("System.Windows.Forms.DataGridView")).toBe("DataGridView");
    expect(iconKey("System.Windows.Forms.Timer", false)).toBe("Timer");
  });

  it("has its own icon for each of winforms-nt's Modern controls, drawn as MAUI NT's designer draws the ones it has", () => {
    const modern = [
      "ActionCard", "ActionCardList", "ApprovalTrail", "Avatar", "AvatarGroup", "ChartView", "ChipGroup", "ChipLabel", "CommandPalette",
      "DiffViewer", "DropZone", "EmptyState", "GanttView", "HeatmapCalendar", "KanbanBoard", "KpiPanel", "MapView", "MediaPlayerView",
      "MeterBar", "OrgChart", "QueryBuilder", "RadialGauge", "SchedulerView", "SegmentedButton", "Sparkline", "Stepper", "Timeline",
    ];
    for (const name of modern) {
      expect(iconKey(`System.Windows.Forms.${name}`)).toBe(name);
    }

    // MAUI NT draws a chart and a sparkline alike (its polyline), a gauge and a meter alike (its progress bar).
    expect(iconMarkup("System.Windows.Forms.ChartView")).toBe(iconMarkup("System.Windows.Forms.Sparkline"));
    expect(iconMarkup("System.Windows.Forms.RadialGauge")).toBe(iconMarkup("System.Windows.Forms.MeterBar"));
  });

  it("reads what a vendor's type name says, and falls back to a control or a component", () => {
    expect(iconKey("Vendor.Controls.FancyButton")).toBe("Button");
    expect(iconKey("Vendor.Data.OrderGrid")).toBe("DataGridView");
    expect(iconKey("Vendor.Gauges.Dial")).toBe("Control");
    expect(iconKey("Vendor.Services.Clock", false)).toBe("Component");
    expect(iconKey("Vendor.Generic`1+Inner")).toBe("Control");
  });

  it("draws the body in the theme's text color and one part in the product colour", () => {
    const svg = iconMarkup("System.Windows.Forms.CheckBox");
    expect(svg).toContain('viewBox="0 0 16 16"');
    expect(svg).toContain("currentColor");
    expect(svg).toContain("var(--nt-accent)");
    expect(svg).not.toContain("var(--accent)");
    expect(svg).not.toMatch(/"[AC]"/);
  });
});

describe("matchesFilter", () => {
  it("matches a part of the name, ignoring case; an empty filter matches all", () => {
    expect(matchesFilter("CheckedListBox", "list")).toBe(true);
    expect(matchesFilter("CheckedListBox", "  LISTB ")).toBe(true);
    expect(matchesFilter("Button", "box")).toBe(false);
    expect(matchesFilter("Button", "")).toBe(true);
  });
});

describe("itemTooltip", () => {
  it("is Visual Studio's: the name, the version and assembly, the provenance, then the description", () => {
    expect(
      itemTooltip({
        id: "Vendor.Gauges.Dial",
        displayName: "Dial",
        fullName: "Vendor.Gauges.Dial",
        description: "A round gauge.",
        assembly: "Vendor.Gauges 1.2.0",
        origin: "NuGet package Vendor.Gauges 1.2.0",
      }),
    ).toBe("Dial\nVersion 1.2.0 from Vendor.Gauges\nNuGet package Vendor.Gauges 1.2.0\n\nA round gauge.");
    // Nothing known of where it is from: Visual Studio's ".NET Component"; the full type name is in no line.
    expect(itemTooltip({ id: "System.Windows.Forms.Button", displayName: "Button", fullName: "System.Windows.Forms.Button" })).toBe("Button\n.NET Component");
    expect(itemTooltip({ id: "A.B", displayName: "B", assembly: "Lib" })).toBe("B\nFrom Lib\n.NET Component");
  });
});
