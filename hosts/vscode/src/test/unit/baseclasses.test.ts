// The base class requests against a stand-in server: what is asked, and every way the picker can end.
import * as assert from "node:assert";
import { createServer, type IncomingMessage, type Server, type ServerResponse } from "node:http";
import type { AddressInfo } from "node:net";
import { listBaseClasses, pickBaseClass, type ServerAddress } from "../../baseclasses";

describe("base classes", () => {
  let server: Server;
  let address: ServerAddress;
  let asked: string[] = [];
  let answer: (response: ServerResponse) => void = (response) => response.end();

  beforeEach(async () => {
    asked = [];
    server = createServer((request: IncomingMessage, response) => {
      asked.push(`${request.method} ${request.url} ${request.headers.authorization}`);
      answer(response);
    });
    await new Promise<void>((resolve) => server.listen(0, "127.0.0.1", resolve));
    address = { port: (server.address() as AddressInfo).port, token: "secret" };
  });
  afterEach(() => server.close());

  it("lists the classes with the session token", async () => {
    const list = { classes: [{ fullName: "MyApp.BaseForm", name: "BaseForm", namespace: "MyApp", origin: "This project (MyApp.csproj)" }], notice: null };
    answer = (response) => response.end(JSON.stringify(list));
    assert.deepStrictEqual(await listBaseClasses(address, "form"), list);
    assert.deepStrictEqual(asked, ["GET /baseClasses?kind=form Bearer secret"]);
  });

  it("reports the dialog's handle, then gives the chosen class", async () => {
    const handles: number[] = [];
    answer = (response) => {
      response.write('{"dialog":1234}\n');
      setTimeout(() => response.end('{"baseClass":"MyApp.BaseControl"}\n'), 20);
    };
    assert.strictEqual(await pickBaseClass(address, "userControl", "My Control", "dark", (handle) => handles.push(handle)), "MyApp.BaseControl");
    assert.deepStrictEqual(handles, [1234]);
    assert.deepStrictEqual(asked, ["POST /baseClasses/pick?kind=userControl&name=My+Control&theme=dark Bearer secret"]);
  });

  it("tells a cancelled picker from one that cannot be shown", async () => {
    answer = (response) => response.end('{"dialog":1}\n{"baseClass":null}\n');
    assert.strictEqual(await pickBaseClass(address, "form", "F", "light", () => undefined), null);
    answer = (response) => response.writeHead(501).end("no windows");
    assert.strictEqual(await pickBaseClass(address, "form", "F", "light", () => undefined), undefined);
  });

  it("fails with the server's reason, and when the server stops meanwhile", async () => {
    answer = (response) => response.writeHead(409).end("The Inheritance Picker is open already.");
    await assert.rejects(pickBaseClass(address, "form", "F", "light", () => undefined), /open already/);
    answer = (response) => response.end('{"dialog":1}\n');
    await assert.rejects(pickBaseClass(address, "form", "F", "light", () => undefined), /stopped before/);
  });
});
