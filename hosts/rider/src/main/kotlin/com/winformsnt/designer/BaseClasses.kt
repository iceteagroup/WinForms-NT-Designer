// The base class of an inherited form or user control: the designer server finds the classes (the project's, its
// references' and its packages') and shows them in its Inheritance Picker, a window of the system, or lists them for a
// list of the IDE's own. Without the IntelliJ platform: the tests run on plain JUnit. Blocking: not for the UI thread.
package com.winformsnt.designer

import com.google.gson.JsonParser
import java.io.IOException
import java.net.HttpURLConnection
import java.net.Proxy
import java.net.URI
import java.net.URLEncoder

/** The inherited items: the server's name of the kind, the template and what the user reads. */
enum class InheritedItem(val kind: String, val template: String, val title: String, val noun: String, val defaultName: String) {
    FORM("form", "winforms-nt-inheritedform", "WinForms NT Inherited Form", "form", "Form2"),
    USER_CONTROL("userControl", "winforms-nt-inheritedusercontrol", "WinForms NT Inherited User Control", "user control", "UserControl2");

    /** The dotnet new arguments of the item, created in [folder] in the project's language. */
    fun arguments(name: String, folder: String, baseClass: String, visualBasic: Boolean): List<String> =
        listOf("new", template, "--name", name, "--output", folder, "--base", baseClass) + (if (visualBasic) listOf("--language", "VB") else emptyList())

    companion object {
        private val identifier = Regex("[A-Za-z_][A-Za-z0-9_]*")

        /** What is wrong with an item's name (it becomes a class name), or null. */
        fun nameProblem(name: String, exists: (String) -> Boolean): String? = when {
            !identifier.matches(name) -> "Use letters, digits and underscores, starting with a letter (it becomes a class name)."
            exists("$name.cs") || exists("$name.vb") -> "$name exists already."
            else -> null
        }
    }
}

/** A class to inherit from, as the server lists it. */
data class BaseClass(val fullName: String, val name: String, val namespace: String, val origin: String)

/** The classes, and what is wrong when the project does not build (they are its last build's then, or none). */
data class BaseClassList(val classes: List<BaseClass>, val notice: String?)

/** How the picker ended. */
sealed interface Picked {
    data class Chosen(val baseClass: String) : Picked
    object Cancelled : Picked

    /** The server can show no window of the system: the caller shows a list. */
    object NoWindows : Picked
}

class BaseClassClient(private val port: Int, private val token: String) {
    /** The classes a new item of the kind can inherit from; the server builds the project first when its sources changed. */
    fun list(kind: String): BaseClassList {
        val connection = open("GET", "/baseClasses", "kind" to kind)
        try {
            refuseFailure(connection)
            val answer = JsonParser.parseReader(connection.inputStream.reader()).asJsonObject
            return BaseClassList(
                answer.getAsJsonArray("classes").map { it.asJsonObject }.map {
                    BaseClass(it["fullName"].asString, it["name"].asString, it["namespace"].asString, it["origin"].asString)
                },
                answer["notice"]?.takeIf { it.isJsonPrimitive }?.asString,
            )
        } finally {
            connection.disconnect()
        }
    }

    /** Shows the picker and waits for it. [shown] gets the dialog's window handle, to make it modal over the IDE. */
    fun pick(kind: String, name: String, theme: String, shown: (Long) -> Unit): Picked {
        val connection = open("POST", "/baseClasses/pick", "kind" to kind, "name" to name, "theme" to theme)
        try {
            if (connection.responseCode == HttpURLConnection.HTTP_NOT_IMPLEMENTED) return Picked.NoWindows
            refuseFailure(connection)
            connection.inputStream.bufferedReader().useLines { lines ->
                for (line in lines) {
                    val said = JsonParser.parseString(line).asJsonObject
                    said["dialog"]?.asLong?.takeIf { it != 0L }?.let(shown)
                    said["baseClass"]?.let { return if (it.isJsonNull) Picked.Cancelled else Picked.Chosen(it.asString) }
                }
            }
            throw IOException("The designer server stopped before a base class was chosen.")
        } finally {
            connection.disconnect()
        }
    }

    // No read timeout: the first request waits for the project's build, the second for the user.
    private fun open(method: String, path: String, vararg query: Pair<String, String>): HttpURLConnection {
        val parameters = query.joinToString("&") { (name, value) -> "$name=${URLEncoder.encode(value, Charsets.UTF_8)}" }
        val connection = URI("http://127.0.0.1:$port$path?$parameters").toURL().openConnection(Proxy.NO_PROXY) as HttpURLConnection
        connection.requestMethod = method
        connection.setRequestProperty("Authorization", "Bearer $token")
        if (method == "POST") {
            connection.doOutput = true
            connection.setFixedLengthStreamingMode(0)
            connection.outputStream.close()
        }
        return connection
    }

    private fun refuseFailure(connection: HttpURLConnection) {
        val status = connection.responseCode
        if (status == HttpURLConnection.HTTP_OK) return
        val reason = connection.errorStream?.bufferedReader()?.readText().orEmpty()
        throw IOException(reason.ifEmpty { "The designer server answered $status." })
    }
}
