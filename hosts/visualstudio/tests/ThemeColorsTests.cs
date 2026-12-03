// Visual Studio's theme colors for the page's panels: the names are the ones the bridge's fixtures list
// (themeKeys.vs, which the client's tests read too), each is a color of a known category, and the colors are read
// through the color service as "#rrggbb" or "#rrggbbaa".
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using Xunit;

namespace WinFormsNT.Designer.VisualStudio.Tests
{
    public class ThemeColorsTests
    {
        private static string[] FixtureNames()
        {
            DirectoryInfo? folder = new DirectoryInfo(AppContext.BaseDirectory);
            while (folder != null && !File.Exists(Path.Combine(folder.FullName, "shared", "web-client", "test", "hostbridge.fixtures.json")))
            {
                folder = folder.Parent;
            }

            Assert.True(folder != null, "shared/web-client/test/hostbridge.fixtures.json was not found above the tests.");
            JObject fixtures = JObject.Parse(File.ReadAllText(Path.Combine(folder!.FullName, "shared", "web-client", "test", "hostbridge.fixtures.json")));
            return ((JArray)fixtures["themeKeys"]!["vs"]!).Select(n => (string)n!).ToArray();
        }

        [Fact]
        public void Names_AreTheOnesThePageReads()
        {
            Assert.Equal(FixtureNames().OrderBy(n => n, StringComparer.Ordinal), ThemeColors.Names.OrderBy(n => n, StringComparer.Ordinal));
        }

        [Fact]
        public void Names_AreKeysOfVisualStudiosOwnColorClasses()
        {
            // The SDK's assemblies beside the tests (the project file copies them; they are not referenced): each name
            // of Environment, TreeView and SearchControl is a key PlatformUI declares, of the category and the kind
            // ThemeColors.Key says. Shell is Visual Studio 2026's: this SDK (17.10) has no class for it, and its names
            // are the theme files'.
            string folder = Path.Combine(AppContext.BaseDirectory, "vssdk");
            Assert.True(File.Exists(Path.Combine(folder, "Microsoft.VisualStudio.Shell.15.0.dll")), $"The Visual Studio SDK's assemblies are not in {folder}.");
            System.Reflection.Assembly[] assemblies =
            {
                System.Reflection.Assembly.LoadFrom(Path.Combine(folder, "Microsoft.VisualStudio.Shell.15.0.dll")),
                System.Reflection.Assembly.LoadFrom(Path.Combine(folder, "Microsoft.VisualStudio.Shell.Framework.dll")),
            };
            var classes = new Dictionary<string, string> { ["Environment"] = "EnvironmentColors", ["TreeView"] = "TreeViewColors", ["SearchControl"] = "SearchControlColors" };
            int checkedNames = 0;
            foreach (string name in ThemeColors.Names.Where(n => !n.StartsWith("Shell.", StringComparison.Ordinal)))
            {
                string category = name.Substring(0, name.IndexOf('.'));
                string color = name.Substring(name.IndexOf('.') + 1);
                (Guid Category, string Name, bool Foreground) key = ThemeColors.Key(name)!.Value;
                Type? type = assemblies.Select(a => a.GetType("Microsoft.VisualStudio.PlatformUI." + classes[category], false)).FirstOrDefault(t => t != null);
                Assert.True(type != null, $"Visual Studio's SDK has no {classes[category]}.");
                // A key's own name is the color's in the theme (TreeViewColors.SelectedItemActiveColorKey is
                // "SelectedItemActive", EnvironmentColors.SystemGrayTextColorKey "GrayText"); a color's text is a key
                // of the same name and the foreground kind (SelectedItemActiveTextColorKey).
                var keys = type!.GetProperties(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static)
                    .Where(p => p.Name.EndsWith("ColorKey", StringComparison.Ordinal))
                    .Select(p => p.GetValue(null)!)
                    .Select(k => (
                        Category: (Guid)k.GetType().GetProperty("Category")!.GetValue(k)!,
                        Name: (string)k.GetType().GetProperty("Name")!.GetValue(k)!,
                        Kind: k.GetType().GetProperty("KeyType")!.GetValue(k)!.ToString()))
                    .ToList();
                Assert.True(keys.Count > 10, $"{type.Name} has no color keys.");
                Assert.True(
                    keys.Contains((key.Category, key.Name, key.Foreground ? "ForegroundColor" : "BackgroundColor")),
                    $"\"{name}\" is no color of Visual Studio: {type.Name} has no {(key.Foreground ? "foreground" : "background")} key named {key.Name} in the category {key.Category}.");
                checkedNames++;
            }

            Assert.Equal(ThemeColors.Names.Count(n => !n.StartsWith("Shell.", StringComparison.Ordinal)), checkedNames);
            Assert.True(checkedNames > 30);
        }

        [Fact]
        public void Key_IsTheCategoryAndTheColor_AndTheForegroundOfATextName()
        {
            foreach (string name in ThemeColors.Names)
            {
                Assert.True(ThemeColors.Key(name) != null, $"\"{name}\" has no category.");
            }

            Assert.Equal((new Guid("92ecf08e-8b13-4cf4-99e9-ae2692382185"), "SelectedItemActive", false), ThemeColors.Key("TreeView.SelectedItemActive"));
            Assert.Equal((new Guid("92ecf08e-8b13-4cf4-99e9-ae2692382185"), "SelectedItemActive", true), ThemeColors.Key("TreeView.SelectedItemActiveText"));
            // A color of its own whose name ends in Text.
            Assert.Equal((new Guid("624ed9c3-bdfd-41fa-96c3-7c824ea32e3d"), "ToolWindowText", false), ThemeColors.Key("Environment.ToolWindowText"));
            Assert.Equal((new Guid("73708ded-2d56-4aad-b8eb-73b20d3f4bff"), "SubtleFillSecondary", false), ThemeColors.Key("Shell.SubtleFillSecondary"));
            Assert.Null(ThemeColors.Key("Editor.Background"));
            Assert.Null(ThemeColors.Key("TreeView"));
            Assert.Null(ThemeColors.Key("TreeView."));
        }

        [Fact]
        public void Hex_WritesTheAlphaOnlyWhenTheColorIsNotOpaque()
        {
            Assert.Equal("#1f1f1f", ThemeColors.Hex(255, 0x1f, 0x1f, 0x1f));
            Assert.Equal("#ffffff0f", ThemeColors.Hex(0x0f, 255, 255, 255));
            Assert.Equal("#00000000", ThemeColors.Hex(0, 0, 0, 0));
        }

        [Fact]
        public void Read_AsksTheColorServiceForEachName_AndLeavesOutWhatTheThemeDoesNotHave()
        {
            var asked = new List<(Guid Category, string Name, bool Foreground)>();
            Dictionary<string, string> colors = ThemeColors.Read(
                (category, name, foreground) =>
                {
                    asked.Add((category, name, foreground));
                    return name switch
                    {
                        "ToolWindowBackground" => 0xFF1F1F1Fu,
                        "SelectedItemActive" => foreground ? 0xFFFAFAFAu : 0xFF3D3D3Du,
                        "SubtleFillSecondary" => 0x0FFFFFFFu,
                        // What the service answers for a color the theme does not have.
                        "ToolWindowText" => 0u,
                        "GrayText" => null,
                        "ComboBoxBorder" => throw new ArgumentException("No such color."),
                        _ => null,
                    };
                },
                shell: true);

            Assert.Equal(ThemeColors.Names.Count, asked.Count);
            Assert.Equal(
                new Dictionary<string, string>
                {
                    ["Environment.ToolWindowBackground"] = "#1f1f1f",
                    ["TreeView.SelectedItemActive"] = "#3d3d3d",
                    ["TreeView.SelectedItemActiveText"] = "#fafafa",
                    ["Shell.SubtleFillSecondary"] = "#ffffff0f",
                },
                colors);
        }

        [Fact]
        public void Read_DoesNotAskAVisualStudioWithoutTheShellColorsForThem()
        {
            var asked = new List<Guid>();
            Dictionary<string, string> colors = ThemeColors.Read(
                (category, name, foreground) =>
                {
                    asked.Add(category);
                    return 0xFF000000u;
                },
                shell: false);

            Assert.DoesNotContain(ThemeColors.Categories["Shell"], asked);
            Assert.DoesNotContain(colors.Keys, k => k.StartsWith("Shell.", StringComparison.Ordinal));
            Assert.Equal(ThemeColors.Names.Count(n => !n.StartsWith("Shell.", StringComparison.Ordinal)), colors.Count);
            Assert.All(colors.Values, v => Assert.Equal("#000000", v));
        }

        [Fact]
        public void FontSize_IsWholePixels_AndNothingOutOfRange()
        {
            Assert.Equal(12, ThemeColors.FontSize(12));
            Assert.Equal(13, ThemeColors.FontSize(12.5));
            Assert.Equal(15, ThemeColors.FontSize(14.6667));
            Assert.Null(ThemeColors.FontSize(0));
            Assert.Null(ThemeColors.FontSize(double.NaN));
            Assert.Null(ThemeColors.FontSize(96));
        }

        [Fact]
        public void Theme_WritesTheColorsAndTheFont_AndNeitherWithoutThem()
        {
            Assert.Equal("{\"type\":\"theme\",\"theme\":\"dark\"}", Messages.Theme("dark"));
            Assert.Equal(
                "{\"type\":\"theme\",\"theme\":\"light\",\"colors\":{\"TreeView.Glyph\":\"#1e1e1e\"},\"font\":{\"family\":\"Segoe UI\",\"size\":12}}",
                Messages.Theme("light", new Dictionary<string, string> { ["TreeView.Glyph"] = "#1e1e1e" }, "Segoe UI", 12));
            // A font needs its family and its size.
            Assert.Equal("{\"type\":\"theme\",\"theme\":\"dark\",\"colors\":{}}", Messages.Theme("dark", new Dictionary<string, string>(), null, 12));
            Assert.Equal("{\"type\":\"theme\",\"theme\":\"dark\"}", Messages.Theme("dark", null, "Segoe UI", null));
        }
    }
}
