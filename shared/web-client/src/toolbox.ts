// The toolbox panel (Phase 5.3): the server's toolbox/list as buttons by category, each with its icon. Choosing
// an item arms the editor's placing tool; a click or a dragged rectangle on the surface adds it (component/add). The
// filter box at the top shows the items whose name contains its text, and hides the categories left empty. A category's
// header folds it (remembered by the browser); a filter shows its matches in a folded category too.

import type { ToolboxCategory, ToolboxItem } from "../../protocol-ts/src/protocol.generated";
import { iconElement, toolIconMarkup } from "./icons";

/** The toolbox's view, remembered by the browser: icons only. */
export interface ToolboxView {
  iconsOnly: boolean;
}

const viewKey = "winformsNT.designer.toolboxView";

/** The view a stored text holds. A "fullNames" stored by an earlier version (D-393 took that view away) is dropped. */
export function storedView(text: string | null): ToolboxView {
  try {
    const stored = JSON.parse(text ?? "{}") as Partial<ToolboxView> | null;
    return { iconsOnly: stored?.iconsOnly === true };
  } catch {
    return { iconsOnly: false };
  }
}

function readView(): ToolboxView {
  try {
    const text = localStorage.getItem(viewKey);
    const view = storedView(text);
    // What an earlier version stored is written again without its full names.
    if (text !== null && text !== JSON.stringify(view)) {
      localStorage.setItem(viewKey, JSON.stringify(view));
    }

    return view;
  } catch {
    return { iconsOnly: false };
  }
}

const foldedKey = "winformsNT.designer.toolboxFolded";

function readFolded(): Set<string> {
  try {
    const stored = JSON.parse(localStorage.getItem(foldedKey) ?? "[]") as unknown;
    return new Set(Array.isArray(stored) ? stored.filter((name): name is string => typeof name === "string") : []);
  } catch {
    return new Set();
  }
}

function writeFolded(folded: ReadonlySet<string>): void {
  try {
    localStorage.setItem(foldedKey, JSON.stringify([...folded]));
  } catch {
    // Not remembered: the categories still fold now.
  }
}

function writeView(view: ToolboxView): void {
  try {
    localStorage.setItem(viewKey, JSON.stringify(view));
  } catch {
    // Not remembered (storage blocked): the view still applies now.
  }
}

/**
 * An item's tooltip, as Visual Studio's toolbox shows one: its name, the version and assembly it is from, its
 * provenance (".NET Component" where the server names none) and, after an empty line, its description.
 */
export function itemTooltip(item: ToolboxItem): string {
  // The server's "Name Version": the version is what follows the last space.
  const assembly = item.assembly?.trim() ?? "";
  const space = assembly.lastIndexOf(" ");
  const from = assembly === "" ? undefined : space > 0 ? `Version ${assembly.slice(space + 1)} from ${assembly.slice(0, space)}` : `From ${assembly}`;
  const head = [item.displayName, from, item.origin || ".NET Component"].filter((line): line is string => typeof line === "string" && line.length > 0);
  return item.description ? `${head.join("\n")}\n\n${item.description}` : head.join("\n");
}

/** The ids of the items not available where the selection is (ToolboxItem.disabled). */
export function unavailableItems(categories: readonly ToolboxCategory[]): ReadonlySet<string> {
  return new Set(categories.flatMap((c) => c.items.filter((i) => i.disabled === true).map((i) => i.id)));
}

/** Whether an item's name matches the filter text (case-insensitive; an empty filter matches all). */
export function matchesFilter(name: string, filter: string): boolean {
  const text = filter.trim().toLowerCase();
  return text.length === 0 || name.toLowerCase().includes(text);
}

/** The drag data type of a toolbox item (its id). */
export const toolboxDragType = "application/x-winforms-nt-toolbox-item";

/** The event a toolbox item dragged with the pointer raises on the element it is released over (detail: item, point). */
export const toolboxPointerDrop = "winforms-nt-toolbox-drop";

/**
 * The event a toolbox item dragged with the pointer raises on the window each time it moves (detail: item, point, the
 * element under the pointer): the surface shows where the item would go.
 */
export const toolboxPointerMove = "winforms-nt-toolbox-move";

/** The event raised on the window when a drag of a toolbox item ends, dropped or not, by the pointer or the browser. */
export const toolboxDragEnd = "winforms-nt-toolbox-drag-end";

let nativeDragged: string | null = null;
let pointerDragged: string | null = null;

/** The toolbox item this page is dragging now, or null (a drop's data cannot be read while it is dragged over). */
export function draggedToolboxItem(): string | null {
  return nativeDragged ?? pointerDragged;
}

/**
 * Where a toolbox in an IDE's tool window gives its drags to the host (Rider): each move, the release
 * ("drop") and a cancel. The host finds where the pointer is and carries the drag to the designer under it, as
 * {@link hostToolDrag} events of that page.
 */
export type HostDrag = (itemId: string, phase: "move" | "drop" | "cancel") => void;

/**
 * A toolbox drag the host carries into this page, at a point of this page (CSS pixels, from its top-left
 * corner): raised as a drag with the pointer would raise it here. <c>leave</c>: it left this page, or ended out of it.
 */
export function hostToolDrag(self: Window, drag: { itemId: string; phase: "move" | "drop" | "leave"; x?: number; y?: number }): void {
  const doc = self.document;
  if (drag.phase === "leave" || drag.x === undefined || drag.y === undefined) {
    self.dispatchEvent(new CustomEvent(toolboxDragEnd));
    return;
  }

  const { itemId, x: clientX, y: clientY } = drag;
  if (drag.phase === "move") {
    self.dispatchEvent(new CustomEvent(toolboxPointerMove, { detail: { itemId, clientX, clientY, over: doc.elementFromPoint(clientX, clientY) } }));
    return;
  }

  self.dispatchEvent(new CustomEvent(toolboxDragEnd));
  doc.elementFromPoint(clientX, clientY)?.dispatchEvent(new CustomEvent(toolboxPointerDrop, { detail: { itemId, clientX, clientY } }));
}

/** How far (CSS pixels) the pointer moves before a press on a toolbox item becomes a drag. */
const dragThreshold = 5;

/**
 * Follows a press on a toolbox item: once it moves {@link dragThreshold} pixels it is a drag, and its release raises
 * {@link toolboxPointerDrop} on the element under the pointer. A native drag ends it: the browser's drag and drop
 * takes over. Chromium cancels the pointer then; WebKitGTK does not, and the next click anywhere would be the release.
 */
function followPointerDrag(down: PointerEvent, itemId: string, toHost: HostDrag | null, onStart: () => void): void {
  if (down.button !== 0) {
    return;
  }

  // A drag the host carries to another window: the pointer stays this page's while it is out of the window, so its
  // moves and its release come here wherever they are.
  if (toHost && down.currentTarget instanceof Element) {
    try {
      down.currentTarget.setPointerCapture(down.pointerId);
    } catch {
      // A pointer that is gone already: its release follows.
    }
  }

  let dragging = false;
  const move = (e: PointerEvent) => {
    if (!dragging && Math.hypot(e.clientX - down.clientX, e.clientY - down.clientY) >= dragThreshold) {
      dragging = true;
      pointerDragged = itemId;
      document.body.dataset["toolboxDrag"] = itemId;
      onStart();
    }

    if (dragging) {
      window.dispatchEvent(new CustomEvent(toolboxPointerMove, { detail: { itemId, clientX: e.clientX, clientY: e.clientY, over: document.elementFromPoint(e.clientX, e.clientY) } }));
      toHost?.(itemId, "move");
    }
  };
  const end = (e: PointerEvent | DragEvent) => {
    if (e.type === "dragstart" && e.defaultPrevented) {
      return;
    }

    window.removeEventListener("pointermove", move, true);
    window.removeEventListener("pointerup", end, true);
    window.removeEventListener("pointercancel", end, true);
    window.removeEventListener("dragstart", end);
    delete document.body.dataset["toolboxDrag"];
    if (dragging) {
      pointerDragged = null;
      // The browser's own drag took over (it cancels the pointer): that drag goes on, and ends with dragend.
      if (nativeDragged === null) {
        window.dispatchEvent(new CustomEvent(toolboxDragEnd));
      }

      toHost?.(itemId, e.type === "pointerup" ? "drop" : "cancel");
      // The click that follows the release (on the captured item) is not a click on the item: it would toggle it.
      const swallow = (click: MouseEvent) => {
        click.stopPropagation();
        click.preventDefault();
      };
      window.addEventListener("click", swallow, { capture: true, once: true });
      setTimeout(() => window.removeEventListener("click", swallow, { capture: true }), 0);
    }

    if (dragging && e.type === "pointerup") {
      e.stopPropagation();
      document.elementFromPoint(e.clientX, e.clientY)?.dispatchEvent(new CustomEvent(toolboxPointerDrop, { detail: { itemId, clientX: e.clientX, clientY: e.clientY } }));
    }
  };
  window.addEventListener("pointermove", move, true);
  window.addEventListener("pointerup", end, true);
  window.addEventListener("pointercancel", end, true);
  window.addEventListener("dragstart", end); // after the item's own listener, which names the native drag
}

const toolboxTextPrefix = "winforms-nt-toolbox:";

/** A toolbox item as drag text, for drops from another view (custom types may not cross frames). */
export function toolboxDragText(itemId: string): string {
  return toolboxTextPrefix + itemId;
}

/** The toolbox item a drop carries, or null for anything else. */
export function droppedToolboxItem(data: { getData(type: string): string } | null): string | null {
  if (!data) {
    return null;
  }

  const item = data.getData(toolboxDragType);
  if (item) {
    return item;
  }

  const text = data.getData("text/plain");
  return text.startsWith(toolboxTextPrefix) && text.length > toolboxTextPrefix.length ? text.slice(toolboxTextPrefix.length) : null;
}

/**
 * An item's icon: the control's own image when the server sent one (its [ToolboxBitmap] or embedded Type.Icon.png,
 * D-500), else the designer's icon for the type.
 */
export function itemIcon(item: ToolboxItem, isControl: boolean): Element {
  if (!item.icon?.startsWith("data:image/")) {
    return iconElement(item.id, isControl);
  }

  const image = document.createElement("img");
  image.className = "icon icon-image";
  image.src = item.icon;
  image.alt = "";
  image.width = 16;
  image.height = 16;
  image.draggable = false;
  image.dataset["icon"] = "own";
  // A broken image: the designer's icon instead.
  image.addEventListener("error", () => image.replaceWith(iconElement(item.id, isControl)), { once: true });
  return image;
}

export class ToolboxPanel {
  private selected: string | null = null;
  private view: ToolboxView = readView();
  private filterText = "";
  private readonly folded = readFolded();

  /** Refresh: the host rebuilds the project and lists the toolbox again (set by the page). */
  onRefresh: (() => Promise<void>) | null = null;

  /** A tool window's toolbox: a drag arms the item in the designer too. */
  armOnDrag = false;

  /**
   * A tool window's toolbox whose host carries drags into the designer's window (Rider): the items are
   * dragged with the pointer only (no HTML drag, which the IDE does not pass between its browsers), and each step of
   * the drag goes to the host. Set before {@link show}.
   */
  hostDrag: HostDrag | null = null;

  /**
   * Where a toolbox in VS Code's tool window says where on the screen its browser drag was let go: VS Code passes no
   * webview's drag to another, so the host passes the point to its designers (null elsewhere).
   */
  screenDrop: ((itemId: string, screenX: number, screenY: number) => void) | null = null;

  private held = false;
  private reason: string | null = null;
  /** The items not available where the selection is (ToolboxItem.disabled: their [ToolboxItemFilter]s): greyed. */
  private unavailable: ReadonlySet<string> = new Set();

  /** Whether the items cannot be used: the document is read-only, or the toolbox is disabled for a reason. */
  private get locked(): boolean {
    return this.held || this.reason !== null;
  }

  /**
   * The host holds the document read-only (readonly.ts): the items are disabled (no click, double click or drag
   * places one) and the choice is cleared; the filter, the view toggles and Refresh stay.
   */
  get readOnly(): boolean {
    return this.held;
  }

  set readOnly(value: boolean) {
    if (value === this.held) {
      return;
    }

    this.held = value;
    this.lock();
  }

  /**
   * Why nothing can be added now, or null when it can (language.ts: a language other than the default is shown).
   * The items are disabled as in a read-only document, and the reason is shown: a note under the toolbox's bar, and
   * each item's tooltip.
   */
  get disabledReason(): string | null {
    return this.reason;
  }

  set disabledReason(value: string | null) {
    if (value === this.reason) {
      return;
    }

    this.reason = value;
    this.lock();
  }

  private lock(): void {
    const locked = this.locked;
    for (const button of this.element.querySelectorAll<HTMLButtonElement>("button[data-item]")) {
      const unavailable = this.unavailable.has(button.dataset["item"] ?? "");
      button.disabled = locked || unavailable;
      button.draggable = !button.disabled && this.hostDrag === null;
      if (button.disabled) {
        button.setAttribute("aria-disabled", "true");
      } else {
        button.removeAttribute("aria-disabled");
      }

      if (unavailable) {
        button.dataset["unavailable"] = "";
      } else {
        delete button.dataset["unavailable"];
      }

      // The item's own tooltip is kept for when the reason goes.
      button.dataset["tip"] ??= button.title;
      button.title = this.reason ?? (unavailable ? `${button.dataset["tip"]}\n\nNot available here.` : button.dataset["tip"]);
    }

    let note = this.element.querySelector<HTMLElement>(".toolbox-note");
    if (this.reason === null) {
      note?.remove();
      delete this.element.dataset["disabled"];
    } else {
      if (!note) {
        note = document.createElement("p");
        note.className = "toolbox-note";
        note.setAttribute("role", "note");
        const bar = this.element.querySelector(".toolbox-bar");
        if (bar) {
          bar.after(note);
        } else {
          this.element.prepend(note);
        }
      }

      note.textContent = this.reason;
      this.element.dataset["disabled"] = "";
    }

    if (this.selected !== null && (locked || this.unavailable.has(this.selected))) {
      this.choose(null);
    }
  }

  /**
   * The items not available where the selection now is (toolbox/list for it: the items' disabled flags), greyed as in
   * Visual Studio: not chosen, added or dragged. The other items are available again.
   */
  setAvailability(categories: readonly ToolboxCategory[]): void {
    this.unavailable = unavailableItems(categories);
    this.lock();
  }

  constructor(
    private readonly element: HTMLElement,
    /** Called with the chosen item, or null when the choice is cleared. */
    private readonly onChoose: (itemId: string | null) => void,
    /** Called with an item double-clicked: it is added to the form at once. */
    private readonly onAdd: ((itemId: string) => void) | null = null,
  ) {}

  show(categories: readonly ToolboxCategory[]): void {
    this.unavailable = unavailableItems(categories);
    const filter = document.createElement("input");
    filter.type = "search";
    filter.className = "toolbox-filter";
    filter.placeholder = "Search toolbox";
    filter.setAttribute("aria-label", "Search toolbox");
    filter.value = this.filterText;
    filter.addEventListener("input", () => this.filter(filter.value));
    filter.addEventListener("keydown", (e) => {
      // Keys typed here are the filter's, not the surface's shortcuts; Escape clears it.
      e.stopPropagation();
      if (e.key === "Escape") {
        filter.value = "";
        this.filter("");
      }
    });
    // The toolbox's toolbar: icons only, refresh (rebuild the project and reload its references).
    const bar = document.createElement("div");
    bar.className = "toolbox-bar";
    const toggle = (key: keyof ToolboxView, icon: string, label: string) => {
      const button = document.createElement("button");
      button.type = "button";
      button.className = "icon-button";
      button.dataset["toggle"] = key;
      button.title = label;
      button.setAttribute("aria-label", label);
      button.setAttribute("aria-pressed", String(this.view[key]));
      button.innerHTML = toolIconMarkup(icon);
      button.addEventListener("click", () => {
        this.view = { ...this.view, [key]: !this.view[key] };
        writeView(this.view);
        this.show(categories);
      });
      return button;
    };
    const refresh = document.createElement("button");
    refresh.type = "button";
    refresh.className = "icon-button";
    refresh.dataset["action"] = "refresh";
    refresh.title = "Refresh (rebuild the project and reload its references)";
    refresh.setAttribute("aria-label", "Refresh");
    refresh.innerHTML = toolIconMarkup("refresh");
    refresh.addEventListener("click", () => {
      if (this.onRefresh && !refresh.disabled) {
        refresh.disabled = true;
        this.element.dataset["refreshing"] = "true";
        void this.onRefresh().finally(() => {
          refresh.disabled = false;
          delete this.element.dataset["refreshing"];
        });
      }
    });
    // One toolbar: the filter, then the view toggles and Refresh.
    bar.append(filter, toggle("iconsOnly", "iconsonly", "Show icons only"), refresh);
    this.element.dataset["view"] = this.view.iconsOnly ? "icons" : "list";
    this.element.replaceChildren(bar);
    for (const category of categories) {
      const group = document.createElement("section");
      group.dataset["category"] = category.name;
      const heading = document.createElement("h2");
      const twisty = document.createElement("span");
      twisty.className = "twisty";
      twisty.innerHTML = toolIconMarkup("chevron");
      const title = document.createElement("span");
      title.textContent = category.name;
      heading.append(twisty, title);
      // The header folds its category (Visual Studio's toolbox tabs): a click, or Enter and Space on it.
      heading.tabIndex = 0;
      heading.setAttribute("role", "button");
      const fold = (folded: boolean) => {
        heading.setAttribute("aria-expanded", String(!folded));
        if (folded) {
          group.dataset["folded"] = "";
        } else {
          delete group.dataset["folded"];
        }
      };
      fold(this.folded.has(category.name));
      const toggleFold = () => {
        // While a filter shows the matches of every category, folded or not, a header folds nothing: the change
        // would show only when the filter is cleared.
        if (this.filterText.trim().length > 0) {
          return;
        }

        const folded = !this.folded.has(category.name);
        if (folded) {
          this.folded.add(category.name);
        } else {
          this.folded.delete(category.name);
        }

        writeFolded(this.folded);
        fold(folded);
      };
      heading.addEventListener("click", toggleFold);
      heading.addEventListener("keydown", (e) => {
        if (e.key === "Enter" || e.key === " ") {
          e.preventDefault();
          e.stopPropagation();
          toggleFold();
        }
      });
      group.append(heading);
      for (const item of category.items) {
        const button = document.createElement("button");
        button.type = "button";
        const label = document.createElement("span");
        const name = item.displayName;
        label.textContent = name;
        button.append(itemIcon(item, category.name !== "Components" && category.name !== "Dialogs"), label);
        button.dataset["item"] = item.id;
        button.dataset["name"] = name;
        button.title = itemTooltip(item);
        button.setAttribute("aria-label", item.displayName);
        if (item.id === this.selected) {
          button.setAttribute("aria-pressed", "true");
        }
        button.addEventListener("click", () => this.choose(this.selected === item.id ? null : item.id));
        // A double click adds the item to the form (Visual Studio's): the tool its first click armed is cleared.
        button.addEventListener("dblclick", () => {
          this.choose(null);
          this.onAdd?.(item.id);
        });
        // Dragged onto the design surface, the item is placed where it is dropped (Visual Studio's gesture), also from
        // a toolbox in another view (a tool window): the item travels as text too.
        button.draggable = this.hostDrag === null;
        // Where the browser runs no HTML drag and drop (an IDE's off-screen browser), the drag is followed with pointer
        // events instead: released over the design surface, the item is placed there (toolboxPointerDrop). Where the
        // host carries the drag to the designer (hostDrag), it is the only drag.
        button.addEventListener("pointerdown", (e) => {
          if (!button.disabled) {
            // The item is armed in the designer too: a click on the form places it if the drop does not.
            followPointerDrag(e, item.id, this.hostDrag, () => {
              if (this.hostDrag && this.armOnDrag) {
                this.choose(item.id);
              }
            });
          }
        });
        // The tooltip goes away while the item is dragged: the browser keeps a title's tooltip over the surface.
        const hideTip = () => {
          button.removeAttribute("title");
          const restore = () => (button.title = itemTooltip(item));
          window.addEventListener("pointerup", restore, { once: true });
          window.addEventListener("dragend", restore, { once: true, capture: true });
        };
        button.addEventListener("pointerdown", hideTip);
        button.addEventListener("dragstart", (e) => {
          // In an IDE's tool window, the item is also armed in the designer: where the IDE does not pass the drop
          // from one window to the other, a click on the form places it.
          if (this.armOnDrag) {
            this.choose(item.id);
          }

          // The browser's drag: the item is known until it ends. A drop into another view may end it without a
          // dragend here, so a drop anywhere and the next drag also forget it.
          nativeDragged = item.id;
          window.addEventListener("drop", () => (nativeDragged = null), { capture: true, once: true });
          e.dataTransfer?.setData(toolboxDragType, item.id);
          e.dataTransfer?.setData("text/plain", toolboxDragText(item.id));
          if (e.dataTransfer) {
            e.dataTransfer.effectAllowed = "copy";
          }
        });
        button.addEventListener("dragend", (e) => {
          nativeDragged = null;
          window.dispatchEvent(new CustomEvent(toolboxDragEnd));
          this.screenDrop?.(item.id, e.screenX, e.screenY);
        });
        group.append(button);
      }

      this.element.append(group);
    }

    this.element.hidden = false;
    this.filter(this.filterText);
    this.lock();
  }

  /** Shows the items whose name contains <c>text</c>; a category without any is hidden. */
  filter(text: string): void {
    this.filterText = text;
    let shown = 0;
    for (const group of this.element.querySelectorAll<HTMLElement>("section[data-category]")) {
      let any = false;
      for (const button of group.querySelectorAll<HTMLButtonElement>("button[data-item]")) {
        const match = matchesFilter(button.dataset["name"] ?? "", text);
        button.hidden = !match;
        any ||= match;
        shown += match ? 1 : 0;
      }

      group.hidden = !any;
    }

    this.element.dataset["shown"] = String(shown);
    // A filter shows its matches whether their category is folded or not.
    if (text.trim().length > 0) {
      this.element.dataset["filtered"] = "";
    } else {
      delete this.element.dataset["filtered"];
    }
  }

  /** The item chosen, or null. */
  get chosen(): string | null {
    return this.selected;
  }

  choose(itemId: string | null): void {
    // Nothing is armed in a read-only document (a drag from a tool window, the host's own message), nor an item not
    // available where the selection is.
    if ((this.locked || this.unavailable.has(itemId ?? "")) && itemId !== null) {
      return;
    }

    this.selected = itemId;
    for (const button of this.element.querySelectorAll<HTMLButtonElement>("button[data-item]")) {
      button.setAttribute("aria-pressed", String(button.dataset["item"] === itemId));
    }

    this.onChoose(itemId);
  }
}
