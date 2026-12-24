// The base class requests against a stand-in server: what is asked and what is listed.
import * as assert from "node:assert";
import { createServer, type IncomingMessage, type Server, type ServerResponse } from "node:http";
import type { AddressInfo } from "node:net";
import { listBaseClasses, type ServerAddress } from "../../baseclasses";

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
});
