package com.winformsnt.designer

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

class DesignerIconsTest {
    private val files = setOf("Form1.cs", "Form1.Designer.cs", "Form1.resx", "Form1.it.resx", "Program.cs", "Strings.resx")
    private fun kind(name: String) = FormFileIcons.kind(name) { it in files }

    @Test
    fun formFilesAreKnownByTheirNeighbours() {
        assertEquals(FormFileIcons.Kind.Form, kind("Form1.cs"))
        assertEquals(FormFileIcons.Kind.DesignerCs, kind("Form1.Designer.cs"))
        assertEquals(FormFileIcons.Kind.Resx, kind("Form1.resx"))
        assertNull(kind("Form1.it.resx"))
        assertNull(kind("Program.cs"))
        assertNull(kind("Strings.resx"))
    }

    /** a VB form's files get the same icons. */
    @Test
    fun visualBasicFormFilesAreKnownByTheirNeighbours() {
        val vb = setOf("Form2.vb", "Form2.Designer.vb", "Form2.resx", "Module1.vb")
        fun kind(name: String) = FormFileIcons.kind(name) { it in vb }
        assertEquals(FormFileIcons.Kind.Form, kind("Form2.vb"))
        assertEquals(FormFileIcons.Kind.DesignerCs, kind("Form2.Designer.vb"))
        assertEquals(FormFileIcons.Kind.Resx, kind("Form2.resx"))
        assertNull(kind("Module1.vb"))
    }

    @Test
    fun onlyWinFormsNTProjectsGetTheIcons() {
        assertTrue(FormFileIcons.isWinFormsNTProjectText("""<PackageReference Include="WinFormsNT" Version="1.0" />""", null))
        assertTrue(FormFileIcons.isWinFormsNTProjectText("<Project/>", """{"libraries":{"WinFormsNT/1.0.0":{}}}"""))
        assertTrue(FormFileIcons.isWinFormsNTProjectText("""<Project Sdk="WinForms-NT/1.0.0-preview">""", null))
        assertTrue(FormFileIcons.isWinFormsNTProjectText("<Project/>", """{"libraries":{"WinForms-NT/1.0.0":{}}}"""))
        assertTrue(FormFileIcons.isWinFormsNTProjectText("""<Project Sdk="IceTeaGroup.WinForms-NT/1.0.0-preview">""", null))
        assertTrue(FormFileIcons.isWinFormsNTProjectText("<Project/>", """{"libraries":{"IceTeaGroup.WinForms-NT/1.0.0":{}}}"""))
        assertFalse(FormFileIcons.isWinFormsNTProjectText("<UseWindowsForms>true</UseWindowsForms>", """{"WinFormsNT/1.0.0":{}}"""))
        assertFalse(FormFileIcons.isWinFormsNTProjectText("<Project/>", null))
    }
}
