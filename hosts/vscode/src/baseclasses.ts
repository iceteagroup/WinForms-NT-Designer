// The base class of an Inherited Form or Inherited User Control: the designer server finds the classes (the project's,
// its references' and its packages') and shows them in its Inheritance Picker, a window of the system, or lists them for
// a list of VS Code's own (a remote window has no desktop to show the picker on). No VS Code here: the unit tests run on
// plain Node.
import { request, type IncomingMessage } from "node:http";
import { createInterface } from "node:readline";

export type BaseClassKind = "form" | "userControl";

/** A class to inherit from, as the server lists it (BaseClass). */
export interface BaseClass {
  readonly fullName: string;
  readonly name: string;
  readonly namespace: string;
  readonly origin: string;
}

export interface BaseClassList {
  readonly classes: readonly BaseClass[];
  /** What is wrong when the project does not build (the classes are its last build's, or none). */
  readonly notice: string | null;
}

/** The part of a running server the requests need. */
export interface ServerAddress {
  readonly port: number;
  readonly token: string;
}

// node:http and not fetch: fetch gives up after five minutes without data, and a picker may stay open longer.
function send(server: ServerAddress, method: string, path: string, query: Record<string, string>, signal?: AbortSignal): Promise<IncomingMessage> {
  return new Promise((resolve, reject) => {
    const sent = request(
      { host: "127.0.0.1", port: server.port, method, path: `${path}?${new URLSearchParams(query).toString()}`, headers: { Authorization: `Bearer ${server.token}`, "Content-Length": 0 }, signal },
      resolve,
    );
    sent.on("error", reject);
    sent.end();
  });
}

async function text(response: IncomingMessage): Promise<string> {
  response.setEncoding("utf8");
  let all = "";
  for await (const part of response) {
    all += String(part);
  }

  return all;
}

/** The classes a new item of the kind can inherit from; the server builds the project first when its sources changed. */
export async function listBaseClasses(server: ServerAddress, kind: BaseClassKind, signal?: AbortSignal): Promise<BaseClassList> {
  const response = await send(server, "GET", "/baseClasses", { kind }, signal);
  const body = await text(response);
  if (response.statusCode !== 200) {
    throw new Error(`The designer server did not list the base classes (${response.statusCode}). ${body}`.trim());
  }

  return JSON.parse(body) as BaseClassList;
}

/**
 * Shows the server's Inheritance Picker and waits for it: the full name of the chosen class, null when it was cancelled,
 * undefined when the server can show no window of the system (the caller shows a list). <c>shown</c> gets the
 * dialog's window handle, to make it modal over VS Code.
 */
export async function pickBaseClass(
  server: ServerAddress, kind: BaseClassKind, name: string, theme: "light" | "dark", shown: (handle: number) => void,
): Promise<string | null | undefined> {
  const response = await send(server, "POST", "/baseClasses/pick", { kind, name, theme });
  if (response.statusCode === 501) {
    response.resume();
    return undefined;
  }

  if (response.statusCode !== 200) {
    throw new Error((await text(response)) || `The designer server did not open the Inheritance Picker (${response.statusCode}).`);
  }

  for await (const line of createInterface({ input: response })) {
    const said = JSON.parse(line) as { dialog?: number; baseClass?: string | null };
    if (said.dialog) {
      shown(said.dialog);
    }

    if (said.baseClass !== undefined) {
      return said.baseClass;
    }
  }

  throw new Error("The designer server stopped before a base class was chosen.");
}
