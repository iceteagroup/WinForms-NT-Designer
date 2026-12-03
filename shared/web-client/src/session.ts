// Opens a designer session: connect the WebSocket with the token, then session/initialize.

import { ProtocolInfo, RpcErrorCodes, type HostName, type InitializeResult, type ThemeKind } from "../../protocol-ts/src/protocol.generated";
import { ConnectionClosedError, RpcClient, RpcRequestError, type Transport } from "./rpc";

export interface SessionOptions {
  /** The server's origin, e.g. http://127.0.0.1:5123 (the page's own origin in standalone mode). */
  origin: string;
  token: string;
  dpr: number;
  theme: ThemeKind;
  host: HostName;

  /**
   * Called with the client before session/initialize is sent: what subscribes here also gets the notifications the
   * server sends while it initializes the session (the progress of a build that is running).
   */
  prepare?: (client: RpcClient) => void;
}

export interface Session {
  client: RpcClient;
  info: InitializeResult;
}

/** Why a session could not start, worded for the person looking at the designer. */
export class SessionError extends Error {
  override name = "SessionError";
}

export function webSocketUrl(origin: string, token: string): string {
  const url = new URL(ProtocolInfo.webSocketPath, origin);
  url.protocol = url.protocol === "https:" ? "wss:" : "ws:";
  url.searchParams.set(ProtocolInfo.tokenQueryParameter, token);
  return url.toString();
}

/** Waits for a WebSocket-like transport to open. */
export type Connect = (url: string) => Promise<Transport>;

export const connectWebSocket: Connect = (url) =>
  new Promise((resolve, reject) => {
    const socket = new WebSocket(url);
    socket.binaryType = "arraybuffer";
    socket.onopen = () => {
      socket.onerror = null;
      resolve(socket as unknown as Transport);
    };
    // The browser does not say why an upgrade failed; a wrong token is the usual cause.
    socket.onerror = () => reject(new SessionError("Could not connect to the designer server. Check that it is running and that the session token is right."));
  });

export async function startSession(options: SessionOptions, connect: Connect = connectWebSocket): Promise<Session> {
  if (!options.token) {
    throw new SessionError("No session token: open the designer from the link the server printed.");
  }

  const transport = await connect(webSocketUrl(options.origin, options.token));
  const client = new RpcClient(transport);
  try {
    options.prepare?.(client);
    const info = await client.request("session/initialize", {
      protocolVersion: ProtocolInfo.version,
      dpr: options.dpr,
      theme: options.theme,
      host: options.host,
    });
    return { client, info };
  } catch (error) {
    client.close();
    throw describe(error);
  }
}

function describe(error: unknown): Error {
  if (error instanceof RpcRequestError && error.code === RpcErrorCodes.protocolVersionMismatch) {
    return new SessionError(`Protocol version mismatch: ${error.message}`);
  }

  if (error instanceof RpcRequestError) {
    return new SessionError(`The server refused the session: ${error.message} (${error.code})`);
  }

  if (error instanceof ConnectionClosedError) {
    return new SessionError(error.message);
  }

  return error instanceof Error ? error : new SessionError(String(error));
}
