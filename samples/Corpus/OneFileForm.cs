using System;
using System.Windows.Forms;

namespace Corpus
{
    /// <summary>A form kept in one file: InitializeComponent beside the user's code, as older projects wrote it.</summary>
    public class OneFileForm : Form
    {
        private System.Windows.Forms.Label titleLabel;

        public OneFileForm()
        {
            InitializeComponent();
        }

        private void InitializeComponent()
        {
            this.titleLabel = new System.Windows.Forms.Label();
            this.SuspendLayout();
            // 
            // titleLabel
            // 
            this.titleLabel.Location = new System.Drawing.Point(12, 12);
            this.titleLabel.Name = "titleLabel";
            this.titleLabel.Size = new System.Drawing.Size(120, 23);
            this.titleLabel.TabIndex = 0;
            this.titleLabel.Text = "One file";
            // 
            // OneFileForm
            // 
            this.ClientSize = new System.Drawing.Size(240, 120);
            this.Controls.Add(this.titleLabel);
            this.Name = "OneFileForm";
            this.Text = "One file";
            this.ResumeLayout(false);
        }
    }
}
