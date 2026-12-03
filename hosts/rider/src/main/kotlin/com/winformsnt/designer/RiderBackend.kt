// What the plugin reads of Rider itself: the solution's active configuration;
// and whether Rider builds (step 18).
// Registered by winforms-nt-rider.xml, so it runs in Rider only; Rider's classes are found by name (RiderModel), the
// rd property types are the platform's own (rd.jar). When Rider's model is not as expected, the IDE's log says so
// once and the designer works as in any other IDE: the setting, or Debug.
package com.winformsnt.designer

import com.intellij.openapi.application.ApplicationManager
import com.intellij.openapi.diagnostic.Logger
import com.intellij.openapi.project.Project
import com.intellij.openapi.rd.createLifetime
import com.intellij.openapi.startup.ProjectActivity
import com.jetbrains.rd.util.lifetime.Lifetime
import com.jetbrains.rd.util.reactive.ISource

class RiderBackend : ProjectActivity {
    override suspend fun execute(project: Project) {
        // Rider's model is read and advised on the UI thread (its protocol's thread).
        ApplicationManager.getApplication().invokeLater({ subscribe(project) }, project.disposed)
    }

    private fun subscribe(project: Project) {
        val servers = project.getService(DesignerServers::class.java)
        try {
            // Told now, when the solution has loaded, and at every change: the servers built in another
            // configuration start again (as in Visual Studio).
            advise(RiderModel.activeConfiguration(project, javaClass.classLoader), servers.createLifetime()) { value ->
                servers.ideConfiguration(RiderModel.configurationName(value))
            }
        } catch (e: Throwable) {
            if (e is VirtualMachineError) throw e
            LOG.warn("WinForms NT Designer: Rider's active configuration could not be read; the designer builds the configuration of its settings, or Debug.", e)
        }

        val host = project.getService(DesignerHost::class.java)
        try {
            // Rider's builds run in its backend; its build host says when one runs. The designers' servers hold the
            // reload of the rebuilt outputs until the build's end, as in Visual Studio.
            advise(RiderModel.building(project, javaClass.classLoader), host.createLifetime()) { value -> host.building(value == true) }
        } catch (e: Throwable) {
            if (e is VirtualMachineError) throw e
            LOG.warn("WinForms NT Designer: Rider's build state could not be read; a rebuilt project reloads after the server's quiet period.", e)
        }
    }

    companion object {
        private val LOG = Logger.getInstance("WinFormsNT.Designer")

        /**
         * Advises an rd property (what RiderModel found: its value now, when it has one, and each change) for as
         * long as the lifetime lasts; a failure of the handler is logged, not thrown at Rider. Throws when the object
         * is no rd source.
         */
        internal fun advise(property: Any, lifetime: Lifetime, handler: (Any?) -> Unit) {
            @Suppress("UNCHECKED_CAST")
            (property as ISource<Any?>).advise(lifetime) { value ->
                try {
                    handler(value)
                } catch (e: Exception) {
                    LOG.warn("WinForms NT Designer: a change of Rider's state could not be handled", e)
                }
            }
        }
    }
}
