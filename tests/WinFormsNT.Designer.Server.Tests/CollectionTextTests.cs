// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Collections;
using System.ComponentModel;
using WinFormsNT.Designer.Server.Documents;

namespace WinFormsNT.Designer.Server.Tests;

/// <summary>A collection property's text in the grid: its number of items, not "(Collection)".</summary>
public sealed class CollectionTextTests
{
    private static readonly CollectionConverter Converter = new();

    [Fact]
    public void ACollection_ShowsItsNumberOfItems()
    {
        Assert.Equal("(0 Items)", DocumentHost.CollectionText(Converter, new ArrayList(), "(Collection)"));
        Assert.Equal("(1 Item)", DocumentHost.CollectionText(Converter, new ArrayList { 1 }, "(Collection)"));
        Assert.Equal("(3 Items)", DocumentHost.CollectionText(Converter, new ArrayList { 1, 2, 3 }, "(Collection)"));
        // A converter of its own that writes "(Collection)" too.
        Assert.Equal("(2 Items)", DocumentHost.CollectionText(new TypeConverter(), new ArrayList { 1, 2 }, "(Collection)"));
    }

    [Fact]
    public void OtherValues_KeepTheirText()
    {
        Assert.Equal("Text", DocumentHost.CollectionText(new StringConverter(), "Text", "Text"));
        Assert.Equal("(none)", DocumentHost.CollectionText(Converter, null, "(none)"));
        // A collection whose converter writes its own text (a value, not "(Collection)").
        Assert.Equal("a, b", DocumentHost.CollectionText(new TypeConverter(), new ArrayList { "a", "b" }, "a, b"));
    }
}
