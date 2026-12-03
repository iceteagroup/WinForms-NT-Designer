// Starts the designer servers of the solution's projects with forms when the project opens: the server's first
// build (or the load of the IDE's build) is done by the time a form is opened in the designer.
package com.winformsnt.designer

import com.intellij.openapi.application.ApplicationManager
import com.intellij.openapi.diagnostic.Logger
import com.intellij.openapi.project.Project
import com.intellij.openapi.startup.ProjectActivity
import java.io.File

class DesignerPrewarm : ProjectActivity {
    override suspend fun execute(project: Project) {
        val base = project.basePath?.let(::File) ?: return
        ApplicationManager.getApplication().executeOnPooledThread {
            try {
                for (csproj in projectsWithForms(base, limit = 3)) {
                    if (project.isDisposed) return@executeOnPooledThread
                    try {
                        project.getService(DesignerServers::class.java).get(csproj)
                    } catch (e: SupersededStart) {
                        // The settings changed meanwhile: this server starts again with them (DesignerServers); the
                        // other projects' servers are still started here.
                    }
                }
            } catch (e: Exception) {
                Logger.getInstance("WinFormsNT.Designer").info("WinForms NT Designer: the designer servers did not start in advance: ${e.message}")
            }
        }
    }

    companion object {
        private val skipped = setOf("bin", "obj", ".git", ".idea", ".vs", "node_modules", "packages")

        /** The .csproj files of the forms under a folder (a form: a .Designer.cs with its .cs), at most <c>limit</c>. */
        fun projectsWithForms(folder: File, limit: Int, depth: Int = 6): List<File> {
            val found = linkedSetOf<File>()
            fun walk(dir: File, level: Int) {
                if (found.size >= limit || level > depth) return
                val children = dir.listFiles() ?: return
                for (file in children) {
                    if (found.size >= limit) return
                    if (file.isFile && Messages.isDesignerFile(file.name) && Messages.isDesignable(file.path)) {
                        // Only winforms-nt projects: a stock Windows Forms project gets no designer server.
                        Messages.findProject(file.path)?.takeIf { Messages.isWinFormsNTProject(it) }?.let { found.add(it) }
                    }
                }

                for (child in children) {
                    if (child.isDirectory && child.name !in skipped) walk(child, level + 1)
                }
            }
            walk(folder, 0)
            return found.toList()
        }
    }
}
