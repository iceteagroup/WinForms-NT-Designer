package com.winformsnt.designer

import com.intellij.openapi.actionSystem.ActionUpdateThread
import com.intellij.openapi.actionSystem.AnAction
import com.intellij.openapi.actionSystem.AnActionEvent
import com.intellij.openapi.actionSystem.CommonDataKeys
import com.intellij.openapi.fileEditor.FileEditorManager

/** Opens the current form in the WinForms NT designer. */
class OpenDesignerAction : AnAction() {
    override fun getActionUpdateThread() = ActionUpdateThread.BGT

    override fun update(e: AnActionEvent) {
        val file = e.getData(CommonDataKeys.VIRTUAL_FILE)?.let { (it as? DesignerVirtualFile)?.form ?: it }
        e.presentation.isEnabledAndVisible = e.project != null && file != null && Messages.isWinFormsNTForm(file.path)
    }

    /**
     * Opens the designer as a tab of its own ("Form1 · WinForms NT Designer"), or shows the one already open: Rider may not
     * offer the designer as a tab of the form's file, where it has its own WinForms designer.
     */
    override fun actionPerformed(e: AnActionEvent) {
        val project = e.project ?: return
        val selected = e.getData(CommonDataKeys.VIRTUAL_FILE) ?: return
        open(project, (selected as? DesignerVirtualFile)?.form ?: selected)
    }

    companion object {
    /** Opens a form's designer tab, or shows the one already open (the action, and an agent's open_document). */
    fun open(project: com.intellij.openapi.project.Project, form: com.intellij.openapi.vfs.VirtualFile) {
        val manager = FileEditorManager.getInstance(project)
        val open = manager.openFiles.filterIsInstance<DesignerVirtualFile>().firstOrNull { it.form == form }
        try {
            val tab = open ?: DesignerVirtualFile(form)
            manager.openFile(tab, true)
            // The IDE may open the editor later (the call can return before it is made): checked once it has had time.
            com.intellij.util.Alarm(com.intellij.util.Alarm.ThreadToUse.SWING_THREAD, project).addRequest({
                if (!project.isDisposed && manager.getEditors(tab).none { it is DesignerFileEditor }) {
                    // Rider did not open the tab: the designer opens in a window of its own, and says why.
                    val shown = manager.getEditors(tab).joinToString { it.javaClass.name }.ifEmpty { "none" }
                    val why = "Rider opened no designer tab for ${form.name} (editors: $shown; ${TabDiagnostics.describe()}). The designer opened in a window of its own."
                    com.intellij.openapi.diagnostic.Logger.getInstance("WinFormsNT.Designer").warn("WinForms NT Designer: $why", TabDiagnostics.error)
                    manager.closeFile(tab)
                    DesignerWindow.open(project, form)
                    com.intellij.notification.Notification("WinForms NT Designer", "WinForms NT Designer", why, com.intellij.notification.NotificationType.WARNING).notify(project)
                }
            }, 3000)
        } catch (e: Throwable) {
            com.intellij.openapi.diagnostic.Logger.getInstance("WinFormsNT.Designer").warn("WinForms NT Designer: opening ${form.path} failed", e)
            com.intellij.openapi.ui.Messages.showErrorDialog(project, "The designer could not open ${form.name}:\n$e\n\nHelp > Show Log has the details (search for WinForms NT Designer).", "WinForms NT Designer")
        }
    }
    }
}

/** A designer command (for keymaps): runs in the selected Designer tab. */
sealed class DesignerCommandAction(private val commandId: String) : AnAction() {
    override fun getActionUpdateThread() = ActionUpdateThread.EDT

    private fun designer(e: AnActionEvent): DesignerFileEditor? =
        e.project?.let { FileEditorManager.getInstance(it).selectedEditor as? DesignerFileEditor }

    override fun update(e: AnActionEvent) {
        e.presentation.isEnabled = designer(e) != null
    }

    override fun actionPerformed(e: AnActionEvent) {
        designer(e)?.post(Messages.command(commandId))
    }

    class Undo : DesignerCommandAction("edit.undo")
    class Redo : DesignerCommandAction("edit.redo")
    class Delete : DesignerCommandAction("edit.delete")
    class SelectAll : DesignerCommandAction("edit.selectAll")
    class RewriteModern : DesignerCommandAction("code.rewriteModern")
    class RewriteModernShort : DesignerCommandAction("code.rewriteModernShort")
}

/**
 * Copies the MCP client configuration of the selected designer's server: paste it into the MCP
 * settings of Copilot or another client. The server must have been started with the MCP setting on.
 */
class CopyMcpConfigurationAction : AnAction() {
    override fun getActionUpdateThread() = ActionUpdateThread.EDT

    private fun designer(e: AnActionEvent): DesignerFileEditor? =
        e.project?.let { FileEditorManager.getInstance(it).selectedEditor as? DesignerFileEditor }

    override fun update(e: AnActionEvent) {
        e.presentation.isEnabled = designer(e)?.server != null
    }

    override fun actionPerformed(e: AnActionEvent) {
        val server = designer(e)?.server ?: return
        if (!server.mcp) {
            com.intellij.openapi.ui.Messages.showInfoMessage(
                e.project,
                "Turn on \"Serve the MCP tools\" in Settings > Tools > WinForms NT Designer: the designer server was started without them, and starts again with them when the setting is applied.",
                "WinForms NT Designer",
            )
            return
        }

        com.intellij.openapi.ide.CopyPasteManager.getInstance().setContents(
            java.awt.datatransfer.StringSelection(Messages.mcpConfiguration(server.project, server.port, server.token)),
        )
    }
}
