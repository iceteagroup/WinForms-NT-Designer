// The IDE's own WinForms designer (Rider's), replaced by this one on forms: its editor tab on a form's file is
// hidden, and its Open Designer action (and the shortcut bound to it) opens this designer. A setting turns it off.
package com.winformsnt.designer

import com.intellij.openapi.actionSystem.ActionManager
import com.intellij.openapi.actionSystem.AnAction
import com.intellij.openapi.actionSystem.AnActionEvent
import com.intellij.openapi.actionSystem.Constraints
import com.intellij.openapi.actionSystem.DefaultActionGroup
import com.intellij.openapi.actionSystem.ex.ActionManagerEx
import com.intellij.openapi.application.ApplicationManager
import com.intellij.openapi.diagnostic.Logger
import com.intellij.openapi.startup.ProjectActivity
import com.intellij.openapi.fileEditor.FileEditorProvider
import com.intellij.openapi.fileEditor.impl.FileEditorProviderSuppressor
import com.intellij.openapi.project.Project
import com.intellij.openapi.vfs.VirtualFile

private val LOG = Logger.getInstance("WinFormsNT.Designer")

object IdeDesigner {
    /** Whether a file editor provider is another WinForms designer (not this plugin's, not a text or code editor). */
    fun isOtherDesigner(provider: FileEditorProvider): Boolean {
        if (provider is DesignerFileEditorProvider || provider is DesignerTabEditorProvider) return false
        val id = provider.editorTypeId.lowercase()
        val type = provider.javaClass.name
        return "winforms" in id || "designer" in id || (!type.startsWith("com.winformsnt.") && "winforms" in type.lowercase())
    }

    /** Whether an action is the IDE's own "Open Designer" (by its text, as its id is the IDE's). */
    fun isOtherOpenDesigner(id: String, action: AnAction): Boolean =
        !id.startsWith("WinFormsNT.") && action.templatePresentation.text?.replace("_", "") == "Open Designer"
}

/** Hides the IDE's own designer tab on a form's files, while this designer replaces it; and every other editor on this designer's own tab. */
class IdeDesignerSuppressor : FileEditorProviderSuppressor {
    override fun isSuppressed(project: Project, file: VirtualFile, provider: FileEditorProvider): Boolean = try {
        suppressed(file, provider)
    } catch (e: Throwable) {
        LOG.warn("WinForms NT Designer: could not decide on ${provider.editorTypeId} for ${file.name}", e)
        false
    }

    private fun suppressed(file: VirtualFile, provider: FileEditorProvider): Boolean {
        // This designer's own tab is only the designer: no other editor takes it.
        if (file is DesignerVirtualFile) return provider !is DesignerTabEditorProvider
        if (!DesignerSettings.instance().state.replaceIdeDesigner || !IdeDesigner.isOtherDesigner(provider)) return false
        // Only on winforms-nt forms: a stock Windows Forms form keeps the IDE's own designer.
        if (!file.isInLocalFileSystem || !Messages.isWinFormsNTForm(file.path)) return false
        LOG.info("WinForms NT Designer: hiding ${provider.editorTypeId} (${provider.javaClass.name}) on ${file.name}")
        return true
    }
}

/**
 * After a project opens (once per IDE session): puts Open in WinForms NT Designer and the Add Inherited commands on the
 * solution explorer's menu (Rider's; absent elsewhere), and, while this designer replaces the IDE's, makes the IDE's Open Designer action (and its
 * shortcut, Shift+F7 in Rider) open this designer. Not while the IDE registers its actions (doing it then stopped
 * Rider from starting); any failure is logged, never thrown.
 */
class IdeDesignerActions : ProjectActivity {
    override suspend fun execute(project: Project) {
        if (!done.compareAndSet(false, true)) return
        ApplicationManager.getApplication().invokeLater {
            try {
                customize(ActionManager.getInstance())
            } catch (e: Throwable) {
                LOG.warn("WinForms NT Designer: the IDE's designer actions could not be replaced", e)
            }
        }
    }

    internal fun customize(actionManager: ActionManager) {
        val open = actionManager.getAction("WinFormsNT.OpenDesigner") ?: return
        (actionManager.getAction("SolutionExplorerPopupMenu") as? DefaultActionGroup)?.let { group ->
            // The last one added comes first: Open, then the two inherited items.
            for (id in listOf("WinFormsNT.AddInheritedUserControl", "WinFormsNT.AddInheritedForm")) {
                val add = actionManager.getAction(id) ?: continue
                if (add !in group.getChildActionsOrStubs()) group.add(add, Constraints.FIRST)
            }
            if (open !in group.getChildActionsOrStubs()) group.add(open, Constraints.FIRST)
        }
        if (!DesignerSettings.instance().state.replaceIdeDesigner) return
        val ids = (actionManager as? ActionManagerEx)?.getActionIdList("") ?: return
        for (id in ids) {
            if (!id.contains("Designer", ignoreCase = true) || id.startsWith("WinFormsNT.")) continue
            val action = try {
                actionManager.getAction(id)
            } catch (e: Throwable) {
                null
            } ?: continue
            if (IdeDesigner.isOtherOpenDesigner(id, action)) {
                LOG.info("WinForms NT Designer: $id (${action.javaClass.name}) now opens this designer")
                actionManager.replaceAction(id, ReplacedOpenDesignerAction(action))
            }
        }
    }

    private companion object {
        val done = java.util.concurrent.atomic.AtomicBoolean(false)
    }
}

/**
 * Rider's Open Designer, replaced: same name, opens this designer on a winforms-nt form, and is still Rider's own action
 * on any other file (a stock Windows Forms form keeps Rider's designer).
 */
class ReplacedOpenDesignerAction(private val original: AnAction? = null) : AnAction("Open Designer", "Opens the form in the WinForms NT designer", null) {
    private val open = OpenDesignerAction()

    // Rider's own action may need the UI thread to update; ours reads a few file names only.
    override fun getActionUpdateThread() = original?.actionUpdateThread ?: open.actionUpdateThread

    override fun update(e: AnActionEvent) {
        if (original == null || ours(e)) open.update(e) else original.update(e)
    }

    override fun actionPerformed(e: AnActionEvent) {
        if (original == null || ours(e)) open.actionPerformed(e) else original.actionPerformed(e)
    }

    private fun ours(e: AnActionEvent): Boolean {
        val file = e.getData(com.intellij.openapi.actionSystem.CommonDataKeys.VIRTUAL_FILE)?.let { (it as? DesignerVirtualFile)?.form ?: it }
        return file != null && (file is DesignerVirtualFile || Messages.isWinFormsNTForm(file.path))
    }
}
