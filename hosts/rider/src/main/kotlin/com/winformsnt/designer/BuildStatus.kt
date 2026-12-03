// The designer server's build as the IDE shows it: the designer's page has no status line, and says where a
// build of the project is through the bridge's buildProgress ("Building the project… 12 s", and whether the page can
// cancel it). BuildStatus says which line is shown (every designer of a project hears the same build: one that can
// be cancelled first, else the one told last), without the IDE: the tests read it. BuildProgressTasks shows it as a
// background task of the IDE, in the status bar's progress, with its Cancel.
package com.winformsnt.designer

import com.intellij.openapi.application.ApplicationManager
import com.intellij.openapi.application.ModalityState
import com.intellij.openapi.progress.ProgressIndicator
import com.intellij.openapi.progress.ProgressManager
import com.intellij.openapi.progress.Task
import com.intellij.openapi.project.Project
import com.intellij.openapi.util.Key

/** A designer's progress line. */
data class BuildLine(val text: String, val cancellable: Boolean)

/**
 * Each open designer's progress line and the one that is shown. [K] is the designer; [changed] runs after each call
 * that changed what is shown (null: no build runs).
 */
class BuildStatus<K : Any>(private val changed: (BuildLine?) -> Unit = {}) {
    /** In the order told: a line told again goes to the end. */
    private val lines = LinkedHashMap<K, BuildLine>()

    /** What is shown now. */
    val line: BuildLine?
        get() {
            var shown: BuildLine? = null
            for (line in lines.values) {
                if (shown == null || line.cancellable || !shown.cancellable) {
                    shown = line
                }
            }

            return shown
        }

    /** The designers whose page can cancel its build: the ones Cancel is sent to. */
    val cancellable: List<K> get() = lines.filterValues { it.cancellable }.keys.toList()

    /** A designer's page told its line (a null text: no build runs, or the page is gone). */
    fun set(designer: K, text: String?, cancellable: Boolean) {
        val before = line
        lines.remove(designer)
        if (text != null) {
            lines[designer] = BuildLine(text, cancellable)
        }

        val after = line
        if (before != after) {
            changed(after)
        }
    }
}

/**
 * A project's designer builds as a background task of the IDE: the status bar's progress shows the line, and its
 * Cancel, there only while the page can cancel its build, is sent to the pages that can (cancelBuild). The task
 * lasts as long as a line is shown; when a build turns from one that can be cancelled to one that cannot (its load
 * began), or back, the task is replaced by one with or without Cancel. [set] on the UI thread.
 */
class BuildProgressTasks(private val project: Project) {
    private class Run(val cancellable: Boolean) {
        /** Opened when the run is over: the task's thread waits on it, and leaves at once. */
        val ended = java.util.concurrent.CountDownLatch(1)

        /** The task's indicator, once it runs: the line is written to it as it changes. */
        @Volatile
        var indicator: ProgressIndicator? = null
    }

    private val status = BuildStatus<DesignerFileEditor>(::show)

    @Volatile
    private var line: BuildLine? = null
    private var running: Run? = null

    /** A designer's page told its line (a null text: no build runs, or the page is gone). */
    fun set(designer: DesignerFileEditor, text: String?, cancellable: Boolean) = status.set(designer, text, cancellable)

    private fun show(shown: BuildLine?) {
        line = shown
        val current = running
        if (shown == null) {
            current?.ended?.countDown()
            running = null
            return
        }

        if (current != null && current.cancellable == shown.cancellable) {
            current.indicator?.text = shown.text
            return
        }

        current?.ended?.countDown()
        val next = Run(shown.cancellable)
        running = next
        if (project.isDisposed) {
            return
        }

        ProgressManager.getInstance().run(object : Task.Backgroundable(project, TITLE, shown.cancellable) {
            override fun run(indicator: ProgressIndicator) {
                indicator.isIndeterminate = true
                next.indicator = indicator
                line?.let { indicator.text = it.text }
                // Until the run is over (the latch): woken a few times a second only to see the user's Cancel,
                // which the indicator does not call back for.
                var told = false
                while (!next.ended.await(250, java.util.concurrent.TimeUnit.MILLISECONDS) && !project.isDisposed) {
                    if (indicator.isCanceled && !told) {
                        told = true
                        cancel()
                    }
                }

                next.indicator = null
            }
        })
    }

    /** The user cancelled the task: each page that can cancel its build is told. */
    private fun cancel() = ApplicationManager.getApplication().invokeLater({
        if (!project.isDisposed) {
            status.cancellable.forEach { it.post(Messages.cancelBuild()) }
        }
    }, ModalityState.any())

    companion object {
        private const val TITLE = "WinForms NT Designer"
        private val KEY = Key.create<BuildProgressTasks>("WinFormsNT.Designer.BuildProgress")

        /** The project's builds (made on the UI thread, with the first designer that tells one). */
        fun of(project: Project): BuildProgressTasks = project.getUserData(KEY) ?: BuildProgressTasks(project).also { project.putUserData(KEY, it) }
    }
}
