import { readFileSync } from "node:fs";
import { describe, expect, it } from "vitest";
import { applyHostTheme, builtinHostColors, colorChannels, colorContrast, hostColor, hostFontFamily, hostThemeKeys, hostThemeTokens, hostVariant, isHostTheme } from "../src/hosttheme";

/** The names each host sends its colors by: the bridge's fixtures hold them for the client's tests and the hosts'. */
const fixtures = JSON.parse(readFileSync(new URL("./hostbridge.fixtures.json", import.meta.url), "utf8")) as { themeKeys: Record<"vs" | "vscode" | "rider", string[]> };

/** A root element as applyHostTheme uses one: its inline custom properties and its data attributes. */
function root() {
  const properties = new Map<string, string>();
  return {
    properties,
    dataset: {} as Record<string, string | undefined>,
    style: {
      setProperty: (name: string, value: string) => void properties.set(name, value),
      removeProperty: (name: string) => void properties.delete(name),
    },
  };
}

describe("the host's color names", () => {
  it("are the ones the bridge's fixtures list for each host, and none alone in a browser", () => {
    for (const host of ["vs", "vscode", "rider"] as const) {
      expect(hostThemeKeys(host), host).toEqual(fixtures.themeKeys[host]);
    }

    expect(hostThemeKeys("standalone")).toEqual([]);
  });

  it("cover each host's default themes: every name of a default is one the page reads", () => {
    for (const host of ["vs", "vscode", "rider"] as const) {
      for (const kind of ["light", "dark"] as const) {
        const unknown = Object.keys(builtinHostColors(host, kind)).filter((key) => !hostThemeKeys(host).includes(key));
        expect(unknown, `${host} ${kind}`).toEqual([]);
      }
    }

    // Visual Studio 2022's stand-in has no Shell color, and names the page reads only.
    for (const kind of ["light", "dark"] as const) {
      const classic = Object.keys(builtinHostColors("vs", kind, "classic"));
      expect(classic.filter((key) => key.startsWith("Shell.") || !hostThemeKeys("vs").includes(key)), kind).toEqual([]);
      expect(classic.length).toBeGreaterThan(20);
    }
  });
});

describe("colorChannels and colorContrast", () => {
  it("read the colors a host sends, and nothing else", () => {
    expect(colorChannels("#2b2d30")).toEqual([0x2b, 0x2d, 0x30]);
    expect(colorChannels("#FFFFFF0F")).toEqual([255, 255, 255]);
    expect(colorChannels("#abc")).toEqual([0xaa, 0xbb, 0xcc]);
    expect(colorChannels("rgba(90, 93, 94, 0.31)")).toEqual([90, 93, 94]);
    expect(colorChannels("rgb(0 95 184 / 20%)")).toEqual([0, 95, 184]);
    expect(colorChannels("var(--p-bg)")).toBeNull();
    expect(colorChannels("red")).toBeNull();
  });

  it("the contrast is WCAG's ratio, the same either way; 0 for a color that is not read", () => {
    expect(colorContrast("#000000", "#ffffff")).toBeCloseTo(21, 5);
    expect(colorContrast("#ffffff", "#000000")).toBeCloseTo(21, 5);
    expect(colorContrast("#2b2d30", "#2b2d30")).toBe(1);
    expect(colorContrast("#3574f0", "#2b2d30")).toBeGreaterThan(3);
    expect(colorContrast("#ffffff", "#f7f8fa")).toBeLessThan(1.1);
    expect(colorContrast("var(--x)", "#ffffff")).toBe(0);
  });
});

describe("hostColor and hostFontFamily", () => {
  it("take hex and rgb() colors, and nothing else", () => {
    expect(hostColor("#1f1f1f")).toBe("#1f1f1f");
    expect(hostColor(" #FFFFFF0F ")).toBe("#FFFFFF0F");
    expect(hostColor("#abc")).toBe("#abc");
    expect(hostColor("rgba(90, 93, 94, 0.31)")).toBe("rgba(90, 93, 94, 0.31)");
    expect(hostColor("rgb(0 95 184 / 20%)")).toBe("rgb(0 95 184 / 20%)");
    expect(hostColor("rgba(121, 121, 121, .4)")).toBe("rgba(121, 121, 121, .4)");
    for (const bad of ["", "red", "#12", "#12345", "url(x)", "#fff; background: url(x)", "var(--x)", "rgb(1,2,3); x", 3, null, undefined]) {
      expect(hostColor(bad), String(bad)).toBeNull();
    }
  });

  it("take a list of font names, and nothing that could end the declaration", () => {
    expect(hostFontFamily("Segoe UI")).toBe("Segoe UI");
    expect(hostFontFamily('"Segoe WPC", "Segoe UI", sans-serif')).toBe('"Segoe WPC", "Segoe UI", sans-serif');
    expect(hostFontFamily("'Fira Code', monospace")).toBe('"Fira Code", monospace');
    expect(hostFontFamily("JetBrains Mono")).toBe("JetBrains Mono");
    expect(hostFontFamily("-apple-system, BlinkMacSystemFont")).toBe("-apple-system, BlinkMacSystemFont");
    for (const bad of ["", "  ", "x; color: red", "url(x)", "a{}", '"a" b', '"a\\"', "a,,b", "a, ", 'x"', 3, null, undefined]) {
      expect(hostFontFamily(bad), String(bad)).toBeNull();
    }
  });

  it("quote a name that is no CSS identifier: the declaration would be dropped, and the page be in a serif", () => {
    // What macOS and the IntelliJ platform call their fonts, and a font whose name begins with a digit.
    expect(hostFontFamily(".AppleSystemUIFont")).toBe('".AppleSystemUIFont"');
    expect(hostFontFamily(".SF NS")).toBe('".SF NS"');
    expect(hostFontFamily("3270 Nerd Font")).toBe('"3270 Nerd Font"');
    expect(hostFontFamily("Source Code Pro 2")).toBe('"Source Code Pro 2"');
    expect(hostFontFamily("Iosevka, 3270 Nerd Font, monospace")).toBe('Iosevka, "3270 Nerd Font", monospace');
    expect(hostFontFamily('".SF NS"')).toBe('".SF NS"');
    // The declaration the root gets is one a browser takes: each name quoted or identifiers, then the fallbacks.
    const r = root();
    applyHostTheme(r as never, "rider", "dark", { font: { family: ".AppleSystemUIFont", size: 13 } });
    expect(r.properties.get("--p-font-family")).toBe('".AppleSystemUIFont", system-ui, sans-serif');
  });
});

describe("hostThemeTokens", () => {
  it("maps Visual Studio 2026's Shell colors first, and 2022's Environment and TreeView colors without them", () => {
    const fluent = hostThemeTokens("vs", "dark", { "Shell.SolidBackgroundFillTertiary": "#282828", "Shell.SubtleFillSecondary": "#ffffff0f", "TreeView.SelectedItemActive": "#3d3d3d", "Environment.ToolWindowBackground": "#1f1f1f" });
    expect(fluent["--p-bg"]).toBe("#282828");
    expect(fluent["--p-sel-bg"]).toBe("#ffffff0f");

    const classic = hostThemeTokens("vs", "light", {
      "Environment.ToolWindowBackground": "#f5f5f5",
      "Environment.ToolWindowText": "#1e1e1e",
      "TreeView.SelectedItemActive": "#007acc",
      "TreeView.SelectedItemActiveText": "#ffffff",
      "TreeView.SelectedItemInactive": "#cccedb",
      "Environment.ToolWindowContentGrid": "#eeeef2",
    });
    expect(classic["--p-bg"]).toBe("#f5f5f5");
    expect(classic["--p-text"]).toBe("#1e1e1e");
    expect(classic["--p-sel-bg"]).toBe("#007acc");
    expect(classic["--p-sel-text"]).toBe("#ffffff");
    expect(classic["--p-sel-inactive-bg"]).toBe("#cccedb");
    expect(classic["--p-cat-bg"]).toBe("#eeeef2");
    // A color the host did not send has the token's literal; without a literal, the color of Visual Studio 2022's
    // default theme of the kind (never 2026's, and never the page's own).
    expect(classic["--p-sel-inactive-text"]).toBe("var(--p-text)");
    expect(classic["--p-input-bg"]).toBe("#ffffff");
    expect(classic["--p-accent"]).toBe("#3399ff");
  });

  it("Rider's accent is the focus ring's color, and the zoom slider has the platform's slider colors: none is the bar's background", () => {
    // The New UI's own themes, as the IDE sends them: the focused border is the line inside the focus ring, of the
    // background's color (Dark) or white (Light), and showed nothing as the accent.
    const themes = {
      dark: { "ToolWindow.background": "#2b2d30", "Component.focusedBorderColor": "#2b2d30", "Component.focusColor": "#3574f0", "Component.borderColor": "#4e5157", "Slider.buttonColor": "#9da0a8", "Slider.buttonBorderColor": "#2b2d30", "Slider.trackColor": "#5a5d63" },
      light: { "ToolWindow.background": "#f7f8fa", "Component.focusedBorderColor": "#ffffff", "Component.focusColor": "#3574f0", "Component.borderColor": "#c9ccd6", "Slider.buttonColor": "#ffffff", "Slider.buttonBorderColor": "#818594", "Slider.trackColor": "#c9ccd6" },
    } as const;
    for (const kind of ["dark", "light"] as const) {
      const sent = themes[kind];
      const tokens = hostThemeTokens("rider", kind, sent);
      const bar = tokens["--p-bar-bg"];
      expect(bar, kind).toBe(sent["ToolWindow.background"]);
      for (const token of ["--p-accent", "--p-drop", "--p-input-focus-border"]) {
        expect(tokens[token], `${kind} ${token}`).toBe("#3574f0");
      }

      expect(tokens["--p-slider-thumb"], kind).toBe(sent["Slider.buttonColor"]);
      expect(tokens["--p-slider-thumb-border"], kind).toBe(sent["Slider.buttonBorderColor"]);
      expect(tokens["--p-slider-track"], kind).toBe(sent["Slider.trackColor"]);
      // The thumb shows on the bar: its fill, or the line around it, is another color.
      expect([tokens["--p-slider-thumb"], tokens["--p-slider-thumb-border"]].some((color) => color !== bar), kind).toBe(true);
      expect(tokens["--p-slider-track"], kind).not.toBe(bar);

      // The same from the default themes, before the IDE has sent anything, and for a theme without slider colors.
      expect(hostThemeTokens("rider", kind, undefined), kind).toMatchObject({ "--p-accent": "#3574f0", "--p-slider-thumb": sent["Slider.buttonColor"], "--p-slider-thumb-border": sent["Slider.buttonBorderColor"], "--p-slider-track": sent["Slider.trackColor"] });
      expect(hostThemeTokens("rider", kind, { "Tree.foreground": "#bbbbbb" })["--p-slider-thumb"], kind).toBe(sent["Slider.buttonColor"]);
    }

    // The platform's older themes, where the focused border is the stronger of the two on the tool window's
    // background: it is the accent there, not the paler ring.
    const classic = {
      dark: { "ToolWindow.background": "#3c3f41", "Component.focusColor": "#3d6185", "Component.focusedBorderColor": "#466d94" },
      light: { "ToolWindow.background": "#f2f2f2", "Component.focusColor": "#97c3f3", "Component.focusedBorderColor": "#87afda" },
    } as const;
    for (const kind of ["dark", "light"] as const) {
      const tokens = hostThemeTokens("rider", kind, classic[kind]);
      for (const token of ["--p-accent", "--p-drop", "--p-input-focus-border"]) {
        expect(tokens[token], `classic ${kind} ${token}`).toBe(classic[kind]["Component.focusedBorderColor"]);
      }
    }

    // Equal on the bar, or a bar that is not read: the ring's color, the first of the two.
    expect(hostThemeTokens("rider", "dark", { "ToolWindow.background": "#000000", "Component.focusColor": "#3574f0", "Component.focusedBorderColor": "#3574f0" })["--p-accent"]).toBe("#3574f0");
    // The other hosts' accents are their first name, as before, whatever its contrast.
    expect(hostThemeTokens("vscode", "dark", { "sideBar.background": "#181818", "focusBorder": "#191919" })["--p-accent"]).toBe("#191919");

    // A theme with the focused border alone (no ring color) still has an accent; the other hosts have no slider colors of their own.
    expect(hostThemeTokens("rider", "dark", { "Component.focusedBorderColor": "#466d94" })["--p-accent"]).toBe("#466d94");
    for (const host of ["vs", "vscode"] as const) {
      expect(Object.keys(hostThemeTokens(host, "dark", undefined)).filter((token) => token.startsWith("--p-slider")), host).toEqual([]);
    }
  });

  it("fills a color one theme leaves out from the host's default theme, key by key", () => {
    // Rider: a theme without the tool window's own background and without a grid color.
    const rider = hostThemeTokens("rider", "dark", { "Tree.foreground": "#bbbbbb", "Tree.selectionBackground": "#4b6eaf" });
    expect(rider["--p-text"]).toBe("#bbbbbb");
    expect(rider["--p-sel-bg"]).toBe("#4b6eaf");
    expect(rider["--p-bg"]).toBe("#2b2d30");
    expect(rider["--p-grid-line"]).toBe("#393b40");
    // Visual Studio 2026 without one Shell color.
    const vs = hostThemeTokens("vs", "light", { "Shell.SolidBackgroundFillTertiary": "#fbfbfb" });
    expect(vs["--p-bg"]).toBe("#fbfbfb");
    expect(vs["--p-accent"]).toBe("#5649b0");
    // VS Code: what a theme leaves out is what the workbench leaves out (the literal), not Dark Modern's color.
    const vscode = hostThemeTokens("vscode", "dark", { "sideBar.background": "#000000" });
    expect(vscode["--p-input-border"]).toBe("transparent");
    expect(vscode["--p-hover-bg"]).toBe("transparent");
    expect(vscode["--p-input-bg"]).toBe("#313131");
  });

  it("gives a high contrast theme of VS Code its borders: around parts, the row under the pointer, the selected row", () => {
    const tokens = hostThemeTokens("vscode", "dark", { "sideBar.background": "#000000", "foreground": "#ffffff", "contrastBorder": "#6fc3df", "contrastActiveBorder": "#f38518", "focusBorder": "#f38518" });
    expect(tokens["--p-border"]).toBe("#6fc3df");
    expect(tokens["--p-input-border"]).toBe("#6fc3df");
    expect(tokens["--p-grid-line"]).toBe("#6fc3df");
    expect(tokens["--p-hover-border"]).toBe("#f38518");
    expect(tokens["--p-sel-border"]).toBe("#f38518");
    expect(tokens["--p-sel-bg"]).toBe("transparent");
    expect(tokens["--p-focus"]).toBe("#f38518");
    // A theme that is not high contrast has neither border.
    const plain = hostThemeTokens("vscode", "dark", { "sideBar.background": "#181818" });
    expect(plain["--p-hover-border"]).toBe("transparent");
    expect(plain["--p-sel-border"]).toBe("transparent");
  });

  it("keeps the three states of a row apart in Visual Studio 2026: under the pointer, selected, selected with the focus", () => {
    const tokens = hostThemeTokens("vs", "dark", undefined);
    expect(tokens["--p-hover-bg"]).toBe("#ffffff0b");
    expect(tokens["--p-sel-inactive-bg"]).toBe("#ffffff0f");
    // The focused panel's selection is this fill laid on twice (styles.css).
    expect(tokens["--p-sel-bg"]).toBe("#ffffff0f");
  });

  it("maps VS Code's color ids, with what the workbench does for a color a theme leaves out", () => {
    const tokens = hostThemeTokens("vscode", "dark", {
      "sideBar.background": "#191a1b",
      "foreground": "#bfbfbf",
      "list.hoverBackground": "rgba(255, 255, 255, 0.05)",
      "list.activeSelectionBackground": "#094771",
      "focusBorder": "#007fd4",
      "scrollbarSlider.background": "rgba(121, 121, 121, 0.4)",
    });
    expect(tokens["--p-bg"]).toBe("#191a1b");
    expect(tokens["--p-text"]).toBe("#bfbfbf");
    expect(tokens["--p-hover-bg"]).toBe("rgba(255, 255, 255, 0.05)");
    expect(tokens["--p-sel-bg"]).toBe("#094771");
    expect(tokens["--p-sel-text"]).toBe("var(--p-text)");
    expect(tokens["--p-focus"]).toBe("#007fd4");
    expect(tokens["--p-input-border"]).toBe("transparent");
    expect(tokens["--p-sb-thumb"]).toBe("rgba(121, 121, 121, 0.4)");
  });

  it("maps the IntelliJ platform's UIManager keys", () => {
    const tokens = hostThemeTokens("rider", "light", { "Tree.background": "#ffffff", "Tree.foreground": "#000000", "Tree.selectionBackground": "#d4e2ff", "Table.gridColor": "#ebecf0" });
    expect(tokens["--p-bg"]).toBe("#ffffff");
    expect(tokens["--p-sel-bg"]).toBe("#d4e2ff");
    expect(tokens["--p-grid-line"]).toBe("#ebecf0");
  });

  it("uses the host's default theme of the kind while the host has sent no color the page reads", () => {
    expect(hostThemeTokens("vs", "dark", undefined)["--p-bg"]).toBe("#282828");
    expect(hostThemeTokens("vs", "light", {})["--p-bg"]).toBe("#f9f9f9");
    expect(hostThemeTokens("vscode", "dark", { "unknown.color": "#123456" })["--p-bg"]).toBe("#181818");
    expect(hostThemeTokens("rider", "dark", { "Tree.background": "javascript:1" })["--p-bg"]).toBe("#2b2d30");
    expect(hostThemeTokens("standalone", "dark", { "Tree.background": "#000000" })).toEqual({});
  });

  it("gives the page's own chrome the panels' colors", () => {
    const tokens = hostThemeTokens("vscode", "dark", undefined);
    expect(tokens["--bar"]).toBe("var(--p-bar-bg)");
    expect(tokens["--text"]).toBe("var(--p-text)");
    expect(tokens["--accent"]).toBe("var(--p-accent)");
  });

  it("leaves out a value that is no color", () => {
    const tokens = hostThemeTokens("vscode", "dark", { "sideBar.background": "#101010", "foreground": "red; background: url(x)" });
    expect(tokens["--p-bg"]).toBe("#101010");
    // Not written into the style: the default theme's color stands in.
    expect(tokens["--p-text"]).toBe("#cccccc");
  });
});

describe("applyHostTheme", () => {
  it("sets the tokens, the font and the host's style on the root; the next call takes the earlier ones off", () => {
    const r = root();
    applyHostTheme(r as never, "vs", "dark", { colors: { "Shell.SolidBackgroundFillTertiary": "#24272b", "Shell.AccentFillDefault": "#b5c0ce" }, font: { family: "Segoe UI", size: 12 } });
    expect(r.dataset["hostStyle"]).toBe("vs");
    expect(r.dataset["hostVariant"]).toBe("fluent");
    expect(r.properties.get("--p-bg")).toBe("#24272b");
    expect(r.properties.get("--p-accent")).toBe("#b5c0ce");
    expect(r.properties.get("--p-font-family")).toBe("Segoe UI, system-ui, sans-serif");
    expect(r.properties.get("--p-font-size")).toBe("12px");

    // Visual Studio 2022: no Shell colors.
    applyHostTheme(r as never, "vs", "dark", { colors: { "Environment.ToolWindowBackground": "#262627" } });
    expect(r.dataset["hostVariant"]).toBe("classic");
    expect(r.properties.get("--p-bg")).toBe("#262627");
    expect(r.properties.get("--p-accent")).toBe("#3399ff");
    expect(r.properties.has("--p-font-family")).toBe(false);

    // Before its colors arrive, a Visual Studio last seen as 2022 starts as 2022, in either theme: never in 2026's look.
    applyHostTheme(r as never, "vs", "light", null, "classic");
    expect(r.dataset["hostVariant"]).toBe("classic");
    expect(r.properties.get("--p-bg")).toBe("#f5f5f5");
    applyHostTheme(r as never, "vs", "dark", null, "classic");
    expect(r.properties.get("--p-bg")).toBe("#252526");
    // Its colors decide once they are there, whatever was remembered.
    applyHostTheme(r as never, "vs", "dark", { colors: { "Shell.SolidBackgroundFillTertiary": "#282828" } }, "classic");
    expect(r.dataset["hostVariant"]).toBe("fluent");
    applyHostTheme(r as never, "vs", "dark", null);
    expect(r.dataset["hostVariant"]).toBe("fluent");

    applyHostTheme(r as never, "vscode", "light", null);
    expect(r.dataset["hostStyle"]).toBe("vscode");
    expect(r.dataset["hostVariant"]).toBeUndefined();
    expect(r.properties.get("--p-bg")).toBe("#f8f8f8");

    applyHostTheme(r as never, "standalone", "light", { colors: { "sideBar.background": "#000000" } });
    expect(r.dataset["hostStyle"]).toBeUndefined();
    expect(r.properties.size).toBe(0);
  });

  it("ignores a font that is no font", () => {
    const r = root();
    applyHostTheme(r as never, "rider", "dark", { font: { family: "Inter; color: red", size: 400 } });
    expect(r.properties.has("--p-font-family")).toBe(false);
    expect(r.properties.has("--p-font-size")).toBe(false);
  });
});

describe("isHostTheme", () => {
  it("takes colors by name and a font with a whole size", () => {
    expect(isHostTheme({})).toBe(true);
    expect(isHostTheme({ colors: {}, font: { family: "Segoe UI", size: 12 } })).toBe(true);
    expect(isHostTheme({ colors: [] })).toBe(false);
    expect(isHostTheme({ colors: { a: 1 } })).toBe(false);
    expect(isHostTheme({ colors: null })).toBe(false);
    expect(isHostTheme({ font: { family: "Segoe UI", size: 12.5 } })).toBe(false);
    expect(isHostTheme({ font: { size: 12 } })).toBe(false);
    expect(isHostTheme({ font: null })).toBe(false);
  });
});

describe("hostVariant", () => {
  it("is Visual Studio's alone: 2026 with a Shell color, 2022 with colors and none of Shell, else what was remembered", () => {
    expect(hostVariant("vs", { "Shell.TextFillPrimary": "#ffffff", "Environment.ToolWindowText": "#fafafa" })).toBe("fluent");
    expect(hostVariant("vs", { "Environment.ToolWindowText": "#f1f1f1" })).toBe("classic");
    expect(hostVariant("vs", { "Environment.ToolWindowText": "#f1f1f1" }, "fluent")).toBe("classic");
    expect(hostVariant("vs", {})).toBe("fluent");
    expect(hostVariant("vs", undefined, "classic")).toBe("classic");
    // A color that is none, and a name the page does not read, say nothing.
    expect(hostVariant("vs", { "Environment.ToolWindowText": "nothing", "Editor.Background": "#000000" }, "classic")).toBe("classic");
    expect(hostVariant("vscode", { "sideBar.background": "#000000" })).toBeNull();
    expect(hostVariant("standalone", undefined)).toBeNull();
  });
});
