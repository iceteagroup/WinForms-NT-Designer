// The page's own tooltips: the browsers of the IDEs (Visual Studio's WebView2, Rider's JCEF) do not show the
// native tooltips of title attributes. Any element with a title shows it after a short hover, in a box drawn by the
// page; the title moves to data-tooltip while it shows, so the browser does not show it a second time.

let box: HTMLElement | null = null;
let timer: ReturnType<typeof setTimeout> | undefined;
let owner: HTMLElement | null = null;
/** Whether the tooltip shown is a region's (regionTooltip): its element has no title to give back. */
let ofRegion = false;
/** Where the pointer last was over the region: its tooltip shows there. */
let regionAt = { x: 0, y: 0 };

const delayMs = 500;

function hide(): void {
  clearTimeout(timer);
  if (owner && owner.dataset["tooltip"] !== undefined) {
    if (!ofRegion && !owner.hasAttribute("title")) {
      owner.setAttribute("title", owner.dataset["tooltip"]!);
    }

    delete owner.dataset["tooltip"];
  }

  owner = null;
  ofRegion = false;
  box?.remove();
  box = null;
}

function show(element: HTMLElement, x: number, y: number): void {
  const text = element.dataset["tooltip"];
  if (!text) {
    return;
  }

  box = document.createElement("div");
  box.className = "tooltip";
  box.setAttribute("role", "tooltip");
  box.textContent = text;
  document.body.append(box);
  // Under the pointer, inside the page (above it when there is no room below).
  const width = box.offsetWidth;
  const height = box.offsetHeight;
  const left = Math.max(4, Math.min(x + 4, window.innerWidth - width - 4));
  const top = y + 20 + height <= window.innerHeight - 4 ? y + 20 : Math.max(4, y - height - 8);
  box.style.left = `${left}px`;
  box.style.top = `${top}px`;
}

/**
 * A tooltip for a region of an element that has no title of its own (something drawn on a canvas): shown after the
 * same hover as a title's, near (x, y) of the window. Called as the pointer moves: the same text keeps the tooltip
 * (or its wait, which then ends where the pointer is by then), another replaces it, null hides it.
 */
export function regionTooltip(element: HTMLElement, text: string | null, x: number, y: number): void {
  regionAt = { x, y };
  if (owner === element && ofRegion && element.dataset["tooltip"] === text) {
    return;
  }

  if (owner === element || text !== null) {
    hide();
  }

  if (text === null || text.length === 0) {
    return;
  }

  owner = element;
  ofRegion = true;
  element.dataset["tooltip"] = text;
  timer = setTimeout(() => owner === element && show(element, regionAt.x, regionAt.y), delayMs);
}

/** Shows the titles of the page as its own tooltips. */
export function installTooltips(): void {
  document.addEventListener(
    "pointerover",
    (event) => {
      const element = event.target instanceof Element ? event.target.closest<HTMLElement>("[title], [data-tooltip]") : null;
      if (element === owner) {
        return;
      }

      hide();
      if (!element || (!element.title && !element.dataset["tooltip"])) {
        return;
      }

      owner = element;
      if (element.title) {
        element.dataset["tooltip"] = element.title;
        element.removeAttribute("title");
      }

      const { clientX, clientY } = event;
      timer = setTimeout(() => owner === element && show(element, clientX, clientY), delayMs);
    },
    true,
  );
  document.addEventListener("pointerdown", hide, true);
  document.addEventListener("keydown", hide, true);
  window.addEventListener("blur", hide);
  document.addEventListener("pointerleave", hide);
}
