using System;

namespace Corpus
{
    /// <summary>A form derived from <see cref="InheritedBaseForm"/>: it changes and extends what the base designed.</summary>
    public partial class InheritedForm : InheritedBaseForm
    {
        public InheritedForm()
        {
            InitializeComponent();
        }

        private void okButton_Click(object sender, EventArgs e)
        {
        }
    }
}
