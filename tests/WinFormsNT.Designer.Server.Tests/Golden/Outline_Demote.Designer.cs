namespace Corpus
{
    partial class GroupsForm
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
            this.optionsGroup = new System.Windows.Forms.GroupBox();
            this.smallRadio = new System.Windows.Forms.RadioButton();
            this.mediumRadio = new System.Windows.Forms.RadioButton();
            this.largeRadio = new System.Windows.Forms.RadioButton();
            this.previewPanel = new System.Windows.Forms.Panel();
            this.previewLabel = new System.Windows.Forms.Label();
            this.optionsGroup.SuspendLayout();
            this.previewPanel.SuspendLayout();
            this.SuspendLayout();
            // 
            // optionsGroup
            // 
            this.optionsGroup.Controls.Add(this.largeRadio);
            this.optionsGroup.Controls.Add(this.mediumRadio);
            this.optionsGroup.Controls.Add(this.smallRadio);
            this.optionsGroup.Dock = System.Windows.Forms.DockStyle.Left;
            this.optionsGroup.Location = new System.Drawing.Point(0, 0);
            this.optionsGroup.Name = "optionsGroup";
            this.optionsGroup.Size = new System.Drawing.Size(140, 220);
            this.optionsGroup.TabIndex = 0;
            this.optionsGroup.TabStop = false;
            this.optionsGroup.Text = "Size";
            // 
            // smallRadio
            // 
            this.smallRadio.AutoSize = true;
            this.smallRadio.Location = new System.Drawing.Point(12, 24);
            this.smallRadio.Name = "smallRadio";
            this.smallRadio.Size = new System.Drawing.Size(54, 19);
            this.smallRadio.TabIndex = 0;
            this.smallRadio.Text = "Small";
            this.smallRadio.UseVisualStyleBackColor = true;
            // 
            // mediumRadio
            // 
            this.mediumRadio.AutoSize = true;
            this.mediumRadio.Checked = true;
            this.mediumRadio.Location = new System.Drawing.Point(12, 49);
            this.mediumRadio.Name = "mediumRadio";
            this.mediumRadio.Size = new System.Drawing.Size(70, 19);
            this.mediumRadio.TabIndex = 1;
            this.mediumRadio.TabStop = true;
            this.mediumRadio.Text = "Medium";
            this.mediumRadio.UseVisualStyleBackColor = true;
            // 
            // largeRadio
            // 
            this.largeRadio.AutoSize = true;
            this.largeRadio.Location = new System.Drawing.Point(12, 74);
            this.largeRadio.Name = "largeRadio";
            this.largeRadio.Size = new System.Drawing.Size(52, 19);
            this.largeRadio.TabIndex = 2;
            this.largeRadio.Text = "Large";
            this.largeRadio.UseVisualStyleBackColor = true;
            // 
            // previewPanel
            // 
            this.previewPanel.Controls.Add(this.optionsGroup);
            this.previewPanel.Controls.Add(this.previewLabel);
            this.previewPanel.AutoScroll = true;
            this.previewPanel.BackColor = System.Drawing.SystemColors.Window;
            this.previewPanel.BorderStyle = System.Windows.Forms.BorderStyle.Fixed3D;
            this.previewPanel.Dock = System.Windows.Forms.DockStyle.Fill;
            this.previewPanel.Location = new System.Drawing.Point(140, 0);
            this.previewPanel.Name = "previewPanel";
            this.previewPanel.Padding = new System.Windows.Forms.Padding(8, 6, 8, 6);
            this.previewPanel.Size = new System.Drawing.Size(260, 220);
            this.previewPanel.TabIndex = 1;
            // 
            // previewLabel
            // 
            this.previewLabel.Dock = System.Windows.Forms.DockStyle.Top;
            this.previewLabel.Location = new System.Drawing.Point(8, 6);
            this.previewLabel.Name = "previewLabel";
            this.previewLabel.Size = new System.Drawing.Size(240, 40);
            this.previewLabel.TabIndex = 0;
            this.previewLabel.Text = "Preview";
            // 
            // GroupsForm
            // 
            this.AutoScaleDimensions = new System.Drawing.SizeF(7F, 15F);
            this.AutoScaleMode = System.Windows.Forms.AutoScaleMode.Font;
            this.ClientSize = new System.Drawing.Size(400, 220);
            this.Controls.Add(this.previewPanel);
            this.Name = "GroupsForm";
            this.Text = "Groups";
            this.optionsGroup.ResumeLayout(false);
            this.optionsGroup.PerformLayout();
            this.previewPanel.ResumeLayout(false);
            this.ResumeLayout(false);

        }

        #endregion

        private System.Windows.Forms.GroupBox optionsGroup;
        private System.Windows.Forms.RadioButton smallRadio;
        private System.Windows.Forms.RadioButton mediumRadio;
        private System.Windows.Forms.RadioButton largeRadio;
        private System.Windows.Forms.Panel previewPanel;
        private System.Windows.Forms.Label previewLabel;
    }
}
