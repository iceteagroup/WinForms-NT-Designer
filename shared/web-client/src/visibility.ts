// Whether the page is shown to anybody, told to the server. A page is hidden when its window is minimised,
// its workstation locked or its screen off (the Page Visibility API; an IDE's webview follows its window). The server
// streams no frames to a hidden page: a browser throttles or suspends one, and a frame nobody sees is work for
// nothing. The protocol has no message of its own for it: a viewport/set of no size says "hidden", and the next one
// with a size says "shown" and brings a full frame. Requests, answers and notifications flow as before.

/** What the page's visibility is read from (the document; a fake in tests). */
export interface VisibilitySource {
  readonly visibilityState: string;
  addEventListener(type: "visibilitychange", listener: () => void): void;
}

export class PageVisibility {
  private started = false;
  private told = false;
  private readonly listeners: (() => void)[] = [];

  /** <c>hide</c>: tells the server that the page is hidden (a viewport/set of no size for the page's document). */
  constructor(
    private readonly source: VisibilitySource,
    private readonly hide: () => void,
  ) {
    source.addEventListener("visibilitychange", () => this.update());
  }

  /**
   * Whether the server was told that the page is hidden: nothing sets a viewport meanwhile (a viewport with a size
   * says that the page is shown). What would have set one does it when the page is shown (<see cref="onShown"/>).
   */
  get hidden(): boolean {
    return this.told;
  }

  /**
   * Called when the page is shown again, in the order added: each sends the viewport of what it shows (the first
   * one tells the server that the page is shown; every stream then begins with a full frame).
   */
  onShown(listener: () => void): void {
    this.listeners.push(listener);
  }

  /**
   * From here on the server is told. Not before the page has asked for what it shows first: a page that begins
   * hidden (a designer restarted while the workstation is locked) is told hidden only then.
   */
  start(): void {
    this.started = true;
    this.update();
  }

  private update(): void {
    const hidden = this.source.visibilityState === "hidden";
    if (!this.started || hidden === this.told) {
      return;
    }

    this.told = hidden;
    if (hidden) {
      this.hide();
      return;
    }

    for (const listener of this.listeners) {
      listener();
    }
  }
}

/** The viewport/set that says "hidden" for a document: no size; the rest is what the server checks. */
export function hiddenViewport(documentId: number, dpr: number, zoom = 1): { documentId: number; zoom: number; dpr: number; scrollX: number; scrollY: number; width: number; height: number } {
  return { documentId, zoom, dpr, scrollX: 0, scrollY: 0, width: 0, height: 0 };
}
