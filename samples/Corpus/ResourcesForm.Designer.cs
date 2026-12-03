namespace Corpus
{
    partial class ResourcesForm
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
            System.ComponentModel.ComponentResourceManager resources = new System.ComponentModel.ComponentResourceManager(typeof(ResourcesForm));
            this.messageLabel = new System.Windows.Forms.Label();
            this.detailsLabel = new System.Windows.Forms.Label();
            this.SuspendLayout();
            // 
            // messageLabel
            // 
            this.messageLabel.Location = new System.Drawing.Point(12, 9);
            this.messageLabel.Name = "messageLabel";
            this.messageLabel.Size = new System.Drawing.Size(300, 23);
            this.messageLabel.TabIndex = 0;
            this.messageLabel.Text = resources.GetString("messageLabel.Text");
            // 
            // detailsLabel
            // 
            this.detailsLabel.Location = new System.Drawing.Point(12, 36);
            this.detailsLabel.Name = "detailsLabel";
            this.detailsLabel.Padding = ((System.Windows.Forms.Padding)(resources.GetObject("detailsLabel.Padding")));
            this.detailsLabel.Size = new System.Drawing.Size(300, 40);
            this.detailsLabel.TabIndex = 1;
            this.detailsLabel.Text = resources.GetString("detailsLabel.Text");
            // 
            // ResourcesForm
            // 
            this.AutoScaleDimensions = new System.Drawing.SizeF(7F, 15F);
            this.AutoScaleMode = System.Windows.Forms.AutoScaleMode.Font;
            this.ClientSize = new System.Drawing.Size(324, 88);
            this.Controls.Add(this.detailsLabel);
            this.Controls.Add(this.messageLabel);
            this.Name = "ResourcesForm";
            this.Text = "Resources";
            this.ResumeLayout(false);

        }

        #endregion

        private System.Windows.Forms.Label messageLabel;
        private System.Windows.Forms.Label detailsLabel;
    }
}
