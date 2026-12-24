// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.ComponentModel;
using System.ComponentModel.Design.Serialization;
using System.Globalization;

namespace WinFormsNT.Designer.Serialization;

/// <summary>
///  The converter of <see cref="decimal"/> while designing: a number is described by the simplest constructor that gives
///  exactly the same number, <c>new decimal(100)</c> or <c>new decimal(1.4673D)</c>, not by its four parts
///  (<c>new decimal(new int[] {100, 0, 0, 0})</c>). The parts remain for what no other constructor gives: 1.50, whose
///  last zero a double doesn't have, or a number with more digits than a double's constructor keeps (15).
/// </summary>
internal sealed class ShortDecimalConverter : DecimalConverter
{
    /// <summary>Beyond it a double may round to more than <see cref="decimal.MaxValue"/>, which its constructor refuses.</summary>
    private const decimal LargestDouble = 1e28m;

    /// <summary>Makes it the converter of <see cref="decimal"/> in this process.</summary>
    public static void Install() => TypeDescriptor.AddAttributes(typeof(decimal), new TypeConverterAttribute(typeof(ShortDecimalConverter)));

    public override object? ConvertTo(ITypeDescriptorContext? context, CultureInfo? culture, object? value, Type destinationType)
    {
        if (destinationType == typeof(InstanceDescriptor) && value is decimal number)
        {
            // Not long.MinValue, which has no literal in Visual Basic.
            if (number is >= int.MinValue and <= int.MaxValue && Same(new decimal((int)number), number))
            {
                return Describe((int)number);
            }

            if (number is > long.MinValue and <= long.MaxValue && Same(new decimal((long)number), number))
            {
                return Describe((long)number);
            }

            if (number is >= -LargestDouble and <= LargestDouble && Same(new decimal((double)number), number))
            {
                return Describe((double)number);
            }
        }

        return base.ConvertTo(context, culture, value, destinationType);
    }

    private static InstanceDescriptor Describe<T>(T argument) where T : struct =>
        new(typeof(decimal).GetConstructor([typeof(T)]), new object[] { argument });

    /// <summary>Whether both are the same number with the same decimal places (1.5 and 1.50 are equal, but not the same).</summary>
    private static bool Same(decimal left, decimal right) => decimal.GetBits(left).AsSpan().SequenceEqual(decimal.GetBits(right));
}
