// The toolbar's drop-downs: a <select> keeps its value, its change event and its keyboard focus, but its list
// is the page's own popup. A native list is drawn where the IDE's browser puts it and can open below the visible area
// (Visual Studio's WebView2 cuts it at the bottom of the designer); this list opens below the box when it fits there,
// else above it, and stays inside the page, scrolling when it is taller than the room.

let open: { select: HTMLSelectElement; anchor: HTMLElement; list: HTMLElement; close: () => void } | null = null;

/** Gives a <select> the page's own list; a searchable one has a filter box (the property grid's components). */
export function enhanceSelect(select: HTMLSelectElement, options: { searchable?: boolean } = {}): void {
  if (select.dataset["popup"] === "page") {
    return;
  }

  select.dataset["popup"] = "page";
  select.addEventListener("mousedown", (event) => {
    if (event.button !== 0 || select.disabled) {
      return;
    }

    // The native list does not open; ours toggles.
    event.preventDefault();
    select.focus();
    if (open?.select === select) {
      open.close();
    } else {
      showList(select, options.searchable === true);
    }
  });
  select.addEventListener("keydown", (event) => {
    if (select.disabled || open?.select === select) {
      return;
    }

    if (event.key === "Enter" || event.key === " " || event.key === "F4" || (event.altKey && (event.key === "ArrowDown" || event.key === "ArrowUp"))) {
      event.preventDefault();
      showList(select, options.searchable === true);
    } else if (options.searchable && event.key.length === 1 && !event.ctrlKey && !event.altKey && !event.metaKey) {
      // Typing on a searchable list opens it with the text in its filter.
      event.preventDefault();
      showList(select, true, event.key);
    }
  });
}

/** Where a list of <c>height</c> goes for a box: below it when it fits (or has the more room), else above it. */
export function placeList(box: { top: number; bottom: number; left: number; width: number }, height: number, width: number, viewport: { width: number; height: number }): { top: number; left: number; maxHeight: number } {
  const margin = 4;
  const below = viewport.height - box.bottom - margin;
  const above = box.top - margin;
  const left = Math.max(margin, Math.min(box.left, viewport.width - width - margin));
  if (height <= below || below >= above) {
    return { top: box.bottom, left, maxHeight: Math.max(0, below) };
  }

  const shown = Math.min(height, above);
  return { top: box.top - shown, left, maxHeight: Math.max(0, above) };
}

/**
 * Opens the page's list for a select that need not be in the page: the list is placed at `anchor` (the select itself
 * when none is given), which gets the focus back, and the select hears the choice (its value, input and change).
 * A second call for the same select while its list is open closes it.
 */
export function openSelectList(select: HTMLSelectElement, options: { searchable?: boolean; anchor?: HTMLElement } = {}): void {
  if (open && (open.select === select || (options.anchor && open.anchor === options.anchor))) {
    open.close();
    return;
  }

  showList(select, options.searchable === true, "", options.anchor ?? select);
}

function showList(select: HTMLSelectElement, searchable = false, typed = "", anchor: HTMLElement = select): void {
  open?.close();
  const list = document.createElement("div");
  list.className = "select-popup";
  list.setAttribute("role", "listbox");
  list.setAttribute("aria-label", select.getAttribute("aria-label") ?? "");
  const search = searchable ? document.createElement("input") : null;
  if (search) {
    search.type = "search";
    search.className = "select-search";
    search.setAttribute("aria-label", "Search");
    search.value = typed;
    list.append(search);
  }

  const items: HTMLElement[] = [];
  for (const option of Array.from(select.options)) {
    if (option.hidden) {
      continue;
    }

    const item = document.createElement("div");
    item.className = "select-item";
    item.setAttribute("role", "option");
    item.textContent = option.text;
    item.dataset["value"] = option.value;
    item.setAttribute("aria-selected", String(option.value === select.value));
    if (option.disabled) {
      item.setAttribute("aria-disabled", "true");
    }

    items.push(item);
    list.append(item);
  }

  document.body.append(list);
  const box = anchor.getBoundingClientRect();
  list.style.minWidth = `${box.width}px`;
  const place = placeList(box, list.scrollHeight, list.offsetWidth, { width: window.innerWidth, height: window.innerHeight });
  list.style.left = `${place.left}px`;
  list.style.top = `${place.top}px`;
  list.style.maxHeight = `${place.maxHeight}px`;
  list.dataset["placement"] = place.top < box.top ? "above" : "below";

  // The items shown: all, or those whose text contains the filter's (any case).
  let shown = items;
  let active = Math.max(0, items.findIndex((i) => i.dataset["value"] === select.value));
  const highlight = (index: number): void => {
    shown[active]?.classList.remove("active");
    active = Math.max(0, Math.min(shown.length - 1, index));
    shown[active]?.classList.add("active");
    shown[active]?.scrollIntoView({ block: "nearest" });
  };
  const applyFilter = (): void => {
    const text = (search?.value ?? "").trim().toLowerCase();
    shown = items.filter((i) => text.length === 0 || (i.textContent ?? "").toLowerCase().includes(text));
    for (const item of items) {
      item.hidden = !shown.includes(item);
      item.classList.remove("active");
    }

    active = 0;
    highlight(text.length === 0 ? Math.max(0, shown.findIndex((i) => i.dataset["value"] === select.value)) : 0);
  };
  if (search) {
    search.addEventListener("input", applyFilter);
    applyFilter();
  } else {
    highlight(active);
  }

  const choose = (item: HTMLElement | undefined): void => {
    if (item && item.getAttribute("aria-disabled") !== "true") {
      const value = item.dataset["value"]!;
      if (select.value !== value) {
        select.value = value;
        select.dispatchEvent(new Event("input", { bubbles: true }));
        select.dispatchEvent(new Event("change", { bubbles: true }));
      }
    }

    close();
    anchor.focus();
  };

  const onKey = (event: KeyboardEvent): void => {
    if (event.key === "ArrowDown") highlight(active + 1);
    else if (event.key === "ArrowUp") highlight(active - 1);
    else if (event.key === "Home" && !search) highlight(0);
    else if (event.key === "End" && !search) highlight(shown.length - 1);
    else if (event.key === "Enter" || (event.key === " " && !search)) choose(shown[active]);
    else if (event.key === "Escape" || event.key === "Tab") close();
    else return;
    event.preventDefault();
    event.stopPropagation();
  };
  const onPointerDown = (event: PointerEvent): void => {
    if (!list.contains(event.target as Node) && event.target !== select && !anchor.contains(event.target as Node)) {
      close();
    }
  };
  const onWindow = (): void => close();
  list.addEventListener("click", (event) => choose((event.target as HTMLElement).closest<HTMLElement>(".select-item") ?? undefined));
  list.addEventListener("pointermove", (event) => {
    const item = (event.target as HTMLElement).closest<HTMLElement>(".select-item");
    if (item) highlight(items.indexOf(item));
  });
  document.addEventListener("keydown", onKey, true);
  document.addEventListener("pointerdown", onPointerDown, true);
  window.addEventListener("resize", onWindow);
  window.addEventListener("blur", onWindow);

  function close(): void {
    document.removeEventListener("keydown", onKey, true);
    document.removeEventListener("pointerdown", onPointerDown, true);
    window.removeEventListener("resize", onWindow);
    window.removeEventListener("blur", onWindow);
    list.remove();
    anchor.removeAttribute("aria-expanded");
    if (open?.list === list) {
      open = null;
    }
  }

  anchor.setAttribute("aria-expanded", "true");
  open = { select, anchor, list, close };
  if (search) {
    search.focus();
    search.setSelectionRange(search.value.length, search.value.length);
  }
}
