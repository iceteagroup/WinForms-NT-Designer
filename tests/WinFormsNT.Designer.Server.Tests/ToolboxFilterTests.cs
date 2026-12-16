// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.ComponentModel;
using System.Windows.Forms;
using WinFormsNT.Designer.Server.Documents;

namespace WinFormsNT.Designer.Server.Tests;

/// <summary>
///  The toolbox's rules that need no project: Visual Studio's [ToolboxItemFilter] matching, and the category a
///  winforms-nt type is listed in (its own [Category] first, as winforms-nt's Modern controls say "Modern").
/// </summary>
public sealed class ToolboxFilterTests
{
    private static ToolboxItemFilterAttribute F(string filter, ToolboxItemFilterType type = ToolboxItemFilterType.Allow) => new(filter, type);

    private static bool Allows(ToolboxItemFilterAttribute[] item, ToolboxItemFilterAttribute[] designer, bool custom = true)
        => DocumentHost.FiltersAllow(item, designer, () => custom);

    [Fact]
    public void AllowFilters_ChangeNothing()
    {
        // A form ("System.Windows.Forms", "...Control.TopLevel") takes a button, a main menu, a component without filters.
        ToolboxItemFilterAttribute[] form = [F("System.Windows.Forms"), F("System.Windows.Forms.Control.TopLevel")];
        Assert.True(Allows([F("System.Windows.Forms")], form));
        Assert.True(Allows([F("System.Windows.Forms.MainMenu")], form));
        Assert.True(Allows([], form));
        Assert.True(Allows([F("Vendor")], []));
    }

    [Fact]
    public void ARequireFilter_NeedsTheSameStringOnTheOtherSide()
    {
        Assert.False(Allows([F("Vendor.Reports", ToolboxItemFilterType.Require)], [F("System.Windows.Forms")]));
        Assert.True(Allows([F("Vendor.Reports", ToolboxItemFilterType.Require)], [F("Vendor.Reports")]));

        // On the designer: only items that share the string.
        ToolboxItemFilterAttribute[] report = [F("Vendor.Reports", ToolboxItemFilterType.Require)];
        Assert.False(Allows([F("System.Windows.Forms")], report));
        Assert.False(Allows([], report));
        Assert.True(Allows([F("Vendor.Reports")], report));
    }

    [Fact]
    public void APreventFilter_RefusesWhatSharesItsString()
    {
        Assert.False(Allows([F("System.Windows.Forms")], [F("System.Windows.Forms", ToolboxItemFilterType.Prevent)]));
        Assert.False(Allows([F("System.Windows.Forms", ToolboxItemFilterType.Prevent)], [F("System.Windows.Forms")]));
        Assert.True(Allows([F("Vendor")], [F("System.Windows.Forms", ToolboxItemFilterType.Prevent)]));
    }

    [Fact]
    public void ACustomFilter_AsksTheRootDesigner()
    {
        // On the designer: it is asked for every item.
        Assert.False(Allows([F("System.Windows.Forms")], [F("Vendor.Pages", ToolboxItemFilterType.Custom)], custom: false));
        Assert.True(Allows([F("System.Windows.Forms")], [F("Vendor.Pages", ToolboxItemFilterType.Custom)], custom: true));

        // On the item: when the designer shares its string.
        Assert.False(Allows([F("Vendor.Pages", ToolboxItemFilterType.Custom)], [F("Vendor.Pages")], custom: false));
        Assert.True(Allows([F("Vendor.Pages", ToolboxItemFilterType.Custom)], [F("System.Windows.Forms")], custom: false));

        // Prevent wins before the designer is asked.
        Assert.False(Allows([F("Vendor.Pages", ToolboxItemFilterType.Prevent)], [F("Vendor.Pages", ToolboxItemFilterType.Custom)], custom: true));
    }

    [Category("Modern")]
    public sealed class ModernSample : Control
    {
    }

    // A vendor's base that is no item, and a control derived from it in the same assembly, and one that says true again.
    [ToolboxItem(false)]
    public class HiddenBase : Control
    {
    }

    public sealed class DerivedFromHiddenBase : HiddenBase
    {
    }

    [ToolboxItem(true)]
    public sealed class ShownAgain : HiddenBase
    {
    }

    public sealed class DerivedFromControl : Control
    {
    }

    /// <summary>
    ///  The three designers' rule (WinForms, WPF, MAUI): the nearest [ToolboxItem] up the base chain decides, and a false
    ///  declared in another assembly does not hide: winforms-nt's Control may say false, a control derived from it is
    ///  still an item.
    /// </summary>
    [Fact]
    public void TheNearestToolboxItem_Decides_AndAFalseOfAnotherAssemblyDoesNotHide()
    {
        Assert.True(DocumentHost.ToolboxItemHides(typeof(HiddenBase)));
        Assert.True(DocumentHost.ToolboxItemHides(typeof(DerivedFromHiddenBase)));
        Assert.False(DocumentHost.ToolboxItemHides(typeof(ShownAgain)));
        Assert.False(DocumentHost.ToolboxItemHides(typeof(DerivedFromControl)));
        Assert.False(DocumentHost.ToolboxItemHides(typeof(Button)));
    }

    [Fact]
    public void AWinFormsNTType_IsInTheCategoryItNames_ElseInThatOfItsKind()
    {
        Assert.Equal("Modern", DocumentHost.WinFormsNTCategory(typeof(ModernSample)));
        Assert.Equal("Common Controls", DocumentHost.WinFormsNTCategory(typeof(Button)));
        Assert.Equal("Containers", DocumentHost.WinFormsNTCategory(typeof(TableLayoutPanel)));
        Assert.Equal("Dialogs", DocumentHost.WinFormsNTCategory(typeof(OpenFileDialog)));

        // winforms-nt's Modern controls say [Category("Modern")] from the package after 1.0.0-preview.7; before, they go by kind.
        Assert.Equal(typeof(KpiPanel).GetCustomAttributes(typeof(CategoryAttribute), true) is [CategoryAttribute { Category: "Modern" }] ? "Modern" : "Common Controls",
            DocumentHost.WinFormsNTCategory(typeof(KpiPanel)));
    }
}
