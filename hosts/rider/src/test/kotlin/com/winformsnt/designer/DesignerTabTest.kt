package com.winformsnt.designer

import com.intellij.openapi.fileEditor.FileEditorManager
import com.intellij.openapi.vfs.LocalFileSystem
import com.intellij.testFramework.fixtures.BasePlatformTestCase
import java.io.File

/** Open in WinForms NT Designer opens a tab that is the designer (in the IDE's test platform, without JCEF). */
class DesignerTabTest : com.intellij.testFramework.FileEditorManagerTestCase() {
    fun testTheDesignerOpensInATabOfItsOwn() {
        val folder = java.nio.file.Files.createTempDirectory("designer-tab").toFile()
        File(folder, "App.csproj").writeText("<Project Sdk=\"Microsoft.NET.Sdk\" />")
        File(folder, "OrdersView.cs").writeText("partial class OrdersView { }")
        File(folder, "OrdersView.Designer.cs").writeText("partial class OrdersView { private void InitializeComponent() { } }")
        val form = LocalFileSystem.getInstance().refreshAndFindFileByIoFile(File(folder, "OrdersView.cs"))!!

        val tab = DesignerVirtualFile(form)
        assertEquals("OrdersView · WinForms NT Designer", tab.name)
        // The IDE's real editor manager (a light test's opens text editors only).
        val editors = manager!!.openFile(tab, true)
        assertTrue("editors: ${editors.map { it.javaClass.name }}", editors.any { it is DesignerFileEditor })
        assertTrue(manager!!.isFileOpen(tab))
        manager!!.closeFile(tab)
    }
}

/** a ready designer page gets the form's documents that are not saved (after a restart: the unsaved changes). */
class UnsavedReloadsTest : BasePlatformTestCase() {
    fun testOnlyTheFormsUnsavedDocumentsAreSent() {
        val folder = java.nio.file.Files.createTempDirectory("designer-unsaved").toFile()
        try {
            fun file(name: String) = File(folder, name).apply { writeText("// $name on disk") }.let { LocalFileSystem.getInstance().refreshAndFindFileByIoFile(it)!! }
            val code = file("OrdersView.cs")
            val designer = file("OrdersView.Designer.cs")
            val other = file("Other.Designer.cs")
            val documents = com.intellij.openapi.fileEditor.FileDocumentManager.getInstance()
            // Open in the IDE, as on disk.
            assertNotNull(documents.getDocument(code))
            assertEquals(emptyList<String>(), unsavedReloads(code.path))

            for (changed in listOf(designer, other)) {
                val document = documents.getDocument(changed)!!
                com.intellij.openapi.command.WriteCommandAction.runWriteCommandAction(project) { document.setText("// ${changed.name} edited") }
            }

            val expected = listOf(Messages.reload(designer.path, "// OrdersView.Designer.cs edited"))
            assertEquals(expected, unsavedReloads(code.path))
            // The form is the same when it is named by its .Designer.cs.
            assertEquals(expected, unsavedReloads(designer.path))

            documents.saveAllDocuments()
            assertEquals(emptyList<String>(), unsavedReloads(code.path))
        } finally {
            folder.deleteRecursively()
        }
    }
}

/** the IDE's own designer is recognized (and hidden on forms); this plugin's editors and other editors are not. */
class IdeDesignerTest : BasePlatformTestCase() {
    private fun provider(typeId: String) = object : com.intellij.openapi.fileEditor.FileEditorProvider {
        override fun accept(project: com.intellij.openapi.project.Project, file: com.intellij.openapi.vfs.VirtualFile) = true
        override fun createEditor(project: com.intellij.openapi.project.Project, file: com.intellij.openapi.vfs.VirtualFile) = throw UnsupportedOperationException()
        override fun getEditorTypeId() = typeId
        override fun getPolicy() = com.intellij.openapi.fileEditor.FileEditorPolicy.PLACE_AFTER_DEFAULT_EDITOR
    }

    fun testTheIdesDesignerIsRecognized() {
        assertTrue(IdeDesigner.isOtherDesigner(provider("WinFormsDesignerEditor")))
        assertTrue(IdeDesigner.isOtherDesigner(provider("rider-designer")))
        assertFalse(IdeDesigner.isOtherDesigner(provider("text-editor")))
        assertFalse(IdeDesigner.isOtherDesigner(DesignerFileEditorProvider()))
        assertFalse(IdeDesigner.isOtherDesigner(DesignerTabEditorProvider()))
    }

    /** The startup step runs over the IDE's whole action list without failing (it is not run while the IDE starts). */
    fun testTheActionsAreCustomizedAfterStartupWithoutFailing() {
        IdeDesignerActions().customize(com.intellij.openapi.actionSystem.ActionManager.getInstance())
        assertNotNull(com.intellij.openapi.actionSystem.ActionManager.getInstance().getAction("WinFormsNT.OpenDesigner"))
    }

    fun testTheIdesOpenDesignerIsRecognized() {
        val other = object : com.intellij.openapi.actionSystem.AnAction("Open _Designer") {
            override fun actionPerformed(e: com.intellij.openapi.actionSystem.AnActionEvent) = Unit
        }
        assertTrue(IdeDesigner.isOtherOpenDesigner("RiderOpenDesigner", other))
        assertFalse(IdeDesigner.isOtherOpenDesigner("WinFormsNT.OpenDesigner", other))
        assertFalse(IdeDesigner.isOtherOpenDesigner("OpenDesignerSettings", object : com.intellij.openapi.actionSystem.AnAction("Designer Settings") {
            override fun actionPerformed(e: com.intellij.openapi.actionSystem.AnActionEvent) = Unit
        }))
    }
}
