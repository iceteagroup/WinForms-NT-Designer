// Popup surfaces (protocol version 19, "surface/popups"): windows shown over a streamed surface, streamed as surfaces
// of their own and drawn at the place the server names, each on a canvas that follows a view's zoom and scroll. Two
// users. The design's: what a designed component shows while designing (an open menu), on canvases above the frame
// and the glyph layer and below the overlay, which keeps the pointer, so a press on such a popup is a press on the
// design (the server looks into its popups first). An open editor's (propertyeditor.ts): what a control of a
// streamed dialog opens (a combo box's list), on canvases over the editor's, which take the pointer themselves; a
// tooltip of such a dialog's control (protocol version 22) is one more, which takes nothing.
// This module knows that a popup is a rectangle of pixels at a place, not what it shows or who takes its input.

import { decodeFrame, type Frame } from "../../protocol-ts/src/frames";
import { FrameFlags, type SurfacePopup } from "../../protocol-ts/src/protocol.generated";
import type { Box, View } from "./glyphs";
import { FramePainter, type MakeImageData, type Paintable } from "./surface";

/**
 * Where a popup's canvas goes in the overlay's CSS pixels: its bounds at the view's zoom and scroll, with the corner
 * on a whole device pixel (a canvas between device pixels is resampled, and its frames are pixel exact).
 */
export function popupBox(popup: SurfacePopup, view: View, dpr: number, origin: { x: number; y: number } = { x: 0, y: 0 }): Box {
  // Device pixels are the window's: the place is snapped where it lands there (origin: where the overlay is in it).
  const snap = (v: number, from: number) => Math.round((from + v) * dpr) / dpr - from;
  return {
    x: snap(popup.bounds.x * view.zoom - view.scrollX, origin.x),
    y: snap(popup.bounds.y * view.zoom - view.scrollY, origin.y),
    width: popup.bounds.width * view.zoom,
    height: popup.bounds.height * view.zoom,
  };
}

/** The design's extent (design units, from the surface's origin) with the popups: a menu may reach beyond the form. */
export function extentWithPopups(width: number, height: number, popups: readonly SurfacePopup[]): { width: number; height: number } {
  return {
    width: Math.max(width, ...popups.map((p) => p.bounds.x + p.bounds.width)),
    height: Math.max(height, ...popups.map((p) => p.bounds.y + p.bounds.height)),
  };
}

/** The class of a popup's canvas: a tooltip's says so (it takes no pointer: styles.css). */
export function popupClass(popup: SurfacePopup): string {
  return popup.tooltip ? "popup-surface tip" : "popup-surface";
}

/** The popups that take input and are closed by a press elsewhere or by Escape: all but the tooltips. */
export function inputPopups(popups: readonly SurfacePopup[]): SurfacePopup[] {
  return popups.filter((p) => !p.tooltip);
}

/** What the popups use of a canvas element (a fake in tests). */
export interface PopupCanvas {
  width: number;
  height: number;
  className: string;
  readonly style: { left: string; top: string; width: string; height: string };
  readonly dataset: Record<string, string | undefined>;
  getContext(kind: "2d"): Paintable | null;
  remove(): void;
}

/** A popup's frames carry their own transparency (a menu's rounded corners): nothing is filled under them. */
const transparent = "rgba(0, 0, 0, 0)";

interface Shown {
  popup: SurfacePopup;
  canvas: PopupCanvas;
  painter: FramePainter | null;
  /** The scale (device pixels a design unit) of the pixels on the canvas, or 0 before the first frame. */
  scale: number;
}

/**
 * The popup surfaces of one document (a designed form, or an editor surface). <c>create</c> makes a canvas and puts it
 * into the page where its user shows them.
 */
export class PopupSurfaces {
  private readonly shown = new Map<number, Shown>();
  private view: View = { zoom: 1, scrollX: 0, scrollY: 0 };

  constructor(
    private readonly create: () => PopupCanvas,
    private readonly dpr: number,
    private readonly makeImageData?: MakeImageData,
    /**
     * Where the overlay's corner is in the window (x, y: places are snapped to the window's device pixels) and from
     * the corner the canvases are placed against (dx, dy: the page may shift the overlay onto whole device pixels).
     */
    private readonly origin: () => { x: number; y: number; dx: number; dy: number } = () => ({ x: 0, y: 0, dx: 0, dy: 0 }),
  ) {}

  /** The popups shown, in the order the server sent them (a nested one after the one it hangs from). */
  get popups(): SurfacePopup[] {
    return [...this.shown.values()].map((s) => s.popup);
  }

  /** Whether frames of this surface id are a popup's. */
  has(surfaceId: number): boolean {
    return this.shown.has(surfaceId);
  }

  /** Replaces the popups: canvases of surfaces that are gone are removed, new ones are made, all are placed. */
  set(popups: readonly SurfacePopup[]): void {
    const ids = new Set(popups.map((p) => p.surfaceId));
    for (const [id, s] of this.shown) {
      if (!ids.has(id)) {
        s.canvas.remove();
        this.shown.delete(id);
      }
    }

    for (const popup of popups) {
      const existing = this.shown.get(popup.surfaceId);
      if (existing) {
        existing.popup = popup;
        continue;
      }

      const canvas = this.create();
      canvas.className = popupClass(popup);
      canvas.dataset["surface"] = String(popup.surfaceId);
      // Nothing is shown before the first frame: no size yet.
      canvas.width = 0;
      canvas.height = 0;
      const context = canvas.getContext("2d");
      this.shown.set(popup.surfaceId, { popup, canvas, painter: context ? new FramePainter(context, transparent, this.makeImageData) : null, scale: 0 });
    }

    this.place();
  }

  /** The view changed: the canvases follow the zoom and the scroll. */
  setView(view: View): void {
    this.view = view;
    this.place();
  }

  private place(): void {
    for (const s of this.shown.values()) {
      const origin = this.origin();
      const box = popupBox(s.popup, this.view, this.dpr, origin);
      s.canvas.style.left = `${box.x + origin.dx}px`;
      s.canvas.style.top = `${box.y + origin.dy}px`;
      // With pixels of this view's scale the canvas is as large as they are, one device pixel each (at a fractional
      // pixel ratio the bounds times the zoom is not a whole number of them). Until a frame of this zoom is in, and
      // for a popup the server renders smaller than the view (a very large one), it is stretched to its place.
      const exact = s.scale > 0 && Math.abs(s.scale - this.view.zoom * this.dpr) < 0.001;
      s.canvas.style.width = `${exact ? s.canvas.width / this.dpr : box.width}px`;
      s.canvas.style.height = `${exact ? s.canvas.height / this.dpr : box.height}px`;
    }
  }

  /**
   * Paints a frame of one of the popups; returns it for the acknowledgement, or null when it is not a popup's. A full
   * frame holds the whole surface (a popup is never cropped to a viewport): the canvas takes its size in device pixels.
   */
  paint(data: ArrayBuffer, header: Frame = decodeFrame(data)): Frame | null {
    const s = this.shown.get(header.documentId);
    if (!s) {
      return null;
    }

    if (header.flags & FrameFlags.fullFrame && header.rects.length > 0) {
      const width = Math.max(...header.rects.map((r) => r.x + r.width));
      const height = Math.max(...header.rects.map((r) => r.y + r.height));
      // A canvas is cleared when it is resized: only when the size changed (another zoom, an item more).
      if (s.canvas.width !== width || s.canvas.height !== height) {
        s.canvas.width = width;
        s.canvas.height = height;
      }

      s.scale = header.scale;
      this.place();
    }

    s.painter?.paint(data, s.canvas.width, s.canvas.height, header);
    s.canvas.dataset["paintedSeq"] = String(header.frameSeq);
    return header;
  }
}
