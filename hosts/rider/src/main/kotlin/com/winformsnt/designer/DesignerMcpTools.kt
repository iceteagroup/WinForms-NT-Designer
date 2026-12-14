// The designer's MCP tools in the IDE's own MCP server (2025.2 and later, where the MCP Server plugin is): AI Assistant,
// Junie and the agents connected to the IDE's MCP server get the winforms_* tools without a configuration. Registered by
// winforms-nt-mcp.xml, which the IDE loads only with that plugin; the forwarding is McpBridge's, the IDE's objects are
// made by McpServerApi.
package com.winformsnt.designer

import com.google.gson.JsonParser
import com.intellij.mcpserver.McpTool
import com.intellij.mcpserver.McpToolCallResult
import com.intellij.mcpserver.McpToolDescriptor
import com.intellij.mcpserver.McpToolsProvider
import com.intellij.openapi.diagnostic.logger
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.currentCoroutineContext
import kotlinx.coroutines.withContext
import kotlinx.serialization.json.JsonObject

class DesignerMcpTools : McpToolsProvider {
    override fun getTools(): List<McpTool> = try {
        val api = api()
        BRIDGE.tools().map { ForwardedTool(it, api.descriptor(it)) }
    } catch (e: Exception) {
        LOG.warn("WinForms NT Designer: the designer's MCP tools are not listed in the IDE's MCP server", e)
        emptyList()
    } catch (e: LinkageError) {
        LOG.warn("WinForms NT Designer: the designer's MCP tools are not listed in the IDE's MCP server", e)
        emptyList()
    }

    /** One designer tool: its name, description and schema are the designer server's; a call goes to the server. */
    private class ForwardedTool(private val tool: BridgedTool, private val made: Any) : McpTool {
        override val descriptor: McpToolDescriptor get() = made as McpToolDescriptor

        override suspend fun call(args: JsonObject): McpToolCallResult {
            val api = api()
            val folder = api.project(currentCoroutineContext())?.basePath
            val result = withContext(Dispatchers.IO) {
                BRIDGE.call(tool.name, JsonParser.parseString(args.toString()).asJsonObject, folder)
            }
            return api.result(result.texts, result.isError) as McpToolCallResult
        }
    }

    companion object {
        private val LOG = logger<DesignerMcpTools>()

        private val BRIDGE = McpBridge(
            "winforms",
            "WinForms NT",
            "Open a form in the WinForms NT designer with \"Serve the MCP tools\" on (Settings > Tools > WinForms NT Designer), then call the tool again.",
            bundledTools = { DesignerMcpTools::class.java.getResource("/mcp/tools.json")?.readText() },
        )

        private fun api() = McpServerApi(McpToolsProvider::class.java.classLoader, "winformsnt", "WinForms NT Designer")
    }
}
