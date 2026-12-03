// The look of the IDE that hosts the page: the toolbox, the property grid and the Document Outline take the
// host's own colors and font, so they read as the IDE's own tool windows in every theme of it. A host sends its colors
// over the bridge (the theme message), keyed by its own names: Visual Studio's theme colors ("TreeView.SelectedItemActive",
// "Shell.SolidBackgroundFillTertiary"), VS Code's color ids ("list.hoverBackground"), the IntelliJ platform's UIManager
// keys ("Tree.selectionBackground"). Here each of the page's tokens (CSS custom properties, styles.css) names the host
// keys it takes its value from, the first one the host sent. Until a host has sent its colors, and for a theme the user
// chose against the IDE's, the host's default theme stands in (the tables below). Nothing here in a browser alone.

import type { HostName } from "../../protocol-ts/src/protocol.generated";

/** What a host says of its look: colors by its own names, and the font of its tool windows (the size in CSS pixels). */
export interface HostTheme {
  colors?: Readonly<Record<string, string>>;
  font?: { family: string; size: number };
}

type Kind = "light" | "dark";
type Style = Exclude<HostName, "standalone">;

/**
 * The page's tokens and, per host, where each comes from: the host's keys in order (the first one sent wins); an entry
 * that begins with "=" is a CSS value used as it is (what the token is when the host has none of the keys before it).
 * A token a host has no entry for, or none of whose keys was sent, keeps the page's default (styles.css).
 */
const sources: Record<Style, Readonly<Record<string, readonly string[]>>> = {
  vs: {
    "--p-bg": ["Shell.SolidBackgroundFillTertiary", "Environment.ToolWindowBackground"],
    "--p-text": ["Shell.TextFillPrimary", "Environment.ToolWindowText"],
    "--p-muted": ["Shell.TextFillSecondary", "Environment.GrayText"],
    "--p-disabled": ["Shell.TextFillDisabled", "Environment.CommandBarTextInactive"],
    "--p-border": ["Shell.DividerStrokeDefault", "Environment.ToolWindowBorder"],
    // Visual Studio 2026 (measured beside the panels, a review): a selected row of a tool window without the
    // focus is SubtleFillSecondary with the accent's bar. The row under the pointer is the step below it; the
    // selection of the panel with the focus is laid on twice (styles.css), so the three differ.
    "--p-hover-bg": ["Shell.SubtleFillTertiary", "Environment.ToolboxContentMouseOver", "Environment.CommandBarMouseOverBackgroundBegin"],
    "--p-hover-text": ["Shell.TextFillPrimary", "Environment.ToolboxContentMouseOverText", "=var(--p-text)"],
    "--p-sel-bg": ["Shell.SubtleFillSecondary", "TreeView.SelectedItemActive"],
    "--p-sel-text": ["Shell.TextFillPrimary", "TreeView.SelectedItemActiveText", "=var(--p-text)"],
    "--p-sel-inactive-bg": ["Shell.SubtleFillSecondary", "TreeView.SelectedItemInactive"],
    "--p-sel-inactive-text": ["Shell.TextFillPrimary", "TreeView.SelectedItemInactiveText", "=var(--p-text)"],
    "--p-focus": ["Shell.ControlStrongStrokeDefault", "TreeView.FocusVisualBorder"],
    "--p-accent": ["Shell.AccentFillDefault", "Environment.CommandBarSelectedBorder"],
    "--p-drop": ["Shell.AccentFillDefault", "TreeView.DragDropInsertionArrow"],
    "--p-glyph": ["Shell.TextFillSecondary", "TreeView.Glyph"],
    "--p-glyph-hover": ["Shell.TextFillPrimary", "TreeView.GlyphMouseOver"],
    "--p-input-bg": ["Shell.ControlFillDefault", "SearchControl.Unfocused"],
    "--p-input-text": ["Shell.TextFillPrimary", "SearchControl.UnfocusedText", "=var(--p-text)"],
    "--p-input-border": ["Shell.ControlStrokeDefault", "SearchControl.UnfocusedBorder"],
    "--p-input-placeholder": ["Shell.TextFillSecondary", "SearchControl.UnfocusedWatermarkText"],
    "--p-input-focus-bg": ["Shell.SolidBackgroundFillSecondary", "SearchControl.FocusedBackground"],
    "--p-input-focus-border": ["Shell.AccentFillDefault", "SearchControl.FocusedBorder"],
    "--p-bar-bg": ["Shell.SolidBackgroundFillTertiary", "Environment.CommandBarGradientBegin"],
    "--p-tb-text": ["Shell.TextFillPrimary", "Environment.CommandBarTextActive"],
    "--p-tb-hover-bg": ["Shell.SubtleFillSecondary", "Environment.CommandBarMouseOverBackgroundBegin"],
    "--p-tb-checked-bg": ["Shell.SubtleFillTertiary", "Environment.CommandBarSelected"],
    "--p-tb-checked-border": ["Shell.AccentFillDefault", "Environment.CommandBarSelectedBorder"],
    "--p-separator": ["Shell.DividerStrokeDefault", "Environment.CommandBarToolBarSeparator"],
    "--p-grid-line": ["Shell.DividerStrokeDefault", "Environment.ToolWindowContentGrid"],
    "--p-cat-bg": ["Shell.SubtleFillTertiary", "Environment.ToolWindowContentGrid"],
    "--p-cat-text": ["Shell.TextFillPrimary", "Environment.ToolWindowText"],
    "--p-combo-bg": ["Shell.ControlFillDefault", "Environment.ComboBoxBackground"],
    "--p-combo-text": ["Shell.TextFillPrimary", "Environment.ComboBoxText"],
    "--p-combo-border": ["Shell.ControlStrokeDefault", "Environment.ComboBoxBorder"],
    "--p-combo-glyph": ["Shell.TextFillSecondary", "Environment.ComboBoxGlyph"],
    "--p-sb-thumb": ["Shell.ControlStrongFillDefault", "Environment.ScrollBarThumbBackground"],
    "--p-sb-thumb-hover": ["Shell.ControlStrongFillDefault", "Environment.ScrollBarThumbMouseOverBackground"],
    "--p-sb-thumb-active": ["Shell.ControlStrongFillDefault", "Environment.ScrollBarThumbPressedBackground"],
    "--p-sb-track": ["Shell.SolidBackgroundFillTertiary", "Environment.ScrollBarBackground"],
    "--p-menu-bg": ["Shell.SolidBackgroundFillQuaternary", "Environment.CommandBarMenuBackgroundGradientBegin"],
    "--p-menu-text": ["Shell.TextFillPrimary", "Environment.CommandBarTextActive"],
    "--p-menu-border": ["Shell.SurfaceStrokeDefault", "Environment.CommandBarMenuBorder"],
    "--p-menu-hover-bg": ["Shell.SubtleFillSecondary", "Environment.CommandBarMenuItemMouseOver"],
    "--p-menu-hover-text": ["Shell.TextFillPrimary", "Environment.CommandBarMenuItemMouseOverText", "=var(--p-menu-text)"],
    "--p-tip-bg": ["Shell.SolidBackgroundFillQuaternary", "Environment.ToolTip"],
    "--p-tip-text": ["Shell.TextFillPrimary", "Environment.ToolTipText"],
    "--p-tip-border": ["Shell.SurfaceStrokeDefault", "Environment.ToolTipBorder"],
    "--p-link": ["Shell.AccentTextFillPrimary", "Environment.PanelHyperlink"],
  },
  vscode: {
    "--p-bg": ["sideBar.background", "editor.background"],
    "--p-text": ["sideBar.foreground", "foreground"],
    "--p-muted": ["descriptionForeground", "=color-mix(in srgb, var(--p-text) 70%, transparent)"],
    "--p-disabled": ["disabledForeground", "=color-mix(in srgb, var(--p-text) 50%, transparent)"],
    // A high contrast theme has borders in place of fills: contrastBorder around parts, contrastActiveBorder around
    // the row under the pointer (dashed) and the selected one.
    "--p-border": ["sideBar.border", "contrastBorder", "sideBarSectionHeader.border", "panel.border", "=transparent"],
    "--p-hover-bg": ["list.hoverBackground", "=transparent"],
    "--p-hover-text": ["list.hoverForeground", "=var(--p-text)"],
    "--p-hover-border": ["contrastActiveBorder", "=transparent"],
    "--p-sel-border": ["contrastActiveBorder", "=transparent"],
    "--p-sel-bg": ["list.activeSelectionBackground", "=transparent"],
    "--p-sel-text": ["list.activeSelectionForeground", "=var(--p-text)"],
    "--p-sel-inactive-bg": ["list.inactiveSelectionBackground", "=transparent"],
    "--p-sel-inactive-text": ["list.inactiveSelectionForeground", "=var(--p-text)"],
    "--p-focus": ["list.focusOutline", "contrastActiveBorder", "focusBorder"],
    "--p-accent": ["focusBorder"],
    "--p-drop": ["list.dropBackground", "focusBorder"],
    "--p-glyph": ["icon.foreground", "foreground"],
    "--p-glyph-hover": ["icon.foreground", "foreground"],
    "--p-input-bg": ["input.background"],
    "--p-input-text": ["input.foreground", "=var(--p-text)"],
    "--p-input-border": ["input.border", "contrastBorder", "=transparent"],
    "--p-input-placeholder": ["input.placeholderForeground"],
    "--p-input-focus-bg": ["input.background"],
    "--p-input-focus-border": ["focusBorder"],
    "--p-bar-bg": ["sideBar.background", "editor.background"],
    "--p-tb-text": ["icon.foreground", "foreground"],
    "--p-tb-hover-bg": ["toolbar.hoverBackground"],
    "--p-tb-checked-bg": ["inputOption.activeBackground"],
    "--p-tb-checked-border": ["inputOption.activeBorder", "contrastActiveBorder", "=transparent"],
    "--p-separator": ["sideBarSectionHeader.border", "contrastBorder", "panel.border", "=transparent"],
    "--p-grid-line": ["tree.tableColumnsBorder", "contrastBorder", "sideBarSectionHeader.border", "panel.border", "=color-mix(in srgb, var(--p-text) 12%, transparent)"],
    "--p-cat-bg": ["sideBarSectionHeader.background", "=transparent"],
    "--p-cat-text": ["sideBarSectionHeader.foreground", "=var(--p-text)"],
    "--p-combo-bg": ["dropdown.background", "input.background"],
    "--p-combo-text": ["dropdown.foreground", "=var(--p-text)"],
    "--p-combo-border": ["dropdown.border", "input.border", "contrastBorder", "=transparent"],
    "--p-combo-glyph": ["icon.foreground", "foreground"],
    "--p-sb-thumb": ["scrollbarSlider.background"],
    "--p-sb-thumb-hover": ["scrollbarSlider.hoverBackground"],
    "--p-sb-thumb-active": ["scrollbarSlider.activeBackground"],
    "--p-sb-track": ["=transparent"],
    "--p-menu-bg": ["menu.background", "dropdown.background"],
    "--p-menu-text": ["menu.foreground", "dropdown.foreground", "=var(--p-text)"],
    "--p-menu-border": ["menu.border", "contrastBorder", "dropdown.border", "=transparent"],
    "--p-menu-hover-bg": ["menu.selectionBackground", "list.activeSelectionBackground"],
    "--p-menu-hover-text": ["menu.selectionForeground", "list.activeSelectionForeground", "=var(--p-menu-text)"],
    "--p-tip-bg": ["editorHoverWidget.background", "editorWidget.background"],
    "--p-tip-text": ["editorHoverWidget.foreground", "editorWidget.foreground", "=var(--p-text)"],
    "--p-tip-border": ["editorHoverWidget.border", "contrastBorder", "editorWidget.border", "=transparent"],
    "--p-link": ["textLink.foreground"],
  },
  rider: {
    "--p-bg": ["ToolWindow.background", "Tree.background", "Panel.background"],
    "--p-text": ["Tree.foreground", "Label.foreground"],
    "--p-muted": ["Label.infoForeground", "Component.infoForeground"],
    "--p-disabled": ["Label.disabledForeground"],
    "--p-border": ["Borders.color", "Component.borderColor"],
    "--p-hover-bg": ["Tree.hoverBackground", "List.hoverBackground", "=transparent"],
    "--p-hover-text": ["=var(--p-text)"],
    "--p-sel-bg": ["Tree.selectionBackground", "List.selectionBackground"],
    "--p-sel-text": ["Tree.selectionForeground", "List.selectionForeground", "=var(--p-text)"],
    "--p-sel-inactive-bg": ["Tree.selectionInactiveBackground", "List.selectionInactiveBackground"],
    "--p-sel-inactive-text": ["Tree.selectionInactiveForeground", "List.selectionInactiveForeground", "=var(--p-text)"],
    "--p-focus": ["=transparent"],
    // The theme's accent is its focus ring's color or its focused border's: the one that stands out more on the
    // bar (see strongest). In the New UI the focused border is the line inside the ring, of the background's own
    // color (#2b2d30 in Dark, #ffffff in Light), which shows on nothing; in Darcula and IntelliJ Light it is the
    // stronger of the two.
    "--p-accent": ["Component.focusColor", "Component.focusedBorderColor"],
    "--p-drop": ["Component.focusColor", "Component.focusedBorderColor"],
    "--p-glyph": ["Label.infoForeground", "Tree.foreground"],
    "--p-glyph-hover": ["Tree.foreground", "Label.foreground"],
    "--p-input-bg": ["TextField.background"],
    "--p-input-text": ["TextField.foreground", "=var(--p-text)"],
    "--p-input-border": ["Component.borderColor"],
    "--p-input-placeholder": ["TextField.inactiveForeground", "Label.infoForeground"],
    "--p-input-focus-bg": ["TextField.background"],
    "--p-input-focus-border": ["Component.focusColor", "Component.focusedBorderColor"],
    "--p-bar-bg": ["ToolWindow.background", "Tree.background", "Panel.background"],
    "--p-tb-text": ["Label.foreground", "Tree.foreground"],
    "--p-tb-hover-bg": ["ActionButton.hoverBackground"],
    "--p-tb-checked-bg": ["ActionButton.pressedBackground"],
    "--p-tb-checked-border": ["ActionButton.pressedBorderColor", "=transparent"],
    "--p-separator": ["Separator.separatorColor", "Borders.color"],
    "--p-grid-line": ["Table.gridColor", "Borders.color"],
    "--p-cat-bg": ["=transparent"],
    "--p-cat-text": ["Label.foreground", "Tree.foreground"],
    "--p-combo-bg": ["ComboBox.nonEditableBackground", "ComboBox.background"],
    "--p-combo-text": ["ComboBox.foreground", "=var(--p-text)"],
    "--p-combo-border": ["Component.borderColor"],
    "--p-combo-glyph": ["ComboBox.ArrowButton.iconColor", "Label.infoForeground"],
    "--p-sb-thumb": ["ScrollBar.Transparent.thumbColor", "ScrollBar.thumbColor"],
    "--p-sb-thumb-hover": ["ScrollBar.Transparent.hoverThumbColor", "ScrollBar.hoverThumbColor"],
    "--p-sb-thumb-active": ["ScrollBar.Transparent.hoverThumbColor", "ScrollBar.hoverThumbColor"],
    "--p-sb-track": ["=transparent"],
    "--p-menu-bg": ["PopupMenu.background", "Popup.background"],
    "--p-menu-text": ["PopupMenu.foreground", "MenuItem.foreground", "=var(--p-text)"],
    "--p-menu-border": ["Popup.borderColor", "Menu.borderColor", "Borders.color"],
    "--p-menu-hover-bg": ["MenuItem.selectionBackground", "List.selectionBackground"],
    "--p-menu-hover-text": ["MenuItem.selectionForeground", "=var(--p-menu-text)"],
    "--p-tip-bg": ["ToolTip.background"],
    "--p-tip-text": ["ToolTip.foreground", "=var(--p-text)"],
    "--p-tip-border": ["ToolTip.borderColor", "Borders.color"],
    "--p-link": ["Link.activeForeground", "Hyperlink.linkColor"],
    // The platform's own slider (the zoom slider): its thumb, the line around it and its track.
    "--p-slider-thumb": ["Slider.buttonColor"],
    "--p-slider-thumb-border": ["Slider.buttonBorderColor"],
    "--p-slider-track": ["Slider.trackColor", "Component.borderColor"],
  },
};

/**
 * The page's own chrome (the designer's toolbar, its notices, menus) takes the panels' colors in a host, so the page
 * is of one piece: each base variable of styles.css and the token it follows.
 */
const chrome: Readonly<Record<string, string>> = {
  "--bar": "--p-bar-bg",
  "--bg": "--p-bg",
  "--text": "--p-text",
  "--muted": "--p-muted",
  "--border": "--p-border",
  "--hover": "--p-tb-hover-bg",
  "--accent": "--p-accent",
};

/** A host's default themes, by its own names: what the page shows until the host has sent its colors. */
const builtin: Record<Style, Record<Kind, Readonly<Record<string, string>>>> = {
  // Visual Studio 2026's Dark and Light themes (its theme files, the Shell category; the tooltip is Environment's).
  vs: {
    dark: {
      "Shell.SolidBackgroundFillTertiary": "#282828",
      "Shell.SolidBackgroundFillQuaternary": "#2c2c2c",
      "Shell.SolidBackgroundFillSecondary": "#1c1c1c",
      "Shell.TextFillPrimary": "#ffffff",
      "Shell.TextFillSecondary": "#ffffffc8",
      "Shell.TextFillDisabled": "#ffffff5d",
      "Shell.DividerStrokeDefault": "#ffffff15",
      "Shell.SubtleFillSecondary": "#ffffff0f",
      "Shell.SubtleFillTertiary": "#ffffff0b",
      "Shell.AccentFillDefault": "#9184ee",
      "Shell.AccentTextFillPrimary": "#d2ccf8",
      "Shell.ControlFillDefault": "#ffffff0f",
      "Shell.ControlStrokeDefault": "#ffffff12",
      "Shell.ControlStrongStrokeDefault": "#ffffff9a",
      "Shell.ControlStrongFillDefault": "#ffffff8b",
      "Shell.SurfaceStrokeDefault": "#75757566",
    },
    light: {
      "Shell.SolidBackgroundFillTertiary": "#f9f9f9",
      "Shell.SolidBackgroundFillQuaternary": "#ffffff",
      "Shell.SolidBackgroundFillSecondary": "#eeeeee",
      "Shell.TextFillPrimary": "#000000e4",
      "Shell.TextFillSecondary": "#0000009e",
      "Shell.TextFillDisabled": "#0000005c",
      "Shell.DividerStrokeDefault": "#00000014",
      "Shell.SubtleFillSecondary": "#0000000f",
      "Shell.SubtleFillTertiary": "#0000000a",
      "Shell.AccentFillDefault": "#5649b0",
      "Shell.AccentTextFillPrimary": "#3f3682",
      "Shell.ControlFillDefault": "#ffffffb2",
      "Shell.ControlStrokeDefault": "#0000000f",
      "Shell.ControlStrongStrokeDefault": "#0000009c",
      "Shell.ControlStrongFillDefault": "#00000072",
      "Shell.SurfaceStrokeDefault": "#75757566",
    },
  },
  // VS Code's Dark Modern and Light Modern.
  vscode: {
    dark: {
      "sideBar.background": "#181818",
      "sideBar.foreground": "#cccccc",
      "sideBar.border": "#2b2b2b",
      "foreground": "#cccccc",
      "descriptionForeground": "#9d9d9d",
      "disabledForeground": "rgba(204, 204, 204, 0.5)",
      "list.hoverBackground": "#2a2d2e",
      "list.activeSelectionBackground": "#04395e",
      "list.activeSelectionForeground": "#ffffff",
      "list.inactiveSelectionBackground": "#37373d",
      "list.focusOutline": "#0078d4",
      "focusBorder": "#0078d4",
      "icon.foreground": "#cccccc",
      "sideBarSectionHeader.background": "#181818",
      "sideBarSectionHeader.foreground": "#cccccc",
      "sideBarSectionHeader.border": "#2b2b2b",
      "input.background": "#313131",
      "input.foreground": "#cccccc",
      "input.border": "#3c3c3c",
      "input.placeholderForeground": "#989898",
      "toolbar.hoverBackground": "rgba(90, 93, 94, 0.31)",
      "inputOption.activeBackground": "rgba(36, 137, 219, 0.51)",
      "inputOption.activeBorder": "#2488db",
      "panel.border": "#2b2b2b",
      "dropdown.background": "#313131",
      "dropdown.foreground": "#cccccc",
      "dropdown.border": "#3c3c3c",
      "scrollbarSlider.background": "rgba(121, 121, 121, 0.4)",
      "scrollbarSlider.hoverBackground": "rgba(100, 100, 100, 0.7)",
      "scrollbarSlider.activeBackground": "rgba(191, 191, 191, 0.4)",
      "menu.background": "#1f1f1f",
      "menu.foreground": "#cccccc",
      "menu.border": "#454545",
      "menu.selectionBackground": "#0078d4",
      "menu.selectionForeground": "#ffffff",
      "editorHoverWidget.background": "#1f1f1f",
      "editorHoverWidget.foreground": "#cccccc",
      "editorHoverWidget.border": "#454545",
      "textLink.foreground": "#4daafc",
    },
    light: {
      "sideBar.background": "#f8f8f8",
      "sideBar.foreground": "#3b3b3b",
      "sideBar.border": "#e5e5e5",
      "foreground": "#3b3b3b",
      "descriptionForeground": "#717171",
      "disabledForeground": "rgba(97, 97, 97, 0.5)",
      "list.hoverBackground": "#f2f2f2",
      "list.activeSelectionBackground": "#e8e8e8",
      "list.activeSelectionForeground": "#000000",
      "list.inactiveSelectionBackground": "#e4e6f1",
      "list.focusOutline": "#005fb8",
      "focusBorder": "#005fb8",
      "icon.foreground": "#3b3b3b",
      "sideBarSectionHeader.background": "#f8f8f8",
      "sideBarSectionHeader.foreground": "#3b3b3b",
      "sideBarSectionHeader.border": "#e5e5e5",
      "input.background": "#ffffff",
      "input.foreground": "#3b3b3b",
      "input.border": "#cecece",
      "input.placeholderForeground": "#767676",
      "toolbar.hoverBackground": "rgba(184, 184, 184, 0.31)",
      "inputOption.activeBackground": "rgba(0, 95, 184, 0.2)",
      "inputOption.activeBorder": "#005fb8",
      "panel.border": "#e5e5e5",
      "dropdown.background": "#ffffff",
      "dropdown.foreground": "#3b3b3b",
      "dropdown.border": "#cecece",
      "scrollbarSlider.background": "rgba(100, 100, 100, 0.4)",
      "scrollbarSlider.hoverBackground": "rgba(100, 100, 100, 0.7)",
      "scrollbarSlider.activeBackground": "rgba(0, 0, 0, 0.6)",
      "menu.background": "#ffffff",
      "menu.foreground": "#3b3b3b",
      "menu.border": "#cecece",
      "menu.selectionBackground": "#005fb8",
      "menu.selectionForeground": "#ffffff",
      "editorHoverWidget.background": "#f8f8f8",
      "editorHoverWidget.foreground": "#3b3b3b",
      "editorHoverWidget.border": "#c8c8c8",
      "textLink.foreground": "#005fb8",
    },
  },
  // The IntelliJ platform's New UI: Dark and Light.
  rider: {
    dark: {
      "ToolWindow.background": "#2b2d30",
      "Tree.foreground": "#dfe1e5",
      "Label.foreground": "#dfe1e5",
      "Label.infoForeground": "#868a91",
      "Label.disabledForeground": "#6f737a",
      "Borders.color": "#393b40",
      "Tree.hoverBackground": "#393b4080",
      "Tree.selectionBackground": "#2e436e",
      "Tree.selectionForeground": "#dfe1e5",
      "Tree.selectionInactiveBackground": "#43454a",
      "Tree.selectionInactiveForeground": "#dfe1e5",
      "Component.borderColor": "#4e5157",
      "Component.focusColor": "#3574f0",
      "Component.focusedBorderColor": "#2b2d30",
      "Slider.buttonColor": "#9da0a8",
      "Slider.buttonBorderColor": "#2b2d30",
      "Slider.trackColor": "#5a5d63",
      "TextField.background": "#2b2d30",
      "TextField.foreground": "#dfe1e5",
      "TextField.inactiveForeground": "#868a91",
      "ActionButton.hoverBackground": "#393b40",
      "ActionButton.pressedBackground": "#43454a",
      "Separator.separatorColor": "#43454a",
      "Table.gridColor": "#393b40",
      "ComboBox.nonEditableBackground": "#2b2d30",
      "ComboBox.foreground": "#dfe1e5",
      "ScrollBar.Transparent.thumbColor": "#ffffff38",
      "ScrollBar.Transparent.hoverThumbColor": "#ffffff5c",
      "PopupMenu.background": "#2b2d30",
      "PopupMenu.foreground": "#dfe1e5",
      "Popup.borderColor": "#43454a",
      "MenuItem.selectionBackground": "#2e436e",
      "MenuItem.selectionForeground": "#dfe1e5",
      "ToolTip.background": "#393b40",
      "ToolTip.foreground": "#dfe1e5",
      "ToolTip.borderColor": "#43454a",
      "Link.activeForeground": "#548af7",
    },
    light: {
      "ToolWindow.background": "#f7f8fa",
      "Tree.foreground": "#000000",
      "Label.foreground": "#000000",
      "Label.infoForeground": "#818594",
      "Label.disabledForeground": "#a8adbd",
      "Borders.color": "#ebecf0",
      "Tree.hoverBackground": "#ebecf080",
      "Tree.selectionBackground": "#d4e2ff",
      "Tree.selectionForeground": "#000000",
      "Tree.selectionInactiveBackground": "#dfe1e5",
      "Tree.selectionInactiveForeground": "#000000",
      "Component.borderColor": "#c9ccd6",
      "Component.focusColor": "#3574f0",
      "Component.focusedBorderColor": "#ffffff",
      "Slider.buttonColor": "#ffffff",
      "Slider.buttonBorderColor": "#818594",
      "Slider.trackColor": "#c9ccd6",
      "TextField.background": "#ffffff",
      "TextField.foreground": "#000000",
      "TextField.inactiveForeground": "#818594",
      "ActionButton.hoverBackground": "#ebecf0",
      "ActionButton.pressedBackground": "#dfe1e5",
      "Separator.separatorColor": "#ebecf0",
      "Table.gridColor": "#ebecf0",
      "ComboBox.nonEditableBackground": "#ffffff",
      "ComboBox.foreground": "#000000",
      "ScrollBar.Transparent.thumbColor": "#00000038",
      "ScrollBar.Transparent.hoverThumbColor": "#0000005c",
      "PopupMenu.background": "#ffffff",
      "PopupMenu.foreground": "#000000",
      "Popup.borderColor": "#c9ccd6",
      "MenuItem.selectionBackground": "#d4e2ff",
      "MenuItem.selectionForeground": "#000000",
      "ToolTip.background": "#ffffff",
      "ToolTip.foreground": "#000000",
      "ToolTip.borderColor": "#c9ccd6",
      "Link.activeForeground": "#3574f0",
    },
  },
};

/**
 * Visual Studio 2022's Dark and Light themes (no Shell colors), by the same names: what stands in for a Visual Studio
 * that was seen to send none (the variant the browser remembers), so its pages never start in 2026's look.
 */
const builtinClassic: Record<Kind, Readonly<Record<string, string>>> = {
  dark: {
    "Environment.ToolWindowBackground": "#252526",
    "Environment.ToolWindowText": "#f1f1f1",
    "Environment.ToolWindowBorder": "#3f3f46",
    "Environment.ToolWindowContentGrid": "#2d2d30",
    "Environment.GrayText": "#999999",
    "Environment.CommandBarTextInactive": "#656565",
    "Environment.CommandBarTextActive": "#f1f1f1",
    "Environment.CommandBarGradientBegin": "#2d2d30",
    "Environment.CommandBarMouseOverBackgroundBegin": "#3e3e40",
    "Environment.CommandBarSelected": "#3e3e40",
    "Environment.CommandBarSelectedBorder": "#3399ff",
    "Environment.CommandBarToolBarSeparator": "#464648",
    "Environment.CommandBarMenuBackgroundGradientBegin": "#1b1b1c",
    "Environment.CommandBarMenuBorder": "#333337",
    "Environment.CommandBarMenuItemMouseOver": "#3e3e40",
    "Environment.CommandBarMenuItemMouseOverText": "#f1f1f1",
    "Environment.ComboBoxBackground": "#333337",
    "Environment.ComboBoxText": "#f1f1f1",
    "Environment.ComboBoxBorder": "#434346",
    "Environment.ComboBoxGlyph": "#999999",
    "Environment.ScrollBarBackground": "#3e3e42",
    "Environment.ScrollBarThumbBackground": "#686868",
    "Environment.ScrollBarThumbMouseOverBackground": "#9e9e9e",
    "Environment.ScrollBarThumbPressedBackground": "#efebef",
    "Environment.ToolTip": "#424245",
    "Environment.ToolTipText": "#f1f1f1",
    "Environment.ToolTipBorder": "#4d4d50",
    "Environment.PanelHyperlink": "#0097fb",
    "Environment.ToolboxContentMouseOver": "#3e3e40",
    "Environment.ToolboxContentMouseOverText": "#f1f1f1",
    "TreeView.SelectedItemActive": "#3399ff",
    "TreeView.SelectedItemActiveText": "#ffffff",
    "TreeView.SelectedItemInactive": "#3f3f46",
    "TreeView.SelectedItemInactiveText": "#f1f1f1",
    "TreeView.Glyph": "#f1f1f1",
    "TreeView.GlyphMouseOver": "#007acc",
    "TreeView.FocusVisualBorder": "#3399ff",
    "TreeView.DragDropInsertionArrow": "#f1f1f1",
    "SearchControl.Unfocused": "#333337",
    "SearchControl.UnfocusedText": "#f1f1f1",
    "SearchControl.UnfocusedBorder": "#3f3f46",
    "SearchControl.UnfocusedWatermarkText": "#999999",
    "SearchControl.FocusedBackground": "#3f3f46",
    "SearchControl.FocusedBorder": "#007acc",
  },
  light: {
    "Environment.ToolWindowBackground": "#f5f5f5",
    "Environment.ToolWindowText": "#1e1e1e",
    "Environment.ToolWindowBorder": "#cccedb",
    "Environment.ToolWindowContentGrid": "#eeeef2",
    "Environment.GrayText": "#717171",
    "Environment.CommandBarTextInactive": "#a2a4a5",
    "Environment.CommandBarTextActive": "#1e1e1e",
    "Environment.CommandBarGradientBegin": "#eeeef2",
    "Environment.CommandBarMouseOverBackgroundBegin": "#c9def5",
    "Environment.CommandBarSelected": "#eeeef2",
    "Environment.CommandBarSelectedBorder": "#3399ff",
    "Environment.CommandBarToolBarSeparator": "#cccedb",
    "Environment.CommandBarMenuBackgroundGradientBegin": "#f6f6f6",
    "Environment.CommandBarMenuBorder": "#cccedb",
    "Environment.CommandBarMenuItemMouseOver": "#c9def5",
    "Environment.CommandBarMenuItemMouseOverText": "#1e1e1e",
    "Environment.ComboBoxBackground": "#ffffff",
    "Environment.ComboBoxText": "#1e1e1e",
    "Environment.ComboBoxBorder": "#cccedb",
    "Environment.ComboBoxGlyph": "#717171",
    "Environment.ScrollBarBackground": "#f5f5f5",
    "Environment.ScrollBarThumbBackground": "#c2c3c9",
    "Environment.ScrollBarThumbMouseOverBackground": "#686868",
    "Environment.ScrollBarThumbPressedBackground": "#5b5b5b",
    "Environment.ToolTip": "#f6f6f6",
    "Environment.ToolTipText": "#1e1e1e",
    "Environment.ToolTipBorder": "#cccedb",
    "Environment.PanelHyperlink": "#0e70c0",
    "Environment.ToolboxContentMouseOver": "#c9def5",
    "Environment.ToolboxContentMouseOverText": "#1e1e1e",
    "TreeView.SelectedItemActive": "#3399ff",
    "TreeView.SelectedItemActiveText": "#ffffff",
    "TreeView.SelectedItemInactive": "#cccedb",
    "TreeView.SelectedItemInactiveText": "#1e1e1e",
    "TreeView.Glyph": "#1e1e1e",
    "TreeView.GlyphMouseOver": "#007acc",
    "TreeView.FocusVisualBorder": "#3399ff",
    "TreeView.DragDropInsertionArrow": "#1e1e1e",
    "SearchControl.Unfocused": "#ffffff",
    "SearchControl.UnfocusedText": "#1e1e1e",
    "SearchControl.UnfocusedBorder": "#cccedb",
    "SearchControl.UnfocusedWatermarkText": "#717171",
    "SearchControl.FocusedBackground": "#ffffff",
    "SearchControl.FocusedBorder": "#007acc",
  },
};

/** Visual Studio's two looks: 2026's (the Shell colors: rounded rows and fields) and 2022's (square). */
export type HostVariant = "fluent" | "classic";

const hex = /^#(?:[0-9a-f]{3,4}|[0-9a-f]{6}|[0-9a-f]{8})$/i;
const rgb = /^rgba?\(\s*\d+(?:\.\d+)?%?(?:\s*[, ]\s*\d+(?:\.\d+)?%?){2}(?:\s*[,/]\s*\d*\.?\d+%?)?\s*\)$/i;

/** A color a host sent, as CSS takes it: a hex color or rgb()/rgba(); null for anything else (it is not used). */
export function hostColor(value: unknown): string | null {
  if (typeof value !== "string") {
    return null;
  }

  const text = value.trim();
  return hex.test(text) || rgb.test(text) ? text : null;
}

/** A CSS identifier, as a font family's unquoted name is a sequence of (CSS Fonts: a custom-ident each). */
const identifier = /^-?[\p{L}_][\p{L}\p{N}_-]*$/u;

/** What a font's name may hold, quoted or not: letters, digits, spaces, dots, underscores and hyphens. */
const fontName = /^[\p{L}\p{N} ._-]+$/u;

/**
 * A font family a host sent, as CSS takes it; null for anything that is no list of names. A name is taken quoted
 * ("Segoe WPC") or bare; a bare one that is not a sequence of CSS identifiers (".AppleSystemUIFont", ".SF NS",
 * "3270 Nerd Font": the declaration would be dropped, and the page fall back to a serif) is written quoted.
 */
export function hostFontFamily(value: unknown): string | null {
  if (typeof value !== "string" || value.trim().length === 0 || value.length > 200) {
    return null;
  }

  const names: string[] = [];
  for (const part of value.split(",")) {
    const item = part.trim();
    const quoted = /^"([^"]*)"$/.exec(item) ?? /^'([^']*)'$/.exec(item);
    const name = (quoted ? quoted[1]! : item).trim();
    if (!fontName.test(name)) {
      return null;
    }

    names.push(!quoted && name.split(/ +/).every((word) => identifier.test(word)) ? name : `"${name}"`);
  }

  return names.join(", ");
}

function isStyle(host: HostName): host is Style {
  return host !== "standalone";
}

/** The host keys the page reads, in a host: what its adapter sends (the bridge's fixtures hold the same list). */
export function hostThemeKeys(host: HostName): string[] {
  if (!isStyle(host)) {
    return [];
  }

  const keys = new Set<string>();
  for (const candidates of Object.values(sources[host])) {
    for (const key of candidates) {
      if (!key.startsWith("=")) {
        keys.add(key);
      }
    }
  }

  return [...keys].sort();
}

/** A host's default theme by its own names (what stands in until it sends its colors); Visual Studio's of a variant. */
export function builtinHostColors(host: HostName, kind: Kind, variant: HostVariant = "fluent"): Readonly<Record<string, string>> {
  return !isStyle(host) ? {} : host === "vs" && variant === "classic" ? builtinClassic[kind] : builtin[host][kind];
}

/** The colors of a host's message that are colors and that the page reads, by name. */
function sentColors(host: Style, colors: Readonly<Record<string, unknown>> | undefined): Record<string, string> {
  const known = new Set(hostThemeKeys(host));
  const sent: Record<string, string> = {};
  for (const [key, value] of Object.entries(colors ?? {})) {
    const color = known.has(key) ? hostColor(value) : null;
    if (color !== null) {
      sent[key] = color;
    }
  }

  return sent;
}

/**
 * Visual Studio's variant for the colors it sent: "fluent" with a Shell color (2026), "classic" with colors but none
 * of Shell (2022). With no color at all it is <c>remembered</c> (what this Visual Studio was last seen to be), or
 * 2026's. Null for another host.
 */
export function hostVariant(host: HostName, colors: Readonly<Record<string, unknown>> | undefined, remembered: HostVariant | null = null): HostVariant | null {
  if (host !== "vs") {
    return null;
  }

  const sent = Object.keys(sentColors("vs", colors));
  return sent.length === 0 ? (remembered ?? "fluent") : sent.some((key) => key.startsWith("Shell.")) ? "fluent" : "classic";
}

/**
 * The tokens of a host that take, of their names, not the first the host sent but the one whose color stands out
 * most against another token's (<c>against</c>): two names of a theme that mean "the accent", of which one may be
 * the background's own color.
 */
const strongest: Partial<Record<Style, { tokens: readonly string[]; against: string }>> = {
  rider: { tokens: ["--p-accent", "--p-drop", "--p-input-focus-border"], against: "--p-bar-bg" },
};

/** A color a host sent (hostColor) as red, green and blue, 0 to 255, whatever its alpha; null for what is not read here. */
export function colorChannels(color: string): [number, number, number] | null {
  const text = color.trim();
  if (hex.test(text)) {
    const digits = text.slice(1);
    const wide = digits.length <= 4 ? [...digits].map((d) => d + d).join("") : digits;
    return [0, 2, 4].map((i) => parseInt(wide.slice(i, i + 2), 16)) as [number, number, number];
  }

  const parts = /^rgba?\(\s*(\d+(?:\.\d+)?)\s*[, ]\s*(\d+(?:\.\d+)?)\s*[, ]\s*(\d+(?:\.\d+)?)\s*(?:[,/]|\))/i.exec(text);
  return parts ? (parts.slice(1, 4).map((v) => Math.min(255, Number(v))) as [number, number, number]) : null;
}

/** The contrast of two colors (WCAG's ratio, 1 for the same color to 21 for black on white); 0 when one is not read. */
export function colorContrast(a: string, b: string): number {
  const luminance = (color: string): number | null => {
    const channels = colorChannels(color);
    if (!channels) {
      return null;
    }

    const [r, g, b] = channels.map((c) => {
      const v = c / 255;
      return v <= 0.03928 ? v / 12.92 : ((v + 0.055) / 1.055) ** 2.4;
    }) as [number, number, number];
    return 0.2126 * r + 0.7152 * g + 0.0722 * b;
  };
  const [la, lb] = [luminance(a), luminance(b)];
  return la === null || lb === null ? 0 : (Math.max(la, lb) + 0.05) / (Math.min(la, lb) + 0.05);
}

/**
 * The page's tokens for a host's colors. Each token takes its first name the host sent (a valid color); with none of
 * them its literal (what the IDE does without the color); and with no literal the name's color in the host's default
 * theme of <c>kind</c>, so a color one theme leaves out does not put the page's own color among the host's. With no
 * usable color at all the default theme is used whole. <c>variant</c>: Visual Studio's, when it sent no color.
 */
export function hostThemeTokens(host: HostName, kind: Kind, colors: Readonly<Record<string, unknown>> | undefined, variant: HostVariant | null = null): Record<string, string> {
  if (!isStyle(host)) {
    return {};
  }

  const sent = sentColors(host, colors);
  const fallback = builtinHostColors(host, kind, hostVariant(host, colors, variant) ?? "fluent");
  const none = Object.keys(sent).length === 0;
  const tokens: Record<string, string> = {};
  for (const [token, candidates] of Object.entries(sources[host])) {
    const names = candidates.filter((c) => !c.startsWith("="));
    const literal = candidates.find((c) => c.startsWith("="))?.slice(1);
    // The default theme whole: its colors by the same order, then the literal.
    const palette = none ? fallback : sent;
    const name = names.find((n) => palette[n] !== undefined);
    const value = name !== undefined ? palette[name] : (literal ?? names.map((n) => fallback[n]).find((v) => v !== undefined));
    if (value !== undefined) {
      tokens[token] = value;
    }
  }

  // Of several names for one thing, the color that shows: the first stays when none stands out more.
  const choice = strongest[host];
  const against = choice ? tokens[choice.against] : undefined;
  if (choice && against !== undefined) {
    const palette = none ? fallback : sent;
    for (const token of choice.tokens) {
      const colors = (sources[host][token] ?? []).map((name) => palette[name]).filter((color): color is string => color !== undefined);
      if (colors.length > 1) {
        tokens[token] = colors.reduce((best, color) => (colorContrast(color, against) > colorContrast(best, against) ? color : best));
      }
    }
  }

  for (const [base, token] of Object.entries(chrome)) {
    if (tokens[token] !== undefined) {
      tokens[base] = `var(${token})`;
    }
  }

  return tokens;
}

const everyToken = [...new Set([...Object.values(sources).flatMap((s) => Object.keys(s)), ...Object.keys(chrome), "--p-font-family", "--p-font-size"])];

/**
 * Gives the page a host's look: its tokens on <c>root</c> (those of an earlier call are taken off first), its font,
 * and <c>data-host-style</c> (the host; Visual Studio's also says "fluent" or "classic" in <c>data-host-variant</c>;
 * <c>variant</c> is the one to show when the theme has no colors), which styles.css keys the host's sizes and shapes
 * on. Nothing in a browser alone.
 */
export function applyHostTheme(root: HTMLElement, host: HostName, kind: Kind, theme: HostTheme | null, variant: HostVariant | null = null): void {
  for (const token of everyToken) {
    root.style.removeProperty(token);
  }

  if (!isStyle(host)) {
    delete root.dataset["hostStyle"];
    delete root.dataset["hostVariant"];
    return;
  }

  root.dataset["hostStyle"] = host;
  const shown = hostVariant(host, theme?.colors, variant);
  if (shown !== null) {
    root.dataset["hostVariant"] = shown;
  } else {
    delete root.dataset["hostVariant"];
  }

  for (const [token, value] of Object.entries(hostThemeTokens(host, kind, theme?.colors, variant))) {
    root.style.setProperty(token, value);
  }

  const family = hostFontFamily(theme?.font?.family);
  if (family !== null) {
    // A font the browser does not have (one the IDE carries with it) falls back to the system's, not to a serif.
    root.style.setProperty("--p-font-family", `${family}, system-ui, sans-serif`);
  }

  const size = theme?.font?.size;
  if (typeof size === "number" && Number.isInteger(size) && size >= 8 && size <= 32) {
    root.style.setProperty("--p-font-size", `${size}px`);
  }
}

const storageKey = "winformsNT.designer.hostTheme";

/** Remembers a host's look (this browser only), so the next page of the host starts in it, not in its default theme. */
export function rememberHostTheme(host: HostName, kind: Kind, theme: HostTheme): void {
  try {
    localStorage.setItem(`${storageKey}.${host}`, JSON.stringify({ kind, colors: theme.colors, font: theme.font }));
    // Visual Studio's variant is the IDE's, whatever its theme: kept apart, for a page that starts in the other kind.
    const variant = theme.colors === undefined ? null : hostVariant(host, theme.colors);
    if (variant !== null && Object.keys(sentColors("vs", theme.colors)).length > 0) {
      localStorage.setItem(`${storageKey}.${host}.variant`, variant);
    }
  } catch {
    // Not remembered: the next page starts in the host's default theme until the host answers.
  }
}

/** Visual Studio's variant as this browser last saw it (2022 or 2026), or null. */
export function recallHostVariant(host: HostName): HostVariant | null {
  try {
    const stored = localStorage.getItem(`${storageKey}.${host}.variant`);
    return stored === "fluent" || stored === "classic" ? stored : null;
  } catch {
    return null;
  }
}

/** The look a host last sent for <c>kind</c>, or null (none, or it was of the other kind). */
export function recallHostTheme(host: HostName, kind: Kind): HostTheme | null {
  try {
    const stored = JSON.parse(localStorage.getItem(`${storageKey}.${host}`) ?? "null") as { kind?: unknown; colors?: unknown; font?: unknown } | null;
    if (!stored || stored.kind !== kind || !isHostTheme(stored)) {
      return null;
    }

    const theme: HostTheme = {};
    if (stored.colors !== undefined) {
      theme.colors = stored.colors as Record<string, string>;
    }

    if (stored.font !== undefined) {
      theme.font = stored.font as { family: string; size: number };
    }

    return theme;
  } catch {
    return null;
  }
}

/** Whether a theme message's colors and font have the bridge's shape: texts by name; a family and a whole size. */
export function isHostTheme(m: { colors?: unknown; font?: unknown }): boolean {
  const colors = m.colors;
  if (colors !== undefined && (typeof colors !== "object" || colors === null || Array.isArray(colors) || Object.values(colors).some((v) => typeof v !== "string"))) {
    return false;
  }

  const font = m.font as { family?: unknown; size?: unknown } | null | undefined;
  return font === undefined || (typeof font === "object" && font !== null && typeof font.family === "string" && typeof font.size === "number" && Number.isInteger(font.size) && font.size > 0);
}
