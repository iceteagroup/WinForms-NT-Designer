// Rider's own model, read without Rider's SDK. The plugin is
// built against IntelliJ IDEA Community, where these classes do not exist: they are found by name, in Rider
// only (RiderBackend is registered by winforms-nt-rider.xml, which loads with com.intellij.modules.rider), and every
// failure means "not known". What is read, in Rider's Kotlin:
//   project.solution.solutionProperties.activeConfigurationPlatform   a property; its value has .configuration
//   BuildHost.getInstance(project).building                           a property of Boolean
// The names are those Rider's frontend has had for years (public plugins use them); nothing guarantees them. Pure
// reflection, no IntelliJ platform: the tests drive it with classes of the same shape.
package com.winformsnt.designer

object RiderModel {
    /** The file of Rider's `val Project.solution`. */
    const val SOLUTION_FACADE = "com.jetbrains.rider.projectView.SolutionHostExtensionsKt"

    /** Rider's build host: `BuildHost.getInstance(project).building`. */
    const val BUILD_HOST = "com.jetbrains.rider.build.BuildHost"

    /**
     * The property of the solution's active configuration and platform (an rd property: it is advised for its value
     * and its changes). Throws when Rider's model is not as expected, or not there.
     */
    fun activeConfiguration(project: Any, loader: ClassLoader, facade: String = SOLUTION_FACADE): Any {
        val solution = callStatic(Class.forName(facade, true, loader), "getSolution", project)
        return get(get(solution, "getSolutionProperties"), "getActiveConfigurationPlatform")
    }

    /**
     * The configuration's name of a value of that property ("Release" of Release | Any CPU); null when there is no
     * value (no solution is loaded) or it is not as expected.
     */
    fun configurationName(value: Any?): String? = try {
        value?.let { get(it, "getConfiguration") as? String }?.takeIf { it.isNotBlank() }
    } catch (e: ReflectiveOperationException) {
        null
    }

    /** The property that says whether Rider builds (an rd property of Boolean). Throws as [activeConfiguration]. */
    fun building(project: Any, loader: ClassLoader, host: String = BUILD_HOST): Any {
        val type = Class.forName(host, true, loader)
        // A Kotlin companion's function, or a static one.
        val instance = try {
            val companion = type.getField("Companion").get(null)
            call(companion, "getInstance", project)
        } catch (e: NoSuchFieldException) {
            callStatic(type, "getInstance", project)
        }

        return get(instance, "getBuilding")
    }

    private fun get(target: Any, getter: String): Any =
        target.javaClass.getMethod(getter).also { it.isAccessible = true }.invoke(target) ?: throw NoSuchFieldException("${target.javaClass.name}.$getter() gave null.")

    private fun call(target: Any, name: String, argument: Any): Any = invoke(target.javaClass, target, name, argument)

    private fun callStatic(type: Class<*>, name: String, argument: Any): Any = invoke(type, null, name, argument)

    /** The public method of that name that takes the argument (its parameter's type is Rider's or the platform's). */
    private fun invoke(type: Class<*>, target: Any?, name: String, argument: Any): Any {
        val method = type.methods.firstOrNull { it.name == name && it.parameterCount == 1 && it.parameterTypes[0].isInstance(argument) }
            ?: throw NoSuchMethodException("${type.name}.$name(${argument.javaClass.name})")
        method.isAccessible = true
        return method.invoke(target, argument) ?: throw NoSuchFieldException("${type.name}.$name gave null.")
    }
}
