using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Windows.Forms;

namespace CustomControls;

/// <summary>A mark on a sampler: a plain object (no converter, no component), created by its parameterless constructor.</summary>
public class Marker
{
    [DefaultValue("")]
    public string Label { get; set; } = "";

    [DefaultValue(0)]
    public int Position { get; set; }
}

/// <summary>
///  A control whose properties have no editor of their own: the fixture of the designer's fallback editors (a list of
///  plain objects, an array of numbers, an object, a nullable value).
/// </summary>
public class Sampler : Control
{
    public Sampler()
    {
        Size = new Size(240, 48);
    }

    /// <summary>The marks: a list that cannot be replaced, of plain objects.</summary>
    [DesignerActionList]
    [Category("Data")]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Content)]
    public List<Marker> Markers { get; } = new();

    /// <summary>More marks: a list of plain objects that can be replaced.</summary>
    [Category("Data")]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Content)]
    public List<Marker> Extras { get; set; } = new();

    /// <summary>A list the control leaves null: there is nothing to edit.</summary>
    [Category("Data")]
    [DefaultValue(null)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Content)]
    public List<Marker>? Spare { get; set; }

    /// <summary>Where the ticks are: an array of numbers.</summary>
    [Category("Data")]
    [DefaultValue(null)]
    public int[]? Ticks { get; set; }

    /// <summary>Anything the application attaches: an object without a converter.</summary>
    [Category("Data")]
    [DefaultValue(null)]
    public object? Payload { get; set; }

    /// <summary>The color of the highlighted mark, or none.</summary>
    [DesignerActionList]
    [Category("Appearance")]
    [DefaultValue(null)]
    public Color? Highlight { get; set; }

    /// <summary>Marked for the quick actions, but not browsable: neither the grid nor the quick actions show it.</summary>
    [DesignerActionList]
    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public int Hidden { get; set; }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        using SolidBrush track = new(GaugeStyle.TrackColor);
        e.Graphics.FillRectangle(track, ClientRectangle);
        using SolidBrush mark = new(Highlight ?? Color.White);
        foreach (Marker marker in Markers)
        {
            e.Graphics.FillRectangle(mark, new Rectangle(marker.Position, 0, 2, Height));
        }
    }
}
