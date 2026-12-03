namespace Corpus
{
    partial class FailingForm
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
            this.licensedControl = new Corpus.Controls.FailingControl();
            this.okButton = new System.Windows.Forms.Button();
            this.SuspendLayout();
            // 
            // licensedControl
            // 
            this.licensedControl.Level = 2;
            this.licensedControl.Location = new System.Drawing.Point(12, 12);
            this.licensedControl.Name = "licensedControl";
            this.licensedControl.Size = new System.Drawing.Size(200, 60);
            this.licensedControl.TabIndex = 0;
            // 
            // okButton
            // 
            this.okButton.Location = new System.Drawing.Point(137, 84);
            this.okButton.Name = "okButton";
            this.okButton.Size = new System.Drawing.Size(75, 23);
            this.okButton.TabIndex = 1;
            this.okButton.Text = "OK";
            // 
            // FailingForm
            // 
            this.AutoScaleDimensions = new System.Drawing.SizeF(7F, 15F);
            this.AutoScaleMode = System.Windows.Forms.AutoScaleMode.Font;
            this.ClientSize = new System.Drawing.Size(224, 119);
            this.Controls.Add(this.okButton);
            this.Controls.Add(this.licensedControl);
            this.Name = "FailingForm";
            this.Text = "Failing";
            this.ResumeLayout(false);

        }

        #endregion

        private Corpus.Controls.FailingControl licensedControl;
        private System.Windows.Forms.Button okButton;
    }
}
