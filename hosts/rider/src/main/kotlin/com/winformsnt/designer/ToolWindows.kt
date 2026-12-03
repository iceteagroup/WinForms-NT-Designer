// The toolbox, properties and outline as Rider tool windows: each a JCEF browser showing the web client's panel
// attached to the active designer's document (?view=...&attach=...). The property grid opens its editors there;
// the toolbox's choice goes to the active designer, which arms its placing tool.
package com.winformsnt.designer

import com.intellij.openapi.Disposable
import com.intellij.openapi.components.Service
import com.intellij.openapi.fileEditor.FileEditorManager
import com.intellij.openapi.fileEditor.FileEditorManagerEvent
import com.intellij.openapi.fileEditor.FileEditorManagerListener
import com.intellij.openapi.project.DumbAware
import com.intellij.openapi.project.Project
import com.intellij.openapi.util.Disposer
import com.intellij.openapi.vfs.VirtualFile
import com.intellij.openapi.wm.ToolWindow
import com.intellij.openapi.wm.ToolWindowFactory
import com.intellij.ui.components.JBLabel
import com.intellij.ui.content.ContentFactory
import com.intellij.ui.jcef.JBCefApp
import com.intellij.ui.jcef.JBCefBrowser
import com.intellij.ui.jcef.JBCefBrowserBase
import com.intellij.ui.jcef.JBCefJSQuery
import org.cef.browser.CefBrowser
import org.cef.browser.CefFrame
import org.cef.handler.CefLoadHandlerAdapter

/** Follows the active designer tab: the tool windows show its document. */
@Service(Service.Level.PROJECT)
class DesignerToolWindows(private val project: Project) : Disposable {
    private val listeners = mutableListOf<() -> Unit>()

    /** The designer tab last selected (it stays the tool windows' document while a code editor is selected). */
    @Volatile
    var active: DesignerFileEditor? = null
        private set

    init {
        project.messageBus.connect(this).subscribe(FileEditorManagerListener.FILE_EDITOR_MANAGER, object : FileEditorManagerListener {
            override fun selectionChanged(event: FileEditorManagerEvent) {
                (event.newEditor as? DesignerFileEditor)?.let { active = it }
                changed()
            }

            // A closed designer is no longer the tool windows' document (RS-F04): the next open one is, or none.
            override fun fileClosed(source: FileEditorManager, file: VirtualFile) {
                val current = active ?: return
                if (current.getFile() != file && current.isValid) return
                active = source.allEditors.filterIsInstance<DesignerFileEditor>().firstOrNull { it !== current && it.isValid }
                changed()
            }
        })
        active = FileEditorManager.getInstance(project).selectedEditor as? DesignerFileEditor
    }

    fun onChanged(listener: () -> Unit) {
        listeners += listener
    }

    /** The active designer or its document changed. */
    fun changed() {
        if (active?.isValid == false) active = null
        listeners.forEach { it() }
    }

    override fun dispose() = listeners.clear()

    companion object {
        /**
         * Shows the toolbox and the properties the first time a designer opens in a project: in the IDE's new UI
         * a plugin's tool windows have no stripe button until shown (they are under More tool windows).
         */
        fun showOnce(project: Project) {
            val windows = project.getService(DesignerToolWindows::class.java)
            if (windows.shown || !DesignerSettings.instance().state.toolWindows) return
            windows.shown = true
            val manager = com.intellij.openapi.wm.ToolWindowManager.getInstance(project)
            for (id in listOf("WinForms NT Toolbox", "WinForms NT Properties")) {
                manager.getToolWindow(id)?.let {
                    it.isShowStripeButton = true
                    it.show()
                }
            }
        }
    }

    /** Whether the tool windows were shown for this project's first designer. */
    @Volatile
    var shown = false
}

abstract class DesignerToolWindowFactory(private val kind: String, private val title: String) : ToolWindowFactory, DumbAware {
    override fun createToolWindowContent(project: Project, toolWindow: ToolWindow) {
        val supported = try {
            JBCefApp.isSupported()
        } catch (e: LinkageError) {
            // 2026.2 and later: JCEF is the Web Browser (JCEF) plugin, which must be enabled.
            toolWindow.contentManager.addContent(ContentFactory.getInstance().createContent(JBLabel("The designer needs the IDE's embedded browser: enable the \"Web Browser (JCEF)\" plugin, then restart."), title, false))
            return
        }

        if (!supported) {
            toolWindow.contentManager.addContent(ContentFactory.getInstance().createContent(JBLabel("The designer needs JCEF, which this IDE does not support."), title, false))
            return
        }

        val browser = designerBrowser()
        val content = ContentFactory.getInstance().createContent(browser.component, title, false)
        toolWindow.contentManager.addContent(content)
        Disposer.register(content, browser)
        val windows = project.getService(DesignerToolWindows::class.java)

        // The page sends with window.winformsNTHost.send(json): a toolbox choice, a file to open.
        val query = JBCefJSQuery.create(browser as JBCefBrowserBase)
        Disposer.register(content, query)
        // The plugin answers with window.winformsNTReceive(message): the IDE's theme, with its colors and font.
        fun postTheme() {
            // A theme change, or a page's question, after the tool window's content is gone: nothing to tell.
            if (project.isDisposed || browser.isDisposed) return
            browser.cefBrowser.executeJavaScript("window.winformsNTReceive && window.winformsNTReceive(${ThemeColors.message()});", browser.cefBrowser.url, 0)
        }
        // The IDE's theme changed: the panel follows it.
        com.intellij.openapi.application.ApplicationManager.getApplication().messageBus.connect(content).subscribe(com.intellij.ide.ui.LafManagerListener.TOPIC, com.intellij.ide.ui.LafManagerListener { postTheme() })
        // A drag of a toolbox item, carried to the designer under the pointer.
        val drags = ToolDragRouter<DesignerFileEditor>()
        query.addHandler { json ->
            val active = windows.active
            when (val message = Messages.parse(json)) {
                // The page listens for the theme from now on: it gets the current one.
                is ClientMessage.ViewReady -> com.intellij.openapi.application.ApplicationManager.getApplication().invokeLater { postTheme() }
                is ClientMessage.Tool -> active?.post(Messages.tool(message.itemId))
                // An editor's dialog opened from a tool window as a window of the system: modal over Rider.
                is ClientMessage.NativeDialogClosed -> com.intellij.openapi.application.ApplicationManager.getApplication().invokeLater { NativeDialogOwner.closed(message.handle) }
                is ClientMessage.NativeDialog -> com.intellij.openapi.application.ApplicationManager.getApplication().invokeLater {
                    if (!project.isDisposed) NativeDialogOwner.own(message.handle, com.intellij.openapi.wm.WindowManager.getInstance().getFrame(project))
                }
                is ClientMessage.AddTool -> active?.post(Messages.addTool(message.itemId))
                // On the IDE's thread, in order: where the pointer is now, over the active designer's page or not.
                is ClientMessage.ToolDrag -> com.intellij.openapi.application.ApplicationManager.getApplication().invokeLater {
                    val designer = windows.active?.takeIf { it.isValid }
                    val at = ToolDragRouter.pointerIn(designer?.page)
                    for ((page, json) in drags.step(message, designer.takeIf { at != null }, at)) page.post(json)
                }
                // What a tool window's page has to say: the IDE's notification, as its designer's.
                is ClientMessage.Notice -> com.intellij.openapi.application.ApplicationManager.getApplication().invokeLater {
                    // On the active designer; without one, still said (the project's notification).
                    val designer = active
                    if (designer != null) {
                        designer.notice(message)
                    } else if (!project.isDisposed) {
                        val type = if (message.severity == "error") com.intellij.notification.NotificationType.ERROR else com.intellij.notification.NotificationType.INFORMATION
                        com.intellij.notification.Notification("WinForms NT Designer", "WinForms NT Designer", Messages.noticeHtml(message.message), type).notify(project)
                    }
                }
                is ClientMessage.OpenFile -> com.intellij.openapi.application.ApplicationManager.getApplication().invokeLater { active?.openFile(message) }
                else -> Unit
            }
            null
        }
        browser.jbCefClient.addLoadHandler(object : CefLoadHandlerAdapter() {
            override fun onLoadEnd(cefBrowser: CefBrowser, frame: CefFrame, httpStatusCode: Int) {
                if (frame.isMain) {
                    cefBrowser.executeJavaScript("window.winformsNTHost = { send: function(json) { ${query.inject("json")} } };", cefBrowser.url, 0)
                }
            }
        }, browser.cefBrowser)

        var shown: String? = null
        fun render() {
            val active = windows.active
            val server = active?.server
            val documentId = active?.documentId
            if (server == null || documentId == null) {
                if (shown != "") {
                    shown = ""
                    browser.loadHTML("<html><body style=\"font-family: sans-serif; padding: 8px\"><p>Open a form in the WinForms NT Designer to see its $kind.</p></body></html>")
                }
                return
            }

            val theme = if (com.intellij.ui.JBColor.isBright()) "light" else "dark"
            val url = Messages.toolWindowUrl(server.port, kind, documentId, theme, server.token)
            if (url != shown) {
                shown = url
                browser.loadURL(url)
            }
        }
        windows.onChanged { render() }
        render()
    }
}

class ToolboxToolWindowFactory : DesignerToolWindowFactory("toolbox", "Toolbox")

class PropertiesToolWindowFactory : DesignerToolWindowFactory("properties", "Properties")

class OutlineToolWindowFactory : DesignerToolWindowFactory("outline", "Document Outline")
