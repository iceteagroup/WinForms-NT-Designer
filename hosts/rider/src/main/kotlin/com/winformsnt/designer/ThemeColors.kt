package com.winformsnt.designer

import java.awt.Color

/**
 * The IDE's colors the designer's panels take: the toolbox, the property grid and the Document Outline are
 * pages of the web client, drawn in the colors of the IDE's own tool windows. The page reads each color by the
 * platform's own name, its UIManager key (shared/web-client/src/hosttheme.ts; the bridge's fixtures hold the list,
 * themeKeys.rider), so any theme of the IDE, light or dark, gives the panels its look.
 */
object ThemeColors {
    /** The UIManager keys the page reads, as the bridge's fixtures list them (themeKeys.rider). */
    val names: List<String> = listOf(
        "ActionButton.hoverBackground",
        "ActionButton.pressedBackground",
        "ActionButton.pressedBorderColor",
        "Borders.color",
        "ComboBox.ArrowButton.iconColor",
        "ComboBox.background",
        "ComboBox.foreground",
        "ComboBox.nonEditableBackground",
        "Component.borderColor",
        "Component.focusColor",
        "Component.focusedBorderColor",
        "Component.infoForeground",
        "Hyperlink.linkColor",
        "Label.disabledForeground",
        "Label.foreground",
        "Label.infoForeground",
        "Link.activeForeground",
        "List.hoverBackground",
        "List.selectionBackground",
        "List.selectionForeground",
        "List.selectionInactiveBackground",
        "List.selectionInactiveForeground",
        "Menu.borderColor",
        "MenuItem.foreground",
        "MenuItem.selectionBackground",
        "MenuItem.selectionForeground",
        "Panel.background",
        "Popup.background",
        "Popup.borderColor",
        "PopupMenu.background",
        "PopupMenu.foreground",
        "ScrollBar.Transparent.hoverThumbColor",
        "ScrollBar.Transparent.thumbColor",
        "ScrollBar.hoverThumbColor",
        "ScrollBar.thumbColor",
        "Separator.separatorColor",
        "Slider.buttonBorderColor",
        "Slider.buttonColor",
        "Slider.trackColor",
        "Table.gridColor",
        "TextField.background",
        "TextField.foreground",
        "TextField.inactiveForeground",
        "ToolTip.background",
        "ToolTip.borderColor",
        "ToolTip.foreground",
        "ToolWindow.background",
        "Tree.background",
        "Tree.foreground",
        "Tree.hoverBackground",
        "Tree.selectionBackground",
        "Tree.selectionForeground",
        "Tree.selectionInactiveBackground",
        "Tree.selectionInactiveForeground",
    )

    /** A color as the page takes it: #rrggbb, or #rrggbbaa when it is not opaque. */
    fun hex(color: Color): String =
        if (color.alpha == 255) String.format("#%02x%02x%02x", color.red, color.green, color.blue)
        else String.format("#%02x%02x%02x%02x", color.red, color.green, color.blue, color.alpha)

    /** The theme's colors by key; a key the theme does not have (the lookup's null) is left out. */
    fun read(lookup: (String) -> Color?): Map<String, String> {
        val colors = LinkedHashMap<String, String>()
        for (name in names) {
            lookup(name)?.let { colors[name] = hex(it) }
        }
        return colors
    }

    /** A font's size for the page: whole CSS pixels, 8 to 32; null for anything else. */
    fun fontSize(size: Float): Int? = if (size.isNaN() || size < 8f || size > 32f) null else Math.round(size)

    /**
     * The labels' font size in the page's CSS pixels. The font's size is in the IDE's own units, the user's scale in
     * it (the IDE's zoom and font size are the size the user reads at): where the runtime scales for the screen (JRE
     * HiDPI, the rule on Windows and macOS) those are the browser's CSS pixels as they are; where it does not, the
     * font's size has the screen's scale in it, which the browser applies itself, so it is taken out.
     */
    fun fontPixels(size: Float, jreHiDpi: Boolean, screenScale: Float): Int? =
        fontSize(if (jreHiDpi || screenScale <= 0f) size else size / screenScale)

    /** A color no theme has: what the platform answers with when a key is not the theme's. */
    private val absent = Color(1, 2, 3, 4)

    /**
     * A color of the IDE's theme by its key, as the platform resolves it (JBColor.namedColor: the theme's value for
     * the key, now); null when the theme has none.
     */
    private fun named(key: String): Color? {
        val color = com.intellij.ui.JBColor.namedColor(key, absent)
        val argb = color.rgb
        return if (argb == absent.rgb) null else Color(argb, true)
    }

    /**
     * The theme message of the bridge as the IDE is now: light or dark, the theme's colors, and the font of the IDE's
     * labels.
     */
    fun message(): String {
        val font = com.intellij.util.ui.JBUI.Fonts.label()
        val size = fontPixels(font.size2D, com.intellij.ui.JreHiDpiUtil.isJreHiDPIEnabled(), com.intellij.ui.scale.JBUIScale.sysScale())
        return Messages.theme(
            if (com.intellij.ui.JBColor.isBright()) "light" else "dark",
            read(::named),
            font.family,
            size,
        )
    }
}
