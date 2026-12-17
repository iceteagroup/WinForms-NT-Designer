// The MCP tools for Copilot: with winformsNT.designer.mcp on (the default), the designer servers start with --mcp, and
// VS Code's MCP support (Copilot agent mode) is offered the designer's MCP launcher (winforms-nt-designer-mcp, next to
// the server) as a stdio server, and the WinForms NT docs' MCP server (https://winforms-nt.org/mcp) over HTTP. The launcher finds the running designer servers through their discovery files and
// forwards each request to the one the user works in, so the definition never changes and holds no port or token
// (VS Code does not pass an extension's secrets to Copilot's native harness). With no server running it still
// answers. The API arrived in VS Code 1.101; on older versions the provider is not registered (the extension targets 1.90).
import * as vscode from "vscode";
import { dirname, join } from "path";

export const mcpProviderId = "winformsNT.designerMcp";

/** The WinForms NT documentation's MCP server (search and read the docs), which Copilot gets with the designer's tools. */
export const docsMcp = { label: "WinForms NT Docs", url: "https://winforms-nt.org/mcp" };

/** The launcher's stdio definition: its label, and the command that runs it with the dotnet that runs the server. */
export function mcpDefinition(dotnet: string, serverDll: string): { label: string; command: string; args: string[] } {
  return {
    label: "WinForms NT Designer",
    command: dotnet,
    args: [join(dirname(serverDll), "winforms-nt-designer-mcp.dll")],
  };
}

/** Whether the setting is on. */
export function mcpEnabled(): boolean {
  return vscode.workspace.getConfiguration("winformsNT.designer").get<boolean>("mcp") ?? true;
}

// The parts of the 1.101 API used here, typed locally (@types/vscode stays at the engine's 1.90).
interface McpApi {
  registerMcpServerDefinitionProvider(id: string, provider: {
    onDidChangeMcpServerDefinitions?: vscode.Event<void>;
    provideMcpServerDefinitions(token: vscode.CancellationToken): unknown[];
  }): vscode.Disposable;
}

type McpStdioServerDefinitionClass = new (label: string, command: string, args?: string[], env?: Record<string, string | number | null>, version?: string) => unknown;
type McpHttpServerDefinitionClass = new (label: string, uri: vscode.Uri, headers?: Record<string, string>, version?: string) => unknown;

/** Registers the provider when VS Code has the API; returns the disposables (none on older versions). */
export function registerMcp(dotnet: () => string, serverDll: () => string, version: string): vscode.Disposable[] {
  const lm = (vscode as unknown as { lm?: Partial<McpApi> }).lm;
  const Definition = (vscode as unknown as { McpStdioServerDefinition?: McpStdioServerDefinitionClass }).McpStdioServerDefinition;
  const HttpDefinition = (vscode as unknown as { McpHttpServerDefinition?: McpHttpServerDefinitionClass }).McpHttpServerDefinition;
  if (!lm?.registerMcpServerDefinitionProvider || !Definition) {
    return [];
  }

  const changed = new vscode.EventEmitter<void>();
  return [
    changed,
    vscode.workspace.onDidChangeConfiguration((e) => {
      if (e.affectsConfiguration("winformsNT.designer.mcp") || e.affectsConfiguration("winformsNT.designer.serverPath")) {
        changed.fire();
      }
    }),
    lm.registerMcpServerDefinitionProvider(mcpProviderId, {
      onDidChangeMcpServerDefinitions: changed.event,
      provideMcpServerDefinitions: () => {
        if (!mcpEnabled()) {
          return [];
        }

        const d = mcpDefinition(dotnet(), serverDll());
        const definitions = [new Definition(d.label, d.command, d.args, {}, version)];
        if (HttpDefinition) {
          definitions.push(new HttpDefinition(docsMcp.label, vscode.Uri.parse(docsMcp.url)));
        }

        return definitions;
      },
    }),
  ];
}
