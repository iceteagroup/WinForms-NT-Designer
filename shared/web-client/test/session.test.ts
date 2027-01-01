import { describe, expect, it } from "vitest";
import { ProtocolInfo } from "../../protocol-ts/src/protocol.generated";
import { preferredTheme, readPageParameters } from "../src/page";
import { SessionError, startSession, webSocketUrl, type SessionOptions } from "../src/session";
import { FakeTransport } from "./fake-transport";

const options: SessionOptions = { origin: "http://127.0.0.1:5123", token: "t0k/en+", dpr: 2, theme: "dark", host: "standalone" };

/** Connects to a fake server whose answer to the first request is given by `answer`. */
function fakeServer(answer: (transport: FakeTransport) => void) {
  const transport = new FakeTransport();
  const urls: string[] = [];
  const connect = (url: string) => {
    urls.push(url);
    const originalSend = transport.send.bind(transport);
    transport.send = (data: string) => {
      originalSend(data);
      queueMicrotask(() => answer(transport));
    };
    return Promise.resolve(transport);
  };
  return { transport, urls, connect };
}

describe("startSession", () => {
  it("lets the page subscribe before it initializes, for what the server sends meanwhile", async () => {
    const server = fakeServer((t) => {
      // A build that runs: the server reports it before it answers session/initialize.
      t.serverSends({ jsonrpc: "2.0", method: "project/buildProgress", params: { phase: "building", elapsedMs: 4000 } });
      t.respond({ protocolVersion: 2, serverVersion: "0.1.0", sessionId: "abc", surfaceBackground: "#f0f0f0" });
    });
    const phases: string[] = [];

    await startSession({ ...options, prepare: (client) => client.on("project/buildProgress", (p) => phases.push(p.phase)) }, server.connect);

    expect(phases).toEqual(["building"]);
  });

  it("connects with the token and initializes with this client's protocol version", async () => {
    const server = fakeServer((t) => t.respond({ protocolVersion: 2, serverVersion: "0.1.0", sessionId: "abc", surfaceBackground: "#f0f0f0" }));

    const session = await startSession(options, server.connect);

    expect(session.info.sessionId).toBe("abc");
    expect(server.urls).toEqual(["ws://127.0.0.1:5123/ws?token=t0k%2Fen%2B"]);
    expect(server.transport.sent).toEqual([
      { jsonrpc: "2.0", id: 1, method: "session/initialize", params: { protocolVersion: ProtocolInfo.version, dpr: 2, theme: "dark", host: "standalone" } },
    ]);
  });

  it("explains a protocol version mismatch and closes the connection", async () => {
    const server = fakeServer((t) => t.fail(-32001, "The client speaks protocol 1, the server 2."));

    const error = await startSession(options, server.connect).catch((e: unknown) => e);

    expect(error).toBeInstanceOf(SessionError);
    expect((error as Error).message).toBe("Protocol version mismatch: The client speaks protocol 1, the server 2.");
    expect(server.transport.closedWith).toEqual({ code: 1000, reason: "client closed" });
  });

  it("reports other refusals with their code", async () => {
    const server = fakeServer((t) => t.fail(-32603, "boom"));

    await expect(startSession(options, server.connect)).rejects.toThrow("The server refused the session: boom (-32603)");
  });

  it("reports a connection that closes during initialization", async () => {
    const server = fakeServer((t) => t.serverCloses(1008, "bad token"));

    await expect(startSession(options, server.connect)).rejects.toThrow("closed (code 1008: bad token)");
  });

  it("refuses to start without a token", async () => {
    await expect(startSession({ ...options, token: "" }, () => Promise.reject(new Error("not called")))).rejects.toThrow(SessionError);
  });
});

describe("page parameters", () => {
  it("reads the token from the fragment and the host from the query", () => {
    expect(readPageParameters("http://127.0.0.1:1/?host=vscode&open=sample%3Abasic#token=abc%2B1")).toEqual({ token: "abc+1", host: "vscode", open: "sample:basic", view: null, hostTheme: null, panelsHidden: false, hostDialogs: false, language: null, hostStatus: false, pointerDrags: false });
  });

  it("reads the IDE's language from the query", () => {
    expect(readPageParameters("http://127.0.0.1:1/?host=vs&lang=it-IT#token=t").language).toBe("it-IT");
  });

  it("defaults to standalone and an empty token", () => {
    expect(readPageParameters("http://127.0.0.1:1/?host=emacs")).toEqual({ token: "", host: "standalone", open: null, view: null, hostTheme: null, panelsHidden: false, hostDialogs: false, language: null, hostStatus: false, pointerDrags: false });
  });

  it("reads the IDE's theme (light or dark) from the query", () => {
    expect(readPageParameters("http://127.0.0.1:1/?host=vscode&theme=dark#token=t").hostTheme).toBe("dark");
    expect(readPageParameters("http://127.0.0.1:1/?host=vscode&theme=light#token=t").hostTheme).toBe("light");
    expect(readPageParameters("http://127.0.0.1:1/?host=vscode&theme=purple#token=t").hostTheme).toBeNull();
  });

  it("reads a panel attached to another page's document", () => {
    expect(readPageParameters("http://127.0.0.1:1/?view=properties&attach=7#token=t").view).toEqual({ panel: "properties", documentId: 7 });
    expect(readPageParameters("http://127.0.0.1:1/?view=properties&attach=x#token=t").view).toBeNull();
    expect(readPageParameters("http://127.0.0.1:1/?view=other&attach=7#token=t").view).toBeNull();
    expect(readPageParameters("http://127.0.0.1:1/?view=outline&attach=3#token=t").view).toEqual({ panel: "outline", documentId: 3 });
    expect(readPageParameters("http://127.0.0.1:1/?view=toolbox&attach=5#token=t").view).toEqual({ panel: "toolbox", documentId: 5 });
  });

  it("reads whether the host shows the panels as tool windows", () => {
    expect(readPageParameters("http://127.0.0.1:1/?open=F.cs&host=vscode&panels=hidden#token=t").panelsHidden).toBe(true);
    expect(readPageParameters("http://127.0.0.1:1/?open=F.cs&host=vscode#token=t").panelsHidden).toBe(false);
    // A host that shows the page's status itself says so; alone in a browser there is no host to.
    expect(readPageParameters("http://127.0.0.1:1/?open=F.cs&host=vscode&status=host#token=t").hostStatus).toBe(true);
    expect(readPageParameters("http://127.0.0.1:1/?open=F.cs&host=vscode#token=t").hostStatus).toBe(false);
    expect(readPageParameters("http://127.0.0.1:1/?open=F.cs&status=host#token=t").hostStatus).toBe(false);
  });

  it("maps media queries to a theme", () => {
    expect(preferredTheme(() => false)).toBe("light");
    expect(preferredTheme((q) => q.includes("dark"))).toBe("dark");
    expect(preferredTheme((q) => q.includes("forced-colors"))).toBe("highContrast");
  });

  it("builds ws and wss URLs", () => {
    expect(webSocketUrl("https://localhost:9", "x")).toBe("wss://localhost:9/ws?token=x");
  });
});
