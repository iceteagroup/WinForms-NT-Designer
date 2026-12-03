using System;
using System.Windows.Forms;

namespace Corpus
{
    public partial class LocalsForm : Form
    {
        public LocalsForm()
        {
            InitializeComponent();
        }

        private void okButton_Click(object sender, EventArgs e)
        {
            this.okButton.Enabled = false;
            nameTextBox.ReadOnly = true;
        }
    }
}
