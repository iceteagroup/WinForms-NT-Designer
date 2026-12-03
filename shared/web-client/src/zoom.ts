// Zoom and scrolling (Phase 9): 25% to 800%. The scroll offset is in design units (the
// protocol's viewport/set); the overlay's view converts it to CSS pixels. Layout stays at 100%: zoom is only a render
// transform on the server, so it can never move a control.

/** The zoom steps of the toolbar's selector, Ctrl+wheel and Ctrl+plus/minus. */
export const zoomLevels: readonly number[] = [0.25, 0.5, 0.75, 1, 1.5, 2, 3, 4, 6, 8];

export const minZoom = zoomLevels[0]!;
export const maxZoom = zoomLevels[zoomLevels.length - 1]!;

/** The next zoom step in or out from <c>zoom</c> (staying at the ends). */
export function stepZoom(zoom: number, direction: 1 | -1): number {
  if (direction > 0) {
    return zoomLevels.find((z) => z > zoom + 1e-9) ?? maxZoom;
  }

  return [...zoomLevels].reverse().find((z) => z < zoom - 1e-9) ?? minZoom;
}

export interface Scroll {
  x: number;
  y: number;
}

/** The scroll (design units) that keeps the design point under <c>at</c> (CSS pixels in the surface) in place when the zoom changes. */
export function zoomAbout(scroll: Scroll, from: number, to: number, at: { x: number; y: number }): Scroll {
  const designX = scroll.x + at.x / from;
  const designY = scroll.y + at.y / from;
  return { x: designX - at.x / to, y: designY - at.y / to };
}

/**
 * The scroll kept within the content: the root's extent (design units) and a margin, in a viewport of the given CSS
 * size. Content smaller than the viewport is not scrolled.
 */
export function clampScroll(scroll: Scroll, extent: { width: number; height: number }, viewport: { width: number; height: number }, zoom: number, margin = 64): Scroll {
  const maxX = Math.max(0, extent.width + margin - viewport.width / zoom);
  const maxY = Math.max(0, extent.height + margin - viewport.height / zoom);
  return { x: Math.min(Math.max(0, scroll.x), maxX), y: Math.min(Math.max(0, scroll.y), maxY) };
}

/** The selector's label of a zoom: "100%". */
export function zoomLabel(zoom: number): string {
  return `${Math.round(zoom * 100)}%`;
}

/** The zoom slider's position of a zoom: logarithmic, 100 a doubling (-200 is 25%, 0 is 100%, 300 is 800%). */
export function sliderValue(zoom: number): number {
  return Math.round(Math.log2(zoom) * 100);
}

/**
 * The zoom at a slider position, to a whole percent and within 25% to 800%; it snaps to a selector's step within 3%
 * of it, so 100% is easy to hit.
 */
export function sliderZoom(value: number): number {
  const zoom = Math.min(maxZoom, Math.max(minZoom, Math.round(2 ** (value / 100) * 100) / 100));
  return zoomLevels.find((z) => Math.abs(z - zoom) / z <= 0.03) ?? zoom;
}

/** A scroll bar of the design area: whether it shows, and its thumb along the track (CSS pixels). */
export interface ScrollBarGeometry {
  visible: boolean;
  thumbStart: number;
  thumbLength: number;
}

/** The smallest thumb, so it stays easy to grab on a long form. */
export const minThumb = 24;

/**
 * One scroll bar of the design area (either axis): shown when the content (the root's extent and the margin, at the
 * zoom) is longer than the viewport; the thumb's length is the visible share of the track and its start the scroll's
 * share of the scrollable range. All in the track's CSS pixels; <c>scroll</c> and <c>extent</c> in design units.
 */
export function scrollBar(scroll: number, extent: number, viewport: number, zoom: number, track: number, margin = 64): ScrollBarGeometry {
  const range = extent + margin - viewport / zoom;
  if (range <= 0 || track <= 0) {
    return { visible: false, thumbStart: 0, thumbLength: track };
  }

  const thumbLength = Math.min(track, Math.max(minThumb, (track * viewport) / ((extent + margin) * zoom)));
  const thumbStart = ((track - thumbLength) * Math.min(Math.max(0, scroll), range)) / range;
  return { visible: true, thumbStart, thumbLength };
}

/** The scroll (design units) that puts the thumb's start at <c>thumbStart</c>: the inverse of {@link scrollBar}. */
export function scrollFromThumb(thumbStart: number, extent: number, viewport: number, zoom: number, track: number, margin = 64): number {
  const { visible, thumbLength } = scrollBar(0, extent, viewport, zoom, track, margin);
  const range = extent + margin - viewport / zoom;
  if (!visible || track - thumbLength <= 0) {
    return 0;
  }

  return (Math.min(Math.max(0, thumbStart), track - thumbLength) / (track - thumbLength)) * range;
}
