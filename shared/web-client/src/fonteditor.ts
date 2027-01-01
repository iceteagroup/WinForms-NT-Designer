// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

/**
 * The font editor of the NT designers: one popup, the same in the WinForms, WPF and MAUI designers. It shows a live
 * preview of the control's text, the font families (each drawn in its own font, searchable, filtered by Sans, Serif or
 * Mono, the recently picked first), the size (a box with steppers and the common sizes) and the style (bold or a
 * weight list, italic, underline, strikeout), and where the font has them a weight beside bold, the letter spacing and
 * the line height. A change applies at once, as one undo step, and the popup stays open;
 * Escape puts back the font it opened with and closes it. What a change writes to the source is the designer's: the
 * popup hands it the whole font and the one before.
 */

/** A font as the editor shows it. */
export interface FontValue {
  family: string;
  /** In the designer's unit (points in WinForms, device-independent pixels in WPF, units in MAUI). */
  size: number;
  /** 100 to 900; 400 is regular and 700 bold. */
  weight: number;
  italic: boolean;
  underline: boolean;
  strike: boolean;
  /** With FontEditorOptions.textSettings: a weight set beside Bold, which it wins over; 0 when Bold decides. */
  setWeight?: number;
  /** With textSettings: the space added after each character, in the designer's unit; 0 adds none. */
  letterSpacing?: number;
  /** With textSettings: the height of a line, as a multiple of the size; 0 is the font's own. */
  lineHeight?: number;
}

export interface FontEditorOptions {
  value: FontValue;
  /** The families to list (the machine's fonts), in any order. */
  families: readonly string[];
  /** The unit after the size box ("pt", "px", "units"). */
  unit: string;
  /** The sizes offered as one-click chips. */
  sizes: readonly number[];
  /** CSS pixels per unit of size, for the preview (96 / 72 for points). */
  pxPerUnit: number;
  /** A weight list (Thin to Black) in place of the Bold button. */
  weights?: boolean;
  /** The weight, letter spacing and line height beside the style (WinForms: FontValue.setWeight and those after it). */
  textSettings?: boolean;
  /** Underline and strikeout buttons (the property exists). */
  decorations?: boolean;
  /** The preview's text: the control's own text, if any. */
  sample?: string;
  /** Writes a change (the popup has already shown it). */
  apply: (value: FontValue, before: FontValue) => void;
  /** Closes the popup (Escape, or the caller's own close). */
  close: () => void;
}

/** The OpenType weights by their WPF names, lightest first. */
export const FONT_WEIGHTS: readonly (readonly [string, number])[] = [
  ["Thin", 100], ["ExtraLight", 200], ["Light", 300], ["Normal", 400], ["Medium", 500],
  ["SemiBold", 600], ["Bold", 700], ["ExtraBold", 800], ["Black", 900],
];

export type FontKind = "sans" | "serif" | "mono";

const MONO = /mono|code|consol|courier|terminal|fixed|menlo|monaco|typewriter|lucida console|ocr/i;
const SERIF = /serif(?!.*sans)|times|georgia|cambria|garamond|book|baskerville|palatino|merriweather|playfair|constantia|bodoni|didot|caslon|century|rockwell|slab|lora|crimson|minion|charter|cormorant|libre caslon|sylfaen|batang|mincho|song|ming/i;

/** Whether a family reads as sans serif, serif or monospaced, from its name (the filter's guess). */
export function fontKind(family: string): FontKind {
  if (MONO.test(family)) return "mono";
  if (/sans/i.test(family)) return "sans";
  return SERIF.test(family) ? "serif" : "sans";
}

/** A CSS font-family for a family name: the name, quoted, then a generic family of its kind. */
export function cssFontFamily(family: string): string {
  const generic = { sans: "sans-serif", serif: "serif", mono: "monospace" }[fontKind(family)];
  return `"${family.replace(/["\\]/g, "")}", ${generic}`;
}

/** The size as text: up to two decimals, no trailing zeros. */
export function fontSizeText(size: number): string {
  return String(Math.round(size * 100) / 100);
}

/** A letter spacing or line height as text: up to three decimals, no trailing zeros. */
export function settingText(value: number): string {
  return String(Math.round(value * 1000) / 1000);
}

/** The weight a font is drawn with: the one set beside Bold, if any. */
function drawnWeight(value: FontValue): number {
  return value.setWeight || value.weight;
}

/** "Segoe UI · 9 pt · Bold · Italic". */
export function fontSummary(value: FontValue, unit: string, weights = false): string {
  const parts = [value.family || "(default)", `${fontSizeText(value.size)} ${unit}`];
  if (weights || value.setWeight) {
    const weight = drawnWeight(value);
    if (weight !== 400) parts.push(FONT_WEIGHTS.find(w => w[1] === weight)?.[0] ?? String(weight));
  } else if (value.weight >= 700) {
    parts.push("Bold");
  }

  if (value.italic) parts.push("Italic");
  if (value.underline) parts.push("Underline");
  if (value.strike) parts.push("Strikeout");
  if (value.letterSpacing) parts.push(`Spacing ${settingText(value.letterSpacing)}`);
  if (value.lineHeight) parts.push(`Line ${settingText(value.lineHeight)}`);
  return parts.join(" · ");
}

const RECENT_KEY = "nt-designer.recent-fonts";

/** The families picked lately, most recent first (kept on this machine). */
export function recentFonts(): string[] {
  try {
    const parsed = JSON.parse(localStorage.getItem(RECENT_KEY) ?? "[]") as unknown;
    return Array.isArray(parsed) ? parsed.filter((x): x is string => typeof x === "string").slice(0, 8) : [];
  } catch {
    return [];
  }
}

function rememberFont(family: string): void {
  if (!family) return;
  try {
    localStorage.setItem(RECENT_KEY, JSON.stringify([family, ...recentFonts().filter(f => f.toLowerCase() !== family.toLowerCase())].slice(0, 8)));
  } catch {
    // No storage (a locked-down host): the list is just not kept.
  }
}

function same(a: FontValue, b: FontValue): boolean {
  return a.family === b.family && a.size === b.size && a.weight === b.weight && a.italic === b.italic && a.underline === b.underline && a.strike === b.strike
    && (a.setWeight ?? 0) === (b.setWeight ?? 0) && (a.letterSpacing ?? 0) === (b.letterSpacing ?? 0) && (a.lineHeight ?? 0) === (b.lineHeight ?? 0);
}

function el<K extends keyof HTMLElementTagNameMap>(tag: K, className?: string, text?: string): HTMLElementTagNameMap[K] {
  const e = document.createElement(tag);
  if (className) e.className = className;
  if (text !== undefined) e.textContent = text;
  return e;
}

function button(className: string, text: string, label?: string): HTMLButtonElement {
  const b = el("button", className, text);
  b.type = "button";
  if (label) {
    b.title = label;
    b.setAttribute("aria-label", label);
  }

  return b;
}

/** The popup. The caller places it (it is position: absolute) and removes it on close. */
export function fontEditor(options: FontEditorOptions): HTMLElement {
  const original: FontValue = { ...options.value };
  let current: FontValue = { ...options.value };
  let kind: "all" | FontKind = "all";

  const popup = el("div", "color-picker font-editor");
  popup.setAttribute("role", "dialog");
  popup.setAttribute("aria-label", "Font");

  // Preview: the control's text in the font, which the user can type over to try other text.
  const preview = el("textarea", "font-preview");
  preview.wrap = "off";
  preview.value = options.sample?.trim() ? options.sample : "The quick brown fox jumps over the lazy dog";
  preview.spellcheck = false;
  preview.setAttribute("aria-label", "Preview text");
  const previewBox = el("div", "font-preview-box");
  previewBox.append(preview);
  // A text of several lines has a higher box, whatever the size of the font: the rest of the popup stays in place.
  const fitPreview = (): void => {
    preview.rows = preview.value.split("\n").length;
    previewBox.classList.toggle("font-preview-lines", preview.rows > 1);
  };
  preview.addEventListener("input", fitPreview);
  fitPreview();
  const summary = el("div", "font-summary");
  const head = el("div", "font-editor-head");
  head.append(previewBox, summary);

  // Family: search, the kind filter and the list.
  const search = el("input", "font-search");
  search.type = "search";
  search.placeholder = "Search fonts";
  search.setAttribute("aria-label", "Search fonts");
  const filters = el("div", "font-filters");
  filters.setAttribute("role", "group");
  filters.setAttribute("aria-label", "Kind of font");
  const filterButtons = (["all", "sans", "serif", "mono"] as const).map(k => {
    const b = button("font-filter", { all: "All", sans: "Sans", serif: "Serif", mono: "Mono" }[k]);
    b.dataset.kind = k;
    b.addEventListener("click", () => {
      kind = k;
      fillList();
    });
    filters.append(b);
    return b;
  });
  const searchRow = el("div", "font-search-row");
  searchRow.append(search, filters);
  const list = el("div", "font-list");
  list.setAttribute("role", "listbox");
  list.setAttribute("aria-label", "Font family");
  list.tabIndex = -1;

  // Size: a box with steppers, the unit and the common sizes.
  const sizeBox = el("input", "font-size-box");
  sizeBox.type = "text";
  sizeBox.inputMode = "decimal";
  sizeBox.setAttribute("aria-label", "Font size");
  const smaller = button("font-step", "−", "Smaller");
  const larger = button("font-step", "+", "Larger");
  const stepper = el("div", "font-stepper");
  stepper.append(smaller, sizeBox, larger);
  const sizeRow = el("div", "font-row");
  sizeRow.append(el("span", "font-label", "Size"), stepper, el("span", "font-unit", options.unit));
  const chips = el("div", "font-sizes");
  const chipButtons = options.sizes.map(s => {
    const b = button("font-size-chip", fontSizeText(s));
    b.dataset.size = String(s);
    b.addEventListener("click", () => set({ size: s }));
    chips.append(b);
    return b;
  });

  // Style: the weight list or Bold, then Italic, Underline and Strikeout.
  const styleRow = el("div", "font-row");
  styleRow.append(el("span", "font-label", "Style"));
  let weightSelect: HTMLSelectElement | undefined;
  if (options.weights) {
    weightSelect = el("select", "font-weight");
    weightSelect.setAttribute("aria-label", "Font weight");
    for (const [name, n] of FONT_WEIGHTS) weightSelect.append(new Option(`${name} (${n})`, String(n)));
    if (!FONT_WEIGHTS.some(w => w[1] === current.weight)) weightSelect.append(new Option(String(current.weight), String(current.weight)));
    weightSelect.addEventListener("change", () => set({ weight: Number(weightSelect!.value) }));
    styleRow.append(weightSelect);
  }

  const toggles = el("div", "font-toggles");
  toggles.setAttribute("role", "group");
  toggles.setAttribute("aria-label", "Font style");
  const toggleSpecs: { key: "bold" | "italic" | "underline" | "strike"; glyph: string; label: string }[] = [
    ...(options.weights ? [] : [{ key: "bold" as const, glyph: "B", label: "Bold" }]),
    { key: "italic", glyph: "I", label: "Italic" },
    ...(options.decorations === false ? [] : [{ key: "underline" as const, glyph: "U", label: "Underline" }, { key: "strike" as const, glyph: "S", label: "Strikeout" }]),
  ];
  const toggleButtons = toggleSpecs.map(spec => {
    const b = button(`font-toggle font-toggle-${spec.key}`, spec.glyph, spec.label);
    b.dataset.style = spec.key;
    b.addEventListener("click", () => {
      // Bold, or not bold, leaves the weight to it again.
      if (spec.key === "bold") set({ weight: drawnWeight(current) >= 700 ? 400 : 700, ...(options.textSettings ? { setWeight: 0 } : {}) });
      else set({ [spec.key]: !current[spec.key] });
    });
    toggles.append(b);
    return { spec, b };
  });
  styleRow.append(toggles);

  // The weight beside Bold, the letter spacing and the line height, each under its name; unset, they read Default.
  const settingRows: { box: HTMLInputElement; key: "letterSpacing" | "lineHeight" }[] = [];
  let setWeightSelect: HTMLSelectElement | undefined;
  const settings = el("div", "font-settings");
  if (options.textSettings) {
    const field = (name: string, control: HTMLElement): void => {
      const column = el("div", "font-setting");
      column.append(el("span", "font-setting-label", name), control);
      settings.append(column);
    };
    const select = setWeightSelect = el("select", "font-set-weight");
    select.setAttribute("aria-label", "Weight");
    select.append(new Option("Default", "0"));
    for (const [name, n] of FONT_WEIGHTS) select.append(new Option(`${n} ${name}`, String(n)));
    if (original.setWeight && !FONT_WEIGHTS.some(w => w[1] === original.setWeight)) select.append(new Option(String(original.setWeight), String(original.setWeight)));
    select.addEventListener("change", () => set({ setWeight: Number(select.value) }));
    field("Weight", select);

    // A box with steppers. An empty box or 0 unsets it; "next" is the value a step goes to.
    const stepped = (key: "letterSpacing" | "lineHeight", name: string, description: string, valid: (n: number) => boolean, next: (value: number, direction: 1 | -1) => number): void => {
      const box = el("input", "font-setting-box");
      box.type = "text";
      box.inputMode = "decimal";
      box.placeholder = "Default";
      box.dataset.setting = key;
      box.setAttribute("aria-label", name);
      box.title = description;
      const go = (direction: 1 | -1): void => {
        set({ [key]: Math.round(next(current[key] ?? 0, direction) * 1000) / 1000 });
        box.value = current[key] ? settingText(current[key]!) : "";
      };
      const typed = (): void => {
        const text = box.value.trim().replace(",", ".");
        const n = text === "" ? 0 : Number(text);
        if (n === 0 || (Number.isFinite(n) && valid(n))) set({ [key]: Math.round(n * 1000) / 1000 });
        box.value = current[key] ? settingText(current[key]!) : "";
      };
      box.addEventListener("change", typed);
      box.addEventListener("keydown", e => {
        if (e.key === "Enter") typed();
        else if (e.key === "ArrowUp" || e.key === "ArrowDown") {
          e.preventDefault();
          go(e.key === "ArrowUp" ? 1 : -1);
        }
      });
      const less = button("font-step", "−", `Less ${name.toLowerCase()}`);
      const more = button("font-step", "+", `More ${name.toLowerCase()}`);
      less.addEventListener("click", () => go(-1));
      more.addEventListener("click", () => go(1));
      const stepper = el("div", "font-stepper");
      stepper.append(less, box, more);
      field(name, stepper);
      settingRows.push({ box, key });
    };
    stepped("letterSpacing", "Letter spacing", `The space added after each character, in ${options.unit}`, () => true, (value, direction) => value + direction * 0.25);
    // The font's own line height is not known here: a step from it goes to 1.25 or 1.
    stepped("lineHeight", "Line height", "The height of a line, as a multiple of the size", n => n > 0, (value, direction) => value ? Math.max(0.1, value + direction * 0.1) : direction > 0 ? 1.25 : 1);
  }

  const status = el("span", "font-status");
  const reset = button("font-reset", "Reset", "Put back the font this opened with");
  reset.addEventListener("click", () => set({ ...original }));
  const foot = el("div", "font-editor-foot");
  foot.append(status, reset);

  const body = el("div", "font-editor-body");
  body.append(searchRow, list, sizeRow, chips, styleRow);
  if (options.textSettings) body.append(settings);
  popup.append(head, body, foot);

  function set(patch: Partial<FontValue>): void {
    const next = { ...current, ...patch };
    if (same(next, current)) return;
    const before = current;
    current = next;
    if (patch.family !== undefined) rememberFont(next.family);
    show();
    options.apply({ ...current }, before);
  }

  function rowFor(family: string, selected: boolean): HTMLButtonElement {
    const row = button("font-family", family);
    row.setAttribute("role", "option");
    row.setAttribute("aria-selected", String(selected));
    row.dataset.family = family;
    row.style.fontFamily = cssFontFamily(family);
    row.tabIndex = -1;
    row.addEventListener("click", () => set({ family }));
    return row;
  }

  function fillList(): void {
    const query = search.value.trim().toLowerCase();
    const match = (f: string): boolean => (query === "" || f.toLowerCase().includes(query)) && (kind === "all" || fontKind(f) === kind);
    const all = [...new Set(options.families.filter(f => f.trim() !== ""))].sort((a, b) => a.localeCompare(b, undefined, { sensitivity: "base" }));
    const known = new Set(all.map(f => f.toLowerCase()));
    const recent = recentFonts().filter(f => known.has(f.toLowerCase()) || f === current.family);
    if (current.family && !recent.some(f => f.toLowerCase() === current.family.toLowerCase())) recent.unshift(current.family);
    list.replaceChildren();
    const group = (title: string, families: string[]): void => {
      const shown = families.filter(match);
      if (shown.length === 0) return;
      const heading = el("div", "font-group", title);
      heading.setAttribute("role", "presentation");
      list.append(heading);
      for (const f of shown) list.append(rowFor(f, f.toLowerCase() === current.family.toLowerCase()));
    };
    group("Recent", recent);
    const recentSet = new Set(recent.map(f => f.toLowerCase()));
    group("All fonts", all.filter(f => !recentSet.has(f.toLowerCase())));
    if (list.childElementCount === 0) list.append(el("div", "font-empty", "No font matches."));
    for (const b of filterButtons) b.setAttribute("aria-pressed", String(b.dataset.kind === kind));
  }

  function show(): void {
    const px = current.size * options.pxPerUnit;
    preview.style.fontFamily = cssFontFamily(current.family);
    preview.style.fontSize = `${Math.min(Math.max(px, 6), 40).toFixed(2)}px`;
    preview.style.fontWeight = String(drawnWeight(current));
    // The preview's size is capped: the spacing keeps its proportion to it.
    preview.style.letterSpacing = current.letterSpacing ? `${(current.letterSpacing * options.pxPerUnit * Math.min(1, 40 / px)).toFixed(2)}px` : "";
    preview.style.fontStyle = current.italic ? "italic" : "normal";
    preview.style.textDecoration = [current.underline ? "underline" : "", current.strike ? "line-through" : ""].filter(Boolean).join(" ") || "none";
    summary.textContent = fontSummary(current, options.unit, options.weights);
    summary.title = summary.textContent;
    if (px > 40) summary.append(el("span", "font-capped", "preview capped at 40 px"));
    if (document.activeElement !== sizeBox) sizeBox.value = fontSizeText(current.size);
    for (const b of chipButtons) b.setAttribute("aria-pressed", String(Number(b.dataset.size) === current.size));
    if (weightSelect) weightSelect.value = String(current.weight);
    if (setWeightSelect) setWeightSelect.value = String(current.setWeight ?? 0);
    for (const { box, key } of settingRows) if (document.activeElement !== box) box.value = current[key] ? settingText(current[key]!) : "";
    for (const { spec, b } of toggleButtons) b.setAttribute("aria-pressed", String(spec.key === "bold" ? drawnWeight(current) >= 700 : current[spec.key]));
    for (const row of list.querySelectorAll<HTMLElement>(".font-family")) {
      row.setAttribute("aria-selected", String(row.dataset.family!.toLowerCase() === current.family.toLowerCase()));
    }

    const changed = !same(current, original);
    status.textContent = changed ? "Applied · Ctrl+Z undoes it" : `Opened with ${fontSummary(original, options.unit, options.weights)}`;
    reset.disabled = !changed;
  }

  const step = (direction: 1 | -1): void => {
    const next = direction > 0 ? options.sizes.find(s => s > current.size) : [...options.sizes].reverse().find(s => s < current.size);
    set({ size: next ?? Math.max(1, Math.round((current.size + direction) * 100) / 100) });
  };
  smaller.addEventListener("click", () => step(-1));
  larger.addEventListener("click", () => step(1));
  const typedSize = (): void => {
    const n = Number(sizeBox.value.trim().replace(",", "."));
    if (Number.isFinite(n) && n > 0 && n <= 1638) set({ size: Math.round(n * 100) / 100 });
    else sizeBox.value = fontSizeText(current.size);
  };
  sizeBox.addEventListener("change", typedSize);
  sizeBox.addEventListener("keydown", e => {
    if (e.key === "Enter") typedSize();
    else if (e.key === "ArrowUp" || e.key === "ArrowDown") {
      e.preventDefault();
      step(e.key === "ArrowUp" ? 1 : -1);
      sizeBox.value = fontSizeText(current.size);
    }
  });

  search.addEventListener("input", fillList);
  search.addEventListener("keydown", e => {
    // Enter takes the first match; Down moves into the list.
    const first = list.querySelector<HTMLButtonElement>(".font-family");
    if (e.key === "Enter" && first) {
      e.preventDefault();
      first.click();
    } else if (e.key === "ArrowDown" && first) {
      e.preventDefault();
      first.focus();
    }
  });
  list.addEventListener("keydown", e => {
    if (e.key !== "ArrowDown" && e.key !== "ArrowUp") return;
    const rows = [...list.querySelectorAll<HTMLButtonElement>(".font-family")];
    const at = rows.indexOf(document.activeElement as HTMLButtonElement);
    const next = rows[Math.min(rows.length - 1, Math.max(0, at + (e.key === "ArrowDown" ? 1 : -1)))];
    if (!next) return;
    e.preventDefault();
    if (at <= 0 && e.key === "ArrowUp") {
      search.focus();
      return;
    }

    next.focus();
    next.click();
  });

  popup.addEventListener("keydown", e => {
    if (e.key !== "Escape") return;
    e.preventDefault();
    e.stopPropagation();
    // Escape puts back the font it opened with.
    if (!same(current, original)) set({ ...original });
    options.close();
  });

  fillList();
  show();
  queueMicrotask(() => {
    search.focus();
    list.querySelector<HTMLElement>('[aria-selected="true"]')?.scrollIntoView({ block: "nearest" });
  });
  return popup;
}
