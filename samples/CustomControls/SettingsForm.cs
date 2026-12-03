using System.Drawing;
using System.Windows.Forms;

namespace CustomControls;

/// <summary>A form of the project: the designer must not instantiate it as a control preview (forms open from source).</summary>
public class SettingsForm : Form
{
    public SettingsForm()
    {
        Text = "Settings";
        ClientSize = new Size(320, 200);
        Controls.Add(new Gauge { Location = new Point(16, 16) });
    }
}
