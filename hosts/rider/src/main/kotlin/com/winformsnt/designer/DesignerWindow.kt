// The designer in a window of its own: where the IDE does not open the designer as an editor tab (Rider, which
// opened none), Open in WinForms NT Designer shows it in a frame of the IDE instead. The same editor component, the same
// server and document; the tool windows do not follow it (they follow the selected editor tab).
package com.winformsnt.designer

import com.intellij.openapi.project.Project
import com.intellij.openapi.ui.FrameWrapper
import com.intellij.openapi.util.Disposer
import com.intellij.openapi.vfs.VirtualFile

object DesignerWindow {
    private val open = mutableMapOf<String, FrameWrapper>()

    /** Shows the form's designer window (a new one, or the one already open). UI thread. */
    fun open(project: Project, form: VirtualFile) {
        open[form.path]?.let {
            it.show()
            return
        }

        val editor = DesignerFileEditor(project, DesignerVirtualFile(form))
        val frame = FrameWrapper(project, "WinFormsNT.DesignerWindow", false, "${form.nameWithoutExtension} - WinForms NT Designer", editor.component)
        Disposer.register(frame, editor)
        Disposer.register(frame) { open.remove(form.path) }
        Disposer.register(project, frame)
        open[form.path] = frame
        frame.show()
    }
}
