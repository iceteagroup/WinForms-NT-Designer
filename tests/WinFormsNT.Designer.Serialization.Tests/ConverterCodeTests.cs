// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.ComponentModel;
using System.ComponentModel.Design.Serialization;
using System.Drawing;
using System.Globalization;
using System.Windows.Forms;

namespace WinFormsNT.Designer.Serialization.Tests;

/// <summary>Values are written as their type converters describe them: the designer has no code of its own for a type.</summary>
public sealed class ConverterCodeTests
{
    [Fact]
    public void AControlsSegoeUI_IsWrittenAsSegoeUI_WhateverTheMachineDraws()
    {
        using Label label = new() { Font = new Font("Segoe UI", 12F, FontStyle.Bold) };
        Assert.Equal("new System.Drawing.Font(\"Segoe UI\", 12F, System.Drawing.FontStyle.Bold)", CodeValueWriter.Write(label.Font));
        Assert.Equal("Segoe UI, 12pt, style=Bold", new FontConverter().ConvertToInvariantString(label.Font));
    }

    /// <summary>A font that asks for Selawik itself is Selawik, installed or not: only winforms-nt's own stand-in is Segoe UI.</summary>
    [Fact]
    public void AControlsSelawik_IsWrittenAsSelawik()
    {
        using Label label = new() { Font = new Font("Selawik", 10F) };
        Assert.Equal("new System.Drawing.Font(\"Selawik\", 10F)", CodeValueWriter.Write(label.Font));
    }

    [Fact]
    public void Fonts_AreWrittenWithAllThatIsSet()
    {
        const string Point = "System.Drawing.GraphicsUnit.Point";
        Assert.Equal("new System.Drawing.Font(\"Courier New\", 9F)", CodeValueWriter.Write(new Font("Courier New", 9F)));
        Assert.Equal("new System.Drawing.Font(\"Courier New\", 9F, System.Drawing.FontStyle.Regular, System.Drawing.GraphicsUnit.Pixel)", CodeValueWriter.Write(new Font("Courier New", 9F, GraphicsUnit.Pixel)));
        Assert.Equal($"new System.Drawing.Font(\"Courier New\", 9F, System.Drawing.FontStyle.Regular, {Point}, ((byte)(0)))", CodeValueWriter.Write(new Font("Courier New", 9F, FontStyle.Regular, GraphicsUnit.Point, 0)));
        Assert.Equal($"new System.Drawing.Font(\"Courier New\", 9F, System.Drawing.FontStyle.Regular, {Point}, ((byte)(1)), false, 600, 0.5F, 0F)", CodeValueWriter.Write(new Font("Courier New", 9F) { Weight = 600, LetterSpacing = 0.5F }));
    }

    [Fact]
    public void Colors_AreWrittenAsVisualStudioDoes()
    {
        Assert.Equal("System.Drawing.Color.Empty", CodeValueWriter.Write(Color.Empty));
        Assert.Equal("System.Drawing.Color.SteelBlue", CodeValueWriter.Write(Color.SteelBlue));
        Assert.Equal("System.Drawing.SystemColors.Control", CodeValueWriter.Write(SystemColors.Control));
        Assert.Equal("System.Drawing.Color.FromArgb(((int)(((byte)(1)))), ((int)(((byte)(2)))), ((int)(((byte)(3)))))", CodeValueWriter.Write(Color.FromArgb(1, 2, 3)));
        Assert.Equal("System.Drawing.Color.FromArgb(((int)(((byte)(9)))), ((int)(((byte)(1)))), ((int)(((byte)(2)))), ((int)(((byte)(3)))))", CodeValueWriter.Write(Color.FromArgb(9, 1, 2, 3)));
    }

    [Fact]
    public void Enums_AreWrittenAsVisualStudioDoes()
    {
        Assert.Equal("System.Windows.Forms.DockStyle.Fill", CodeValueWriter.Write(DockStyle.Fill));
        Assert.Equal("((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Left)))", CodeValueWriter.Write(AnchorStyles.Top | AnchorStyles.Left));
        Assert.Equal("((System.Windows.Forms.Keys)((System.Windows.Forms.Keys.Control | System.Windows.Forms.Keys.S)))", CodeValueWriter.Write(Keys.Control | Keys.S));
        Assert.Equal("((System.Windows.Forms.DockStyle)(77))", CodeValueWriter.Write((DockStyle)77));
    }

    /// <summary>A decimal is written by the simplest constructor that gives exactly the same number, else by its parts.</summary>
    [Theory]
    [InlineData("0", "new decimal(0)")]
    [InlineData("100", "new decimal(100)")]
    [InlineData("-100", "new decimal(-100)")]
    [InlineData("2147483647", "new decimal(2147483647)")]
    [InlineData("2147483648", "new decimal(((long)(2147483648)))")]
    [InlineData("-3000000000", "new decimal(((long)(-3000000000)))")]
    [InlineData("9223372036854775807", "new decimal(((long)(9223372036854775807)))")]
    [InlineData("9223372036854775808", "new decimal(new int[] {0, -2147483648, 0, 0})")]
    [InlineData("79228162514264337593543950335", "new decimal(new int[] {-1, -1, -1, 0})")]
    [InlineData("-79228162514264337593543950335", "new decimal(new int[] {-1, -1, -1, -2147483648})")]
    [InlineData("1.4673", "new decimal(1.4673D)")]
    [InlineData("-0.1", "new decimal(-0.1D)")]
    [InlineData("0.00001", "new decimal(1E-05D)")]
    [InlineData("100000000000000000000", "new decimal(1E+20D)")]
    [InlineData("1.0", "new decimal(new int[] {10, 0, 0, 65536})")]
    [InlineData("1.50", "new decimal(new int[] {150, 0, 0, 131072})")]
    [InlineData("1.2345678901234567", "new decimal(new int[] {1567312775, 2874452, 0, 1048576})")]
    public void Decimals_AreWrittenByTheSimplestConstructor(string number, string code)
    {
        decimal value = decimal.Parse(number, CultureInfo.InvariantCulture);
        Assert.Equal(code, CodeValueWriter.Write(value));
        InstanceDescriptor descriptor = (InstanceDescriptor)TypeDescriptor.GetConverter(typeof(decimal)).ConvertTo(value, typeof(InstanceDescriptor))!;
        Assert.Equal(decimal.GetBits(value), decimal.GetBits((decimal)descriptor.Invoke()!));
    }

    [Fact]
    public void ATypesOwnConverter_IsUsed()
        => Assert.Equal("WinFormsNT.Designer.Serialization.Tests.ConverterCodeTests.Celsius.FromKelvin(300F)", CodeValueWriter.Write(new Celsius(300F)));

    [TypeConverter(typeof(CelsiusConverter))]
    public sealed record Celsius(float Kelvin)
    {
        public static Celsius FromKelvin(float kelvin) => new(kelvin);
    }

    private sealed class CelsiusConverter : TypeConverter
    {
        public override bool CanConvertTo(ITypeDescriptorContext? context, Type? destinationType)
            => destinationType == typeof(InstanceDescriptor) || base.CanConvertTo(context, destinationType);

        public override object? ConvertTo(ITypeDescriptorContext? context, CultureInfo? culture, object? value, Type destinationType)
            => destinationType == typeof(InstanceDescriptor)
                ? new InstanceDescriptor(typeof(Celsius).GetMethod(nameof(Celsius.FromKelvin)), new object[] { ((Celsius)value!).Kelvin })
                : base.ConvertTo(context, culture, value, destinationType);
    }
}
