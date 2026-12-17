import { describe, expect, it, vi } from "vitest";
import { isServerBusy, readOutline } from "../src/outlineread";
import { RpcClient, RpcRequestError } from "../src/rpc";
import { FakeTransport } from "./fake-transport";

const outline = (id: string) => ({ root: { id, typeName: "System.Windows.Forms.Form", children: [] }, tray: [] });
const requests = (transport: FakeTransport) => transport.sent.filter((m) => (m as { method?: string }).method === "outline/get") as { id: number }[];
const answer = (transport: FakeTransport, id: number, result: unknown) => transport.serverSends({ jsonrpc: "2.0", id, result });
const settle = () => new Promise((resolve) => setTimeout(resolve, 0));

describe("readOutline", () => {
  it("shares the reads of a burst: one runs, one more follows for everyone who asked meanwhile", async () => {
    const transport = new FakeTransport();
    const client = new RpcClient(transport);
    const first = readOutline(client, 1);
    const later = Array.from({ length: 40 }, () => readOutline(client, 1));
    expect(requests(transport)).toHaveLength(1);

    answer(transport, requests(transport)[0]!.id, outline("old"));
    expect((await first).root.id).toBe("old");
    await settle();
    expect(requests(transport)).toHaveLength(2);

    answer(transport, requests(transport)[1]!.id, outline("new"));
    for (const read of later) {
      expect((await read).root.id).toBe("new");
    }

    expect(requests(transport)).toHaveLength(2);
  });

  it("keeps documents apart", () => {
    const transport = new FakeTransport();
    const client = new RpcClient(transport);
    void readOutline(client, 1);
    void readOutline(client, 2);
    expect(requests(transport)).toHaveLength(2);
  });

  it("tries again when the server is busy", async () => {
    vi.useFakeTimers();
    try {
      const transport = new FakeTransport();
      const client = new RpcClient(transport);
      const read = readOutline(client, 1);
      transport.serverSends({ jsonrpc: "2.0", id: requests(transport)[0]!.id, error: { code: -32600, message: "The server is busy: 256 requests of this connection wait already. outline/get was not run." } });
      await vi.advanceTimersByTimeAsync(100);
      expect(requests(transport)).toHaveLength(2);
      answer(transport, requests(transport)[1]!.id, outline("form1"));
      expect((await read).root.id).toBe("form1");
    } finally {
      vi.useRealTimers();
    }
  });

  it("passes other errors on", async () => {
    const transport = new FakeTransport();
    const client = new RpcClient(transport);
    const read = readOutline(client, 1);
    transport.serverSends({ jsonrpc: "2.0", id: requests(transport)[0]!.id, error: { code: -32005, message: "No document 1." } });
    await expect(read).rejects.toThrow("No document 1.");
    expect(requests(transport)).toHaveLength(1);
  });
});

describe("isServerBusy", () => {
  it("knows the refusal of a full queue", () => {
    expect(isServerBusy(new RpcRequestError("outline/get", -32600, "The server is busy: 256 requests of this connection wait already. outline/get was not run."))).toBe(true);
    expect(isServerBusy(new RpcRequestError("outline/get", -32600, "Invalid request."))).toBe(false);
    expect(isServerBusy(new Error("The server is busy"))).toBe(false);
  });
});
