// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

// The font editor (fonteditor.ts) for a Font property whose editor is winforms-nt's stock FontEditor (the server marks
// it, PropertyItem.webEditor "font"): the same popup as in the WPF and MAUI designers, in place of the classic Font
// dialog. It reads the font from the row's parts (Font.Name, Font.Size, Font.Unit, Font.Bold...) and writes each change
// to the part it changes (Font.Size), one property/set and one undo step: the server's converter makes the new font and
// says how Designer.cs writes it.

import type { PropertyItem } from "../../protocol-ts/src/protocol.generated";
import { fontEditor, settingText, type FontValue } from "./fonteditor";
import { enhanceSelect } from "./selectpopup";

/** The units as the editor shows them, by GraphicsUnit name. */
const UNITS: Readonly<Record<string, string>> = { Point: "pt", Pixel: "px", Inch: "in", Millimeter: "mm", Document: "doc", World: "world", Display: "display" };

/** CSS pixels per unit, for the preview at 96 DPI. */
const PIXELS: Readonly<Record<string, number>> = { pt: 96 / 72, px: 1, in: 96, mm: 96 / 25.4, doc: 96 / 300, world: 1, display: 1 };

const SIZES = [8, 9, 10, 12, 14, 18, 24, 36];

/**
 * The font of a Font row, from its parts, and its unit ("pt"), with the weight, letter spacing and line height when the
 * row has them (0 when not set: an empty part); undefined when the row has none (no value, mixed).
 */
export function readFont(item: PropertyItem): { value: FontValue; unit: string } | undefined {
  const part = (name: string): string | undefined => item.children?.find((c) => c.name === `${item.name}.${name}`)?.valueText;
  const family = part("Name");
  const size = Number(part("Size")?.replace(",", "."));
  if (item.isMixed || !family || !Number.isFinite(size) || size <= 0) {
    return undefined;
  }

  const on = (name: string): boolean => part(name) === "True";
  const setting = (name: string): number => Number(part(name)?.replace(",", ".")) || 0;
  return {
    value: {
      family, size, weight: on("Bold") ? 700 : 400, italic: on("Italic"), underline: on("Underline"), strike: on("Strikeout"),
      ...(part("Weight") === undefined ? {} : { setWeight: setting("Weight"), letterSpacing: setting("LetterSpacing"), lineHeight: setting("LineHeight") }),
    },
    unit: UNITS[part("Unit") ?? "Point"] ?? "pt",
  };
}

/**
 * The parts of the font that a change of the editor changed, by the names of the row's parts: the server sets each one
 * through the font's converter, which keeps the others (the character set...).
 */
export function changedParts(before: FontValue, after: FontValue): [name: string, value: string | boolean][] {
  const parts = (v: FontValue): Record<string, string | boolean> => ({
    Name: v.family, Size: String(Math.round(v.size * 100) / 100), Bold: v.weight >= 700, Italic: v.italic, Underline: v.underline, Strikeout: v.strike,
    // An empty text unsets them.
    Weight: v.setWeight ? String(v.setWeight) : "", LetterSpacing: v.letterSpacing ? settingText(v.letterSpacing) : "", LineHeight: v.lineHeight ? settingText(v.lineHeight) : "",
  });
  const old = parts(before);
  return Object.entries(parts(after)).filter(([name, value]) => old[name] !== value);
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
export function openFontEditor(item: PropertyItem, at: { x: number; y: number }, write: (part: string, value: string | boolean) => void, reset: () => void, sample?: string): boolean {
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
    textSettings: font.value.setWeight !== undefined,
    ...(sample !== undefined ? { sample } : {}),
    // Back at the font it opened with: a font that was not set (the parent's) is reset, not written.
    apply: (value, before) => {
      if (item.isDefault && changedParts(font.value, value).length === 0) {
        reset();
        return;
      }

      for (const [part, partValue] of changedParts(before, value)) {
        write(part, partValue);
      }
    },
    close: () => close(),
  });
  popup.classList.add("font-editor-floating");
  popup.querySelectorAll("select").forEach((select) => enhanceSelect(select));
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
    if (e.target instanceof Node && !popup.contains(e.target) && !(e.target instanceof Element && e.target.closest(`.select-popup, .property[data-name="${CSS.escape(item.name)}"] .property-editor`))) {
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
