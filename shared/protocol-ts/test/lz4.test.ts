import { describe, expect, it } from "vitest";
import { lz4DecompressBlock, Lz4Error } from "../src/lz4";
import { lz4FrameFixture } from "./fixtures.generated";

const hex = (s: string) => Uint8Array.from(Buffer.from(s, "hex"));

describe("lz4DecompressBlock", () => {
  it("decompresses the block .NET compressed (fixture)", () => {
    const rect = lz4FrameFixture.rects[0]!;
    const output = new Uint8Array(rect.width * rect.height * 4);

    lz4DecompressBlock(hex(rect.payloadHex), output);

    expect(Buffer.from(output).toString("hex")).toBe(lz4FrameFixture.pixelsHex);
  });

  it("handles literal-only blocks", () => {
    const output = new Uint8Array(3);
    lz4DecompressBlock(Uint8Array.of(0x30, 1, 2, 3), output);
    expect([...output]).toEqual([1, 2, 3]);
  });

  it("handles overlapping matches (runs)", () => {
    // literal "ab", then match offset 2 length 6 -> "abababab", then 5 literals (LZ4 ends with literals).
    const block = Uint8Array.of(0x22, 0x61, 0x62, 0x02, 0x00, 0x50, 0x63, 0x63, 0x63, 0x63, 0x63);
    const output = new Uint8Array(13);

    lz4DecompressBlock(block, output);

    expect(Buffer.from(output).toString("latin1")).toBe("ababababccccc");
  });

  it("handles extended literal and match lengths", () => {
    // 20 literals (15 + 5), then a match of 4 + 15 + 1 = 20 at offset 20, then one literal.
    const literals = Array.from({ length: 20 }, (_, i) => i + 1);
    const block = Uint8Array.of(0xff, 5, ...literals, 20, 0, 1, 0x10, 99);
    const output = new Uint8Array(41);

    lz4DecompressBlock(block, output);

    expect([...output]).toEqual([...literals, ...literals, 99]);
  });

  it.each([
    ["an empty block", [], 1],
    ["truncated literals", [0x30, 1, 2], 3],
    ["a zero offset", [0x10, 1, 0, 0, 0x10, 2], 7],
    ["an offset before the start", [0x10, 1, 5, 0, 0x10, 2], 7],
    ["output too short", [0x30, 1, 2, 3], 2],
    ["output too long", [0x30, 1, 2, 3], 4],
    ["a truncated offset", [0x10, 1, 2], 6],
    ["a match past the end", [0x1f, 1, 1, 0, 200], 30],
  ] as const)("rejects %s", (_what, bytes, size) => {
    expect(() => lz4DecompressBlock(Uint8Array.from(bytes), new Uint8Array(size))).toThrow(Lz4Error);
  });
});
