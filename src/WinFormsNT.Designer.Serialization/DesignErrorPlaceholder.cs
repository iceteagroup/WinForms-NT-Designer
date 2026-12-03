// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

using System.ComponentModel;
using System.Drawing;
using System.Windows.Forms;

namespace WinFormsNT.Designer.Serialization;

/// <summary>
///  What the designer shows in place of a control whose constructor threw: a box at the control's
///  place, under its name, that says which type failed and why. The statements on the control run on the box where
///  they are a Control's (its Location, Size, Dock, its parent's Controls.Add), and are kept as written where they
///  are not (WFD4001); the source is never rewritten for it. Only a Control's members: whatever is set on it in the
///  designer is a member the real control has too.
/// </summary>
[ToolboxItem(false)]
[DesignTimeVisible(true)]
public sealed class DesignErrorPlaceholder : Control
{
    /// <summary>A placeholder for <paramref name="failedType"/>, whose constructor threw <paramref name="message"/>.</summary>
    public DesignErrorPlaceholder(Type failedType, string message)
    {
        FailedType = failedType;
        Failure = message;
        SetStyle(ControlStyles.ResizeRedraw, true);
        // The size a control gets from the toolbox until the statements give it its own.
        Size = new Size(100, 50);
    }

    /// <summary>The control's type, whose constructor threw.</summary>
    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Type FailedType { get; }

    /// <summary>What the constructor threw.</summary>
    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public string Failure { get; }

    /// <summary>The box's text: the type and the failure.</summary>
    public string Message => $"{FailedType.Name} could not be created: {Failure}";

    /// <inheritdoc/>
    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        Rectangle box = new(0, 0, Width - 1, Height - 1);
        using (SolidBrush back = new(Color.FromArgb(255, 255, 240, 240)))
        {
            e.Graphics.FillRectangle(back, box);
        }

        using (Pen border = new(Color.FromArgb(255, 200, 0, 0)))
        {
            e.Graphics.DrawRectangle(border, box);
        }

        using SolidBrush text = new(Color.FromArgb(255, 160, 0, 0));
        e.Graphics.DrawString(Message, Font, text, new RectangleF(4, 4, Math.Max(0, Width - 8), Math.Max(0, Height - 8)));
    }
}
