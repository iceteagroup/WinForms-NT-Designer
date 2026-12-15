package com.winformsnt.designer

import com.intellij.ide.FileIconProvider
import com.intellij.openapi.project.Project
import com.intellij.openapi.util.IconLoader
import com.intellij.openapi.vfs.VirtualFile
import java.io.File
import java.util.concurrent.ConcurrentHashMap
import javax.swing.Icon

/**
 * The icons of the WinForms NT Designer (tools/icons/gen-icons.mjs): the blue form-window mark and the files with the
 * WinForms NT badge, each with a `_dark` variant the platform picks on a dark theme.
 */
object WinFormsNTIcons {
    @JvmField val Designer: Icon = load("designer")
    @JvmField val Form: Icon = load("fileForm")
    @JvmField val DesignerCs: Icon = load("fileDesignerCs")
    @JvmField val Resx: Icon = load("fileResx")

    private fun load(name: String) = IconLoader.getIcon("/icons/$name.svg", WinFormsNTIcons::class.java)
}

/**
 * The icons of a form's files in the IDE's file views and editor tabs: the form's .cs, its .Designer.cs and its .resx,
 * in a winforms-nt project only (a stock WinForms project keeps the IDE's icons); and the designer's own tab
 * ([DesignerVirtualFile]), which would otherwise show the plain-text icon. Asked for often and on the UI thread, so it
 * looks only at names beside the file and a project's answer is kept until its file changes.
 */
class DesignerIcons : FileIconProvider {
    override fun getIcon(file: VirtualFile, flags: Int, project: Project?): Icon? {
        if (file is DesignerVirtualFile) return WinFormsNTIcons.Designer
        if (!file.isInLocalFileSystem || file.isDirectory) return null
        val icon = FormFileIcons.kind(file.name) { sibling -> file.parent?.findChild(sibling) != null } ?: return null
        val csproj = Messages.findProject(file.path) ?: return null
        return if (FormFileIcons.isWinFormsNTProject(csproj)) icon.icon() else null
    }
}

/** Which of a form's files a name is, from the names beside it (testable without the IDE). */
object FormFileIcons {
    enum class Kind(val icon: () -> Icon) { Form({ WinFormsNTIcons.Form }), DesignerCs({ WinFormsNTIcons.DesignerCs }), Resx({ WinFormsNTIcons.Resx }) }

    /**
     * The kind of a file of a form: a .cs with a .Designer.cs beside it, that .Designer.cs, or the form's .resx; a VB
     * form's .vb and .Designer.vb the same.
     */
    fun kind(name: String, exists: (String) -> Boolean): Kind? {
        val lower = name.lowercase()
        return when {
            lower.endsWith(".designer.cs") -> if (exists(name.dropLast(".Designer.cs".length) + ".cs")) Kind.DesignerCs else null
            lower.endsWith(".designer.vb") -> if (exists(name.dropLast(".Designer.vb".length) + ".vb")) Kind.DesignerCs else null
            lower.endsWith(".cs") -> if (exists(name.dropLast(3) + ".Designer.cs")) Kind.Form else null
            lower.endsWith(".vb") -> if (exists(name.dropLast(3) + ".Designer.vb")) Kind.Form else null
            lower.endsWith(".resx") && !lower.substringBeforeLast(".resx").contains('.') ->
                if (exists(name.dropLast(5) + ".Designer.cs") || exists(name.dropLast(5) + ".Designer.vb")) Kind.Resx else null
            else -> null
        }
    }

    private val projects = ConcurrentHashMap<String, Pair<Long, Boolean>>()

    /**
     * Whether a project uses winforms-nt (as Visual Studio's FormIcons decides): it does not set UseWindowsForms,
     * and it is built on the WinForms-NT project SDK, references a WinFormsNT project, or its restore names the
     * WinFormsNT or WinForms-NT package. The SDK and package id is IceTeaGroup.WinForms-NT; WinForms-NT, the id before
     * it, is still accepted for projects made with it.
     */
    fun isWinFormsNTProject(csproj: File): Boolean {
        val assets = File(csproj.parentFile, "obj/project.assets.json")
        val stamp = maxOf(csproj.lastModified(), assets.lastModified())
        projects[csproj.path]?.let { (at, result) -> if (at == stamp) return result }
        val result = try {
            isWinFormsNTProjectText(csproj.readText(), if (assets.isFile) assets.readText() else null)
        } catch (e: java.io.IOException) {
            false
        }
        projects[csproj.path] = stamp to result
        return result
    }

    fun isWinFormsNTProjectText(csproj: String, assets: String?): Boolean =
        !Regex("""<UseWindowsForms>\s*true\s*</UseWindowsForms>""", RegexOption.IGNORE_CASE).containsMatchIn(csproj) &&
            (Regex("""Sdk="(IceTeaGroup\.)?WinForms-NT[/"]""", RegexOption.IGNORE_CASE).containsMatchIn(csproj) ||
                Regex("""Include="[^"]*WinFormsNT(\.csproj)?"""", RegexOption.IGNORE_CASE).containsMatchIn(csproj) ||
                assets?.contains("\"WinFormsNT/", ignoreCase = true) == true ||
                assets?.contains("\"WinForms-NT/", ignoreCase = true) == true ||
                assets?.contains("\"IceTeaGroup.WinForms-NT/", ignoreCase = true) == true)
}
