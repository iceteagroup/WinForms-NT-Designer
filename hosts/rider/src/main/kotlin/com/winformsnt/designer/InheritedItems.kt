// Add WinForms NT Inherited Form... and Inherited User Control..., on the solution explorer's menu: the new item's name,
// its base class in the designer server's Inheritance Picker, and the item's files from the dotnet new template. A
// command of the plugin's own: a dotnet new template has no way to open a dialog.
package com.winformsnt.designer

import com.intellij.openapi.actionSystem.ActionUpdateThread
import com.intellij.openapi.actionSystem.AnAction
import com.intellij.openapi.actionSystem.AnActionEvent
import com.intellij.openapi.actionSystem.CommonDataKeys
import com.intellij.openapi.application.ApplicationManager
import com.intellij.openapi.application.ex.ApplicationUtil
import com.intellij.openapi.diagnostic.Logger
import com.intellij.openapi.fileEditor.FileEditorManager
import com.intellij.openapi.progress.ProcessCanceledException
import com.intellij.openapi.progress.ProgressIndicator
import com.intellij.openapi.progress.Task
import com.intellij.openapi.project.Project
import com.intellij.openapi.ui.InputValidatorEx
import com.intellij.openapi.ui.popup.JBPopupFactory
import com.intellij.openapi.ui.popup.PopupStep
import com.intellij.openapi.ui.popup.util.BaseListPopupStep
import com.intellij.openapi.vfs.LocalFileSystem
import com.intellij.openapi.vfs.VirtualFile
import com.intellij.openapi.wm.WindowManager
import java.io.File
import java.util.concurrent.Callable
import com.intellij.openapi.ui.Messages as Dialogs

sealed class AddInheritedItemAction(private val item: InheritedItem) : AnAction() {
    class Form : AddInheritedItemAction(InheritedItem.FORM)
    class UserControl : AddInheritedItemAction(InheritedItem.USER_CONTROL)

    override fun getActionUpdateThread() = ActionUpdateThread.BGT

    override fun update(e: AnActionEvent) {
        e.presentation.isEnabledAndVisible = e.project != null && target(e) != null
    }

    override fun actionPerformed(e: AnActionEvent) {
        val project = e.project ?: return
        val (folder, csproj) = target(e) ?: return
        val exists = { file: String -> File(folder, file).exists() }
        val validator = object : InputValidatorEx {
            override fun getErrorText(input: String): String? = InheritedItem.nameProblem(input, exists)
            override fun checkInput(input: String) = getErrorText(input) == null
            override fun canClose(input: String) = checkInput(input)
        }
        val name = Dialogs.showInputDialog(project, "Name:", "Add ${item.title}", null, item.defaultName, validator) ?: return
        Adding(project, item, name, folder, csproj).queue()
    }

    /** The folder the item goes in (the selected one, or the selected file's) and its WinForms NT project. */
    private fun target(e: AnActionEvent): Pair<File, File>? {
        val selected = e.getData(CommonDataKeys.VIRTUAL_FILE)?.takeIf { it.isInLocalFileSystem } ?: return null
        val folder = File((if (selected.isDirectory) selected else selected.parent ?: return null).path)
        val csproj = Messages.findProject(File(folder, "item").path) ?: return null
        return if (Messages.isWinFormsNTProject(csproj)) folder to csproj else null
    }

    /** Finds the classes, lets the user choose one and creates the item, under the IDE's progress. */
    private class Adding(project: Project, private val item: InheritedItem, private val name: String, private val folder: File, private val csproj: File) :
        Task.Backgroundable(project, "Adding $name", true) {
        override fun run(indicator: ProgressIndicator) {
            try {
                indicator.text = "Finding the classes $name can inherit from..."
                val (client, list) = ApplicationUtil.runWithCheckCanceled(Callable {
                    val server = project.getService(DesignerServers::class.java).get(csproj)
                    BaseClassClient(server.port, server.token).let { it to it.list(item.kind) }
                }, indicator)
                indicator.text = "Choosing the class $name inherits from..."
                when (val picked = pick(client)) {
                    is Picked.Chosen -> create(picked.baseClass)
                    is Picked.Cancelled -> Unit
                    is Picked.NoWindows -> ui { choose(list) }
                }
            } catch (e: ProcessCanceledException) {
                throw e
            } catch (e: Exception) {
                failed(e)
            }
        }

        private fun pick(client: BaseClassClient): Picked {
            var dialog = 0L
            try {
                return client.pick(item.kind, name, if (com.intellij.ui.JBColor.isBright()) "light" else "dark") { handle ->
                    dialog = handle
                    ui { NativeDialogOwner.own(handle, WindowManager.getInstance().getFrame(project)) }
                }
            } finally {
                if (dialog != 0L) ApplicationManager.getApplication().invokeLater { NativeDialogOwner.closed(dialog) }
            }
        }

        /** The IDE's own list, where the server can show no window. */
        private fun choose(list: BaseClassList) {
            if (list.classes.isEmpty()) {
                Dialogs.showWarningDialog(project, list.notice ?: "There is no ${item.noun} to inherit from in the project, its references or its packages.", "Add ${item.title}")
                return
            }
            val step = object : BaseListPopupStep<BaseClass>("The ${item.noun} that $name inherits from", list.classes) {
                override fun getTextFor(value: BaseClass) = "${value.fullName} (${value.origin})"
                override fun isSpeedSearchEnabled() = true
                override fun onChosen(selectedValue: BaseClass, finalChoice: Boolean): PopupStep<*>? = doFinalStep {
                    ApplicationManager.getApplication().executeOnPooledThread {
                        try {
                            create(selectedValue.fullName)
                        } catch (e: Exception) {
                            failed(e)
                        }
                    }
                }
            }
            JBPopupFactory.getInstance().createListPopup(step).showCenteredInCurrentWindow(project)
        }

        private fun create(baseClass: String) {
            val visualBasic = csproj.name.endsWith(".vbproj", ignoreCase = true)
            val (code, output) = TemplateInstaller.run(ServerLauncher.findDotNet() ?: "dotnet", *item.arguments(name, folder.path, baseClass, visualBasic).toTypedArray())
            LOG.info("WinForms NT Designer: dotnet new ${item.template} --base $baseClass\n$output")
            check(code == 0) { output.trim() }
            val file: VirtualFile? = LocalFileSystem.getInstance().refreshAndFindFileByIoFile(File(folder, name + if (visualBasic) ".vb" else ".cs"))
            LocalFileSystem.getInstance().refreshAndFindFileByIoFile(folder)?.refresh(true, false)
            if (file != null) ui { FileEditorManager.getInstance(project).openFile(file, true) }
        }

        private fun failed(e: Exception) {
            LOG.warn("WinForms NT Designer: $name was not added", e)
            ui { Dialogs.showErrorDialog(project, "$name could not be added: ${e.message?.take(600)}", "Add ${item.title}") }
        }

        private fun ui(run: () -> Unit) = ApplicationManager.getApplication().invokeLater({ run() }, { project.isDisposed })
    }

    private companion object {
        val LOG = Logger.getInstance("WinFormsNT.Designer")
    }
}
