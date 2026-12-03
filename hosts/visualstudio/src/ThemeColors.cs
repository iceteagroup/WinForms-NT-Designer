// Visual Studio's theme colors the designer's panels take: the toolbox, the property grid and the Document
// Outline are pages of the web client, drawn in the colors of Visual Studio's own tool windows. The page reads each
// color by Visual Studio's own name, "Category.Name" (shared/web-client/src/hosttheme.ts; the bridge's fixtures hold
// the list, themeKeys.vs): the categories of the theme files (Environment, TreeView, SearchControl, and Visual Studio
// 2026's Shell), and the names PlatformUI's keys have (TreeViewColors.SelectedItemActiveColorKey is
// "TreeView.SelectedItemActive", its text TreeViewColors.SelectedItemActiveTextColorKey "TreeView.SelectedItemActiveText").
// No Visual Studio type here: the tests read the colors through a stand-in of the color service.
using System;
using System.Collections.Generic;
using System.Globalization;

namespace WinFormsNT.Designer.VisualStudio
{
    internal static class ThemeColors
    {
        /// <summary>The categories of Visual Studio's theme colors, by the name the theme files give them.</summary>
        public static readonly IReadOnlyDictionary<string, Guid> Categories = new Dictionary<string, Guid>(StringComparer.Ordinal)
        {
            ["Environment"] = new Guid("624ed9c3-bdfd-41fa-96c3-7c824ea32e3d"),
            ["TreeView"] = new Guid("92ecf08e-8b13-4cf4-99e9-ae2692382185"),
            ["SearchControl"] = new Guid("f1095fad-881f-45f1-8580-589e10325eb8"),
            // Visual Studio 2026's Fluent colors: the tool windows' background, the rows' fills, the accent.
            ["Shell"] = new Guid("73708ded-2d56-4aad-b8eb-73b20d3f4bff"),
        };

        /// <summary>
        ///  The names that are the foreground of a color (its "Text" key): "TreeView.SelectedItemActiveText" is the
        ///  foreground of TreeView's SelectedItemActive. Every other name is a color's background, also the ones that
        ///  end in Text (Environment's ToolWindowText is a color of its own).
        /// </summary>
        private static readonly HashSet<string> s_foregrounds = new HashSet<string>(StringComparer.Ordinal)
        {
            "Environment.CommandBarMenuItemMouseOverText",
            "Environment.ToolTipText",
            "Environment.ToolboxContentMouseOverText",
            "SearchControl.UnfocusedText",
            "TreeView.SelectedItemActiveText",
            "TreeView.SelectedItemInactiveText",
        };

        /// <summary>The colors the page reads, as the bridge's fixtures list them (themeKeys.vs).</summary>
        public static readonly IReadOnlyList<string> Names = new[]
        {
            "Environment.ComboBoxBackground",
            "Environment.ComboBoxBorder",
            "Environment.ComboBoxGlyph",
            "Environment.ComboBoxText",
            "Environment.CommandBarGradientBegin",
            "Environment.CommandBarMenuBackgroundGradientBegin",
            "Environment.CommandBarMenuBorder",
            "Environment.CommandBarMenuItemMouseOver",
            "Environment.CommandBarMenuItemMouseOverText",
            "Environment.CommandBarMouseOverBackgroundBegin",
            "Environment.CommandBarSelected",
            "Environment.CommandBarSelectedBorder",
            "Environment.CommandBarTextActive",
            "Environment.CommandBarTextInactive",
            "Environment.CommandBarToolBarSeparator",
            "Environment.GrayText",
            "Environment.PanelHyperlink",
            "Environment.ScrollBarBackground",
            "Environment.ScrollBarThumbBackground",
            "Environment.ScrollBarThumbMouseOverBackground",
            "Environment.ScrollBarThumbPressedBackground",
            "Environment.ToolTip",
            "Environment.ToolTipBorder",
            "Environment.ToolTipText",
            "Environment.ToolWindowBackground",
            "Environment.ToolWindowBorder",
            "Environment.ToolWindowContentGrid",
            "Environment.ToolWindowText",
            "Environment.ToolboxContentMouseOver",
            "Environment.ToolboxContentMouseOverText",
            "SearchControl.FocusedBackground",
            "SearchControl.FocusedBorder",
            "SearchControl.Unfocused",
            "SearchControl.UnfocusedBorder",
            "SearchControl.UnfocusedText",
            "SearchControl.UnfocusedWatermarkText",
            "Shell.AccentFillDefault",
            "Shell.AccentTextFillPrimary",
            "Shell.ControlFillDefault",
            "Shell.ControlStrokeDefault",
            "Shell.ControlStrongFillDefault",
            "Shell.ControlStrongStrokeDefault",
            "Shell.DividerStrokeDefault",
            "Shell.SolidBackgroundFillQuaternary",
            "Shell.SolidBackgroundFillSecondary",
            "Shell.SolidBackgroundFillTertiary",
            "Shell.SubtleFillSecondary",
            "Shell.SubtleFillTertiary",
            "Shell.SurfaceStrokeDefault",
            "Shell.TextFillDisabled",
            "Shell.TextFillPrimary",
            "Shell.TextFillSecondary",
            "TreeView.DragDropInsertionArrow",
            "TreeView.FocusVisualBorder",
            "TreeView.Glyph",
            "TreeView.GlyphMouseOver",
            "TreeView.SelectedItemActive",
            "TreeView.SelectedItemActiveText",
            "TreeView.SelectedItemInactive",
            "TreeView.SelectedItemInactiveText",
        };

        /// <summary>
        ///  Where a name's color is in Visual Studio's color service: its category, the color's name there, and
        ///  whether the value is the color's foreground. Null for a name of no known category.
        /// </summary>
        public static (Guid Category, string Name, bool Foreground)? Key(string name)
        {
            int dot = name.IndexOf('.');
            if (dot <= 0 || dot == name.Length - 1 || !Categories.TryGetValue(name.Substring(0, dot), out Guid category))
            {
                return null;
            }

            string color = name.Substring(dot + 1);
            return s_foregrounds.Contains(name)
                ? (category, color.Substring(0, color.Length - "Text".Length), true)
                : (category, color, false);
        }

        /// <summary>A color as the page takes it: #rrggbb, or #rrggbbaa when it is not opaque.</summary>
        public static string Hex(byte a, byte r, byte g, byte b)
            => a == 255
                ? string.Format(CultureInfo.InvariantCulture, "#{0:x2}{1:x2}{2:x2}", r, g, b)
                : string.Format(CultureInfo.InvariantCulture, "#{0:x2}{1:x2}{2:x2}{3:x2}", r, g, b, a);

        /// <summary>
        ///  The theme's colors by name. <paramref name="lookup"/> is the color service: a color's ARGB by category, name
        ///  and whether its foreground is asked for; null, or 0 (which the service answers for a color the theme does not
        ///  have), leaves the name out, and so does a lookup that throws. <paramref name="shell"/>: whether the Shell
        ///  colors are read at all (Visual Studio 2026 has them; an earlier one is not asked).
        /// </summary>
        public static Dictionary<string, string> Read(Func<Guid, string, bool, uint?> lookup, bool shell)
        {
            var colors = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (string name in Names)
            {
                if (!shell && name.StartsWith("Shell.", StringComparison.Ordinal))
                {
                    continue;
                }

                (Guid Category, string Name, bool Foreground)? key = Key(name);
                if (key == null)
                {
                    continue;
                }

                uint? argb;
                try
                {
                    argb = lookup(key.Value.Category, key.Value.Name, key.Value.Foreground);
                }
                catch (Exception e) when (e is ArgumentException || e is InvalidOperationException || e is System.Runtime.InteropServices.COMException || e is KeyNotFoundException)
                {
                    argb = null;
                }

                if (argb is uint value && value != 0)
                {
                    colors[name] = Hex((byte)(value >> 24), (byte)(value >> 16), (byte)(value >> 8), (byte)value);
                }
            }

            return colors;
        }

        /// <summary>The environment font's size in the page's units: WPF's device-independent pixels are CSS pixels; whole, 8 to 32.</summary>
        public static int? FontSize(double size)
            => double.IsNaN(size) || size < 8 || size > 32 ? (int?)null : (int)Math.Round(size, MidpointRounding.AwayFromZero);
    }
}
