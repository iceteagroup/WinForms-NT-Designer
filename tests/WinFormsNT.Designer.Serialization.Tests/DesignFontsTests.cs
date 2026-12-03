// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.Drawing;
using System.Windows.Forms;

namespace WinFormsNT.Designer.Serialization.Tests;

/// <summary>a font is written with the family the form asked for, on every OS.</summary>
public sealed class DesignFontsTests
{
    [Fact]
    public void AControlsSegoeUI_IsWrittenAsSegoeUI_WhateverTheMachineDraws()
    {
        using Label label = new() { Font = new Font("Segoe UI", 12F, FontStyle.Bold) };
        Assert.Equal("new System.Drawing.Font(\"Segoe UI\", 12F, System.Drawing.FontStyle.Bold, System.Drawing.GraphicsUnit.Point)", CodeValueWriter.Write(label.Font));
        Assert.StartsWith("Segoe UI, 12pt", DesignFonts.WithRequestedFamily(label.Font, new FontConverter().ConvertToInvariantString(label.Font)), StringComparison.Ordinal);
    }

    /// <summary>A font that asks for Selawik itself is Selawik, installed or not: only winforms-nt's own stand-in is Segoe UI.</summary>
    [Fact]
    public void AControlsSelawik_IsWrittenAsSelawik()
    {
        using Label label = new() { Font = new Font("Selawik", 10F) };
        Assert.Equal("Selawik", DesignFonts.RequestedFamily(label.Font));
    }

    [Fact]
    public void AnotherFamily_IsTheOneAskedFor()
    {
        using Font font = new("Courier New", 9F);
        Assert.Equal("Courier New", DesignFonts.RequestedFamily(font));
    }
}
