// LZ4 block decompression, written for this project from the published LZ4 block format description
// (sequences of: token, literal length, literals, 2-byte little-endian offset, match length). Frames use one block per
// rectangle and the decompressed size is always known (width * height * 4), so no frame format or checksum is needed.

export class Lz4Error extends Error {
  override name = "Lz4Error";
}

/**
 * Decompresses one LZ4 block into `output`, which must be exactly the decompressed size.
 * Throws Lz4Error on malformed input or a size mismatch (never reads or writes out of bounds).
 */
export function lz4DecompressBlock(input: Uint8Array, output: Uint8Array): void {
  const inEnd = input.length;
  const outEnd = output.length;
  let ip = 0;
  let op = 0;

  for (;;) {
    if (ip >= inEnd) {
      throw new Lz4Error("Truncated block: missing token.");
    }

    const token = input[ip++]!;

    // Literals.
    let literals = token >>> 4;
    if (literals === 15) {
      let b: number;
      do {
        if (ip >= inEnd) {
          throw new Lz4Error("Truncated block in a literal length.");
        }

        b = input[ip++]!;
        literals += b;
      } while (b === 255);
    }

    if (literals > inEnd - ip) {
      throw new Lz4Error("Literals run past the end of the block.");
    }

    if (literals > outEnd - op) {
      throw new Lz4Error("Literals run past the end of the output.");
    }

    output.set(input.subarray(ip, ip + literals), op);
    ip += literals;
    op += literals;

    // The last sequence has literals only.
    if (ip === inEnd) {
      break;
    }

    // Match.
    if (inEnd - ip < 2) {
      throw new Lz4Error("Truncated block in a match offset.");
    }

    const offset = input[ip]! | (input[ip + 1]! << 8);
    ip += 2;
    if (offset === 0 || offset > op) {
      throw new Lz4Error(`Invalid match offset ${offset} at output position ${op}.`);
    }

    let length = (token & 15) + 4;
    if ((token & 15) === 15) {
      let b: number;
      do {
        if (ip >= inEnd) {
          throw new Lz4Error("Truncated block in a match length.");
        }

        b = input[ip++]!;
        length += b;
      } while (b === 255);
    }

    if (length > outEnd - op) {
      throw new Lz4Error("Match runs past the end of the output.");
    }

    let from = op - offset;
    if (offset >= length) {
      output.copyWithin(op, from, from + length);
      op += length;
    } else {
      // Overlapping match (a repeated pattern): copy forward byte by byte.
      for (const end = op + length; op < end; ) {
        output[op++] = output[from++]!;
      }
    }
  }

  if (op !== outEnd) {
    throw new Lz4Error(`The block decompresses to ${op} bytes, expected ${outEnd}.`);
  }
}
