package com.winformsnt.designer

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test
import java.io.File

class MessagesTest {
    @Test
    fun parsesTheClientsMessages() {
        val changed = Messages.parse("""{"type":"sourceChanged","documentId":1,"path":"/p/F.Designer.cs","edits":[{"start":3,"end":5,"newText":"ab"}]}""")
        assertEquals(ClientMessage.SourceChanged("/p/F.Designer.cs", listOf(TextEdit(3, 5, "ab"))), changed)
        assertEquals(ClientMessage.Ready(4), Messages.parse("""{"type":"ready","documentId":4}"""))
        assertEquals(ClientMessage.OpenFile("/p/F.cs", 12), Messages.parse("""{"type":"openFile","path":"/p/F.cs","line":12}"""))
        assertEquals(ClientMessage.OpenFile("/p/F.Designer.cs", 0), Messages.parse("""{"type":"openFile","path":"/p/F.Designer.cs"}"""))
        assertEquals(ClientMessage.Tool("System.Windows.Forms.Button"), Messages.parse("""{"type":"tool","itemId":"System.Windows.Forms.Button"}"""))
        assertEquals(ClientMessage.Tool(null), Messages.parse("""{"type":"tool","itemId":null}"""))
        assertNull(Messages.parse("""{"type":"tool","itemId":3}"""))
        assertEquals(ClientMessage.ShowToolWindow("properties"), Messages.parse("""{"type":"toolWindow","panel":"properties"}"""))
        assertEquals(ClientMessage.AddTool("System.Windows.Forms.Button"), Messages.parse("""{"type":"addTool","itemId":"System.Windows.Forms.Button"}"""))
        assertEquals("""{"type":"addTool","itemId":"System.Windows.Forms.Button"}""", Messages.addTool("System.Windows.Forms.Button"))
        assertNull(Messages.parse("""{"type":"toolWindow","panel":"terminal"}"""))
        assertEquals(ClientMessage.Timings(4, 412, 468), Messages.parse("""{"type":"timings","documentId":4,"openMs":412,"firstFrameMs":468}"""))
        assertNull(Messages.parse("""{"type":"timings","documentId":4,"openMs":412}"""))
        assertNull(Messages.parse("""{"type":"eval","code":"1"}"""))
        assertNull(Messages.parse("not json"))
    }

    @Test
    fun appliesEditsInOrder() {
        assertEquals("a-XY-d", Messages.apply("abcd", listOf(TextEdit(1, 3, "-XYZ-"), TextEdit(4, 5, ""))))
    }

    @Test
    fun writesTheHostsMessages() {
        assertEquals("""{"type":"reload","path":"/p/F.cs","text":"x\n\"y\""}""", Messages.reload("/p/F.cs", "x\n\"y\""))
        assertEquals("""{"type":"command","commandId":"edit.undo"}""", Messages.command("edit.undo"))
        assertEquals("""{"type":"save"}""", Messages.save())
        assertEquals("""{"type":"settings","gridSize":8,"snapToGrid":false}""", Messages.settings(8, false))
        assertEquals("""{"type":"settings","gridSize":16}""", Messages.settings(16, null))
        assertEquals("""{"type":"settings","snapToGrid":true}""", Messages.settings(null, true))
        assertEquals("""{"type":"settings","modernCode":false}""", Messages.settings(null, null, false))
        // The bridge refuses a settings message without a member: none is written.
        assertNull(Messages.settings(null, null))
        assertEquals("""{"type":"readOnly","readOnly":true,"reason":"Read-only while debugging."}""", Messages.readOnly(true, "Read-only while debugging."))
        assertEquals("""{"type":"readOnly","readOnly":false}""", Messages.readOnly(false))
        assertEquals("""{"type":"buildState","building":true}""", Messages.buildState(true))
        assertEquals("""{"type":"buildState","building":false}""", Messages.buildState(false))
        assertEquals("""{"type":"tool","itemId":"System.Windows.Forms.Button"}""", Messages.tool("System.Windows.Forms.Button"))
        assertEquals("http://127.0.0.1:5000/?view=properties&attach=7&host=rider&status=host&theme=dark#token=t0k", Messages.toolWindowUrl(5000, "properties", 7, "dark", "t0k"))
    }

    @Test
    fun opensOnlyTheProjectsOwnFiles() {
        val project = java.nio.file.Files.createTempDirectory("designer").toFile()
        try {
            assertEquals(java.io.File(project, "F.Designer.cs").canonicalFile, Messages.projectFile(project, java.io.File(project, "F.Designer.cs").path))
            assertEquals(java.io.File(project, "Forms/G.cs").canonicalFile, Messages.projectFile(project, "Forms/G.cs"))
            assertNull(Messages.projectFile(project, "../secret.txt"))
            assertNull(Messages.projectFile(project, project.path))
        } finally {
            project.deleteRecursively()
        }
    }

    @Test
    fun knowsAFormsFilesAndTheServersPort() {
        assertEquals(listOf("/p/F.cs", "/p/F.Designer.cs", "/p/F.resx"), Messages.formFiles("/p/F.Designer.cs"))
        assertEquals("/p/F.Designer.xaml", Messages.designFiles("/p/F.cs").last())
        assertEquals(5123, Messages.port("""{"port":5123,"url":"http://127.0.0.1:5123/"}"""))
        assertTrue(runCatching { Messages.port("""{"url":"x"}""") }.isFailure)
    }

    @Test
    fun tellsAFormsCultureFilesByTheirNamesShape() {
        assertTrue(Messages.isCultureFile("/p/F.Designer.cs", "/p/F.it.resx"))
        assertTrue(Messages.isCultureFile("C:/p/F.cs", "c:\\P\\f.PT-br.RESX"))
        assertTrue(Messages.isCultureFile("/p/F.cs", "/p/F.zh-Hans-CN.resx"))
        // The neutral file, another form's, another folder's, and names that have no culture's shape.
        for (other in listOf("/p/F.resx", "/p/G.it.resx", "/q/F.it.resx", "/p/F.backup.resx", "/p/F.i.resx", "/p/F.it.txt", "/p/F.it.de.resx", "/p/F..resx")) {
            assertTrue(other, !Messages.isCultureFile("/p/F.cs", other))
        }
        // Followed as the form's own: its three files and its culture files, not another file of its class.
        assertTrue(Messages.isFollowed("/p/F.cs", "/p/F.resx"))
        assertTrue(Messages.isFollowed("/p/F.cs", "/p/F.it.resx"))
        // In another case only where the file system has none.
        assertEquals(Messages.fileKey("/p/F") == Messages.fileKey("/p/f"), Messages.isFollowed("/p/F.cs", "/p/f.designer.cs"))
        assertTrue(Messages.isFollowed("C:/p/F.cs", "c:\\P\\f.designer.cs"))
        assertFalse(Messages.fileKey("/p/Form1.cs", ignoreCase = false) == Messages.fileKey("/p/form1.cs", ignoreCase = false))
        assertEquals(Messages.fileKey("/p/form1.cs", ignoreCase = true), Messages.fileKey("/p/Form1.cs", ignoreCase = true))
        assertTrue(!Messages.isFollowed("/p/F.cs", "/p/F.Keys.cs"))
    }

    @Test
    fun listsTheCultureFilesOnDisk() {
        val root = java.nio.file.Files.createTempDirectory("winforms-nt-rider-cultures").toFile()
        try {
            val form = File(root, "Form1.cs").path
            assertEquals(emptyList<String>(), Messages.cultureFiles(form))
            for (name in listOf("Form1.resx", "Form1.pt-BR.resx", "Form1.it.resx", "Form1.backup.resx", "Form2.it.resx")) File(root, name).writeText("")
            assertEquals(listOf(File(root, "Form1.it.resx").path, File(root, "Form1.pt-BR.resx").path), Messages.cultureFiles(form))
        } finally {
            root.deleteRecursively()
        }
    }

    @Test
    fun writesTheMcpConfiguration() {
        val json = com.google.gson.JsonParser.parseString(Messages.mcpConfiguration(File("/work/App/App.csproj"), 5123, "abc")).asJsonObject
        val server = json.getAsJsonObject("servers").getAsJsonObject("winforms-nt-designer-app")
        assertEquals("http", server.get("type").asString)
        assertEquals("http://127.0.0.1:5123/mcp", server.get("url").asString)
        assertEquals("Bearer abc", server.getAsJsonObject("headers").get("Authorization").asString)
    }

    @Test
    fun findsTheProjectsWithForms() {
        val folder = java.nio.file.Files.createTempDirectory("prewarm").toFile()
        val app = File(folder, "App").apply { mkdirs() }
        // Only winforms-nt projects are prewarmed: App references it, Lib does not.
        File(app, "App.csproj").writeText("<Project><PropertyGroup><ReferencesWinFormsNT>true</ReferencesWinFormsNT></PropertyGroup></Project>")
        File(app, "MainForm.cs").writeText("")
        File(app, "MainForm.Designer.cs").writeText("")
        File(app, "obj").mkdirs()
        File(File(app, "obj"), "Ignored.Designer.cs").writeText("")
        val lib = File(folder, "Lib").apply { mkdirs() }
        File(lib, "Lib.csproj").writeText("<Project />")
        File(lib, "Helper.cs").writeText("")
        assertEquals(listOf(File(app, "App.csproj").path), DesignerPrewarm.projectsWithForms(folder, 3).map { it.path })
    }

    /** the wording of a stopped or failed designer, as in Visual Studio. */
    @Test
    fun saysWhatHappenedToTheServer() {
        assertEquals("Restart the designer", Messages.RESTART)
        assertEquals(
            "The designer server stopped unexpectedly (exit code 7). The form's unsaved changes are kept; the IDE's log (Help > Show Log) may say why.",
            Messages.stoppedText(7),
        )
        assertEquals(
            "The designer server stopped unexpectedly. The form's unsaved changes are kept; the IDE's log (Help > Show Log) may say why.",
            Messages.stoppedText(null),
        )
        assertEquals("The designer could not start: no dotnet", Messages.startFailedText(IllegalStateException("no dotnet")))
        assertEquals("The designer could not start: java.lang.IllegalStateException", Messages.startFailedText(IllegalStateException()))
    }

    /** a form's parts found as the server finds them beside each other. */
    @Test
    fun `form files are found as the server finds them`() {
        val folder = java.nio.file.Files.createTempDirectory("winforms-nt-rider-parts").toFile()
        try {
            fun at(name: String, text: String): String = File(folder, name).also { it.writeText(text) }.path
            val main = at("Parts.cs", "public partial class Parts : Form { }")
            val layout = at("Parts.Layout.cs", "partial class Parts { private void InitializeComponent() { } }")
            val expected = listOf(main, layout, File(folder, "Parts.resx").path)
            assertEquals(expected, Messages.formFiles(main))
            assertEquals(expected, Messages.formFiles(layout))
            assertTrue(Messages.isCultureFile(layout, File(folder, "Parts.de.resx").path))
            assertFalse(Messages.isCultureFile(layout, File(folder, "Parts.Layout.de.resx").path))

            val one = at("One.cs", "class One : Form { void InitializeComponent() { } }")
            assertEquals(listOf(one, one, File(folder, "One.resx").path), Messages.formFiles(one))

            val lower = at("Lower.cs", "partial class Lower : Form { }")
            val lowerDesigner = at("Lower.designer.cs", "partial class Lower { }")
            assertEquals(listOf(lower, lowerDesigner), Messages.formFiles(lower).take(2))
            assertEquals(listOf(lower, lowerDesigner), Messages.formFiles(lowerDesigner).take(2))
        } finally {
            folder.deleteRecursively()
        }
    }

    /** a VB form's .vb, .Designer.vb and .resx, and its .vbproj. */
    @Test
    fun `a VB form and its vbproj are found`() {
        val folder = java.nio.file.Files.createTempDirectory("winforms-nt-rider-vb").toFile()
        try {
            fun at(name: String, text: String): String = File(folder, name).also { it.writeText(text) }.path
            val code = at("Form1.vb", "Public Class Form1\nEnd Class")
            val designer = at("Form1.Designer.vb", "Partial Class Form1\n  Private Sub InitializeComponent()\n  End Sub\nEnd Class")
            val expected = listOf(code, designer, File(folder, "Form1.resx").path)
            assertEquals(expected, Messages.formFiles(code))
            assertEquals(expected, Messages.formFiles(designer))
            assertTrue(Messages.isDesignable(code))
            assertTrue(Messages.isDesignable(designer))
            assertEquals(designer, Messages.designerFileOf(code))

            val main = at("Parts.vb", "Public Class Parts\nEnd Class")
            val layout = at("Parts.Layout.vb", "Partial Class Parts\n  private sub initializeComponent()\n  End Sub\nEnd Class")
            assertEquals(listOf(main, layout), Messages.formFiles(main).take(2))
            assertFalse(Messages.isDesignable(at("Module1.vb", "Module Module1\nEnd Module")))

            assertNull(Messages.findProject(code)?.takeIf { it.parentFile == folder })
            val vbproj = File(folder, "App.vbproj").apply { writeText("<Project/>") }
            assertEquals(vbproj, Messages.findProject(code))
            val csproj = File(folder, "App.csproj").apply { writeText("<Project/>") }
            assertEquals(csproj, Messages.findProject(code))
        } finally {
            folder.deleteRecursively()
        }
    }

    /** a part named otherwise, one file, a class built in code, a control; not a plain class. */
    @Test
    fun `designable text is InitializeComponent or a form, user control or control class`() {
        assertTrue(Messages.designableText("partial class Parts { private void InitializeComponent() { } }"))
        assertTrue(Messages.designableText("public class CodeFirst : System.Windows.Forms.Form { }"))
        assertTrue(Messages.designableText("public class Rating : Control { }"))
        assertTrue(Messages.designableText("public class Panel1 : global::System.Windows.Forms.UserControl { }"))
        assertFalse(Messages.designableText("public class Model : INotifyPropertyChanged { }"))
        assertFalse(Messages.designableText("static class Helpers { static void Initialize() { } }"))
    }

    @Test
    fun claimsOnlyTheFormsOfWinFormsNTProjects() {
        val root = kotlin.io.path.createTempDirectory("projectkind").toFile()
        try {
            fun project(name: String, body: String): File {
                val folder = File(root, name).apply { mkdirs() }
                File(folder, "$name.csproj").writeText("""<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup>$body</PropertyGroup></Project>""")
                File(folder, "Form1.cs").writeText("partial class Form1 : Form { }")
                File(folder, "Form1.Designer.cs").writeText("partial class Form1 { void InitializeComponent() { } }")
                return File(folder, "Form1.cs")
            }
            val nt = project("Nt", "<ReferencesWinFormsNT>true</ReferencesWinFormsNT>")
            val stock = project("Ms", "<UseWindowsForms>true</UseWindowsForms>")
            val restored = project("Restored", "")
            assertTrue(Messages.isWinFormsNTForm(nt.path))
            assertFalse(Messages.isWinFormsNTForm(stock.path))
            assertFalse(Messages.isWinFormsNTForm(restored.path))
            // The restored assets name the package: read again once they change.
            File(restored.parentFile, "obj").mkdirs()
            File(restored.parentFile, "obj/project.assets.json").apply {
                writeText("""{"libraries":{"WinFormsNT/1.0.0":{}}}""")
                setLastModified(System.currentTimeMillis() + 5000)
            }
            assertTrue(Messages.isWinFormsNTForm(restored.path))
            assertFalse(Messages.isWinFormsNTForm(File(root, "Nt/Missing.txt").path))
        } finally {
            root.deleteRecursively()
        }
    }
}
