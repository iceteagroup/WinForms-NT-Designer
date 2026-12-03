using System.Windows.Forms;

namespace Corpus
{
    /// <summary>A form with a control whose constructor throws.</summary>
    public partial class FailingForm : Form
    {
        public FailingForm()
        {
            InitializeComponent();
        }
    }
}
