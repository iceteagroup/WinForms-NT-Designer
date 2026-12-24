// The messages between the web client and the plugin, and the text arithmetic of the designer's edits.
// Pure Kotlin: unit-tested without the IDE.
package com.winformsnt.designer

import com.google.gson.JsonObject
import com.google.gson.JsonParser
import java.io.File

/** A replacement of the UTF-16 range [start, end) of a file's text (the protocol's TextEdit). */
data class TextEdit(val start: Int, val end: Int, val newText: String)

/** What the web client sends: a designer change of a file, or that it is ready. */
sealed interface ClientMessage {
    data class SourceChanged(val path: String, val edits: List<TextEdit>) : ClientMessage
    data class Ready(val documentId: Int) : ClientMessage
    /** A page listens for the IDE's theme from now on (a tool window's, or the designer's before its form is open): it is sent the theme and its colors. */
    object ViewReady : ClientMessage
    /** View Code or an event handler: open the file in the IDE's editor, at a line (1-based; 0 for none). */
    data class OpenFile(val path: String, val line: Int, val column: Int = 0) : ClientMessage

    /** An agent's open_document (MCP): the form's file in the designer. */
    data class OpenDesigner(val path: String) : ClientMessage
    /** A toolbox tool window chose an item (null: none), for the active designer. */
    data class Tool(val itemId: String?) : ClientMessage

    /** The designer's toolbar asks for a panel shown as a tool window: "toolbox", "properties" or "outline". */
    data class ShowToolWindow(val panel: String, val toggle: Boolean = false) : ClientMessage

    /** A toolbox item double-clicked in the tool window: the active designer adds it. */
    data class AddTool(val itemId: String) : ClientMessage

    /**
     * A step of a toolbox item's drag in the tool window: "move", "drop" (released) or "cancel". The plugin
     * carries it to the designer under the pointer (JCEF passes no drag from one browser to another).
     */
    data class ToolDrag(val itemId: String, val phase: String) : ClientMessage

    /** Once per page: how long the form's open and its first painted frame took, in milliseconds. */
    data class Timings(val documentId: Int, val openMs: Int, val firstFrameMs: Int, val protocolVersion: Int? = null, val serverVersion: String? = null) : ClientMessage

    /** The page lost its connection and the user asks for the designer again. */
    object Restart : ClientMessage

    /** Ctrl+S in the designer: the plugin saves the form's documents, and the page hears it (save). */
    object SaveRequested : ClientMessage

    /**
     * The primary selection's name, Location in its parent and Size, for the status bar. A component without
     * bounds has its name and four zeros; nothing selected: no name.
     */
    data class SelectionBounds(val documentId: Int, val name: String?, val x: Int, val y: Int, val width: Int, val height: Int) : ClientMessage

    /**
     * Where the server's build is, for the IDE's progress (the page has no status line): the line as it reads
     * now, null when no build runs, and whether the page can cancel it (cancelBuild).
     */
    data class BuildProgress(val text: String?, val cancellable: Boolean) : ClientMessage

    /** Something the page has to say that nothing else shows, for a notification of the IDE's: "error" or "info". */
    data class Notice(val severity: String, val message: String) : ClientMessage

    /** An editor's dialog as a window of the system, with its handle: Rider's frame owns it, modal. */
    data class NativeDialog(val handle: Long) : ClientMessage

    /** That dialog has ended: on macOS and Linux Rider's frame takes input again. */
    data class NativeDialogClosed(val handle: Long) : ClientMessage
}

object Messages {
    /**
     * Reads a message of the client's bridge (what the client calls ToHost) that this plugin handles, with every
     * member of the kind it must be; null for anything else: a type the plugin does not know (the bridge is not
     * versioned, a newer client may send more) and a known type that is malformed are both ignored. The messages are
     * those of shared/web-client/test/hostbridge.fixtures.json, which the tests read.
     */
    fun parse(json: String): ClientMessage? {
        val m = try {
            JsonParser.parseString(json).asJsonObject
        } catch (e: Exception) {
            return null
        }

        return when (m.string("type")) {
            "sourceChanged" -> {
                val path = m.string("path") ?: return null
                val list = m.get("edits")?.takeIf { it.isJsonArray }?.asJsonArray ?: return null
                val edits = list.map {
                    val e = it.takeIf { it.isJsonObject }?.asJsonObject ?: return null
                    TextEdit(e.int("start") ?: return null, e.int("end") ?: return null, e.string("newText") ?: return null)
                }
                ClientMessage.SourceChanged(path, edits)
            }
            "ready" -> ClientMessage.Ready(m.int("documentId") ?: return null)
            "viewReady" -> ClientMessage.ViewReady
            "addTool" -> m.string("itemId")?.let { ClientMessage.AddTool(it) }
            "toolDrag" -> ClientMessage.ToolDrag(m.string("itemId") ?: return null, m.string("phase")?.takeIf { it in setOf("move", "drop", "cancel") } ?: return null)
            "toolWindow" -> {
                // toggle (the toolbar's panel buttons): true or absent.
                val toggle = m.get("toggle")
                if (toggle != null && !(toggle.isJsonPrimitive && toggle.asJsonPrimitive.isBoolean && toggle.asBoolean)) return null
                m.string("panel")?.takeIf { it in setOf("toolbox", "properties", "outline") }?.let { ClientMessage.ShowToolWindow(it, toggle != null) }
            }
            "openDesigner" -> m.string("path")?.takeIf { it.isNotEmpty() }?.let { ClientMessage.OpenDesigner(it) }
            "openFile" -> ClientMessage.OpenFile(
                m.string("path") ?: return null,
                if (m.has("line")) m.int("line") ?: return null else 0,
                if (m.has("column")) m.int("column") ?: return null else 0,
            )
            "timings" -> ClientMessage.Timings(
                m.int("documentId") ?: return null,
                m.int("openMs") ?: return null,
                m.int("firstFrameMs") ?: return null,
                // With the page's connection when it says it: of the kinds they must be, or the message is malformed.
                if (m.has("protocolVersion")) m.int("protocolVersion") ?: return null else null,
                if (m.has("serverVersion")) m.string("serverVersion") ?: return null else null,
            )
            "restart" -> ClientMessage.Restart
            "saveRequested" -> ClientMessage.SaveRequested
            "nativeDialog" -> m.int("handle")?.let { ClientMessage.NativeDialog(it.toLong()) }
            "nativeDialogClosed" -> m.int("handle")?.let { ClientMessage.NativeDialogClosed(it.toLong()) }
            "selectionBounds" -> {
                // The name is a text, or null when nothing is selected; absent, the message is malformed.
                val name = when {
                    !m.has("name") -> return null
                    m.get("name").isJsonNull -> null
                    else -> m.string("name") ?: return null
                }
                ClientMessage.SelectionBounds(m.int("documentId") ?: return null, name, m.int("x") ?: return null, m.int("y") ?: return null, m.int("width") ?: return null, m.int("height") ?: return null)
            }
            "buildProgress" -> {
                // The text is the line, or null when no build runs; absent, the message is malformed.
                val text = when {
                    !m.has("text") -> return null
                    m.get("text").isJsonNull -> null
                    // One line of at most 120 characters: the page cuts what it sends.
                    else -> m.string("text")?.takeIf { it.length <= 120 && '\n' !in it && '\r' !in it } ?: return null
                }
                ClientMessage.BuildProgress(text, m.boolean("cancellable") ?: return null)
            }
            "notice" -> {
                val severity = m.string("severity")?.takeIf { it == "error" || it == "info" } ?: return null
                ClientMessage.Notice(severity, m.string("message")?.takeIf { it.isNotEmpty() && it.length <= 500 } ?: return null)
            }
            "tool" -> when {
                !m.has("itemId") -> null
                m.get("itemId").isJsonNull -> ClientMessage.Tool(null)
                else -> m.string("itemId")?.let { ClientMessage.Tool(it) }
            }
            else -> null
        }
    }

    /** A member that is a text; null when it is absent or anything else. */
    private fun JsonObject.string(name: String): String? = get(name)?.takeIf { it.isJsonPrimitive && it.asJsonPrimitive.isString }?.asString

    /** A member that is true or false; null when it is absent or anything else. */
    private fun JsonObject.boolean(name: String): Boolean? = get(name)?.takeIf { it.isJsonPrimitive && it.asJsonPrimitive.isBoolean }?.asBoolean

    /** A member that is a whole number; null when it is absent or anything else (a text, a fraction). */
    private fun JsonObject.int(name: String): Int? =
        get(name)?.takeIf { it.isJsonPrimitive && it.asJsonPrimitive.isNumber }?.let { runCatching { it.asBigDecimal.intValueExact() }.getOrNull() }

    fun reload(path: String, text: String): String = JsonObject().apply {
        addProperty("type", "reload")
        addProperty("path", path)
        addProperty("text", text)
    }.toString()

    fun command(commandId: String): String = JsonObject().apply {
        addProperty("type", "command")
        addProperty("commandId", commandId)
    }.toString()

    fun save(): String = JsonObject().apply { addProperty("type", "save") }.toString()

    /**
     * A notice's text as the content of a notification, which the IDE reads as HTML: the text's own "<", "&" and
     * quotes are text there (a type's name, "List<string>", is not a tag, and nothing of it is a link), and its
     * lines stay lines.
     */
    fun noticeHtml(text: String): String = buildString(text.length + 16) {
        for (c in text) {
            when (c) {
                '&' -> append("&amp;")
                '<' -> append("&lt;")
                '>' -> append("&gt;")
                '"' -> append("&quot;")
                '\'' -> append("&#39;")
                '\n' -> append("<br>")
                '\r' -> Unit
                else -> append(c)
            }
        }
    }

    /** The user cancelled, in the IDE's progress, the build the page said can be cancelled. */
    fun cancelBuild(): String = JsonObject().apply { addProperty("type", "cancelBuild") }.toString()

    /**
     * The IDE's theme, when a page asks and each time it changes. With it the IDE's look: its colors
     * by their UIManager keys (ThemeColors) and the font of its labels (the size in whole CSS pixels); the page's
     * panels take them. A font needs its family and its size.
     */
    fun theme(theme: String, colors: Map<String, String>? = null, fontFamily: String? = null, fontSize: Int? = null): String = JsonObject().apply {
        addProperty("type", "theme")
        addProperty("theme", theme)
        if (colors != null) {
            add("colors", JsonObject().apply { colors.forEach { (name, color) -> addProperty(name, color) } })
        }
        if (!fontFamily.isNullOrBlank() && fontSize != null) {
            add("font", JsonObject().apply {
                addProperty("family", fontFamily)
                addProperty("size", fontSize)
            })
        }
    }.toString()

    /** This designer is the IDE's selected editor: the MCP tools act on it. */
    fun active(): String = JsonObject().apply { addProperty("type", "active") }.toString()

    /** The toolbox tool window's choice, for the designer's client. */
    fun addTool(itemId: String): String = JsonObject().apply {
        addProperty("type", "addTool")
        addProperty("itemId", itemId)
    }.toString()

    /**
     * A drag from the toolbox tool window, for the designer's page: over it at x, y (CSS pixels from its
     * top-left corner) while it moves ("move") and where it is released ("drop"); "leave" (no point) when it left the
     * page or ended out of it.
     */
    fun toolDrag(itemId: String, phase: String, x: Int? = null, y: Int? = null): String = JsonObject().apply {
        addProperty("type", "toolDrag")
        addProperty("itemId", itemId)
        addProperty("phase", phase)
        if (phase != "leave" && x != null && y != null) {
            addProperty("x", x)
            addProperty("y", y)
        }
    }.toString()

    fun tool(itemId: String?): String = JsonObject().apply {
        addProperty("type", "tool")
        addProperty("itemId", itemId)
    }.toString()

    /**
     * The designer options: the members given only; null when there is none (the bridge refuses a settings
     * message without a member).
     */
    fun settings(gridSize: Int?, snapToGrid: Boolean?, modernCode: Boolean? = null): String? {
        if (gridSize == null && snapToGrid == null && modernCode == null) return null
        return JsonObject().apply {
            addProperty("type", "settings")
            gridSize?.let { addProperty("gridSize", it) }
            snapToGrid?.let { addProperty("snapToGrid", it) }
            modernCode?.let { addProperty("modernCode", it) }
        }.toString()
    }

    /** The page's document is read-only for the IDE, with why (while debugging), or editable again. */
    fun readOnly(readOnly: Boolean, reason: String? = null): String = JsonObject().apply {
        addProperty("type", "readOnly")
        addProperty("readOnly", readOnly)
        reason?.let { addProperty("reason", it) }
    }.toString()

    /** The IDE's build began or ended: the server holds the reload of the rebuilt outputs until the end. */
    fun buildState(building: Boolean): String = JsonObject().apply {
        addProperty("type", "buildState")
        addProperty("building", building)
    }.toString()

    /** The address of a tool window's page: a panel (toolbox, properties, outline) attached to a document of the server. */
    fun toolWindowUrl(port: Int, kind: String, documentId: Int, theme: String, token: String): String =
        "http://127.0.0.1:$port/?view=$kind&attach=$documentId&host=rider&status=host&theme=$theme#token=$token"

    /** The text after the edits, applied in order (each edit's offsets are in the text after the previous ones). */
    fun apply(text: String, edits: List<TextEdit>): String =
        edits.fold(text) { t, e -> t.substring(0, e.start) + e.newText + t.substring(e.end) }

    /** The files of a form: the .cs (.vb), the .Designer.cs (.Designer.vb) and the .resx (the designer changes all three). */
    fun formFiles(path: String): List<String> {
        val (code, designer) = formParts(path)
        val stem = code.dropLast(sourceExtension(code).length)
        val folder = File(code).parentFile
        return listOf(code, designer, onDisk(folder, File(stem).name + ".resx") ?: "$stem.resx")
    }

    /** The files a form's designer changes and hears: its three files and its XAML file (Form1.Designer.xaml, whether or not it exists). */
    fun designFiles(path: String): List<String> {
        val designer = formParts(path).second
        var stem = designer.dropLast(sourceExtension(designer).length)
        if (stem.endsWith(".designer", ignoreCase = true)) stem = stem.dropLast(".designer".length)
        return formFiles(path) + (onDisk(File(designer).parentFile, File(stem).name + ".Designer.xaml") ?: "$stem.Designer.xaml")
    }

    /**
     * A form's code and design part, from either file, found as the server finds them beside each other (* D-470): the .Designer.cs in any spelling; a part named otherwise that declares InitializeComponent
     * (Form1.Layout.cs, whose main part Form1.cs is the code); a form kept in one file (code and design the same
     * file). A class built by its constructor has a design part that is never written.
     */
    fun formParts(path: String): Pair<String, String> {
        val folder = File(path).parentFile
        // A C# form's .cs and .Designer.cs; a VB form's .vb and .Designer.vb.
        val ext = sourceExtension(path)
        if (path.endsWith(".designer$ext", ignoreCase = true)) {
            val stem = path.dropLast(".designer$ext".length)
            return Pair(onDisk(folder, File(stem).name + ext) ?: "$stem$ext", onDisk(folder, File(path).name) ?: "$stem.Designer$ext")
        }

        val stem = path.dropLast(ext.length)
        val name = File(stem).name
        onDisk(folder, "$name.Designer$ext")?.let { return Pair(path, it) }
        if (declaresInitializeComponent(File(path))) {
            // Form1.Layout.cs beside Form1.cs: the main part is the code. Else the form is kept in one file.
            val dot = name.indexOf('.')
            return Pair((if (dot > 0) onDisk(folder, name.substring(0, dot) + ext) else null) ?: path, path)
        }

        val part = (folder?.listFiles() ?: emptyArray())
            .filter { it.name.startsWith("$name.", ignoreCase = true) && it.name.endsWith(ext, ignoreCase = true) && !it.name.endsWith(".designer$ext", ignoreCase = true) }
            .sortedBy { it.name.lowercase() }
            .firstOrNull { declaresInitializeComponent(it) }
        return Pair(path, part?.let { File(folder, it.name).path } ?: "$stem.Designer$ext")
    }

    /** The source extension of a file: ".vb" for a VB file, else ".cs". */
    fun sourceExtension(path: String): String = if (path.endsWith(".vb", ignoreCase = true)) ".vb" else ".cs"

    /** Whether a file is a C# or VB source file, a form's code or design part. */
    fun isSourceFile(path: String): Boolean = path.endsWith(".cs", ignoreCase = true) || path.endsWith(".vb", ignoreCase = true)

    /** Whether a file is a form's design part: Form1.Designer.cs or Form1.Designer.vb, in any spelling. */
    fun isDesignerFile(path: String): Boolean = path.endsWith(".designer.cs", ignoreCase = true) || path.endsWith(".designer.vb", ignoreCase = true)

    /** A form's design part named after its code file: Form1.cs gives Form1.Designer.cs, Form1.vb Form1.Designer.vb. */
    fun designerFileOf(path: String): String {
        if (isDesignerFile(path)) return path
        val ext = sourceExtension(path)
        return path.dropLast(ext.length) + ".Designer$ext"
    }

    /** A file of the folder by its name, as the folder spells it (any case), or null. */
    private fun onDisk(folder: File?, name: String): String? =
        folder?.listFiles()?.firstOrNull { it.name.equals(name, ignoreCase = true) }?.let { File(folder, it.name).path }

    private fun declaresInitializeComponent(file: File): Boolean =
        try { file.isFile && (if (sourceExtension(file.name) == ".vb") vbInitializeComponent else initializeComponent).containsMatchIn(file.readText()) } catch (e: java.io.IOException) { false }

    private val cultureName = Regex("^[a-z]{2,3}(-[a-z0-9]{1,8})*$")

    /**
     * Whether [candidate] is named as a culture's resource file of the form is (F.it.resx, F.pt-BR.resx beside
     * F.resx): the form's name, a culture name's shape (a language of two or three letters, then its subtags) and
     * .resx, in the form's folder. The shape is all that is asked: the server knows which names are cultures, and
     * takes nothing from a file that only looks like one (F.old.resx). Either separator, any case.
     */
    fun isCultureFile(formPath: String, candidate: String): Boolean {
        // The culture and the extension in any case; the form's name as the file system compares it.
        val neutral = fileKey(formFiles(formPath)[2])
        val prefix = neutral.substring(0, neutral.length - ".resx".length) + "."
        val other = fileKey(candidate)
        return other.startsWith(prefix) && other.endsWith(".resx", ignoreCase = true) && other.length > prefix.length + ".resx".length &&
            cultureName.matches(other.substring(prefix.length, other.length - ".resx".length).lowercase())
    }

    /** The form's culture files on disk ([isCultureFile]), in the order of their names. */
    fun cultureFiles(formPath: String): List<String> {
        val neutral = File(formFiles(formPath)[2])
        val names = neutral.parentFile?.list() ?: return emptyList()
        return names.sorted().map { File(neutral.parentFile, it).path }.filter { isCultureFile(formPath, it) }
    }

    /**
     * Whether the designer follows a file as one of the form's own: its three files and its culture files.
     * What is typed in one goes to the designer, its save tells the designer, and a designer change of it is applied
     * as a change of the form's files is.
     */
    fun isFollowed(formPath: String, candidate: String): Boolean =
        designFiles(formPath).any { fileKey(it) == fileKey(candidate) } || isCultureFile(formPath, candidate)

    private val caseless = System.getProperty("os.name").orEmpty().lowercase().let { it.startsWith("windows") || it.startsWith("mac") }

    /**
     * A file's key, to compare paths: either separator; without case where the file system has none (Windows,
     * macOS, and a path with a drive letter, which is a Windows one). On Linux Form1.cs and form1.cs are two files.
     */
    fun fileKey(path: String, ignoreCase: Boolean = caseless): String =
        path.replace('\\', '/').let { if (ignoreCase || windowsPath.containsMatchIn(it)) it.lowercase() else it }

    private val windowsPath = Regex("""^[A-Za-z]:/""")

    /**
     * Whether a C# file is a class the designer opens: its .Designer.cs part exists (in any spelling); else it
     * declares InitializeComponent (a part named otherwise, a form kept in one file), or a class whose base type is a
     * form, a user control or a control as the source names it (a class its constructor builds). The server decides;
     * this only says which files are offered.
     */
    fun isDesignable(path: String): Boolean {
        if (!isSourceFile(path)) return false
        val designer = File(designerFileOf(path))
        if (designer.isFile || designer.parentFile?.listFiles()?.any { it.name.equals(designer.name, ignoreCase = true) } == true) return true
        return try {
            val text = File(path).readText()
            // A VB form is designed from its InitializeComponent, in its .Designer.vb or another part.
            if (sourceExtension(path) == ".vb") vbInitializeComponent.containsMatchIn(text) else designableText(text)
        } catch (e: java.io.IOException) {
            false
        }
    }

    private val initializeComponent = Regex("""\bvoid\s+InitializeComponent\s*\(\s*\)""")
    private val vbInitializeComponent = Regex("""\bSub\s+InitializeComponent\s*\(\s*\)""", RegexOption.IGNORE_CASE)
    private val classBase = Regex("""\bclass\s+\w+(?:\s*<[^>]*>)?\s*:\s*(?:global::)?([\w.]+)""")

    /** Whether a C# source declares InitializeComponent, or a class deriving from a ...Form, ...UserControl or ...Control. */
    fun designableText(text: String): Boolean {
        if (initializeComponent.containsMatchIn(text)) return true
        val base = classBase.find(text)?.groupValues?.get(1)?.substringAfterLast('.') ?: return false
        return base.endsWith("Form") || base.endsWith("UserControl") || base.endsWith("Control")
    }

    /** The file, resolved, when it is inside the project's folder (the only files the client may open); else null. */
    fun projectFile(projectDirectory: File, path: String): File? {
        val root = projectDirectory.canonicalFile
        val file = File(path).let { if (it.isAbsolute) it else File(root, path) }.canonicalFile
        return if (file != root && file.toPath().startsWith(root.toPath())) file else null
    }

    /** The nearest .csproj or .vbproj at or above the file's folder, or null; a .csproj first in one folder. */
    fun findProject(path: String): File? {
        var folder: File? = File(path).absoluteFile.parentFile
        while (folder != null) {
            folder.listFiles { f -> f.isFile && f.name.endsWith(".csproj", ignoreCase = true) }?.firstOrNull()?.let { return it }
            folder.listFiles { f -> f.isFile && f.name.endsWith(".vbproj", ignoreCase = true) }?.firstOrNull()?.let { return it }
            folder = folder.parentFile
        }
        return null
    }

    private data class ProjectKind(val stamp: Long, val winFormsNT: Boolean)

    private val projectKinds = java.util.concurrent.ConcurrentHashMap<String, ProjectKind>()
    private val useWindowsForms = Regex("""<UseWindowsForms>\s*true\s*</UseWindowsForms>""", RegexOption.IGNORE_CASE)
    private val winFormsNTMarks = listOf(
        Regex("""Include="[^"]*WinFormsNT(\.csproj)?"""", RegexOption.IGNORE_CASE),
        Regex("""<ReferencesWinFormsNT>\s*true\s*</ReferencesWinFormsNT>""", RegexOption.IGNORE_CASE),
        Regex("""Sdk="[^"]*WinForms-?NT""", RegexOption.IGNORE_CASE),
    )

    /**
     * Whether a project uses winforms-nt: it references it (a package or project named
     * WinFormsNT, the ReferencesWinFormsNT switch, or the restored assets name it) and is not a stock Windows Forms
     * project (UseWindowsForms). Read again when the project or its assets change. As the VS Code extension decides.
     */
    fun isWinFormsNTProject(project: File): Boolean {
        val assets = File(project.parentFile, "obj/project.assets.json")
        val stamp = maxOf(project.lastModified(), assets.lastModified())
        projectKinds[project.path]?.let { if (it.stamp == stamp) return it.winFormsNT }
        val winFormsNT = try {
            val text = project.readText()
            !useWindowsForms.containsMatchIn(text) && (winFormsNTMarks.any { it.containsMatchIn(text) }
                || (assets.isFile && assets.readText().lowercase().contains("\"winformsnt/")))
        } catch (e: java.io.IOException) {
            false
        }
        projectKinds[project.path] = ProjectKind(stamp, winFormsNT)
        return winFormsNT
    }

    /** Whether a C# file is a designable class of a winforms-nt project: the only files this designer claims. */
    fun isWinFormsNTForm(path: String): Boolean {
        if (!isDesignable(path)) return false
        val project = findProject(path) ?: return false
        return isWinFormsNTProject(project)
    }

    /**
     * The MCP client configuration of a designer server started with --mcp: the URL of its endpoint
     * and the session token as a bearer token, in the "servers" form of GitHub Copilot's mcp.json.
     */
    fun mcpConfiguration(csproj: File, port: Int, token: String): String {
        val server = JsonObject().apply {
            addProperty("type", "http")
            addProperty("url", "http://127.0.0.1:$port/mcp")
            add("headers", JsonObject().apply { addProperty("Authorization", "Bearer $token") })
        }
        val servers = JsonObject().apply { add("winforms-nt-designer-" + csproj.nameWithoutExtension.lowercase(), server) }
        return com.google.gson.GsonBuilder().setPrettyPrinting().create().toJson(JsonObject().apply { add("servers", servers) })
    }

    /** The button of a stopped or failed designer, as in Visual Studio. */
    const val RESTART = "Restart the designer"

    /** What a designer shows when its project's server exited without being stopped. */
    fun stoppedText(exitCode: Int?): String =
        "The designer server stopped unexpectedly${exitCode?.let { " (exit code $it)" } ?: ""}. The form's unsaved changes are kept; the IDE's log (Help > Show Log) may say why."

    /** What a designer shows when it could not start. */
    fun startFailedText(error: Throwable): String = "The designer could not start: ${error.message ?: error.toString()}"

    /** The server's first stdout line: {"port": n, ...}. */
    fun port(line: String): Int {
        val port = JsonParser.parseString(line).asJsonObject.get("port")?.asInt ?: 0
        require(port > 0) { "The designer server printed no port: $line" }
        return port
    }
}
