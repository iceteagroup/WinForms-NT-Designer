using System.Windows.Forms;

namespace Corpus
{
    /// <summary>A form other forms derive from (visual inheritance): its protected controls are designed in them.</summary>
    public partial class InheritedBaseForm : Form
    {
        public InheritedBaseForm()
        {
            InitializeComponent();
        }
    }
}
