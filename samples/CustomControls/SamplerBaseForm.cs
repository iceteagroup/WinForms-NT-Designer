using System.Windows.Forms;

namespace CustomControls;

/// <summary>A base form whose <see cref="Sampler"/> a derived form inherits: its marker and its highlight are the base's.</summary>
public partial class SamplerBaseForm : Form
{
    public SamplerBaseForm()
    {
        InitializeComponent();
    }
}
