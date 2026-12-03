import type { Transport } from "../src/rpc";

/** An in-memory transport: records what the client sends and lets tests play the server. */
export class FakeTransport implements Transport {
  readonly sent: unknown[] = [];
  closedWith: { code?: number; reason?: string } | null = null;
  onmessage: ((event: { data: unknown }) => void) | null = null;
  onclose: ((event: { code: number; reason: string }) => void) | null = null;

  send(data: string): void {
    this.sent.push(JSON.parse(data));
  }

  close(code?: number, reason?: string): void {
    this.closedWith = { ...(code === undefined ? {} : { code }), ...(reason === undefined ? {} : { reason }) };
  }

  serverSends(message: unknown): void {
    this.onmessage?.({ data: typeof message === "string" ? message : JSON.stringify(message) });
  }

  serverSendsBinary(data: ArrayBuffer): void {
    this.onmessage?.({ data });
  }

  serverCloses(code = 1006, reason = ""): void {
    this.onclose?.({ code, reason });
  }

  /** Answers the last request with `result`. */
  respond(result: unknown): void {
    const last = this.sent.at(-1) as { id: number };
    this.serverSends({ jsonrpc: "2.0", id: last.id, result });
  }

  fail(code: number, message: string): void {
    const last = this.sent.at(-1) as { id: number };
    this.serverSends({ jsonrpc: "2.0", id: last.id, error: { code, message } });
  }
}
