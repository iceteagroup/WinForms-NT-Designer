// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

// The font editor (fonteditor.ts) for a Font property whose editor is winforms-nt's stock FontEditor (the server marks
// it, PropertyItem.webEditor "font"): the same popup as in the WPF and MAUI designers, in place of the classic Font
// dialog. It reads the font from the row's parts (Font.Name, Font.Size, Font.Unit, Font.Bold...) and writes each change
// as the font's text through its converter ("Segoe UI, 12pt, style=Bold, Italic"), one property/set and one undo step;
// the designer writes that to Designer.cs as new System.Drawing.Font(...).

import type { PropertyItem } from "../../protocol-ts/src/protocol.generated";
import { fontEditor, type FontValue } from "./fonteditor";

/** The units FontConverter reads after a size, by GraphicsUnit name. */
const UNITS: Readonly<Record<string, string>> = { Point: "pt", Pixel: "px", Inch: "in", Millimeter: "mm", Document: "doc", World: "world", Display: "display" };

/** CSS pixels per unit, for the preview at 96 DPI. */
const PIXELS: Readonly<Record<string, number>> = { pt: 96 / 72, px: 1, in: 96, mm: 96 / 25.4, doc: 96 / 300, world: 1, display: 1 };

const SIZES = [8, 9, 10, 12, 14, 18, 24, 36];

/** The font of a Font row, from its parts, and its unit ("pt"); undefined when the row has none (no value, mixed). */
export function readFont(item: PropertyItem): { value: FontValue; unit: string } | undefined {
  const part = (name: string): string | undefined => item.children?.find((c) => c.name === `${item.name}.${name}`)?.valueText;
  const family = part("Name");
  const size = Number(part("Size")?.replace(",", "."));
  if (item.isMixed || !family || !Number.isFinite(size) || size <= 0) {
    return undefined;
  }

  const on = (name: string): boolean => part(name) === "True";
  return {
    value: { family, size, weight: on("Bold") ? 700 : 400, italic: on("Italic"), underline: on("Underline"), strike: on("Strikeout") },
    unit: UNITS[part("Unit") ?? "Point"] ?? "pt",
  };
}

/** The font as FontConverter reads it with the invariant culture: "Segoe UI, 12pt, style=Bold, Italic". */
export function fontText(value: FontValue, unit: string): string {
  const style = [value.weight >= 700 ? "Bold" : "", value.italic ? "Italic" : "", value.underline ? "Underline" : "", value.strike ? "Strikeout" : ""].filter(Boolean);
  const size = String(Math.round(value.size * 100) / 100);
  return `${value.family}, ${size}${unit}${style.length > 0 ? `, style=${style.join(", ")}` : ""}`;
}

/** The families the row offers: its Name part's standard values (the machine's fonts). */
export function fontFamilies(item: PropertyItem): readonly string[] {
  return item.children?.find((c) => c.name === `${item.name}.Name`)?.standardValues ?? [];
}

let open: { name: string; close: () => void } | undefined;

/** Whether the font editor is open for the property. */
export function isFontEditorOpen(name: string): boolean {
  return open?.name === name;
}

/** Closes the font editor, if open. */
export function closeFontEditor(): void {
  open?.close();
}

/**
 * Opens the font editor for a Font row at a point of the page (under the row's value cell). It stays open while the
 * grid redraws after each change; Escape, a click elsewhere or the row's button again closes it. False when the row
 * shows no single font (several components with different fonts): the caller opens the server's editor instead.
 */
export function openFontEditor(item: PropertyItem, at: { x: number; y: number }, write: (text: string) => void, reset: () => void, sample?: string): boolean {
  const font = readFont(item);
  if (!font) {
    return false;
  }

  closeFontEditor();
  const popup = fontEditor({
    value: font.value,
    families: fontFamilies(item),
    unit: font.unit,
    sizes: SIZES,
    pxPerUnit: PIXELS[font.unit] ?? 1,
    ...(sample !== undefined ? { sample } : {}),
    // Back at the font it opened with: a font that was not set (the parent's) is reset, not written.
    apply: (value) => (item.isDefault && fontText(value, font.unit) === fontText(font.value, font.unit) ? reset() : write(fontText(value, font.unit))),
    close: () => close(),
  });
  popup.classList.add("font-editor-floating");
  popup.style.left = `${Math.round(at.x)}px`;
  popup.style.top = `${Math.round(at.y)}px`;
  document.body.append(popup);
  // Kept inside the window: moved left or above the row when it would end past the right or bottom edge.
  const box = popup.getBoundingClientRect();
  if (box.right > window.innerWidth - 4) {
    popup.style.left = `${Math.max(4, window.innerWidth - 4 - box.width)}px`;
  }

  if (box.bottom > window.innerHeight - 4) {
    popup.style.top = `${Math.max(4, window.innerHeight - 4 - box.height)}px`;
  }

  const outside = (e: PointerEvent): void => {
    if (e.target instanceof Node && !popup.contains(e.target) && !(e.target instanceof Element && e.target.closest(`.property[data-name="${CSS.escape(item.name)}"] .property-editor`))) {
      close();
    }
  };
  const close = (): void => {
    document.removeEventListener("pointerdown", outside, true);
    popup.remove();
    if (open?.close === close) {
      open = undefined;
    }
  };
  document.addEventListener("pointerdown", outside, true);
  open = { name: item.name, close };
  return true;
}
