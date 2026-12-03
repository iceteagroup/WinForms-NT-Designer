// The page's context menus: items with their shortcut, checks, separators and submenus, inside the page.
import { keyLabel } from "./i18n";

export interface MenuItem {
  label: string;
  shortcut?: string;
  enabled?: boolean;
  checked?: boolean;
  run?: () => void;
  /** A submenu instead of an action (it may hold separators too). */
  items?: readonly MenuEntry[];
}

export type MenuEntry = MenuItem | "separator";

/** What a key does in an open menu; null: nothing of the menu's (Enter on a plain item is the button's own click). */
export type MenuKeyAction = "close" | "next" | "previous" | "open" | "back";

/**
 * The menu's keyboard: Escape closes; the up and down arrows move among the items; Enter and the right arrow open the
 * focused item's submenu; the left arrow closes a submenu (<c>level</c> above 0) and goes back to the item that opened it.
 */
export function menuKeyAction(key: string, hasSubmenu: boolean, level: number): MenuKeyAction | null {
  switch (key) {
    case "Escape":
      return "close";
    case "ArrowDown":
      return "next";
    case "ArrowUp":
      return "previous";
    case "ArrowRight":
    case "Enter":
      return hasSubmenu ? "open" : null;
    case "ArrowLeft":
      return level > 0 ? "back" : null;
    default:
      return null;
  }
}

/** The index of the item the focus moves to from <c>from</c> (-1: none focused) by <c>step</c>, among the enabled ones, around the ends; -1 when none is enabled. */
export function nextMenuItem(enabled: readonly boolean[], from: number, step: 1 | -1): number {
  for (let i = 1; i <= enabled.length; i++) {
    const index = (((from < 0 && step < 0 ? 0 : from) + step * i) % enabled.length + enabled.length) % enabled.length;
    if (enabled[index]) {
      return index;
    }
  }

  return -1;
}

let current: { close: () => void } | null = null;

/** Closes the open context menu, if any. */
export function closeContextMenu(): void {
  current?.close();
}

/**
 * Shows a menu at (x, y) of the window, inside the page. The focus starts on the first item that can be chosen, or on
 * the one after <c>focusAfter</c> entries (a menu opened by the keyboard whose first entries are another's).
 */
export function showContextMenu(entries: readonly MenuEntry[], x: number, y: number, focusAfter = 0): HTMLElement {
  closeContextMenu();
  const menus: HTMLElement[] = [];
  /** The submenu each item with one opens (it replaces the open ones from its level on), and the item that opened each open submenu. */
  const submenus = new WeakMap<HTMLElement, () => HTMLElement>();
  const openers: HTMLElement[] = [];
  const itemsOf = (menu: HTMLElement): HTMLButtonElement[] => [...menu.querySelectorAll<HTMLButtonElement>(":scope > .menu-item")];
  const onKey = (event: KeyboardEvent): void => {
    const focused = document.activeElement instanceof HTMLElement ? document.activeElement : null;
    const level = focused ? menus.findIndex((m) => m === focused.parentElement) : -1;
    const action = menuKeyAction(event.key, focused !== null && level >= 0 && submenus.has(focused), Math.max(0, level));
    if (action === null) {
      return;
    }

    event.preventDefault();
    event.stopPropagation();
    if (action === "close") {
      close();
      return;
    }

    // Without a focused item the arrows start in the last menu opened.
    const menu = menus[level < 0 ? menus.length - 1 : level]!;
    const items = itemsOf(menu);
    switch (action) {
      case "next":
      case "previous": {
        const to = nextMenuItem(items.map((i) => !i.disabled), focused && level >= 0 ? items.indexOf(focused as HTMLButtonElement) : -1, action === "next" ? 1 : -1);
        items[to]?.focus();
        break;
      }
      case "open":
        itemsOf(submenus.get(focused!)!()).find((i) => !i.disabled)?.focus();
        break;
      case "back":
        menus.splice(level).forEach((m) => m.remove());
        openers[level]?.focus();
        break;
    }
  };
  const onPointerDown = (event: PointerEvent): void => {
    if (!menus.some((m) => m.contains(event.target as Node))) {
      close();
    }
  };
  function close(): void {
    menus.forEach((m) => m.remove());
    document.removeEventListener("keydown", onKey, true);
    document.removeEventListener("pointerdown", onPointerDown, true);
    window.removeEventListener("blur", close);
    window.removeEventListener("resize", close);
    current = null;
  }

  const build = (items: readonly MenuEntry[], left: number, top: number, level: number): HTMLElement => {
    const menu = document.createElement("div");
    menu.className = "context-menu";
    menu.setAttribute("role", "menu");
    for (const entry of items) {
      if (entry === "separator") {
        const line = document.createElement("div");
        line.className = "menu-separator";
        line.setAttribute("role", "separator");
        menu.append(line);
        continue;
      }

      const item = document.createElement("button");
      item.type = "button";
      item.className = "menu-item";
      item.setAttribute("role", entry.checked === undefined ? "menuitem" : "menuitemcheckbox");
      if (entry.checked !== undefined) {
        item.setAttribute("aria-checked", String(entry.checked));
      }

      item.disabled = entry.enabled === false;
      const check = document.createElement("span");
      check.className = "menu-check";
      check.textContent = entry.checked ? "✓" : "";
      const label = document.createElement("span");
      label.className = "menu-label";
      label.textContent = entry.label;
      const shortcut = document.createElement("span");
      shortcut.className = "menu-shortcut";
      shortcut.textContent = entry.items ? "›" : keyLabel(entry.shortcut ?? "");
      item.append(check, label, shortcut);
      if (entry.items) {
        const sub = entry.items;
        item.setAttribute("aria-haspopup", "menu");
        const open = (): HTMLElement => {
          menus.splice(level + 1).forEach((m) => m.remove());
          const box = item.getBoundingClientRect();
          openers[level + 1] = item;
          return build(sub, box.right, box.top, level + 1);
        };
        submenus.set(item, open);
        item.addEventListener("pointerenter", open);
      } else {
        item.addEventListener("pointerenter", () => menus.splice(level + 1).forEach((m) => m.remove()));
        item.addEventListener("click", () => {
          close();
          entry.run?.();
        });
      }

      menu.append(item);
    }

    document.body.append(menu);
    menus.push(menu);
    // Inside the page: shifted left or up when it would cross the right or the bottom edge.
    const width = menu.offsetWidth;
    const height = menu.offsetHeight;
    menu.style.left = `${Math.max(2, left + width > window.innerWidth - 2 ? (level === 0 ? window.innerWidth - width - 2 : left - width - (menus[level - 1]?.offsetWidth ?? 0)) : left)}px`;
    menu.style.top = `${Math.max(2, Math.min(top, window.innerHeight - height - 2))}px`;
    return menu;
  };

  const menu = build(entries, x, y, 0);
  document.addEventListener("keydown", onKey, true);
  document.addEventListener("pointerdown", onPointerDown, true);
  window.addEventListener("blur", close);
  window.addEventListener("resize", close);
  current = { close };
  // The entries before the one to focus are items or separators: the items among them come first in the menu.
  const own = entries.slice(0, focusAfter).filter((e) => e !== "separator").length;
  const items = itemsOf(menu);
  (items.slice(own).find((i) => !i.disabled) ?? items.find((i) => !i.disabled))?.focus();
  return menu;
}
