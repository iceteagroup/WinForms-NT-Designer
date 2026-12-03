namespace Corpus
{
    partial class InheritedForm
    {
        /// <summary>
        /// The components that need disposing with the form.
        /// </summary>
        private System.ComponentModel.IContainer components = null;

        /// <summary>
        /// Disposes the components the designer created.
        /// </summary>
        /// <param name="disposing">true when called from Dispose().</param>
        protected override void Dispose(bool disposing)
        {
            if (disposing && (components != null))
            {
                components.Dispose();
            }
            base.Dispose(disposing);
        }

        #region Windows Form Designer generated code

        /// <summary>
        /// Creates and lays out the components (maintained by the designer).
        /// </summary>
        private void InitializeComponent()
        {
            this.agreeCheckBox = new System.Windows.Forms.CheckBox();
            this.noteLabel = new System.Windows.Forms.Label();
            this.contentPanel.SuspendLayout();
            this.SuspendLayout();
            // 
            // contentPanel
            // 
            this.contentPanel.Controls.Add(this.noteLabel);
            this.contentPanel.Controls.Add(this.agreeCheckBox);
            // 
            // okButton
            // 
            this.okButton.Text = "Save";
            this.okButton.Click += new System.EventHandler(this.okButton_Click);
            // 
            // agreeCheckBox
            // 
            this.agreeCheckBox.AutoSize = true;
            this.agreeCheckBox.Location = new System.Drawing.Point(12, 12);
            this.agreeCheckBox.Name = "agreeCheckBox";
            this.agreeCheckBox.Size = new System.Drawing.Size(123, 19);
            this.agreeCheckBox.TabIndex = 0;
            this.agreeCheckBox.Text = "I agree to the terms";
            this.agreeCheckBox.UseVisualStyleBackColor = true;
            // 
            // noteLabel
            // 
            this.noteLabel.AutoSize = true;
            this.noteLabel.Location = new System.Drawing.Point(12, 44);
            this.noteLabel.Name = "noteLabel";
            this.noteLabel.Text = "Read the terms first.";
            // 
            // InheritedForm
            // 
            this.ClientSize = new System.Drawing.Size(360, 220);
            this.Name = "InheritedForm";
            this.Text = "InheritedForm";
            this.contentPanel.ResumeLayout(false);
            this.contentPanel.PerformLayout();
            this.ResumeLayout(false);
            this.PerformLayout();

        }

        #endregion

        private System.Windows.Forms.CheckBox agreeCheckBox;
        private System.Windows.Forms.Label noteLabel;
    }
}
