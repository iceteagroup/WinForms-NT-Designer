package com.winformsnt.designer

import com.google.gson.JsonElement
import com.google.gson.JsonObject
import com.google.gson.JsonParser
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test
import java.io.File

/**
 * The bridge's contract: the messages of shared/web-client/test/hostbridge.fixtures.json,
 * which the client's tests and the other hosts' read too. This plugin takes the client's valid messages it handles,
 * ignores every other, and writes its own messages as the fixtures have them.
 */
class BridgeFixturesTest {
    private class Fixture(val name: String, val valid: Boolean, val message: JsonElement) {
        val type: String? get() = (message as? JsonObject)?.get("type")?.takeIf { it.isJsonPrimitive && it.asJsonPrimitive.isString }?.asString
    }

    /** The client's messages this plugin handles. */
    private val handled = setOf("ready", "sourceChanged", "openFile", "openDesigner", "toolWindow", "tool", "addTool", "toolDrag", "viewReady", "timings", "selectionBounds", "buildProgress", "notice", "restart", "nativeDialog", "nativeDialogClosed", "saveRequested")

    /** The client's messages this plugin has no use for: ignored, as a type it does not know. */
    private val ignored = setOf("commandStates", "dirtyChanged", "noticeCleared", "toolDrop", "editorDialog", "editorDialogClosed", "editorDialogRoom")

    /**
     * The client's message this plugin does not handle, so ignores: diagnostics. Rider's
     * error views are its backend's.
     */
    private val notYet = setOf("diagnostics")

    /** The messages of a host this plugin never sends: toolDrop and editorDialog, VS Code's (the theme since D-393: its colors go with it). */
    private val notSent = setOf("toolDrop", "editorDialog")

    private fun fixtures(direction: String): List<Fixture> {
        var folder: File? = File("").absoluteFile
        while (folder != null && !File(folder, "shared/web-client/test/hostbridge.fixtures.json").isFile) {
            folder = folder.parentFile
        }

        assertTrue("shared/web-client/test/hostbridge.fixtures.json was not found above ${File("").absolutePath}.", folder != null)
        val all = JsonParser.parseString(File(folder, "shared/web-client/test/hostbridge.fixtures.json").readText(Charsets.UTF_8)).asJsonObject
        return all.getAsJsonArray(direction).map { it.asJsonObject }.map { Fixture(it.get("name").asString, it.get("valid").asBoolean, it.get("message")) }
    }

    /** The names of the colors the client reads from this host (themeKeys.rider). */
    private fun themeKeys(): List<String> {
        var folder: File? = File("").absoluteFile
        while (folder != null && !File(folder, "shared/web-client/test/hostbridge.fixtures.json").isFile) {
            folder = folder.parentFile
        }

        val all = JsonParser.parseString(File(folder, "shared/web-client/test/hostbridge.fixtures.json").readText(Charsets.UTF_8)).asJsonObject
        return all.getAsJsonObject("themeKeys").getAsJsonArray("rider").map { it.asString }
    }

    @Test
    fun theThemesColorsAreTheOnesThePageReads() {
        assertEquals(themeKeys().sorted(), ThemeColors.names.sorted())
    }

    @Test
    fun theThemesColorsAreReadByKeyAndWrittenAsHex() {
        val colors = ThemeColors.read { key ->
            when (key) {
                "Tree.selectionBackground" -> java.awt.Color(0x2e, 0x43, 0x6e)
                "ScrollBar.Transparent.thumbColor" -> java.awt.Color(255, 255, 255, 0x38)
                else -> null
            }
        }
        assertEquals(mapOf("ScrollBar.Transparent.thumbColor" to "#ffffff38", "Tree.selectionBackground" to "#2e436e"), colors)
        assertEquals(13, ThemeColors.fontSize(13f))
        assertEquals(13, ThemeColors.fontSize(12.6f))
        assertNull(ThemeColors.fontSize(0f))
        assertNull(ThemeColors.fontSize(Float.NaN))
        assertNull(ThemeColors.fontSize(72f))
        // The runtime scales for the screen (Windows, macOS): the font's size is CSS pixels. Where it does not, the
        // screen's scale is in the size and is taken out (the browser applies it itself).
        assertEquals(13, ThemeColors.fontPixels(13f, true, 1.5f))
        assertEquals(13, ThemeColors.fontPixels(19.5f, false, 1.5f))
        assertEquals(13, ThemeColors.fontPixels(13f, false, 1f))
        assertEquals(13, ThemeColors.fontPixels(13f, false, 0f))
        // The user's own scale (a larger IDE font) stays: it is the size the IDE is read at.
        assertEquals(16, ThemeColors.fontPixels(16.25f, true, 1f))
        assertEquals("{\"type\":\"theme\",\"theme\":\"dark\"}", Messages.theme("dark"))
        assertEquals("{\"type\":\"theme\",\"theme\":\"light\",\"colors\":{}}", Messages.theme("light", emptyMap(), "Inter", null))
        assertEquals(
            "{\"type\":\"theme\",\"theme\":\"dark\",\"colors\":{\"Tree.foreground\":\"#dfe1e5\"},\"font\":{\"family\":\"Inter\",\"size\":13}}",
            Messages.theme("dark", mapOf("Tree.foreground" to "#dfe1e5"), "Inter", 13),
        )
    }

    /** What the plugin reads from a valid message it handles. */
    private fun expected(m: JsonObject): ClientMessage = when (m.get("type").asString) {
        "ready" -> ClientMessage.Ready(m.get("documentId").asInt)
        "viewReady" -> ClientMessage.ViewReady
        "sourceChanged" -> ClientMessage.SourceChanged(
            m.get("path").asString,
            m.getAsJsonArray("edits").map { it.asJsonObject }.map { TextEdit(it.get("start").asInt, it.get("end").asInt, it.get("newText").asString) },
        )
        "openFile" -> ClientMessage.OpenFile(m.get("path").asString, m.get("line")?.asInt ?: 0, m.get("column")?.asInt ?: 0)
        "openDesigner" -> ClientMessage.OpenDesigner(m.get("path").asString)
        "toolWindow" -> ClientMessage.ShowToolWindow(m.get("panel").asString, m.get("toggle")?.asBoolean ?: false)
        "tool" -> ClientMessage.Tool(m.get("itemId").takeUnless { it.isJsonNull }?.asString)
        "addTool" -> ClientMessage.AddTool(m.get("itemId").asString)
        "toolDrag" -> ClientMessage.ToolDrag(m.get("itemId").asString, m.get("phase").asString)
        "timings" -> ClientMessage.Timings(m.get("documentId").asInt, m.get("openMs").asInt, m.get("firstFrameMs").asInt, m.get("protocolVersion")?.asInt, m.get("serverVersion")?.asString)
        "restart" -> ClientMessage.Restart
        "saveRequested" -> ClientMessage.SaveRequested
        "selectionBounds" -> ClientMessage.SelectionBounds(
            m.get("documentId").asInt, m.get("name").takeUnless { it.isJsonNull }?.asString, m.get("x").asInt, m.get("y").asInt, m.get("width").asInt, m.get("height").asInt,
        )
        "buildProgress" -> ClientMessage.BuildProgress(m.get("text").takeUnless { it.isJsonNull }?.asString, m.get("cancellable").asBoolean)
        "notice" -> ClientMessage.Notice(m.get("severity").asString, m.get("message").asString)
        "nativeDialog" -> ClientMessage.NativeDialog(m.get("handle").asLong)
        "nativeDialogClosed" -> ClientMessage.NativeDialogClosed(m.get("handle").asLong)
        else -> throw AssertionError("No expectation for ${m.get("type")}.")
    }

    @Test
    fun takesTheClientsValidMessagesItHandlesAndIgnoresTheOthers() {
        val fixtures = fixtures("toHost")
        assertTrue(fixtures.isNotEmpty())
        for (fixture in fixtures) {
            val taken = Messages.parse(fixture.message.toString())
            if (fixture.valid && fixture.type in handled) {
                assertEquals(fixture.name, expected(fixture.message.asJsonObject), taken)
            } else {
                assertNull(fixture.name, taken)
            }
        }
    }

    @Test
    fun everyTypeOfTheClientIsHandledOrIgnoredOnPurpose() {
        // A message added to the bridge fails here until this plugin handles it or says it does not.
        assertEquals((handled + ignored + notYet).sorted(), fixtures("toHost").filter { it.valid }.mapNotNull { it.type }.distinct().sorted())
    }

    @Test
    fun writesEveryValidMessageOfAHostAsTheFixturesHaveIt() {
        // Every message of a host: settings since step 15, readOnly and buildState since step 18,
        // the theme since D-393.
        val fixtures = fixtures("fromHost").filter { it.valid && it.type !in notSent }
        assertTrue(fixtures.isNotEmpty())
        for (fixture in fixtures) {
            val m = fixture.message.asJsonObject
            // A message added to the bridge fails here until this plugin writes it or says it does not.
            val written = when (fixture.type) {
                "reload" -> Messages.reload(m.get("path").asString, m.get("text").asString)
                "command" -> Messages.command(m.get("commandId").asString)
                "save" -> Messages.save()
                "active" -> Messages.active()
                "cancelBuild" -> Messages.cancelBuild()
                "tool" -> Messages.tool(m.get("itemId").takeUnless { it.isJsonNull }?.asString)
                "addTool" -> Messages.addTool(m.get("itemId").asString)
                "toolDrag" -> Messages.toolDrag(m.get("itemId").asString, m.get("phase").asString, m.get("x")?.asInt, m.get("y")?.asInt)
                "settings" -> Messages.settings(m.get("gridSize")?.asInt, m.get("snapToGrid")?.asBoolean, m.get("modernCode")?.asBoolean)!!
                "readOnly" -> Messages.readOnly(m.get("readOnly").asBoolean, m.get("reason")?.asString)
                "buildState" -> Messages.buildState(m.get("building").asBoolean)
                "theme" -> Messages.theme(
                    m.get("theme").asString,
                    m.getAsJsonObject("colors")?.entrySet()?.associate { it.key to it.value.asString },
                    m.getAsJsonObject("font")?.get("family")?.asString,
                    m.getAsJsonObject("font")?.get("size")?.asInt,
                )
                else -> throw AssertionError("This plugin has no writer for \"${fixture.type}\" (${fixture.name}).")
            }
            assertEquals(fixture.name, m, JsonParser.parseString(written))
        }
    }
}
