package com.winformsnt.designer

import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Assert.assertSame
import org.junit.Assert.assertTrue
import org.junit.Test

// Classes of the shape RiderModel reads in Rider: `project.solution.solutionProperties
// .activeConfigurationPlatform`, whose value has `.configuration`, and `BuildHost.getInstance(project).building`.
class FakeProject(val properties: FakeSolutionProperties?)

class FakeConfigurationAndPlatform(val configuration: String, val platform: String)

class FakeSolutionProperties(val activeConfigurationPlatform: Any)

class FakeSolution(val solutionProperties: FakeSolutionProperties?)

/** As Rider's `val Project.solution`: a static getSolution(project) of this file's class. */
val FakeProject.solution: FakeSolution get() = FakeSolution(properties)

class FakeBuildHost(val building: Any) {
    companion object {
        val property = Any()

        fun getInstance(project: FakeProject): FakeBuildHost = FakeBuildHost(property)
    }
}

/** A build host whose getInstance is static, as Java sees a @JvmStatic one. */
object FakeStaticBuildHost {
    val property = Any()

    val building: Any get() = property

    @JvmStatic
    fun getInstance(project: FakeProject): FakeStaticBuildHost = this
}

/** the spike: Rider's model is found by name and read by reflection. */
class RiderModelTest {
    private val loader = javaClass.classLoader
    private val facade = "com.winformsnt.designer.RiderModelTestKt"

    @Test
    fun readsTheActiveConfigurationsPropertyAndAValuesName() {
        val property = Any()

        assertSame(property, RiderModel.activeConfiguration(FakeProject(FakeSolutionProperties(property)), loader, facade))

        assertEquals("Release", RiderModel.configurationName(FakeConfigurationAndPlatform("Release", "Any CPU")))
        // No solution is loaded, or the value is not what Rider had: not known.
        assertNull(RiderModel.configurationName(null))
        assertNull(RiderModel.configurationName(FakeConfigurationAndPlatform(" ", "Any CPU")))
        assertNull(RiderModel.configurationName("Release"))
        assertNull(RiderModel.configurationName(FakeSolution(null)))
    }

    @Test
    fun readsTheBuildHostsProperty() {
        val project = FakeProject(null)
        assertSame(FakeBuildHost.property, RiderModel.building(project, loader, FakeBuildHost::class.java.name))
        assertSame(FakeStaticBuildHost.property, RiderModel.building(project, loader, FakeStaticBuildHost::class.java.name))
    }

    /** With rd's own property (rd.jar is the platform's): what RiderBackend does with what RiderModel found. */
    @Test
    fun advisesAnRdPropertyForItsValueAndItsChanges_UntilTheLifetimeEnds() {
        val property = com.jetbrains.rd.util.reactive.Property<Any?>(null)
        val lifetime = com.jetbrains.rd.util.lifetime.LifetimeDefinition()
        val heard = mutableListOf<String?>()

        RiderBackend.advise(property, lifetime) { value -> heard.add(RiderModel.configurationName(value)) }

        // The value it has (none: no solution is loaded yet), then each change.
        assertEquals(listOf<String?>(null), heard)
        property.set(FakeConfigurationAndPlatform("Debug", "Any CPU"))
        property.set(FakeConfigurationAndPlatform("Release", "Any CPU"))
        assertEquals(listOf(null, "Debug", "Release"), heard)

        // A handler that fails is not thrown at the one that set the value, and the next change is still heard.
        var fail = true
        RiderBackend.advise(property, lifetime) { if (fail) error("handler") }
        property.set(FakeConfigurationAndPlatform("Staging", "x64"))
        fail = false
        assertEquals("Staging", heard.last())

        lifetime.terminate()
        property.set(FakeConfigurationAndPlatform("Debug", "Any CPU"))
        assertEquals(4, heard.size)

        // A property without a value yet (rd's optional one) tells nothing until it has one; a Boolean one as the
        // build host's.
        val building = com.jetbrains.rd.util.reactive.OptProperty<Boolean>()
        val states = mutableListOf<Boolean>()
        RiderBackend.advise(building, com.jetbrains.rd.util.lifetime.LifetimeDefinition()) { states.add(it == true) }
        assertTrue(states.isEmpty())
        building.set(true)
        building.set(false)
        assertEquals(listOf(true, false), states)
        // What is no rd source is refused where the caller logs it.
        assertTrue(runCatching { RiderBackend.advise(Any(), lifetime) {} }.exceptionOrNull() is ClassCastException)
    }

    @Test
    fun failsWhereRidersModelIsNotThereOrNotAsExpected() {
        val project = FakeProject(FakeSolutionProperties(Any()))
        // Not Rider (the tests' IDE is IntelliJ IDEA Community): the classes do not exist.
        assertTrue(runCatching { RiderModel.activeConfiguration(project, loader) }.exceptionOrNull() is ClassNotFoundException)
        assertTrue(runCatching { RiderModel.building(project, loader) }.exceptionOrNull() is ClassNotFoundException)
        // Another project type than the facade takes, a member that is gone, a member without a value.
        assertTrue(runCatching { RiderModel.activeConfiguration("a project", loader, facade) }.exceptionOrNull() is NoSuchMethodException)
        assertTrue(runCatching { RiderModel.activeConfiguration(project, loader, FakeBuildHost::class.java.name) }.exceptionOrNull() is NoSuchMethodException)
        assertTrue(runCatching { RiderModel.activeConfiguration(FakeProject(null), loader, facade) }.exceptionOrNull() is ReflectiveOperationException)
        assertTrue(runCatching { RiderModel.building(project, loader, facade) }.exceptionOrNull() is ReflectiveOperationException)
        assertEquals("com.jetbrains.rider.projectView.SolutionHostExtensionsKt", RiderModel.SOLUTION_FACADE)
        assertEquals("com.jetbrains.rider.build.BuildHost", RiderModel.BUILD_HOST)
    }
}
