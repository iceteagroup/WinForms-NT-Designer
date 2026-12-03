namespace Corpus
{
    partial class HandEditedForm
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
            this.titleLabel = new System.Windows.Forms.Label();
            this.itemsList = new System.Windows.Forms.ListBox();
            this.SuspendLayout();
            // 
            // titleLabel
            // 
            this.titleLabel.Location = new System.Drawing.Point(12, 9);
            this.titleLabel.Name = "titleLabel";
            this.titleLabel.Size = new System.Drawing.Size(200, 23);
            this.titleLabel.TabIndex = 0;
            this.titleLabel.Text = "Items";
            // 
            // itemsList
            // 
            this.itemsList.FormattingEnabled = true;
            this.itemsList.ItemHeight = 15;
            this.itemsList.Location = new System.Drawing.Point(12, 36);
            this.itemsList.Name = "itemsList";
            this.itemsList.Size = new System.Drawing.Size(200, 109);
            this.itemsList.TabIndex = 1;
            // Hand-written: fill the list in a loop (kept as written by the designer).
            for (int i = 1; i <= 3; i++)
            {
                this.itemsList.Items.Add("Item " + i);
            }
            this.ConfigureExtras();
            // 
            // HandEditedForm
            // 
            this.AutoScaleDimensions = new System.Drawing.SizeF(7F, 15F);
            this.AutoScaleMode = System.Windows.Forms.AutoScaleMode.Font;
            this.ClientSize = new System.Drawing.Size(224, 157);
            this.Controls.Add(this.itemsList);
            this.Controls.Add(this.titleLabel);
            this.Name = "HandEditedForm";
            this.Text = "Hand edited";
            this.ResumeLayout(false);

        }

        #endregion

        private System.Windows.Forms.Label titleLabel;
        private System.Windows.Forms.ListBox itemsList;
    }
}
