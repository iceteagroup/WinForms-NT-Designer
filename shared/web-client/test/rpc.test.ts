import { describe, expect, it, vi } from "vitest";
import { ConnectionClosedError, RpcClient, RpcRequestError } from "../src/rpc";
import { FakeTransport } from "./fake-transport";

const initialize = { protocolVersion: 1, dpr: 1, theme: "light", host: "standalone" } as const;

describe("RpcClient", () => {
  it("sends JSON-RPC 2.0 requests with increasing ids and resolves results", async () => {
    const transport = new FakeTransport();
    const client = new RpcClient(transport);

    const first = client.request("session/initialize", initialize);
    transport.respond({ protocolVersion: 2, serverVersion: "0.1.0", sessionId: "s", surfaceBackground: "#f0f0f0" });
    const second = client.request("session/shutdown");
    transport.respond(null);

    await expect(first).resolves.toEqual({ protocolVersion: 2, serverVersion: "0.1.0", sessionId: "s", surfaceBackground: "#f0f0f0" });
    await expect(second).resolves.toBeNull();
    expect(transport.sent).toEqual([
      { jsonrpc: "2.0", id: 1, method: "session/initialize", params: initialize },
      { jsonrpc: "2.0", id: 2, method: "session/shutdown" },
    ]);
  });

  it("matches responses by id when they arrive out of order", async () => {
    const transport = new FakeTransport();
    const client = new RpcClient(transport);
    const a = client.request("undo", { documentId: 1 });
    const b = client.request("redo", { documentId: 1 });

    transport.serverSends({ jsonrpc: "2.0", id: 2, result: null });
    transport.serverSends({ jsonrpc: "2.0", id: 1, error: { code: -32601, message: "nope" } });

    await expect(b).resolves.toBeNull();
    await expect(a).rejects.toMatchObject({ name: "RpcRequestError", method: "undo", code: -32601, message: "nope" });
  });

  it("rejects error responses with RpcRequestError including data", async () => {
    const transport = new FakeTransport();
    const client = new RpcClient(transport);
    const pending = client.request("undo", { documentId: 1 });
    transport.serverSends({ jsonrpc: "2.0", id: 1, error: { code: -32005, message: "No document 1.", data: { documentId: 1 } } });

    const error = await pending.catch((e: unknown) => e);
    expect(error).toBeInstanceOf(RpcRequestError);
    expect((error as RpcRequestError).data).toEqual({ documentId: 1 });
  });

  it("sends notifications without an id", () => {
    const transport = new FakeTransport();
    new RpcClient(transport).notify("frame/ack", { documentId: 1, seq: 9 });

    expect(transport.sent).toEqual([{ jsonrpc: "2.0", method: "frame/ack", params: { documentId: 1, seq: 9 } }]);
  });

  it("dispatches server notifications to subscribers until they unsubscribe", () => {
    const transport = new FakeTransport();
    const client = new RpcClient(transport);
    const handler = vi.fn();
    const off = client.on("document/dirtyChanged", handler);

    transport.serverSends({ jsonrpc: "2.0", method: "document/dirtyChanged", params: { documentId: 1, isDirty: true } });
    off();
    transport.serverSends({ jsonrpc: "2.0", method: "document/dirtyChanged", params: { documentId: 1, isDirty: false } });

    expect(handler).toHaveBeenCalledTimes(1);
    expect(handler).toHaveBeenCalledWith({ documentId: 1, isDirty: true });
  });

  it("hands binary messages to onFrame", () => {
    const transport = new FakeTransport();
    const client = new RpcClient(transport);
    const onFrame = vi.fn();
    client.onFrame = onFrame;
    const data = new ArrayBuffer(4);

    transport.serverSendsBinary(data);

    expect(onFrame).toHaveBeenCalledWith(data);
  });

  it("reports malformed or unknown messages without throwing", () => {
    const transport = new FakeTransport();
    const client = new RpcClient(transport);
    const onProtocolError = vi.fn();
    client.onProtocolError = onProtocolError;

    transport.serverSends("{not json");
    transport.serverSends({ jsonrpc: "2.0", id: 99, result: null });
    transport.serverSends({ jsonrpc: "2.0", id: null, error: { code: -32700, message: "Parse error" } });
    transport.serverSends({ jsonrpc: "2.0" });

    expect(onProtocolError.mock.calls.map((c) => c[0])).toEqual([
      "Malformed JSON from the server.",
      "Response to an unknown request id 99.",
      "Server error -32700: Parse error",
      "Unrecognized message from the server.",
    ]);
  });

  it("sends request/cancel when a request's signal is aborted, and settles with the server's answer", async () => {
    const transport = new FakeTransport();
    const client = new RpcClient(transport);
    const controller = new AbortController();
    const build = client.request("project/build", controller.signal);
    const open = client.request("document/open", { path: "Form1.cs" }, controller.signal);

    // The signal is not part of the message.
    expect(transport.sent).toEqual([
      { jsonrpc: "2.0", id: 1, method: "project/build" },
      { jsonrpc: "2.0", id: 2, method: "document/open", params: { path: "Form1.cs" } },
    ]);

    controller.abort();
    expect(transport.sent.slice(2)).toEqual([
      { jsonrpc: "2.0", method: "request/cancel", params: { id: 1 } },
      { jsonrpc: "2.0", method: "request/cancel", params: { id: 2 } },
    ]);

    // Cancelled on the server, or too late to stop: the answer decides.
    transport.serverSends({ jsonrpc: "2.0", id: 1, error: { code: -32006, message: "project/build was cancelled." } });
    transport.serverSends({ jsonrpc: "2.0", id: 2, result: { documentId: 7, rootBounds: { x: 0, y: 0, width: 1, height: 1 }, diagnostics: [] } });
    await expect(build).rejects.toMatchObject({ name: "RpcRequestError", method: "project/build", code: -32006 });
    await expect(open).resolves.toMatchObject({ documentId: 7 });
  });

  it("sends nothing for a signal aborted beforehand, and no cancel once the request is answered", async () => {
    const transport = new FakeTransport();
    const client = new RpcClient(transport);
    const aborted = new AbortController();
    aborted.abort();

    await expect(client.request("project/build", aborted.signal)).rejects.toMatchObject({ name: "RpcRequestError", code: -32006 });
    expect(transport.sent).toEqual([]);

    const controller = new AbortController();
    const build = client.request("project/build", controller.signal);
    transport.respond({ succeeded: true, generation: 1, durationMs: 1, diagnostics: [] });
    await build;
    controller.abort();
    expect(transport.sent).toEqual([{ jsonrpc: "2.0", id: 1, method: "project/build" }]);
  });

  it("rejects pending and later requests when the connection closes", async () => {
    const transport = new FakeTransport();
    const client = new RpcClient(transport);
    const onClose = vi.fn();
    client.onClose = onClose;
    const pending = client.request("undo", { documentId: 1 });

    transport.serverCloses(1011, "server error");

    await expect(pending).rejects.toBeInstanceOf(ConnectionClosedError);
    await expect(client.request("redo", { documentId: 1 })).rejects.toMatchObject({ code: 1011, reason: "server error" });
    expect(onClose).toHaveBeenCalledTimes(1);
    expect(transport.sent).toHaveLength(1);
  });

  it("tells what listens for the connection's end once, before onClose; at once when it has ended; not what stopped listening", () => {
    const transport = new FakeTransport();
    const client = new RpcClient(transport);
    const order: string[] = [];
    client.onClose = () => order.push("onClose");
    client.whenClosed(() => order.push("first"));
    const stop = client.whenClosed(() => order.push("stopped"));
    client.whenClosed(() => order.push("second"));
    stop();

    transport.serverCloses(1011, "server error");
    transport.serverCloses(1011, "again");
    expect(order).toEqual(["first", "second", "onClose"]);

    client.whenClosed(() => order.push("late"));
    expect(order).toEqual(["first", "second", "onClose", "late"]);
  });
});
