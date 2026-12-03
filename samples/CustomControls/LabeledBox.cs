using System.Drawing;
using System.Windows.Forms;

namespace CustomControls;

/// <summary>A composite custom control: a panel with a caption label and a text box.</summary>
public class LabeledBox : UserControl
{
    private readonly Label _caption = new() { Text = "Caption", AutoSize = true, Location = new Point(4, 6) };
    private readonly TextBox _text = new() { Location = new Point(80, 3), Width = 150 };

    public LabeledBox()
    {
        Size = new Size(240, 30);
        Controls.Add(_caption);
        Controls.Add(_text);
    }

    public string Caption
    {
        get => _caption.Text;
        set => _caption.Text = value;
    }
}
