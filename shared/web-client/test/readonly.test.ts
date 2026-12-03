import { afterEach, describe, expect, it } from "vitest";
import { setLanguage } from "../src/i18n";
import { RpcErrorCodes } from "../../protocol-ts/src/protocol.generated";
import { ignoreReadOnly, ReadOnlyState } from "../src/readonly";
import { RpcClient, RpcRequestError } from "../src/rpc";
import { FakeTransport } from "./fake-transport";

function setup(reason: string | null = null) {
  const transport = new FakeTransport();
  const client = new RpcClient(transport);
  const state = new ReadOnlyState(client, 7, reason);
  const heard: (string | null)[] = [];
  state.onChange((r) => heard.push(r));
  const tell = (params: unknown) => transport.serverSends({ jsonrpc: "2.0", method: "document/readOnlyChanged", params });
  return { state, heard, tell };
}

describe("ReadOnlyState", () => {
  afterEach(() => setLanguage("en"));

  it("starts editable in the page that opened the document, and says so to a listener at once", () => {
    const { state, heard } = setup();
    expect(state.isReadOnly).toBe(false);
    expect(state.reason).toBeNull();
    expect(heard).toEqual([null]);
  });

  it("starts with the reason document/attach answered, in a view", () => {
    const { state, heard } = setup("Read-only while debugging");
    expect(state.isReadOnly).toBe(true);
    expect(heard).toEqual(["Read-only while debugging"]);
  });

  it("follows document/readOnlyChanged of its document, with the reason", () => {
    const { state, heard, tell } = setup();
    tell({ documentId: 7, readOnly: true, reason: "Read-only while debugging" });
    expect(state.reason).toBe("Read-only while debugging");
    tell({ documentId: 7, readOnly: true, reason: "The file is read-only" });
    tell({ documentId: 7, readOnly: false });
    expect(state.isReadOnly).toBe(false);
    expect(heard).toEqual([null, "Read-only while debugging", "The file is read-only", null]);
  });

  it("does not tell its listeners what they know already", () => {
    const { heard, tell } = setup();
    tell({ documentId: 7, readOnly: true, reason: "Debugging" });
    tell({ documentId: 7, readOnly: true, reason: "Debugging" });
    tell({ documentId: 7, readOnly: false });
    tell({ documentId: 7, readOnly: false });
    expect(heard).toEqual([null, "Debugging", null]);
  });

  it("ignores another document's", () => {
    const { state, heard, tell } = setup();
    tell({ documentId: 8, readOnly: true, reason: "Debugging" });
    expect(state.isReadOnly).toBe(false);
    expect(heard).toEqual([null]);
  });

  it("has a reason of its own when the server gives none, in the page's language", () => {
    const { state, tell } = setup();
    tell({ documentId: 7, readOnly: true });
    expect(state.reason).toBe("The document is read-only.");
    tell({ documentId: 7, readOnly: false });
    setLanguage("it");
    tell({ documentId: 7, readOnly: true });
    expect(state.reason).toBe("Il documento è di sola lettura.");
  });
});

describe("ignoreReadOnly", () => {
  it("takes the refusal of a read-only document and throws anything else on", async () => {
    const transport = new FakeTransport();
    const client = new RpcClient(transport);
    const refused = client.request("command/invoke", { documentId: 7, commandId: "edit.delete" }).catch(ignoreReadOnly);
    transport.fail(RpcErrorCodes.documentReadOnly, "Read-only while debugging");
    await expect(refused).resolves.toBeUndefined();

    const failed = client.request("command/invoke", { documentId: 7, commandId: "edit.delete" }).catch(ignoreReadOnly);
    transport.fail(RpcErrorCodes.invalidParams, "No command.");
    await expect(failed).rejects.toBeInstanceOf(RpcRequestError);
    expect(() => ignoreReadOnly(new Error("x"))).toThrow("x");
  });
});
