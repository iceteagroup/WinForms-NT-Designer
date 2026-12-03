// A JSON-RPC 2.0 client over a WebSocket-like transport. Text messages are JSON-RPC; binary messages are frames and
// are handed to onFrame unparsed. Responses are matched by id: the server answers its concurrent methods (project/build)
// out of order.

import type { ClientNotifications, ClientRequests, ServerNotifications } from "../../protocol-ts/src/protocol.generated";
import { RpcErrorCodes } from "../../protocol-ts/src/protocol.generated";
import type { RpcErrorObject, RpcFailure, RpcIncoming, RpcSuccess } from "../../protocol-ts/src/jsonrpc";

/** The subset of WebSocket the client uses (a fake in tests). */
export interface Transport {
  send(data: string): void;
  close(code?: number, reason?: string): void;
  onmessage: ((event: { data: unknown }) => void) | null;
  onclose: ((event: { code: number; reason: string }) => void) | null;
}

/** An error response from the server. */
export class RpcRequestError extends Error {
  override name = "RpcRequestError";

  constructor(
    readonly method: string,
    readonly code: number,
    message: string,
    readonly data?: unknown,
  ) {
    super(message);
  }
}

/** The connection closed while a request was pending. */
export class ConnectionClosedError extends Error {
  override name = "ConnectionClosedError";

  constructor(
    readonly code: number,
    readonly reason: string,
  ) {
    super(`The connection to the designer server closed (code ${code}${reason ? `: ${reason}` : ""}).`);
  }
}

type Pending = { method: string; resolve: (value: unknown) => void; reject: (error: Error) => void; unlisten: (() => void) | null };
type ParamsArg<T> = T extends undefined ? [] : [params: T];

export class RpcClient {
  private nextId = 1;
  private readonly pending = new Map<number, Pending>();
  private readonly handlers = new Map<string, Set<(params: unknown) => void>>();
  private closed: ConnectionClosedError | null = null;

  /** Binary messages (frames, Phase 2). */
  onFrame: ((data: ArrayBuffer) => void) | null = null;

  /** Messages the client could not use (malformed JSON, unknown ids). For diagnostics only. */
  onProtocolError: ((message: string) => void) | null = null;

  /** The connection closed. */
  onClose: ((error: ConnectionClosedError) => void) | null = null;

  private readonly closeListeners = new Set<() => void>();

  /**
   * Calls <c>listener</c> once the connection has closed, before <see cref="onClose"/> (at once when it has already):
   * for what shows something only the server has (an open editor). Returns what removes it.
   */
  whenClosed(listener: () => void): () => void {
    if (this.closed) {
      listener();
      return () => undefined;
    }

    this.closeListeners.add(listener);
    return () => void this.closeListeners.delete(listener);
  }

  constructor(private readonly transport: Transport) {
    transport.onmessage = (event) => this.receive(event.data);
    transport.onclose = (event) => this.closeAll(new ConnectionClosedError(event.code, event.reason));
  }

  /**
   * Sends a request. An AbortSignal may follow the parameters: aborting it tells the server the client no longer
   * waits (request/cancel). The promise still settles with the server's answer: the error requestCancelled when the
   * request was dropped or stopped, or its result when it could not stop. A signal aborted beforehand sends nothing.
   */
  request<M extends keyof ClientRequests>(method: M, ...args: [...ParamsArg<ClientRequests[M]["params"]>, signal?: AbortSignal]): Promise<ClientRequests[M]["result"]> {
    if (this.closed) {
      return Promise.reject(this.closed);
    }

    const last: unknown = args.at(-1);
    const signal = last instanceof AbortSignal ? last : null;
    const params: readonly unknown[] = signal ? args.slice(0, -1) : args;
    if (signal?.aborted) {
      return Promise.reject(new RpcRequestError(method, RpcErrorCodes.requestCancelled, `${method} was cancelled.`));
    }

    const id = this.nextId++;
    const message = params.length === 0 ? { jsonrpc: "2.0", id, method } : { jsonrpc: "2.0", id, method, params: params[0] };
    return new Promise((resolve, reject) => {
      let unlisten: (() => void) | null = null;
      if (signal) {
        const cancel = () => this.notify("request/cancel", { id });
        signal.addEventListener("abort", cancel, { once: true });
        unlisten = () => signal.removeEventListener("abort", cancel);
      }

      this.pending.set(id, { method, resolve: resolve as (value: unknown) => void, reject, unlisten });
      this.transport.send(JSON.stringify(message));
    });
  }

  notify<M extends keyof ClientNotifications>(method: M, params: ClientNotifications[M]): void {
    if (!this.closed) {
      this.transport.send(JSON.stringify({ jsonrpc: "2.0", method, params }));
    }
  }

  /** Subscribes to a server notification; returns the unsubscribe function. */
  on<M extends keyof ServerNotifications>(method: M, handler: (params: ServerNotifications[M]) => void): () => void {
    let set = this.handlers.get(method);
    if (!set) {
      set = new Set();
      this.handlers.set(method, set);
    }

    const h = handler as (params: unknown) => void;
    set.add(h);
    return () => set.delete(h);
  }

  close(): void {
    this.transport.close(1000, "client closed");
  }

  private receive(data: unknown): void {
    if (data instanceof ArrayBuffer) {
      this.onFrame?.(data);
      return;
    }

    if (typeof data !== "string") {
      this.onProtocolError?.("Unexpected message type.");
      return;
    }

    let message: RpcIncoming;
    try {
      message = JSON.parse(data) as RpcIncoming;
    } catch {
      this.onProtocolError?.("Malformed JSON from the server.");
      return;
    }

    if ("id" in message && message.id !== null && ("result" in message || "error" in message)) {
      const pending = typeof message.id === "number" ? this.pending.get(message.id) : undefined;
      if (!pending || typeof message.id !== "number") {
        this.onProtocolError?.(`Response to an unknown request id ${String(message.id)}.`);
        return;
      }

      this.pending.delete(message.id);
      pending.unlisten?.();
      if ("error" in message) {
        const error: RpcErrorObject = (message as RpcFailure).error;
        pending.reject(new RpcRequestError(pending.method, error.code, error.message, error.data));
      } else {
        pending.resolve((message as RpcSuccess).result);
      }

      return;
    }

    if ("error" in message) {
      // An error the server could not tie to a request (for example, it could not parse ours).
      this.onProtocolError?.(`Server error ${message.error.code}: ${message.error.message}`);
      return;
    }

    if ("method" in message) {
      this.handlers.get(message.method)?.forEach((handler) => handler(message.params));
      return;
    }

    this.onProtocolError?.("Unrecognized message from the server.");
  }

  private closeAll(error: ConnectionClosedError): void {
    if (this.closed) {
      return;
    }

    this.closed = error;
    for (const pending of this.pending.values()) {
      pending.unlisten?.();
      pending.reject(error);
    }

    this.pending.clear();
    for (const listener of [...this.closeListeners]) {
      listener();
    }

    this.closeListeners.clear();
    this.onClose?.(error);
  }
}
