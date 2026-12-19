package com.winformsnt.designer

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test
import java.io.File

/** the start options, which servers a change restarts, the designer options. */
class OptionsTest {
    private val dll = File("server/winforms-nt-designer.dll")

    @Test
    fun theLogLevelIsOneOfTheServers() {
        assertEquals(listOf("trace", "debug", "information", "warning", "error", "none"), Options.LOG_LEVELS)
        assertEquals("debug", Options.logLevel("debug"))
        assertEquals("trace", Options.logLevel(" Trace "))
        assertEquals("information", Options.logLevel("verbose"))
        assertEquals("information", Options.logLevel(""))
        assertEquals("information", Options.logLevel(null))
    }

    @Test
    fun theConfigurationIsTheSettingElseTheIdesElseDebug() {
        assertEquals(Checked("Release"), Options.configuration("Release", "Debug"))
        assertEquals(Checked("Release"), Options.configuration(" Release ", null))
        // Empty is automatic: Rider's active configuration, where it is known.
        assertEquals(Checked("Staging"), Options.configuration("", "Staging"))
        assertEquals(Checked("Staging"), Options.configuration(null, " Staging "))
        assertEquals(Checked("Debug"), Options.configuration("", null))
        assertEquals(Checked("Debug"), Options.configuration("  ", ""))
    }

    @Test
    fun aNameTheServerWouldRefuseBuildsDebug_AndSaysSo() {
        val setting = Options.configuration("Debug Fast", "Release")
        assertEquals("Debug", setting.value)
        assertEquals("The build configuration 'Debug Fast' of the settings is not a configuration name (letters, digits, '.', '_' and '-'): the designer builds Debug.", setting.problem)
        val ide = Options.configuration("", "Debug Fast")
        assertEquals("Debug", ide.value)
        assertEquals("The IDE's active configuration 'Debug Fast' is not a name the designer server takes (letters, digits, '.', '_' and '-'): the designer builds Debug.", ide.problem)
        for (name in listOf("-bl", "..", ".hidden", "a;b", "Debug|AnyCPU")) {
            assertFalse(name, Options.isConfigurationName(name))
        }
        for (name in listOf("Debug", "Release-x64", "net10.0_Fast", "1")) {
            assertTrue(name, Options.isConfigurationName(name))
        }
    }

    @Test
    fun theLogFileIsAnAbsolutePathInAFolderThatExists() {
        val folders = mutableListOf<String>()
        val exists = { folder: String -> folders.add(folder); true }
        assertEquals(Checked<String?>(null), Options.logFile("", windows = true, exists))
        assertEquals(Checked<String?>(null), Options.logFile("   ", windows = false, exists))
        assertEquals(Checked<String?>(null), Options.logFile(null, windows = false, exists))
        assertEquals(Checked<String?>("C:\\logs\\designer.log"), Options.logFile(" C:\\logs\\designer.log ", windows = true, exists))
        assertEquals(Checked<String?>("C:/designer.log"), Options.logFile("C:/designer.log", windows = true, exists))
        assertEquals(Checked<String?>("\\\\host\\share\\designer.log"), Options.logFile("\\\\host\\share\\designer.log", windows = true, exists))
        assertEquals(Checked<String?>("/var/log/designer.log"), Options.logFile("/var/log/designer.log", windows = false, exists))
        assertEquals(Checked<String?>("/designer.log"), Options.logFile("/designer.log", windows = false, exists))
        assertEquals(listOf("C:\\logs", "C:/", "\\\\host\\share", "/var/log", "/"), folders)
    }

    @Test
    fun aLogFileThatCannotBePassedIsRefusedWithWhy() {
        val exists = { _: String -> true }
        fun refused(value: String, windows: Boolean, folderExists: (String) -> Boolean = exists): String {
            val checked = Options.logFile(value, windows, folderExists)
            assertNull(value, checked.value)
            return checked.problem!!
        }

        // A quote or a control character would end the argument on the server's command line.
        assertEquals("The log file of the settings has a quote or a control character: the designer servers write no log file.", refused("C:\\logs\\a\".log", true))
        assertTrue(refused("/var/log/a.log\n", false).contains("a quote or a control character"))
        assertTrue(refused("/var/log/a\tb.log", false).contains("a quote or a control character"))
        // The servers run in the IDE's folder: a relative path is nobody's choice.
        assertEquals("The log file 'designer.log' of the settings is not an absolute path: the designer servers write no log file.", refused("designer.log", false))
        assertTrue(refused("logs\\designer.log", true).contains("is not an absolute path"))
        // Without its drive or share it is another file on each drive.
        assertTrue(refused("\\logs\\designer.log", true).contains("is not an absolute path"))
        assertTrue(refused("C:designer.log", true).contains("is not an absolute path"))
        assertTrue(refused("C:\\logs\\designer.log", false).contains("is not an absolute path"))
        // The server does not create the folder and would end before it listens.
        assertEquals("The log file '/missing/designer.log' of the settings: its folder does not exist. The designer servers write no log file.", refused("/missing/designer.log", false) { false })
        assertEquals("The log file '/var/log/' of the settings: it names no file. The designer servers write no log file.", refused("/var/log/", false))
    }

    @Test
    fun theLogFilesFolderIsLookedForOnThisMachine() {
        val folder = java.nio.file.Files.createTempDirectory("designer-options").toFile()
        try {
            val file = File(folder, "designer.log").path
            assertEquals(Checked<String?>(file), Options.logFile(file))
            assertTrue(Options.logFile(File(File(folder, "missing"), "designer.log").path).problem!!.contains("its folder does not exist"))
        } finally {
            folder.deleteRecursively()
        }
    }

    @Test
    fun theCommandLineHasTheLogOptionsOnlyWhenTheyAreNotTheServersDefaults() {
        val csproj = File("App.csproj")
        val plain = listOf(dll.path, "--host", "rider", "--port", "0", "--project", "App.csproj", "--configuration", "Debug", "--parent-pid", "42", "--dialogs", "native")
        // Without options the command line is the one of before.
        assertEquals(plain, Options.arguments(StartOptions(dll), csproj, 42))
        assertEquals(plain, Options.arguments(StartOptions(dll, logLevel = "information"), csproj, 42))
        assertEquals(
            listOf(dll.path, "--host", "rider", "--port", "0", "--project", "App.csproj", "--configuration", "Release", "--parent-pid", "42", "--dialogs", "native", "--mcp", "--log-level", "trace", "--log", "C:\\logs\\my designer.log"),
            Options.arguments(StartOptions(dll, "Release", mcp = true, logLevel = "trace", logFile = "C:\\logs\\my designer.log"), csproj, 42),
        )
        assertEquals(plain + listOf("--log-level", "none"), Options.arguments(StartOptions(dll, logLevel = "none"), csproj, 42))
    }

    @Test
    fun aChangeOfAStartOptionRestartsTheServersItConcerns_AndNothingElse() {
        val started = StartOptions(dll, "Debug", mcp = false, logLevel = "information", logFile = null)
        val servers = mapOf("A.csproj" to started, "B.csproj" to started.copy(configuration = "Release"))
        assertEquals(emptyList<String>(), Options.restartPlan(mapOf("A.csproj" to started), started.copy()))
        // Configuration names compare without case.
        assertEquals(emptyList<String>(), Options.restartPlan(mapOf("A.csproj" to started), started.copy(configuration = "debug")))
        assertEquals(listOf("B.csproj"), Options.restartPlan(servers, started))
        assertEquals(listOf("A.csproj"), Options.restartPlan(servers, started.copy(configuration = "Release")))
        for (wanted in listOf(started.copy(mcp = true), started.copy(logLevel = "debug"), started.copy(logFile = "/var/log/d.log"), started.copy(dll = File("other.dll")))) {
            assertEquals("$wanted", listOf("A.csproj"), Options.restartPlan(mapOf("A.csproj" to started), wanted))
        }
        assertEquals(emptyList<String>(), Options.restartPlan(emptyMap(), started))
    }

    @Test
    fun theReasonOfARestartNamesWhatChanged() {
        val started = StartOptions(dll)
        assertEquals("the configuration is now Release", Options.restartReason(started, started.copy(configuration = "Release")))
        assertEquals("the MCP tools are now on", Options.restartReason(started, started.copy(mcp = true)))
        assertEquals("the MCP tools are now off", Options.restartReason(started.copy(mcp = true), started))
        assertEquals("the log level is now debug", Options.restartReason(started, started.copy(logLevel = "debug")))
        // A path is the user's: not in the reason.
        assertEquals("the log file changed", Options.restartReason(started, started.copy(logFile = "/var/log/d.log")))
        assertEquals("the log file is now off", Options.restartReason(started.copy(logFile = "/var/log/d.log"), started))
        assertEquals("the server's file changed", Options.restartReason(started, started.copy(dll = File("other.dll"))))
        assertEquals("the configuration is now Release, the log level is now trace", Options.restartReason(started, started.copy(configuration = "Release", logLevel = "trace")))
    }

    @Test
    fun theDesignerOptionsAreWithinTheirBounds_AndAChangeSendsOnlyWhatChanged() {
        assertEquals(DesignerOptions(8, false), DesignerOptions())
        assertEquals(DesignerOptions(16, true), Options.designerOptions(16, true))
        assertEquals(DesignerOptions(2, false), Options.designerOptions(0, false))
        assertEquals(DesignerOptions(200, false), Options.designerOptions(1000, false))

        val before = DesignerOptions(8, false)
        assertNull(Options.settingsChange(before, before.copy()))
        assertEquals("""{"type":"settings","gridSize":16}""", Options.settingsChange(before, before.copy(gridSize = 16)))
        assertEquals("""{"type":"settings","snapToGrid":true}""", Options.settingsChange(before, before.copy(snapToGrid = true)))
        assertEquals("""{"type":"settings","gridSize":4,"snapToGrid":true}""", Options.settingsChange(before, DesignerOptions(4, true)))
        assertEquals("""{"type":"settings","modernCode":false}""", Options.settingsChange(before, before.copy(modernCode = false)))
    }

    @Test
    fun theLogsLinesSayTimesAndNamesNeverPaths() {
        assertEquals("The designer server for App.csproj started in 412 ms (port 5123, Debug).", Options.startedText("App.csproj", 412, 5123, StartOptions(dll)))
        assertEquals(
            "The designer server for App.csproj started in 9 ms (port 1, Release, log level trace).",
            Options.startedText("App.csproj", 9, 1, StartOptions(dll, "Release", logLevel = "trace", logFile = "/var/log/d.log")),
        )
        assertEquals("Form1.cs: opened in 412 ms, first frame after 468 ms.", Options.timingsText("Form1.cs", 412, 468))
        // With the page's connection, which its status line said; a version's characters only.
        assertEquals("Form1.cs: opened in 412 ms, first frame after 468 ms. Connected: protocol v19, server 0.1.300.", Options.timingsText("Form1.cs", 412, 468, 19, "0.1.300"))
        assertEquals("Form1.cs: opened in 1 ms, first frame after 2 ms. Connected: protocol v19, server 1?x.", Options.timingsText("Form1.cs", 1, 2, 19, "1\nx"))
        assertEquals("The designer server for App.csproj ended after it was stopped (exit code 1).", Options.stoppedText("App.csproj", 1))
        // A restart is said with what goes with it: a build the server runs is stopped too.
        assertEquals(
            "Restarting the designer server for App.csproj: the configuration is now Release. It is stopped with the processes it started (a build it runs is stopped too); the form's unsaved changes stay in the IDE.",
            Options.restartingText("App.csproj", "the configuration is now Release"),
        )
        assertEquals("Starting the designer for App.csproj again: the log level is now debug...", Options.restartingStatus("App.csproj", "the log level is now debug"))
    }

    @Test
    fun aProblemIsSaidOncePerValue() {
        val said = mutableListOf<String>()
        val once = SaidOnce { said.add(it) }
        once.say("a")
        once.say("a")
        once.say(null)
        once.say(null)
        once.say("a")
        once.say("b")
        assertEquals(listOf("a", "a", "b"), said)
    }
}
