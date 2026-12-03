namespace Corpus
{
    partial class ShadowedForm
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
            this.hiddenLabel = new System.Windows.Forms.Label();
            this.shownTextBox = new System.Windows.Forms.TextBox();
            this.disabledButton = new System.Windows.Forms.Button();
            this.SuspendLayout();
            //
            // hiddenLabel
            //
            this.hiddenLabel.AutoSize = true;
            this.hiddenLabel.Location = new System.Drawing.Point(12, 15);
            this.hiddenLabel.Name = "hiddenLabel";
            this.hiddenLabel.Size = new System.Drawing.Size(77, 15);
            this.hiddenLabel.TabIndex = 0;
            this.hiddenLabel.Text = "Hidden label:";
            this.hiddenLabel.Visible = false;
            //
            // shownTextBox
            //
            this.shownTextBox.Location = new System.Drawing.Point(100, 12);
            this.shownTextBox.Name = "shownTextBox";
            this.shownTextBox.Size = new System.Drawing.Size(172, 23);
            this.shownTextBox.TabIndex = 1;
            //
            // disabledButton
            //
            this.disabledButton.Enabled = false;
            this.disabledButton.Location = new System.Drawing.Point(197, 47);
            this.disabledButton.Name = "disabledButton";
            this.disabledButton.Size = new System.Drawing.Size(75, 23);
            this.disabledButton.TabIndex = 2;
            this.disabledButton.Text = "Disabled";
            this.disabledButton.UseVisualStyleBackColor = true;
            //
            // ShadowedForm
            //
            this.AutoScaleDimensions = new System.Drawing.SizeF(7F, 15F);
            this.AutoScaleMode = System.Windows.Forms.AutoScaleMode.Font;
            this.ClientSize = new System.Drawing.Size(284, 82);
            this.Controls.Add(this.disabledButton);
            this.Controls.Add(this.shownTextBox);
            this.Controls.Add(this.hiddenLabel);
            this.IsMdiContainer = true;
            this.Name = "ShadowedForm";
            this.Opacity = 0D;
            this.ShowInTaskbar = false;
            this.Text = "Shadowed";
            this.TopMost = true;
            this.WindowState = System.Windows.Forms.FormWindowState.Minimized;
            this.ResumeLayout(false);
            this.PerformLayout();

        }

        #endregion

        private System.Windows.Forms.Label hiddenLabel;
        private System.Windows.Forms.TextBox shownTextBox;
        private System.Windows.Forms.Button disabledButton;
    }
}
