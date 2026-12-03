// The binary frame format (server to client). Mirrors WinFormsNT.Designer.Protocol.Frames; the layout is described
// there. Both implementations are tested against fixtures/frames.

import { FrameCompression, FrameFormat } from "./protocol.generated";

export interface FrameRect {
  x: number;
  y: number;
  width: number;
  height: number;
  /** RGBA8 with straight alpha (canvas ImageData layout), or one LZ4 block when the frame says so. */
  payload: Uint8Array;
}

export interface Frame {
  flags: number;
  documentId: number;
  frameSeq: number;
  scale: number;
  viewportX: number;
  viewportY: number;
  viewportWidth: number;
  viewportHeight: number;
  compression: number;
  rects: FrameRect[];
}

export class FrameFormatError extends Error {
  override name = "FrameFormatError";
}

/** Decodes a frame. Payloads are views on `data` (no copy). */
export function decodeFrame(data: ArrayBuffer | Uint8Array): Frame {
  const bytes = data instanceof Uint8Array ? data : new Uint8Array(data);
  const view = new DataView(bytes.buffer, bytes.byteOffset, bytes.byteLength);
  if (bytes.byteLength < FrameFormat.headerSize) {
    throw new FrameFormatError(`A frame has at least ${FrameFormat.headerSize} bytes, this one ${bytes.byteLength}.`);
  }

  if (view.getUint32(0, true) !== FrameFormat.magic) {
    throw new FrameFormatError("Not a frame: bad magic.");
  }

  const version = view.getUint16(4, true);
  if (version !== FrameFormat.version) {
    throw new FrameFormatError(`Frame version ${version} is not supported (expected ${FrameFormat.version}).`);
  }

  const compression = view.getUint8(38);
  if (compression > FrameCompression.lz4) {
    throw new FrameFormatError(`Unknown frame compression ${compression}.`);
  }

  const count = view.getUint16(36, true);
  const rects: FrameRect[] = [];
  let offset = FrameFormat.headerSize;
  for (let i = 0; i < count; i++) {
    if (bytes.byteLength - offset < FrameFormat.rectHeaderSize) {
      throw new FrameFormatError(`Frame truncated in the header of rectangle ${i}.`);
    }

    const width = view.getInt32(offset + 8, true);
    const height = view.getInt32(offset + 12, true);
    const length = view.getUint32(offset + 16, true);
    if (width < 0 || height < 0) {
      throw new FrameFormatError(`Rectangle ${i} has a negative size.`);
    }

    if (length > bytes.byteLength - offset - FrameFormat.rectHeaderSize) {
      throw new FrameFormatError(`Frame truncated in the payload of rectangle ${i}.`);
    }

    if (compression === FrameCompression.none && length !== width * height * FrameFormat.bytesPerPixel) {
      throw new FrameFormatError(`Rectangle ${i} is ${width}x${height} but has ${length} payload bytes.`);
    }

    const start = offset + FrameFormat.rectHeaderSize;
    rects.push({
      x: view.getInt32(offset, true),
      y: view.getInt32(offset + 4, true),
      width,
      height,
      payload: bytes.subarray(start, start + length),
    });
    offset = start + length;
  }

  if (offset !== bytes.byteLength) {
    throw new FrameFormatError(`${bytes.byteLength - offset} bytes after the last rectangle.`);
  }

  return {
    flags: view.getUint16(6, true),
    documentId: view.getUint32(8, true),
    frameSeq: view.getUint32(12, true),
    scale: view.getFloat32(16, true),
    viewportX: view.getInt32(20, true),
    viewportY: view.getInt32(24, true),
    viewportWidth: view.getInt32(28, true),
    viewportHeight: view.getInt32(32, true),
    compression,
    rects,
  };
}

/** Encodes a frame (used by tests and tools; the server is the producer in the designer). */
export function encodeFrame(frame: Frame): Uint8Array {
  if (frame.rects.length > 0xffff) {
    throw new FrameFormatError("A frame has at most 65535 rectangles.");
  }

  const length = frame.rects.reduce<number>((sum, r) => sum + FrameFormat.rectHeaderSize + r.payload.byteLength, FrameFormat.headerSize);
  const bytes = new Uint8Array(length);
  const view = new DataView(bytes.buffer);
  view.setUint32(0, FrameFormat.magic, true);
  view.setUint16(4, FrameFormat.version, true);
  view.setUint16(6, frame.flags, true);
  view.setUint32(8, frame.documentId, true);
  view.setUint32(12, frame.frameSeq, true);
  view.setFloat32(16, frame.scale, true);
  view.setInt32(20, frame.viewportX, true);
  view.setInt32(24, frame.viewportY, true);
  view.setInt32(28, frame.viewportWidth, true);
  view.setInt32(32, frame.viewportHeight, true);
  view.setUint16(36, frame.rects.length, true);
  view.setUint8(38, frame.compression);
  view.setUint8(39, 0);

  let offset = FrameFormat.headerSize;
  for (const rect of frame.rects) {
    if (frame.compression === FrameCompression.none && rect.payload.byteLength !== rect.width * rect.height * FrameFormat.bytesPerPixel) {
      throw new FrameFormatError(`An uncompressed ${rect.width}x${rect.height} rectangle needs ${rect.width * rect.height * 4} bytes, not ${rect.payload.byteLength}.`);
    }

    view.setInt32(offset, rect.x, true);
    view.setInt32(offset + 4, rect.y, true);
    view.setInt32(offset + 8, rect.width, true);
    view.setInt32(offset + 12, rect.height, true);
    view.setUint32(offset + 16, rect.payload.byteLength, true);
    bytes.set(rect.payload, offset + FrameFormat.rectHeaderSize);
    offset += FrameFormat.rectHeaderSize + rect.payload.byteLength;
  }

  return bytes;
}
