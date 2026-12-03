// The TypeScript half of the cross-language round-trip: fixtures written by .NET (tools/ProtocolGen) are read here.
// tsc checks the typed literals in fixtures.generated.ts against the generated types (`npm test` runs tsc first).

import { readFileSync } from "node:fs";
import { fileURLToPath } from "node:url";
import { describe, expect, it } from "vitest";
import { decodeFrame, encodeFrame, FrameFormatError, type Frame } from "../src/frames";
import { frameFixture, messageFixtures } from "./fixtures.generated";

const fixtures = fileURLToPath(new URL("../fixtures/", import.meta.url));
const read = (file: string) => readFileSync(fixtures + file);

describe("message fixtures", () => {
  it("cover every method part", () => {
    expect(messageFixtures.length).toBeGreaterThan(30);
  });

  it.each(messageFixtures.map((f) => [f.key, f] as const))("%s matches the .NET JSON and round-trips", (_key, fixture) => {
    const text = read(fixture.file).toString("utf8");
    const parsed: unknown = JSON.parse(text);

    expect(parsed).toEqual(fixture.value);
    expect(JSON.parse(JSON.stringify(parsed))).toEqual(parsed);
  });
});

function fromDescription(): Frame {
  return {
    ...frameFixture,
    rects: frameFixture.rects.map((r) => ({ x: r.x, y: r.y, width: r.width, height: r.height, payload: Uint8Array.from(Buffer.from(r.payloadHex, "hex")) })),
  };
}

describe("frame fixture", () => {
  const bin = new Uint8Array(read("frames/sample.bin"));

  it("decodes to its description", () => {
    const frame = decodeFrame(bin);
    const { rects, ...header } = frame;
    const { rects: expectedRects, ...expectedHeader } = frameFixture;

    expect(header).toEqual(expectedHeader);
    expect(rects.map((r) => ({ x: r.x, y: r.y, width: r.width, height: r.height, payloadHex: Buffer.from(r.payload).toString("hex") }))).toEqual(expectedRects);
  });

  it("encodes from its description to the .NET bytes", () => {
    expect(encodeFrame(fromDescription())).toEqual(bin);
  });

  it("decodes from an offset inside a larger buffer", () => {
    const padded = new Uint8Array(bin.byteLength + 8);
    padded.set(bin, 8);

    expect(decodeFrame(padded.subarray(8)).frameSeq).toBe(frameFixture.frameSeq);
  });

  it.each([
    ["bad magic", 0, [0x58]],
    ["unsupported version", 4, [0x02, 0x00]],
    ["unknown compression", 38, [0x07]],
    ["negative width", 48, [0xff, 0xff, 0xff, 0xff]],
    ["payload longer than the data", 56, [0xff, 0x00, 0x00, 0x00]],
    ["payload size not width*height*4", 56, [0x04, 0x00, 0x00, 0x00]],
  ] as const)("rejects %s", (_what, offset, patch) => {
    const bytes = bin.slice();
    bytes.set(patch, offset);

    expect(() => decodeFrame(bytes)).toThrow(FrameFormatError);
  });

  it("rejects truncated and padded frames", () => {
    expect(() => decodeFrame(bin.subarray(0, 39))).toThrow(FrameFormatError);
    expect(() => decodeFrame(bin.subarray(0, bin.byteLength - 1))).toThrow(FrameFormatError);
    const padded = new Uint8Array(bin.byteLength + 1);
    padded.set(bin);
    expect(() => decodeFrame(padded)).toThrow(FrameFormatError);
  });
});
