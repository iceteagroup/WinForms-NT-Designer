namespace SlowBuild
{
    partial class SlowForm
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
            this.waitLabel = new System.Windows.Forms.Label();
            this.okButton = new System.Windows.Forms.Button();
            this.SuspendLayout();
            // 
            // waitLabel
            // 
            this.waitLabel.Location = new System.Drawing.Point(12, 12);
            this.waitLabel.Name = "waitLabel";
            this.waitLabel.Size = new System.Drawing.Size(260, 23);
            this.waitLabel.TabIndex = 0;
            this.waitLabel.Text = "This project builds slowly";
            // 
            // okButton
            // 
            this.okButton.Location = new System.Drawing.Point(197, 56);
            this.okButton.Name = "okButton";
            this.okButton.Size = new System.Drawing.Size(75, 23);
            this.okButton.TabIndex = 1;
            this.okButton.Text = "OK";
            this.okButton.UseVisualStyleBackColor = true;
            // 
            // SlowForm
            // 
            this.AutoScaleDimensions = new System.Drawing.SizeF(7F, 15F);
            this.AutoScaleMode = System.Windows.Forms.AutoScaleMode.Font;
            this.ClientSize = new System.Drawing.Size(284, 91);
            this.Controls.Add(this.okButton);
            this.Controls.Add(this.waitLabel);
            this.Name = "SlowForm";
            this.Text = "Slow build";
            this.ResumeLayout(false);

        }

        #endregion

        private System.Windows.Forms.Label waitLabel;
        private System.Windows.Forms.Button okButton;
    }
}
