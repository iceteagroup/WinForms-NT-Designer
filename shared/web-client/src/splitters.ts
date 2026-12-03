// The splitters between the side panels and the design area: the toolbox, the document outline and the properties can
// be made wider or narrower by dragging their inner edge (or with the arrow keys on it); a double click restores the
// panel's default width. The widths are remembered in the browser (a convenience: without storage they still apply).

/** Where the browser remembers the panels' widths. */
const storageKey = "winformsNT.designer.panelWidths";

/** The narrowest a panel gets. */
export const minPanelWidth = 120;

/** The share of the window a panel may take at most. */
const maxShare = 0.6;

/** The panels with a splitter, and the side of the panel their edge is on (toward the design area). */
const panels = [
  ["toolbox", "right", "Toolbox"],
  ["outline", "right", "Document Outline"],
  ["properties", "left", "Properties"],
] as const;

/**
 * A panel's width after its edge moved <c>dx</c> CSS pixels: an edge on the panel's right side widens it to the right,
 * one on its left side to the left; kept between {@link minPanelWidth} and <c>max</c>.
 */
export function draggedWidth(start: number, dx: number, edge: "left" | "right", max: number): number {
  const width = edge === "right" ? start + dx : start - dx;
  return Math.round(Math.min(Math.max(minPanelWidth, width), Math.max(minPanelWidth, max)));
}

function readWidths(): Record<string, number> {
  try {
    const parsed = JSON.parse(localStorage.getItem(storageKey) ?? "{}") as unknown;
    return typeof parsed === "object" && parsed !== null ? (parsed as Record<string, number>) : {};
  } catch {
    return {};
  }
}

function writeWidths(widths: Record<string, number>): void {
  try {
    localStorage.setItem(storageKey, JSON.stringify(widths));
  } catch {
    // Not remembered (storage blocked): the width still applies now.
  }
}

/** Adds a splitter beside each side panel (once); it shows while its panel does. */
export function installSplitters(doc: Document): void {
  const widths = readWidths();
  const view = doc.defaultView ?? window;
  for (const [id, edge, label] of panels) {
    const panel = doc.getElementById(id);
    if (!panel || doc.querySelector(`.splitter[data-panel="${id}"]`)) {
      continue;
    }

    const handle = doc.createElement("div");
    handle.className = "splitter";
    handle.dataset["panel"] = id;
    handle.setAttribute("role", "separator");
    handle.setAttribute("aria-orientation", "vertical");
    handle.setAttribute("aria-label", `Resize ${label}`);
    handle.title = `Drag to resize ${label} (double-click: default width)`;
    handle.tabIndex = 0;
    if (edge === "right") {
      panel.after(handle);
    } else {
      panel.before(handle);
    }

    const sync = () => (handle.hidden = panel.hidden);
    new MutationObserver(sync).observe(panel, { attributes: true, attributeFilter: ["hidden"] });
    sync();
    const stored = widths[id];
    if (typeof stored === "number" && stored >= minPanelWidth) {
      panel.style.width = `${stored}px`;
    }

    const apply = (width: number) => {
      panel.style.width = `${width}px`;
      handle.setAttribute("aria-valuenow", String(width));
    };
    const save = () => {
      widths[id] = Math.round(panel.getBoundingClientRect().width);
      writeWidths(widths);
    };
    handle.addEventListener("pointerdown", (e) => {
      if (e.button !== 0) {
        return;
      }

      e.preventDefault();
      const start = panel.getBoundingClientRect().width;
      const x0 = e.clientX;
      handle.setPointerCapture(e.pointerId);
      handle.toggleAttribute("data-dragging", true);
      const move = (m: PointerEvent) => apply(draggedWidth(start, m.clientX - x0, edge, view.innerWidth * maxShare));
      const end = () => {
        handle.removeEventListener("pointermove", move);
        handle.removeEventListener("pointerup", end);
        handle.removeEventListener("pointercancel", end);
        handle.toggleAttribute("data-dragging", false);
        save();
      };
      handle.addEventListener("pointermove", move);
      handle.addEventListener("pointerup", end);
      handle.addEventListener("pointercancel", end);
    });
    handle.addEventListener("dblclick", () => {
      panel.style.width = "";
      delete widths[id];
      writeWidths(widths);
    });
    handle.addEventListener("keydown", (e) => {
      if (e.key !== "ArrowLeft" && e.key !== "ArrowRight") {
        return;
      }

      e.preventDefault();
      const dx = (e.key === "ArrowRight" ? 1 : -1) * (e.shiftKey ? 50 : 10);
      apply(draggedWidth(panel.getBoundingClientRect().width, dx, edge, view.innerWidth * maxShare));
      save();
    });
  }
}
