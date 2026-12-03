package com.winformsnt.designer

import com.intellij.openapi.command.WriteCommandAction
import com.intellij.openapi.fileEditor.FileDocumentManager
import com.intellij.openapi.vfs.LocalFileSystem
import com.intellij.testFramework.fixtures.BasePlatformTestCase
import java.io.File

/**
 * the plan's platform test: a read-only file's edit is not written and a reload
 * is sent. In the IDE's test platform the question for a read-only file is answered "no" without a dialog.
 */
class RefusedEditTest : BasePlatformTestCase() {
    fun testAReadOnlyFilesEditIsNotWritten_AndAReloadIsSent() {
        val folder = java.nio.file.Files.createTempDirectory("designer-readonly").toFile()
        try {
            fun file(name: String, text: String) = File(folder, name).apply { writeText(text) }.let { LocalFileSystem.getInstance().refreshAndFindFileByIoFile(it)!! }
            val designer = file("OrdersView.Designer.cs", "0123456789")
            val code = file("OrdersView.cs", "abcdef")
            val documents = FileDocumentManager.getInstance()
            WriteCommandAction.runWriteCommandAction(project) { designer.isWritable = false }
            assertFalse(designer.isWritable)

            var debugging = false
            val host = IdeEditHost(project) { debugging }
            val posts = mutableListOf<String>()
            val log = mutableListOf<String>()
            val warnings = mutableListOf<String>()
            // The page's own spelling of the paths (the server's, on Windows with backslashes).
            val designerPath = File(folder, "OrdersView.Designer.cs").path
            val codePath = File(folder, "OrdersView.cs").path
            // The form's files, as the designer's editor gives them: the .resx does not exist and is not asked for.
            val gate = EditGate(host, Messages.formFiles(codePath))
            // Each later turn at once: the test is the UI thread.
            val changes = ChangeDrain(gate, host, { it() }, { posts.add(it) }, { log.add(it) }, { warnings.add(it) })
            assertTrue(host.exists(designerPath))
            assertFalse(host.exists(File(folder, "OrdersView.resx").path))

            // The first part of a change is of the writable file: the form's read-only file refuses it already (the
            // IDE is asked for all the form's files), so nothing is half made.
            changes.add(ClientMessage.SourceChanged(codePath, listOf(TextEdit(0, 0, "x"))))

            assertEquals("abcdef", documents.getDocument(code)!!.text)
            assertEquals(listOf(Messages.reload(codePath, "abcdef")), posts)
            assertEquals(listOf("The IDE did not apply the designer's change to OrdersView.cs: OrdersView.Designer.cs is read-only and was not made writable. The designer is set back to the IDE's text."), log)
            assertEquals(listOf("OrdersView.Designer.cs could not be changed in Rider: it is read-only, or it changed at the same moment. The designer's last change was undone."), warnings)

            // Its second part, of the read-only file itself: not written, sent back, and not told a second time.
            changes.add(ClientMessage.SourceChanged(designerPath, listOf(TextEdit(0, 1, "A"))))

            assertEquals("0123456789", documents.getDocument(designer)!!.text)
            assertEquals("0123456789", File(folder, "OrdersView.Designer.cs").readText())
            assertEquals(Messages.reload(designerPath, "0123456789"), posts.last())
            assertEquals(2, posts.size)
            assertEquals(1, warnings.size)

            // As one batch: neither file is written.
            val both = gate.apply(listOf(ClientMessage.SourceChanged(codePath, listOf(TextEdit(0, 1, "y"))), ClientMessage.SourceChanged(designerPath, listOf(TextEdit(0, 1, "A")))))
            assertFalse(both.applied)
            assertEquals(listOf(codePath, designerPath), both.rollBack)
            assertEquals("abcdef", documents.getDocument(code)!!.text)
            assertEquals("0123456789", documents.getDocument(designer)!!.text)

            // Writable again: the next change is applied, as one undo step, and is not echoed as the IDE's own change.
            WriteCommandAction.runWriteCommandAction(project) { designer.isWritable = true }
            changes.add(ClientMessage.SourceChanged(designerPath, listOf(TextEdit(0, 1, "A"), TextEdit(1, 2, "B"))))
            changes.add(ClientMessage.SourceChanged(codePath, listOf(TextEdit(0, 0, "x"))))
            assertEquals("AB23456789", documents.getDocument(designer)!!.text)
            assertEquals("xabcdef", documents.getDocument(code)!!.text)
            assertEquals(2, posts.size)
            assertEquals(0, host.applying)

            // While a .NET debug session runs nothing is written.
            debugging = true
            changes.add(ClientMessage.SourceChanged(designerPath, listOf(TextEdit(0, 1, "Z"))))
            assertEquals("AB23456789", documents.getDocument(designer)!!.text)
            assertEquals(Messages.reload(designerPath, "AB23456789"), posts.last())
            assertEquals("Read-only while debugging. The designer's last change was undone.", warnings.last())
        } finally {
            runCatching { File(folder, "OrdersView.Designer.cs").setWritable(true) }
            folder.deleteRecursively()
        }
    }

    /** The project's host state: no debug session, no build; a build's begin and end are told once each. */
    fun testTheHostStateTellsABuildsBeginAndEndOnce() {
        val host = project.getService(DesignerHost::class.java)
        val heard = mutableListOf<String>()
        project.messageBus.connect(testRootDisposable).subscribe(DesignerHostListener.TOPIC, object : DesignerHostListener {
            override fun buildingChanged(building: Boolean) {
                heard.add("building $building")
            }

            override fun debuggingChanged(debugging: Boolean) {
                heard.add("debugging $debugging")
            }
        })
        // Read from the debugger's sessions as they are: none runs.
        assertFalse(host.debugging)
        assertFalse(host.building)

        host.building(true)
        host.building(true)
        assertTrue(host.building)
        host.building(false)
        host.building(false)

        assertEquals(listOf("building true", "building false"), heard)
    }
}
