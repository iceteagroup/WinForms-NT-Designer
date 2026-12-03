// Paints frames onto the frame canvas and keeps the server informed of the viewport.

import { decodeFrame, type Frame } from "../../protocol-ts/src/frames";
import { lz4DecompressBlock } from "../../protocol-ts/src/lz4";
import { FrameCompression, FrameFlags, FrameFormat } from "../../protocol-ts/src/protocol.generated";

/** The subset of a 2D canvas context the surface uses (a fake in tests). */
export interface Paintable {
  fillStyle: string | CanvasGradient | CanvasPattern;
  fillRect(x: number, y: number, w: number, h: number): void;
  putImageData(data: ImageData, x: number, y: number): void;
}

export type MakeImageData = (pixels: Uint8ClampedArray<ArrayBuffer>, width: number, height: number) => ImageData;

const defaultMakeImageData: MakeImageData = (pixels, width, height) => new ImageData(pixels, width, height);

/** Decodes frames and paints them; returns what to acknowledge. */
export class FramePainter {
  /** The sequence number of the last frame painted. */
  lastSeq = 0;

  constructor(
    private readonly context: Paintable,
    private background: string,
    private readonly makeImageData: MakeImageData = defaultMakeImageData,
  ) {}

  setBackground(color: string): void {
    this.background = color;
  }

  /** Paints a binary frame; returns the decoded frame (for the acknowledgement). <c>frame</c>: the frame when the caller has decoded it already. */
  paint(data: ArrayBuffer, canvasWidth: number, canvasHeight: number, frame: Frame = decodeFrame(data)): Frame {
    if (frame.flags & FrameFlags.fullFrame) {
      this.context.fillStyle = this.background;
      this.context.fillRect(0, 0, canvasWidth, canvasHeight);
    }

    for (const rect of frame.rects) {
      const size = rect.width * rect.height * FrameFormat.bytesPerPixel;
      if (size === 0) {
        continue;
      }

      let pixels: Uint8ClampedArray<ArrayBuffer>;
      if (frame.compression === FrameCompression.lz4) {
        pixels = new Uint8ClampedArray(size);
        lz4DecompressBlock(rect.payload, new Uint8Array(pixels.buffer));
      } else {
        // ImageData needs its own buffer at offset 0 of a plain ArrayBuffer; copy the payload view.
        pixels = new Uint8ClampedArray(size);
        pixels.set(rect.payload);
      }

      this.context.putImageData(this.makeImageData(pixels, rect.width, rect.height), rect.x - frame.viewportX, rect.y - frame.viewportY);
    }

    this.lastSeq = frame.frameSeq;
    return frame;
  }
}

/**
 * The CSS shift that puts a box's top-left corner on a whole device pixel. A canvas that starts between device pixels
 * is resampled by the browser, so frames would no longer be pixel exact (blurry on HiDPI screens).
 */
export function snapToDevicePixels(left: number, top: number, dpr: number): { dx: number; dy: number } {
  const snap = (v: number) => (Math.round(v * dpr) - v * dpr) / dpr;
  return { dx: snap(left), dy: snap(top) };
}

/** The canvas size in device pixels for a CSS box, and the viewport to report (CSS pixels that map to it exactly). */
export function viewportFor(cssWidth: number, cssHeight: number, dpr: number): { deviceWidth: number; deviceHeight: number; width: number; height: number } {
  const deviceWidth = Math.max(1, Math.floor(cssWidth * dpr));
  const deviceHeight = Math.max(1, Math.floor(cssHeight * dpr));
  return { deviceWidth, deviceHeight, width: deviceWidth / dpr, height: deviceHeight / dpr };
}
