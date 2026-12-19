package com.winformsnt.designer

import com.intellij.openapi.application.ApplicationManager
import com.intellij.openapi.options.ConfigurationException
import com.intellij.testFramework.fixtures.BasePlatformTestCase

/** applying the settings page publishes the change, once, and only a change. */
class DesignerSettingsTest : BasePlatformTestCase() {
    fun testApplyingThePagePublishesTheChange() {
        val settings = DesignerSettings.instance()
        val original = settings.state.copy()
        val heard = mutableListOf<Pair<DesignerSettings.State, DesignerSettings.State>>()
        ApplicationManager.getApplication().messageBus.connect(testRootDisposable).subscribe(DesignerSettingsListener.TOPIC, object : DesignerSettingsListener {
            override fun settingsChanged(before: DesignerSettings.State, after: DesignerSettings.State) {
                heard.add(before to after)
            }
        })
        try {
            settings.loadState(DesignerSettings.State())
            val page = DesignerSettingsConfigurable()
            page.createComponent()
            page.reset()
            assertFalse(page.isModified)
            // The defaults: the configuration is automatic, the server's own log level and grid.
            assertEquals("", page.configuration.text)
            assertEquals("information", page.logLevel.selectedItem)
            assertEquals(8, page.gridSize.number)
            assertFalse(page.snapToGrid.isSelected)
            assertTrue(page.modernCode.isSelected)

            page.configuration.text = " Release "
            page.logLevel.selectedItem = "debug"
            page.gridSize.number = 16
            page.snapToGrid.isSelected = true
            assertTrue(page.isModified)
            page.apply()

            val changed = DesignerSettings.State(configuration = "Release", logLevel = "debug", gridSize = 16, snapToGrid = true)
            assertEquals(listOf(DesignerSettings.State() to changed), heard)
            assertEquals(changed, settings.state)
            assertEquals(DesignerOptions(16, true), settings.designerOptions())
            assertFalse(page.isModified)

            // Applied again without a change: nobody is told.
            page.apply()
            assertEquals(1, heard.size)

            // A value the server would refuse is refused by the page, and nothing changes.
            page.configuration.text = "Debug Fast"
            assertTrue(runCatching { page.apply() }.exceptionOrNull() is ConfigurationException)
            page.configuration.text = ""
            page.logFile.text = "designer.log"
            val refused = runCatching { page.apply() }.exceptionOrNull()
            assertTrue("$refused", refused is ConfigurationException)
            assertEquals("The log file 'designer.log' of the settings is not an absolute path: the designer servers write no log file.", refused!!.message)
            assertEquals(1, heard.size)
            assertEquals(changed, settings.state)

            // Back to automatic: told with what was and what is.
            page.logFile.text = ""
            page.apply()
            assertEquals(2, heard.size)
            assertEquals(changed to changed.copy(configuration = ""), heard[1])
        } finally {
            settings.loadState(original)
        }
    }

    /** A settings file that changed under the IDE (a sync, an import) is a change like the page's. */
    fun testLoadedSettingsThatDifferAreAChangeToo() {
        val settings = DesignerSettings.instance()
        val original = settings.state.copy()
        val heard = mutableListOf<Pair<DesignerSettings.State, DesignerSettings.State>>()
        try {
            settings.loadState(DesignerSettings.State())
            ApplicationManager.getApplication().messageBus.connect(testRootDisposable).subscribe(DesignerSettingsListener.TOPIC, object : DesignerSettingsListener {
                override fun settingsChanged(before: DesignerSettings.State, after: DesignerSettings.State) {
                    heard.add(before to after)
                }
            })

            settings.loadState(DesignerSettings.State(logLevel = "debug"))
            settings.loadState(DesignerSettings.State(logLevel = "debug"))

            assertEquals(listOf(DesignerSettings.State() to DesignerSettings.State(logLevel = "debug")), heard)
            assertEquals("debug", settings.state.logLevel)
        } finally {
            settings.loadState(original)
        }
    }

    fun testASettingsFileOutOfBoundsIsShownWithinThem() {
        val settings = DesignerSettings.instance()
        val original = settings.state.copy()
        try {
            settings.loadState(DesignerSettings.State(logLevel = "Loud", gridSize = 0, startTimeoutSeconds = 1))
            assertEquals(DesignerOptions(2, false), settings.designerOptions())
            val page = DesignerSettingsConfigurable()
            page.createComponent()
            page.reset()
            assertEquals("information", page.logLevel.selectedItem)
            assertEquals(2, page.gridSize.number)
            assertEquals(5, page.startTimeout.number)
            assertFalse(page.isModified)
        } finally {
            settings.loadState(original)
        }
    }
}
