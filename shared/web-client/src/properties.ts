// The property grid (Phase 7.1): the selection's properties as the server describes them (property/list), edited
// with plain controls. Every change is one property/set or property/reset, a transaction on the server; the panel
// re-reads the list after the selection or the source changes. No designer code runs here.

import { t, valueLabel } from "./i18n";
import { enhanceSelect } from "./selectpopup";
import { isLanguageRow, languageName } from "./language";
import { toolIconMarkup } from "./icons";
import type { EventItem, EventSetResult, OutlineNode, OutlineResult, PropertyItem } from "../../protocol-ts/src/protocol.generated";
import { readOutline } from "./outlineread";
import type { RpcClient } from "./rpc";
import { fitPopup, type EditorPopup } from "./propertyeditor";
import { createColorPicker, parseColor } from "./colorpicker";
import { colorText, systemColors, webColors } from "./colors";
import { closeFontEditor, isFontEditorOpen, openFontEditor } from "./fontproperty";
import { LayoutBlock } from "./layout";
import { closeLayoutPopup, isLayoutPopupOpen, openLayoutPopup, type LayoutPopupKind } from "./layoutpopups";

export type PropertyOrder = "categorized" | "alphabetical";

export interface PropertySection {
  /** The category, or "" in alphabetical order. */
  title: string;
  items: PropertyItem[];
}

/** The grid's sections: categories in name order ("Misc" for none), or one alphabetical list. */
export function sections(items: readonly PropertyItem[], order: PropertyOrder): PropertySection[] {
  const byName = (a: PropertyItem, b: PropertyItem) => a.displayName.localeCompare(b.displayName, "en", { sensitivity: "base" });
  if (order === "alphabetical") {
    return [{ title: "", items: [...items].sort(byName) }];
  }

  const groups = new Map<string, PropertyItem[]>();
  for (const item of items) {
    const title = item.category || "Misc";
    groups.set(title, [...(groups.get(title) ?? []), item]);
  }

  return [...groups.entries()].sort(([a], [b]) => a.localeCompare(b, "en")).map(([title, list]) => ({ title, items: list.sort(byName) }));
}

/**
 * The rows the search box keeps (the Properties window's search): those whose name or shown name contains the
 * text (any case), and a row one of whose sub-properties does, with those; all of them for an empty text.
 */
export function filterItems(items: readonly PropertyItem[], text: string): PropertyItem[] {
  const wanted = text.trim().toLowerCase();
  if (wanted === "") {
    return [...items];
  }

  const keep = (item: PropertyItem): PropertyItem | null => {
    if (item.displayName.toLowerCase().includes(wanted) || (item.name.split(".").pop() ?? "").toLowerCase().includes(wanted)) {
      return item;
    }

    const children = (item.children ?? []).map(keep).filter((c): c is PropertyItem => c !== null);
    return children.length > 0 ? { ...item, children } : null;
  };
  return items.map(keep).filter((i): i is PropertyItem => i !== null);
}

/** The flags set in a flags value's text ("Top, Left"). */
export function flagsOf(text: string): string[] {
  return text
    .split(",")
    .map((f) => f.trim())
    .filter((f) => f !== "" && f !== "None");
}

/** A flags value with one flag switched, as text for the converter ("None" when empty). Keeps the order of `all`. */
export function toggleFlag(text: string, flag: string, all: readonly string[]): string {
  const set = new Set(flagsOf(text));
  if (set.has(flag)) {
    set.delete(flag);
  } else {
    set.add(flag);
  }

  const ordered = all.filter((f) => set.has(f));
  return ordered.length === 0 ? "None" : ordered.join(", ");
}

export class PropertyPanel {
  /** The components shown (the selection). */
  private components: readonly string[] = [];
  /** The open color picker (toggleColorPicker), and what closes it. */
  private colorPicker: HTMLElement | null = null;
  private colorPickerCleanup: (() => void) | null = null;
  private items: PropertyItem[] = [];
  private events: EventItem[] = [];
  private order: PropertyOrder = "categorized";
  /** The grid's tab: the properties, or the events (Visual Studio's lightning bolt). */
  private tab: "properties" | "events" = "properties";
  private readonly expanded = new Set<string>();
  /** The search box's text: the rows shown are those it finds. */
  private filter = "";
  private readonly search = document.createElement("input");
  /** Property Pages: the selected component's own editor of all its properties (a ComponentEditor), when it has one. */
  private readonly pages: HTMLButtonElement;
  /** The categories folded by their headers (Visual Studio's grid folds them so). */
  private readonly folded = new Set<string>();
  /** The property whose row is selected (the one the description is of). */
  private selected: string | null = null;
  private readonly list: HTMLElement;
  private readonly description: HTMLElement;
  /** The selected component's designer verbs, as links between the grid and the description. */
  private readonly verbs: HTMLElement;
  /** Whether the verbs pane is shown when the selection has verbs (the usual context menu: Commands). */
  private showsCommands = readFlag(commandsKey) !== false;
  private refreshing: Promise<void> = Promise.resolve();
  /**
   * Show all: the rows the Layout block edits (Location, Size, Dock, Anchor...) are listed under it too. Off by default,
   * remembered by the browser, as the WPF and MAUI designers have it.
   */
  private showAll = readFlag(showAllKey) === true;
  /** The Layout block (layout.ts), kept while the grid redraws so a box being typed in keeps its text. */
  private readonly layout = new LayoutBlock({ set: (name, text) => this.setByName(name, text) });

  private locked = false;

  /**
   * The host holds the document read-only (readonly.ts): the grid shows the values and edits none. Its editors, the
   * values' fields and lists, Reset and the verbs are disabled; the rows still expand and describe themselves, and a
   * double click on an event still goes to the handler it has.
   */
  get readOnly(): boolean {
    return this.locked;
  }

  set readOnly(value: boolean) {
    if (value === this.locked) {
      return;
    }

    this.locked = value;
    if (value) {
      void this.editors?.cancel();
      closeFontEditor();
      closeLayoutPopup();
    }

    this.lock(this.verbs);
    if (this.tab === "events") {
      this.renderEvents();
    } else {
      this.render();
    }
  }

  /** Disables (read-only) or enables again what edits under `root`: every field, list and button but a row's expander. */
  private lock(root: HTMLElement): void {
    for (const control of root.querySelectorAll<HTMLInputElement | HTMLSelectElement | HTMLButtonElement>("input, select, button:not(.property-expand)")) {
      // The language a form is shown in is no edit (language.ts): its list works in a read-only document.
      control.disabled = this.locked && control.dataset["view"] !== "language";
    }
  }

  /** Called when a property was changed here (tests). */
  onChanged: ((name: string) => void) | null = null;

  /**
   * Called with the server's reason when it refused a value (Margin "1,2,3": "expected left, top, right, bottom"), for
   * the page to show it; with null when a value was then taken.
   */
  onError: ((message: string | null) => void) | null = null;

  /** Called with where an event's handler is (the host shows the code; alone in a browser a notice says where). */
  onShowCode: ((result: EventSetResult) => void) | null = null;

  constructor(
    private readonly element: HTMLElement,
    private readonly client: RpcClient,
    private readonly documentId: number,
    private readonly editors: EditorPopup | null = null,
  ) {
    const bar = document.createElement("div");
    bar.className = "properties-bar";
    for (const [order, label] of [
      ["categorized", "Categorized"],
      ["alphabetical", "Alphabetical"],
    ] as const) {
      const button = iconButton(order, label);
      button.dataset["order"] = order;
      button.setAttribute("aria-pressed", String(order === this.order));
      button.addEventListener("click", () => {
        this.order = order;
        for (const b of bar.querySelectorAll<HTMLButtonElement>("button[data-order]")) {
          b.setAttribute("aria-pressed", String(b.dataset["order"] === order));
        }

        if (this.tab === "events") {
          this.renderEvents();
        } else {
          this.render();
        }
      });
      bar.append(button);
    }

    const separator = document.createElement("span");
    separator.className = "separator";
    bar.append(separator);

    const events = iconButton("events", "Events");
    events.dataset["tab"] = "events";
    events.setAttribute("aria-pressed", "false");
    events.addEventListener("click", () => {
      this.tab = this.tab === "events" ? "properties" : "events";
      events.setAttribute("aria-pressed", String(this.tab === "events"));
      void this.show(this.components);
    });
    bar.append(events);

    // Property Pages, as Visual Studio's toolbar has it: the component's own editor of its properties.
    this.pages = iconButton("pages", "Property Pages");
    this.pages.dataset["action"] = "pages";
    this.pages.disabled = true;
    this.pages.addEventListener("click", () => {
      if (this.editors && this.components.length === 1) {
        const box = this.pages.getBoundingClientRect();
        void this.editors.open(this.components[0]!, "(PropertyPages)", { x: box.left, y: box.bottom + 2 }, "modal");
      }
    });
    bar.append(this.pages);

    // The description pane under the grid: shown by default, its button toggles it (remembered by the browser).
    // Show all: the rows the Layout block edits are listed too (the block stays).
    const showAll = iconButton("showall", "Show all properties");
    showAll.dataset["toggle"] = "showAll";
    showAll.setAttribute("aria-pressed", String(this.showAll));
    showAll.addEventListener("click", () => {
      this.showAll = !this.showAll;
      writeFlag(showAllKey, this.showAll);
      showAll.setAttribute("aria-pressed", String(this.showAll));
      if (this.tab === "properties") {
        this.render();
      }
    });
    bar.append(showAll);

    const spacer = document.createElement("span");
    spacer.className = "spacer";
    const describe = iconButton("description", "Description");
    describe.dataset["toggle"] = "description";
    bar.append(spacer, describe);

    // The component combo below the toolbar: every component of the form, the selection shown; picking one selects it.
    this.picker = document.createElement("select");
    this.picker.className = "properties-component";
    this.picker.setAttribute("aria-label", "Component");
    // Its list has a filter box: typing a name finds the component.
    enhanceSelect(this.picker, { searchable: true });
    this.picker.addEventListener("change", () => {
      const id = this.picker.value;
      if (id) {
        void this.client.request("selection/set", { documentId: this.documentId, componentIds: [id], primaryId: id });
      }
    });
    client.on("outline/changed", (p) => {
      if (p.documentId === documentId) {
        void this.fillPicker();
      }
    });
    void this.fillPicker();

    this.list = document.createElement("div");
    this.list.className = "properties-list";
    this.list.setAttribute("role", "grid");
    this.description = document.createElement("div");
    this.description.className = "properties-description";
    this.verbs = document.createElement("div");
    this.verbs.className = "properties-verbs";
    this.verbs.setAttribute("role", "group");
    this.verbs.setAttribute("aria-label", "Commands");
    this.verbs.hidden = true;
    // The search box under the toolbar, as Visual Studio's Properties window has it: the rows found as one types;
    // Escape clears it.
    this.search.type = "search";
    this.search.className = "properties-search";
    this.search.placeholder = "Search Properties";
    this.search.setAttribute("aria-label", "Search Properties");
    this.search.addEventListener("input", () => {
      this.filter = this.search.value;
      if (this.tab === "events") {
        this.renderEvents();
      } else {
        this.render();
      }
    });
    this.search.addEventListener("keydown", (e) => {
      e.stopPropagation();
      if (e.key === "Escape" && this.search.value !== "") {
        e.preventDefault();
        this.search.value = "";
        this.search.dispatchEvent(new Event("input"));
      }
    });
    element.replaceChildren(bar, this.picker, this.search, this.list, this.verbs, this.description);
    this.installColumnSplitter();
    this.description.hidden = readFlag(descriptionKey) === false;
    this.installDescriptionSplitter();
    describe.setAttribute("aria-pressed", String(!this.description.hidden));
    describe.addEventListener("click", () => this.toggleDescription());

    client.on("selection/changed", (p) => {
      if (p.documentId === documentId) {
        void this.show(p.componentIds);
      }
    });
    client.on("document/sourceChanged", (p) => {
      if (p.documentId === documentId) {
        void this.show(this.components);
      }
    });
  }

  private readonly picker: HTMLSelectElement;

  /** The combo's components: the root, its controls (depth first) and the tray, "name  Type". */
  private async fillPicker(): Promise<void> {
    let outline: OutlineResult;
    try {
      outline = await readOutline(this.client, this.documentId);
    } catch {
      return;
    }

    // Each component once: a strip is both on the surface and in the tray. Then the components of other components
    // (column headers, strip items, grid columns), as Visual Studio's list names them.
    const options: HTMLOptionElement[] = [];
    const listed = new Set<string>();
    const add = (node: OutlineNode) => {
      if (!listed.has(node.id)) {
        listed.add(node.id);
        options.push(new Option(`${node.id}  ${node.typeName.split(".").pop()}`, node.id));
      }

      node.children.forEach(add);
    };
    add(outline.root);
    outline.tray.forEach(add);
    (outline.others ?? []).forEach(add);
    this.picker.replaceChildren(new Option("", ""), ...options);
    this.syncPicker();
  }

  /** Shows the selection in the combo (empty for none or several). */
  private syncPicker(): void {
    this.picker.value = this.components.length === 1 ? this.components[0]! : "";
  }

  /** The split above the description pane: dragged, it sets the pane's height, as in a property grid. */
  private readonly descriptionSplitter = document.createElement("div");

  private installDescriptionSplitter(): void {
    const handle = this.descriptionSplitter;
    handle.className = "properties-pane-splitter";
    handle.setAttribute("role", "separator");
    handle.setAttribute("aria-orientation", "horizontal");
    handle.setAttribute("aria-label", "Resize the description");
    handle.hidden = this.description.hidden;
    this.element.insertBefore(handle, this.description);
    const apply = (height: number) => {
      const max = Math.max(40, this.element.clientHeight * 0.6);
      const clamped = Math.round(Math.min(max, Math.max(40, height)));
      this.description.style.height = `${clamped}px`;
      this.description.style.maxHeight = "none";
      return clamped;
    };
    try {
      const stored = Number(localStorage.getItem(descriptionHeightKey));
      if (stored >= 40) {
        apply(stored);
      }
    } catch {
      // Not remembered: the default height.
    }

    handle.addEventListener("pointerdown", (e) => {
      e.preventDefault();
      handle.setPointerCapture(e.pointerId);
      const bottom = this.description.getBoundingClientRect().bottom;
      let height = this.description.getBoundingClientRect().height;
      const move = (m: PointerEvent) => {
        height = apply(bottom - m.clientY);
      };
      const end = () => {
        handle.removeEventListener("pointermove", move);
        handle.removeEventListener("pointerup", end);
        try {
          localStorage.setItem(descriptionHeightKey, String(height));
        } catch {
          // Not remembered.
        }
      };
      handle.addEventListener("pointermove", move);
      handle.addEventListener("pointerup", end);
    });
  }

  /** The split between the names and the values: dragged, it sets the names' width. */
  private installColumnSplitter(): void {
    const handle = document.createElement("div");
    handle.className = "properties-column-splitter";
    handle.setAttribute("role", "separator");
    handle.setAttribute("aria-label", "Resize the name column");
    // Over the list's visible area (not in its scrolled content), from the list's top to its bottom.
    this.element.append(handle);
    // Fixed, at the list's box in the window (the panel stays unpositioned: it does not cover the toolbar).
    const place = () => {
      const box = this.list.getBoundingClientRect();
      const percent = parseFloat(this.element.style.getPropertyValue("--name-width")) || 45;
      handle.hidden = box.width === 0;
      handle.style.left = `${box.left + (box.width * percent) / 100 - 2}px`;
      handle.style.top = `${box.top}px`;
      handle.style.height = `${this.list.clientHeight}px`;
    };
    new ResizeObserver(place).observe(this.list);
    window.addEventListener("resize", place);
    new ResizeObserver(place).observe(document.body);
    try {
      const stored = Number(localStorage.getItem(nameWidthKey));
      if (stored >= 15 && stored <= 85) {
        this.element.style.setProperty("--name-width", `${stored}%`);
      }
    } catch {
      // Not remembered: the default width.
    }

    place();
    handle.addEventListener("pointerdown", (e) => {
      e.preventDefault();
      handle.setPointerCapture(e.pointerId);
      const move = (m: PointerEvent) => {
        const box = this.list.getBoundingClientRect();
        const percent = Math.min(85, Math.max(15, ((m.clientX - box.left) / Math.max(1, box.width)) * 100));
        this.element.style.setProperty("--name-width", `${percent.toFixed(1)}%`);
        place();
      };
      const end = () => {
        handle.removeEventListener("pointermove", move);
        handle.removeEventListener("pointerup", end);
        try {
          localStorage.setItem(nameWidthKey, String(parseFloat(this.element.style.getPropertyValue("--name-width"))));
        } catch {
          // Not remembered.
        }
      };
      handle.addEventListener("pointermove", move);
      handle.addEventListener("pointerup", end);
    });
  }

  /** The verbs of the one selected component (its action list's methods), as Visual Studio's commands pane shows them. */
  private async showVerbs(ids: readonly string[]): Promise<void> {
    const actions = ids.length === 1 ? await this.client.request("action/list", { documentId: this.documentId, componentId: ids[0]! }).catch(() => null) : null;
    if (ids !== this.components) {
      return;
    }

    const verbs = (actions?.items ?? []).filter((a) => a.kind === "method");
    this.verbs.replaceChildren(
      ...verbs.map((verb) => {
        const link = document.createElement("button");
        link.type = "button";
        link.className = "properties-verb";
        link.textContent = verb.displayName;
        if (verb.description) {
          link.title = verb.description;
        }

        link.addEventListener("click", () => void this.client.request("action/invoke", { documentId: this.documentId, componentId: ids[0]!, actionId: verb.id }));
        return link;
      }),
    );
    this.verbs.hidden = verbs.length === 0 || !this.showsCommands;
    if (this.locked) {
      this.lock(this.verbs);
    }
  }

  /** Shows the properties of <c>componentIds</c> (re-read from the server). */
  show(componentIds: readonly string[]): Promise<void> {
    // Another selection closes the color picker and the font editor, which edit the one they opened for.
    if (componentIds.join(",") !== this.components.join(",")) {
      this.closeColorPicker();
      closeFontEditor();
      closeLayoutPopup();
    }

    this.components = componentIds;
    this.syncPicker();
    void this.showVerbs(componentIds);
    // One read at a time, the last selection wins. A read that fails (the component was deleted meanwhile: the
    // selection that follows the delete comes next) must not end the chain, or the grid would never follow the
    // selection again.
    this.refreshing = this.refreshing.catch(() => undefined).then(async () => {
      const ids = this.components;
      if (this.tab === "events") {
        // Events belong to one component.
        const { events } = ids.length !== 1 ? { events: [] } : await this.client.request("event/list", { documentId: this.documentId, componentId: ids[0]! }).catch(() => ({ events: [] }));
        if (ids === this.components) {
          this.events = events;
          this.element.dataset["components"] = ids.join(",");
          this.renderEvents();
        }

        return;
      }

      // A component gone meanwhile (deleted, cut, its add undone) has no properties: the grid is emptied, never left on
      // the rows of the last component it showed.
      const { properties, hasPropertyPages } = ids.length === 0
        ? { properties: [], hasPropertyPages: false }
        : await this.client.request("property/list", { documentId: this.documentId, componentIds: [...ids] }).catch(() => ({ properties: [], hasPropertyPages: false }));
      if (ids === this.components) {
        this.items = properties;
        this.pages.disabled = this.locked || !hasPropertyPages || !this.editors;
        this.element.dataset["components"] = ids.join(",");
        this.render();
      }
    });
    return this.refreshing;
  }

  /** The events tab: each event with its handler; a list of the compatible methods, a double click creates one. */
  private renderEvents(): void {
    const component = this.components[0];
    const rows = sections(
      filterItems(
        this.events.map((e) => ({ ...e, typeName: e.delegateTypeName, valueText: e.handler ?? "", isReadOnly: e.isReadOnly ?? false, isDefault: !e.handler, editor: "none" as const, isMixed: false, isFlags: false, isLocalizable: false })),
        this.filter,
      ),
      this.order,
    ).flatMap((section) => {
      const folded = section.title !== "" && this.folded.has(section.title);
      return [
        ...(section.title ? [this.categoryRow(section.title, () => this.renderEvents())] : []),
        ...(folded ? [] : section.items.map((item) => this.eventRow(this.events.find((e) => e.name === item.name)!, component!))),
      ];
    });
    this.list.replaceChildren(...rows);
    this.element.dataset["count"] = String(this.events.length);
    this.element.dataset["tab"] = "events";
    if (this.locked) {
      this.lock(this.list);
    }
  }

  private eventRow(item: EventItem, component: string): HTMLElement {
    const row = document.createElement("div");
    row.className = "property event";
    row.dataset["name"] = item.name;
    if (item.handler) {
      row.classList.add("changed");
    }

    const name = document.createElement("span");
    name.className = "property-name";
    name.textContent = item.displayName;
    const cell = document.createElement("span");
    cell.className = "property-value";
    const select = document.createElement("select");
    select.setAttribute("aria-label", item.displayName);
    select.append(new Option("", "", false, !item.handler));
    for (const method of new Set([...(item.handler ? [item.handler] : []), ...item.compatible])) {
      select.append(new Option(method, method, false, method === item.handler));
    }

    // An inherited read-only component's events cannot be wired: shown, like Visual Studio's, as read-only.
    const readOnly = item.isReadOnly === true;
    if (readOnly) {
      select.disabled = true;
      row.classList.add("read-only");
      row.title = t("Inherited control (Private)");
    } else {
      select.append(new Option("(new handler)", "\u0000new"));
    }

    const set = (handler: string | null) => {
      // Read-only: only the handler the event has is gone to (nothing is written).
      if ((this.locked || readOnly) && (handler === null || !item.handler || handler !== item.handler)) {
        return;
      }

      void this.change(item.name, async () => {
        // No handler (omitted) unwires the event.
        const result = await this.client.request("event/set", { documentId: this.documentId, componentId: component, eventName: item.name, ...(handler === null ? {} : { handler }) });
        if (result.handler) {
          this.onShowCode?.(result);
        }
      });
    };
    select.addEventListener("change", () => set(select.value === "\u0000new" ? "" : select.value === "" ? null : select.value));
    // A double click on the event creates its handler, or goes to it (Visual Studio).
    row.addEventListener("dblclick", () => set(item.handler ?? ""));
    if (item.name === this.selected) {
      row.classList.add("selected");
    }

    // The row of the event the pointer or the keyboard is on is the selected one, and the description is its.
    const choose = () => {
      this.select(item.name);
      const title = document.createElement("strong");
      title.textContent = item.displayName;
      const text = document.createElement("div");
      text.textContent = item.description ?? "";
      this.description.replaceChildren(title, text);
    };
    row.addEventListener("click", choose);
    row.addEventListener("focusin", choose);
    cell.append(select);
    row.append(name, cell);
    return row;
  }

  private render(): void {
    this.element.dataset["tab"] = "properties";
    const rows: HTMLElement[] = [];
    const filtering = this.filter.trim() !== "";
    // The Layout block (layout.ts) opens the category of the layout properties: one component, by category, not while
    // searching. The rows it edits are listed under it only with Show all.
    const block = this.order === "categorized" && !filtering && this.components.length === 1 ? this.layout : null;
    block?.update(this.components[0]!, this.items, this.locked);
    const blockShown = block !== null && !block.isEmpty;
    for (const section of sections(filterItems(this.items, this.filter), this.order)) {
      if (section.items.length === 0) {
        continue;
      }

      if (section.title) {
        rows.push(this.categoryRow(section.title, () => this.render()));
        if (this.folded.has(section.title)) {
          continue;
        }
      }

      if (blockShown && section.items.some((item) => block.takes(item.name))) {
        rows.push(block.element);
      }

      for (const item of section.items) {
        if (blockShown && !this.showAll && block.takes(item.name)) {
          continue;
        }

        // A row found by a sub-property shows it: opened while searching.
        if (filtering && item.children) {
          this.expanded.add(item.name);
        }

        rows.push(...this.rows(item, 0));
      }
    }

    // The block is put back where it was: the box that had the focus (a value was just written with Enter) keeps it.
    const active = document.activeElement instanceof HTMLInputElement && this.layout.element.contains(document.activeElement) ? document.activeElement : null;
    const caret = active ? [active.selectionStart, active.selectionEnd] : null;
    this.list.replaceChildren(...rows);
    if (active && this.layout.element.isConnected && !active.disabled) {
      active.focus({ preventScroll: true });
      if (caret) {
        active.setSelectionRange(caret[0] ?? null, caret[1] ?? null);
      }
    }

    this.element.dataset["count"] = String(this.items.length);
    if (this.locked) {
      this.lock(this.list);
    }
  }

  /** A category's header: its name after the glyph that folds it (a click, or Enter and Space on it). */
  private categoryRow(title: string, render: () => void): HTMLElement {
    const header = document.createElement("div");
    header.className = "properties-category";
    header.dataset["category"] = title;
    const folded = this.folded.has(title);
    header.setAttribute("aria-expanded", String(!folded));
    header.tabIndex = 0;
    const twisty = document.createElement("span");
    twisty.className = "twisty";
    twisty.dataset["open"] = String(!folded);
    twisty.innerHTML = toolIconMarkup("chevron");
    const name = document.createElement("span");
    name.textContent = title;
    header.append(twisty, name);
    const toggle = () => {
      if (this.folded.has(title)) {
        this.folded.delete(title);
      } else {
        this.folded.add(title);
      }

      // The rows are made again: the header that had the focus (it was folded with the keyboard) is this one's
      // successor, and takes the focus back.
      const focused = document.activeElement === header;
      render();
      if (focused) {
        for (const next of this.list.querySelectorAll<HTMLElement>(".properties-category")) {
          if (next.dataset["category"] === title) {
            next.focus();
          }
        }
      }
    };
    header.addEventListener("click", toggle);
    header.addEventListener("keydown", (e) => {
      if (e.key === "Enter" || e.key === " ") {
        e.preventDefault();
        e.stopPropagation();
        toggle();
      }
    });
    return header;
  }

  /** Marks the row of the selected property (the grid draws its name as the IDE's selection). */
  private select(name: string): void {
    this.selected = name;
    for (const row of this.list.querySelectorAll<HTMLElement>(".property")) {
      row.classList.toggle("selected", row.dataset["name"] === name);
    }
  }

  private rows(item: PropertyItem, depth: number): HTMLElement[] {
    const row = document.createElement("div");
    row.className = "property";
    row.dataset["name"] = item.name;
    row.setAttribute("role", "row");
    if (!item.isDefault && !item.isMixed) {
      row.classList.add("changed");
    }

    if (item.name === this.selected) {
      row.classList.add("selected");
    }

    const name = document.createElement("span");
    name.className = "property-name";
    // The indent is the host's (styles.css): a level per depth, and the glyph's place whether the row has one or not.
    name.style.setProperty("--depth", String(depth));
    if (item.children) {
      const open = this.expanded.has(item.name);
      const toggle = document.createElement("button");
      toggle.type = "button";
      toggle.className = "property-expand twisty";
      toggle.dataset["open"] = String(open);
      toggle.innerHTML = toolIconMarkup("chevron");
      toggle.setAttribute("aria-label", open ? "Collapse" : "Expand");
      toggle.setAttribute("aria-expanded", String(open));
      toggle.addEventListener("click", () => {
        if (this.expanded.has(item.name)) {
          this.expanded.delete(item.name);
        } else {
          this.expanded.add(item.name);
        }

        this.render();
      });
      name.append(toggle);
    }

    const label = document.createElement("span");
    label.className = "property-label";
    label.textContent = item.displayName;
    name.append(label, this.flags(item));
    // A double click on the name, as in a property grid: the next of the standard values (True/False, an
    // enum's); else the dialog of a property that has one opens (Font, a collection); else an expandable row opens
    // or closes.
    name.addEventListener("dblclick", (e) => {
      if (e.target instanceof Element && e.target.closest(".property-expand")) {
        return;
      }

      this.doubleClicked(item, row);
    });
    row.addEventListener("focusin", () => {
      this.select(item.name);
      this.describe(item);
    });
    row.addEventListener("click", () => {
      this.select(item.name);
      this.describe(item);
    });
    // A click on the name puts the keyboard on the row, as on a property grid's label: Up, Down, + and - then act on it.
    name.addEventListener("click", (e) => {
      if (e.target instanceof Element && e.target.closest("button")) {
        return;
      }

      row.tabIndex = -1;
      row.focus();
    });
    // F4 and Alt+Down anywhere in the row (its value's field, list or check boxes) open the property's editor, as in
    // a property grid. A text field handles them itself (it commits what was typed first).
    row.addEventListener("keydown", (e) => {
      // Up and Down move between rows (a list's own value changes with Alt+Down and its list, as is usual); + and -
      // open and close an expandable row.
      const text = e.target instanceof HTMLInputElement && e.target.type !== "checkbox";
      if (!e.altKey && !e.ctrlKey && (e.key === "ArrowUp" || e.key === "ArrowDown") && !text) {
        if (this.moveFrom(row, e.key === "ArrowDown" ? 1 : -1)) {
          e.preventDefault();
          e.stopPropagation();
        }

        return;
      }

      if (item.children && !text && (e.key === "+" || e.key === "-" || (e.target === row && (e.key === "ArrowRight" || e.key === "ArrowLeft")))) {
        e.preventDefault();
        e.stopPropagation();
        this.toggle(item, e.key === "+" || e.key === "ArrowRight");
        return;
      }

      if ((e.key === "F4" || (e.altKey && e.key === "ArrowDown")) && item.editor !== "none") {
        const button = row.querySelector<HTMLButtonElement>("button.property-editor");
        if (button && !button.disabled) {
          e.preventDefault();
          e.stopPropagation();
          button.click();
        }
      }
    });
    row.addEventListener("contextmenu", (e) => {
      // The grid's menu: Reset, and Description (the pane under the grid).
      e.preventDefault();
      this.select(item.name);
      this.describe(item);
      this.showMenu(item, e.clientX, e.clientY);
    });
    const value = this.valueOf(item);
    value.addEventListener("dblclick", (e) => {
      if (e.target instanceof HTMLInputElement && e.target.type !== "checkbox" && item.editor !== "modal") {
        return;
      }

      if (e.target instanceof Element && e.target.closest("button")) {
        return;
      }

      e.preventDefault();
      this.doubleClicked(item, row);
    });
    row.append(name, value);

    const children = item.children && this.expanded.has(item.name) ? item.children.flatMap((c) => this.rows(c, depth + 1)) : [];
    return [row, ...children];
  }

  /**
   * A double click on a row's name or value, as a property grid (OnGridEntryLabelDoubleClick, OnGridEntryValueDoubleClick):
   * the next of the standard values; else the dialog of a property that has one; else an expandable row opens or closes.
   */
  private doubleClicked(item: PropertyItem, row: HTMLElement): void {
    const next = nextStandardValue(item);
    if (next !== null) {
      void this.set(item, typeof item.value === "boolean" ? next === "True" : next);
    } else if (item.editor === "modal" && !this.locked) {
      row.querySelector<HTMLButtonElement>("button.property-editor")?.click();
    } else if (item.children) {
      this.toggle(item, !this.expanded.has(item.name));
    }
  }

  /** Opens or closes an expandable row, keeping the keyboard on it. */
  private toggle(item: PropertyItem, open: boolean): void {
    if (open === this.expanded.has(item.name)) {
      return;
    }

    if (open) {
      this.expanded.add(item.name);
    } else {
      this.expanded.delete(item.name);
    }

    this.render();
    // The keyboard stays on the row (not its value's field), so + and - go on acting on it.
    const row = this.list.querySelector<HTMLElement>(`.property[data-name="${CSS.escape(item.name)}"]`);
    if (row) {
      row.tabIndex = -1;
      row.focus();
    }
  }

  /** The keyboard on a row: its value's field or list, else the row itself (as a property grid selects a row). */
  private focusRow(row: HTMLElement | null): void {
    if (!row) {
      return;
    }

    const field = row.querySelector<HTMLElement>(".property-value input:not([type=checkbox]), .property-value select, .property-value input, .property-value button");
    if (field && !(field as HTMLInputElement).disabled) {
      field.focus();
    } else {
      row.tabIndex = -1;
      row.focus();
    }

    this.select(row.dataset["name"] ?? "");
    row.scrollIntoView({ block: "nearest" });
  }

  /** Up and Down: the previous or next row, as in a property grid (also from a value's field or its closed list). */
  private moveFrom(row: HTMLElement, delta: number): boolean {
    const rows = [...this.list.querySelectorAll<HTMLElement>(".property")];
    const next = rows[rows.indexOf(row) + delta];
    if (!next) {
      return false;
    }

    this.focusRow(next);
    return true;
  }

  /** Whether a property can go back to its default value (Reset). */
  private canReset(item: PropertyItem): boolean {
    return !this.locked && !item.isDefault && !item.isReadOnly && !item.name.includes(".") && item.name !== "Name";
  }

  private reset(item: PropertyItem): void {
    void this.change(item.name, () => this.client.request("property/reset", { documentId: this.documentId, componentIds: [...this.components], name: item.name }));
  }

  /**
   * The small icons after a property's name: localizable (its value goes to the form's .resx), data bound (the tooltip
   * names the source and member), and changed (a double click resets it to its default value).
   */
  private flags(item: PropertyItem): HTMLElement {
    const flags = document.createElement("span");
    flags.className = "property-flags";
    const flag = (icon: string, kind: string, title: string) => {
      const span = document.createElement("span");
      span.className = "property-flag";
      span.dataset["flag"] = kind;
      span.title = title;
      span.innerHTML = toolIconMarkup(icon);
      flags.append(span);
      return span;
    };
    if (item.isLocalizable) {
      flag("localizable", "localizable", "Localizable: in a Localizable form the value is kept in the form's .resx");
    }

    if (item.boundTo) {
      flag("bound", "bound", `Data bound to ${item.boundTo}`);
    }

    if (this.canReset(item)) {
      const reset = flag("reset", "reset", "Changed from its default value: double-click to reset it");
      reset.addEventListener("dblclick", (e) => {
        e.stopPropagation();
        this.reset(item);
      });
    }

    return flags;
  }

  /** The context menu of a property: Reset (when it is not at its default), Description (the pane, checked when shown). */
  private showMenu(item: PropertyItem, x: number, y: number): void {
    document.querySelector(".property-menu")?.remove();
    const menu = document.createElement("div");
    menu.className = "property-menu";
    menu.setAttribute("role", "menu");
    const close = () => {
      menu.remove();
      document.removeEventListener("pointerdown", outside, true);
      document.removeEventListener("keydown", escape, true);
    };
    const outside = (e: Event) => {
      if (!menu.contains(e.target as Node)) {
        close();
      }
    };
    const escape = (e: KeyboardEvent) => {
      if (e.key === "Escape") {
        e.stopPropagation();
        close();
      }
    };
    const entry = (text: string, action: string, enabled: boolean, run: () => void, checked?: boolean) => {
      const button = document.createElement("button");
      button.type = "button";
      button.setAttribute("role", checked === undefined ? "menuitem" : "menuitemcheckbox");
      if (checked !== undefined) {
        button.setAttribute("aria-checked", String(checked));
      }

      button.dataset["action"] = action;
      button.textContent = text;
      button.disabled = !enabled;
      button.addEventListener("click", () => {
        close();
        run();
      });
      menu.append(button);
    };
    entry("Reset", "reset", this.canReset(item), () => this.reset(item));
    menu.append(Object.assign(document.createElement("hr"), { className: "separator" }));
    // the usual menu: Reset, then Commands (the verbs pane) and Description, each checked while shown.
    entry("Commands", "commands", true, () => this.toggleCommands(), this.showsCommands);
    entry("Description", "description", true, () => this.toggleDescription(), !this.description.hidden);
    menu.style.left = `${x}px`;
    menu.style.top = `${y}px`;
    document.body.append(menu);
    // Kept in the window.
    const box = menu.getBoundingClientRect();
    menu.style.left = `${Math.max(0, Math.min(x, window.innerWidth - box.width - 2))}px`;
    menu.style.top = `${Math.max(0, Math.min(y, window.innerHeight - box.height - 2))}px`;
    document.addEventListener("pointerdown", outside, true);
    document.addEventListener("keydown", escape, true);
  }

  /** Shows or hides the verbs pane (the context menu's Commands), remembered by the browser. */
  toggleCommands(): void {
    this.showsCommands = !this.showsCommands;
    writeFlag(commandsKey, this.showsCommands);
    this.verbs.hidden = !this.showsCommands || this.verbs.childElementCount === 0;
  }

  /** Shows or hides the description pane (the toolbar's button and the context menu's Description). */
  toggleDescription(): void {
    this.description.hidden = !this.description.hidden;
    this.descriptionSplitter.hidden = this.description.hidden;
    this.element.querySelector('button[data-toggle="description"]')?.setAttribute("aria-pressed", String(!this.description.hidden));
    writeFlag(descriptionKey, !this.description.hidden);
  }

  private describe(item: PropertyItem): void {
    const title = document.createElement("strong");
    title.textContent = item.displayName;
    const text = document.createElement("div");
    text.textContent = item.description ?? "";
    this.description.replaceChildren(title, text);
  }

  /** Sets a property of the selection by its name (the Layout block). */
  private setByName(name: string, text: string): void {
    const item = this.items.find((i) => i.name === name);
    if (item) {
      this.set(item, text);
    }
  }

  private set(item: PropertyItem, value: unknown): void {
    if (this.locked && !isLanguageRow(item)) {
      return;
    }

    void this.change(item.name, () => this.client.request("property/set", { documentId: this.documentId, componentIds: [...this.components], name: item.name, value }));
  }

  private async change(name: string, request: () => Promise<unknown>): Promise<void> {
    try {
      await request();
      delete this.element.dataset["error"];
      this.onError?.(null);
      this.onChanged?.(name);
    } catch (error) {
      // The server refused the value (a converter's error): shown, and the grid shows the value it has.
      const message = error instanceof Error ? error.message : String(error);
      this.element.dataset["error"] = message;
      this.onError?.(message);
      this.render();
    }
  }

  private valueOf(item: PropertyItem): HTMLElement {
    const cell = document.createElement("span");
    cell.className = "property-value";
    if (item.isReadOnly) {
      // A collection the property cannot replace (Items) still has its editor, which changes it in place.
      const text = document.createElement("span");
      text.textContent = valueLabel(item.valueText);
      cell.append(text);
      cell.classList.add("read-only");
      this.appendEditorButton(cell, item);
      return cell;
    }

    // Flags with an editor (Anchor, Border Sides, Shortcut Keys) are the usual: the value as text ("Top, Left") and the
    // drop-down button that opens the editor. Flags without one: a check box per flag.
    if (item.isFlags && item.standardValues && (item.editor === "none" || !this.editors)) {
      const all = item.standardValues;
      for (const flag of all) {
        const label = document.createElement("label");
        const box = document.createElement("input");
        box.type = "checkbox";
        box.checked = !item.isMixed && flagsOf(item.valueText).includes(flag);
        box.dataset["flag"] = flag;
        box.addEventListener("change", () => this.set(item, toggleFlag(item.isMixed ? "" : item.valueText, flag, all)));
        label.append(box, flag);
        cell.append(label);
      }

      return cell;
    }

    // The value as its type editor paints it (a color's swatch, an image's thumbnail).
    if (item.paintValue) {
      const paint = document.createElement("img");
      paint.className = "property-paint";
      paint.src = item.paintValue;
      paint.alt = "";
      cell.append(paint);
    }

    // A property with an editor (Color, Dock...) gets the editor, also when its type lists standard values.
    if (item.standardValues && item.standardValues.length > 0 && (item.editor === "none" || !this.editors)) {
      const select = document.createElement("select");
      select.setAttribute("aria-label", item.displayName);
      if (item.isMixed) {
        select.append(new Option("", "", true, true));
      }

      // The root's Language row lists cultures by their display names (language.ts); the value stays the name.
      const named = isLanguageRow(item);
      if (named) {
        select.dataset["view"] = "language";
      }

      for (const value of item.standardValues) {
        const option = new Option(named ? languageName(value) : value, value, false, !item.isMixed && value === item.valueText);
        if (named && option.text !== value) {
          option.title = value;
        }

        select.append(option);
      }

      select.addEventListener("change", () => {
        // (ApplicationSettings)'s "(New...)": the Application Settings dialog, where (New...) makes the setting.
        if (item.name.startsWith("(ApplicationSettings).") && select.value === "(New...)") {
          select.value = item.valueText;
          const box = cell.getBoundingClientRect();
          if (this.editors && this.components.length === 1) {
            void this.editors.open(this.components[0]!, "(ApplicationSettings).(PropertyBinding)", { x: box.left, y: box.bottom + 1 }, "modal");
          }

          return;
        }

        this.set(item, typeof item.value === "boolean" ? select.value === "True" : select.value);
      });
      cell.append(select);
      return cell;
    }

    const input = document.createElement("input");
    input.value = item.valueText;
    input.setAttribute("aria-label", item.displayName);
    // Enter, the change event and Ctrl+S may all commit: each value is sent once.
    let sent = item.isMixed ? null : item.valueText;
    const commit = () => {
      if (input.value !== sent) {
        sent = input.value;
        this.set(item, input.value);
      }
    };
    input.addEventListener("keydown", (e) => {
      // Ctrl+S saves with the value typed so far (the set and the save reach the server in that order).
      if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === "s") {
        commit();
        return;
      }

      // Other keys typed here are the panel's, not the surface's shortcuts.
      e.stopPropagation();
      // F4 and Alt+Down open the property's editor (its drop-down or its dialog), as in a property grid.
      if ((e.key === "F4" || (e.altKey && e.key === "ArrowDown")) && item.editor !== "none") {
        const button = cell.querySelector<HTMLButtonElement>("button.property-editor");
        if (button && !button.disabled) {
          e.preventDefault();
          commit();
          button.click();
        }

        return;
      }

      if (!e.altKey && !e.ctrlKey && (e.key === "ArrowUp" || e.key === "ArrowDown")) {
        const row = cell.closest<HTMLElement>(".property");
        commit();
        if (row && this.moveFrom(row, e.key === "ArrowDown" ? 1 : -1)) {
          e.preventDefault();
        }

        return;
      }

      if (e.key === "Enter") {
        commit();
      } else if (e.key === "Escape") {
        input.value = item.valueText;
      }
    });
    input.addEventListener("change", commit);
    cell.append(input);

    this.appendEditorButton(cell, item);
    return cell;
  }

  /**
   * The color picker of a Color property whose editor is winforms-nt's ColorEditor (the WPF and MAUI designers show the
   * same one): under the value cell, over the grid, which goes on redrawing under it. A pick is set as the text Color's
   * converter reads ("Tomato", "Control", "255, 128, 0") and written to the code as Color.Tomato,
   * SystemColors.Control or Color.FromArgb. It closes on Escape (putting back the value it opened with), on a press
   * outside it, on its own button again, and when the selection changes.
   */
  private toggleColorPicker(item: PropertyItem, cell: HTMLElement, components: readonly string[]): void {
    const open = this.colorPicker;
    this.closeColorPicker();
    if (open?.dataset["property"] === item.name) {
      return;
    }

    const standard = item.standardValues;
    const web = webColors(standard);
    const system = systemColors(standard);
    const known = [...web, ...system.map((c) => ({ name: c.name, color: c.color! }))];
    const original = item.isMixed ? "" : item.valueText;
    const set = (text: string) => {
      if (!this.locked) {
        void this.change(item.name, () => this.client.request("property/set", { documentId: this.documentId, componentIds: [...components], name: item.name, value: text }));
      }
    };
    const picker = createColorPicker({
      value: original,
      color: parseColor(original, known),
      webColors: web,
      webText: (name) => name,
      customText: colorText,
      system: { label: "System", note: "Follows the Windows theme at run time.", list: () => system },
      pick: set,
      // A property at its default is reset, not set to the value it showed; a sub-property (FlatAppearance.BorderColor)
      // is set back.
      revert: item.isDefault && !item.name.includes(".") && !item.isMixed
        ? () => void this.change(item.name, () => this.client.request("property/reset", { documentId: this.documentId, componentIds: [...components], name: item.name }))
        : undefined,
      close: () => this.closeColorPicker(),
      storageKey: "winformsNT.designer.colors",
    });
    picker.classList.add("cp-popup");
    picker.dataset["property"] = item.name;
    document.body.append(picker);
    const box = cell.getBoundingClientRect();
    const at = fitPopup({ x: Math.max(0, box.left), y: box.bottom + 1 }, { width: picker.offsetWidth, height: picker.offsetHeight }, { width: window.innerWidth, height: window.innerHeight });
    picker.style.left = `${at.x}px`;
    picker.style.top = `${at.y}px`;
    this.colorPicker = picker;
    // A press outside the picker closes it (keeping what was picked), as a press elsewhere closes a drop-down; the
    // press on its own button toggles it there.
    const outside = (e: PointerEvent) => {
      // The grid redraws its rows as picks are written: the row is found again by its property.
      const target = e.target instanceof Element ? e.target : null;
      if (target && (picker.contains(target) || target.closest<HTMLElement>(".property")?.dataset["name"] === item.name)) {
        return;
      }

      this.closeColorPicker();
    };
    document.addEventListener("pointerdown", outside, true);
    this.colorPickerCleanup = () => document.removeEventListener("pointerdown", outside, true);
  }

  private closeColorPicker(): void {
    this.colorPickerCleanup?.();
    this.colorPickerCleanup = null;
    this.colorPicker?.remove();
    this.colorPicker = null;
  }

  /** The button (a chevron, or "…" for a dialog) of a property with an editor (one component selected): it opens the editor below the button. */
  private appendEditorButton(cell: HTMLElement, item: PropertyItem): void {
    // Several components: the server lists an editor only where its value goes to all of them.
    // Margin, Padding and the other Padding properties have no editor of their own: the page's drop-down (layoutpopups.ts).
    const padding = item.webEditor === "padding" && !item.isReadOnly;
    if ((item.editor !== "none" || padding) && this.editors && this.components.length >= 1) {
      const editors = this.editors;
      const components = [...this.components];
      const component = components[0]!;
      const more = document.createElement("button");
      more.type = "button";
      more.className = "property-editor";
      // A drop-down editor (Anchor, Dock, the data source and member trees) gets a chevron, a dialog "…", as Visual Studio shows them.
      more.innerHTML = toolIconMarkup(item.editor === "dropDown" || padding ? "dropdown" : "ellipsis");

      more.dataset["kind"] = padding ? "dropDown" : item.editor;
      more.title = `Edit ${item.displayName}`;
      // winforms-nt's stock Font editor: the font editor the NT designers share (fontproperty.ts), a drop-down.
      const webFont = item.webEditor === "font" && !item.isMixed;
      if (webFont) {
        more.innerHTML = toolIconMarkup("dropdown");
        more.dataset["kind"] = "dropDown";
        more.dataset["webEditor"] = "font";
        more.setAttribute("aria-haspopup", "dialog");
      }

      // winforms-nt's own Anchor, Dock and ContentAlignment editors: the page's layout drop-downs (layoutpopups.ts).
      // A Padding's drop-down takes several values too (it sets all four sides at once).
      const layoutKind = item.isMixed && !padding ? null : layoutPopupKind(item.webEditor);
      if (layoutKind) {
        more.setAttribute("aria-haspopup", "dialog");
        more.dataset["webEditor"] = layoutKind;
      }

      more.addEventListener("click", () => {
        // winforms-nt's own ColorEditor: the designers' shared color picker, drawn by the page.
        if (item.webEditor === "color") {
          this.toggleColorPicker(item, cell, components);
          return;
        }

        if (layoutKind) {
          if (isLayoutPopupOpen(item.name)) {
            closeLayoutPopup();
            return;
          }

          const box = cell.getBoundingClientRect();
          const reset = (): void => void this.change(item.name, () => this.client.request("property/reset", { documentId: this.documentId, componentIds: [...components], name: item.name }));
          openLayoutPopup(layoutKind, item.name, item.isMixed ? "" : item.valueText, { x: Math.max(0, box.left), y: box.bottom + 1 }, box.width, (text) => this.set(item, text), padding ? reset : undefined);
          return;
        }

        // Under the value cell, from its left edge and at least as wide, as a property grid opens a drop-down.
        const box = cell.getBoundingClientRect();
        if (webFont) {
          if (isFontEditorOpen(item.name)) {
            closeFontEditor();
            return;
          }

          const sample = this.items.find((i) => i.name === "Text")?.valueText;
          const write = (part: string, value: string | boolean): void => this.set({ ...item, name: `${item.name}.${part}` }, value);
          const reset = (): void => void this.change(item.name, () => this.client.request("property/reset", { documentId: this.documentId, componentIds: [...components], name: item.name }));
          if (openFontEditor(item, { x: Math.max(0, box.left), y: box.bottom + 1 }, write, reset, sample)) {
            return;
          }
        }

        void editors.open(component, item.name, { x: Math.max(0, box.left), y: box.bottom + 1 }, item.editor, item.editor === "dropDown" ? box.width : undefined, components);
      });
      cell.append(more);
    }
  }
}

/** Where the browser remembers whether the description pane is shown. */
const descriptionKey = "winformsNT.designer.propertyDescription";
const commandsKey = "winformsNT.designer.propertyCommands";
const descriptionHeightKey = "winformsNT.designer.propertyDescriptionHeight";

/** Where the browser remembers Show all (the rows the Layout block edits listed too). */
const showAllKey = "winformsNT.designer.propertyShowAll";

/** The page's layout drop-down for a property the server marks (PropertyItem.webEditor), or null. */
function layoutPopupKind(webEditor: string | undefined): LayoutPopupKind | null {
  return webEditor === "anchor" || webEditor === "dock" || webEditor === "alignment" || webEditor === "padding" ? webEditor : null;
}

/** Where the browser remembers the width of the names column (percent). */
const nameWidthKey = "winformsNT.designer.propertyNameWidth";

/** The standard value after the current one (wrapping), or null when the property has none to cycle. */
export function nextStandardValue(item: Pick<PropertyItem, "standardValues" | "valueText" | "isReadOnly" | "isFlags" | "isMixed">): string | null {
  const values = item.standardValues;
  if (item.isReadOnly || item.isFlags || !values || values.length < 2) {
    return null;
  }

  const at = item.isMixed ? -1 : values.indexOf(item.valueText);
  return values[(at + 1) % values.length]!;
}

function readFlag(key: string): boolean | null {
  try {
    const value = localStorage.getItem(key);
    return value === null ? null : value === "true";
  } catch {
    return null;
  }
}

function writeFlag(key: string, value: boolean): void {
  try {
    localStorage.setItem(key, String(value));
  } catch {
    // Not remembered (storage blocked): the choice still applies now.
  }
}

/** A button of the grid's toolbar: an icon, its name as tooltip and accessible label. */
function iconButton(icon: string, label: string): HTMLButtonElement {
  const button = document.createElement("button");
  button.type = "button";
  button.className = "icon-button";
  button.title = label;
  button.setAttribute("aria-label", label);
  button.innerHTML = toolIconMarkup(icon);
  return button;
}
