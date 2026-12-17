// The document's outline (outline/get), read once for all the panels of a page. Each change (outline/changed) makes the
// outline, the tray, the Properties combo and the surface's screen-reader tree read it again: a burst of changes (an
// MCP tool's edits, typing in the form's code, an undo of many steps) queued one request per panel per change on the
// connection, behind the edits, until the server refused the next one ("The server is busy: 256 requests of this
// connection wait already"). Now at most one outline/get runs per document and at most one more waits behind it:
// whoever asks while one runs shares the next, which starts after the ask and so sees every change before it. A
// refusal because the server is busy is not an error of the panels: the read is tried again a little later.

import type { OutlineResult } from "../../protocol-ts/src/protocol.generated";
import { RpcErrorCodes } from "../../protocol-ts/src/protocol.generated";
import { RpcRequestError, type RpcClient } from "./rpc";

interface Reads {
  running: Promise<OutlineResult> | null;
  next: Promise<OutlineResult> | null;
}

const reads = new WeakMap<RpcClient, Map<number, Reads>>();

/** The waits before each new try of a read the server refused as busy (ms); then the refusal is the answer. */
export const busyRetryDelays: readonly number[] = [100, 250, 500, 1000, 2000, 2000, 2000, 2000];

/** The server refused the request because too many of the connection's requests wait already. */
export function isServerBusy(error: unknown): boolean {
  return error instanceof RpcRequestError && error.code === RpcErrorCodes.invalidRequest && error.message.startsWith("The server is busy");
}

/** Reads the document's outline, sharing a read with the other panels (see above). */
export function readOutline(client: RpcClient, documentId: number): Promise<OutlineResult> {
  let byDocument = reads.get(client);
  if (!byDocument) {
    byDocument = new Map();
    reads.set(client, byDocument);
  }

  let state = byDocument.get(documentId);
  if (!state) {
    state = { running: null, next: null };
    byDocument.set(documentId, state);
  }

  const s = state;
  const start = (): Promise<OutlineResult> => {
    const read = readWithRetry(client, documentId);
    s.running = read;
    const done = () => {
      if (s.running === read) {
        s.running = null;
      }
    };
    read.then(done, done);
    return read;
  };

  if (!s.running) {
    return start();
  }

  // One runs: it may have started before the change the caller heard of. The callers share the read after it.
  s.next ??= s.running.then(
    () => undefined,
    () => undefined,
  ).then(() => {
    s.next = null;
    return start();
  });
  return s.next;
}

async function readWithRetry(client: RpcClient, documentId: number): Promise<OutlineResult> {
  for (let attempt = 0; ; attempt++) {
    try {
      return await client.request("outline/get", { documentId });
    } catch (error) {
      const wait = busyRetryDelays[attempt];
      if (!isServerBusy(error) || wait === undefined) {
        throw error;
      }

      await new Promise((resolve) => setTimeout(resolve, wait));
    }
  }
}
