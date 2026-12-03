namespace Corpus
{
    partial class DataEntryForm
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
            this.phoneLabel = new System.Windows.Forms.Label();
            this.phoneMaskedTextBox = new System.Windows.Forms.MaskedTextBox();
            this.birthLabel = new System.Windows.Forms.Label();
            this.birthPicker = new System.Windows.Forms.DateTimePicker();
            this.commentTextBox = new System.Windows.Forms.TextBox();
            this.SuspendLayout();
            // 
            // phoneLabel
            // 
            this.phoneLabel.AutoSize = true;
            this.phoneLabel.Font = new System.Drawing.Font("Segoe UI", 9F, System.Drawing.FontStyle.Italic, System.Drawing.GraphicsUnit.Point);
            this.phoneLabel.Location = new System.Drawing.Point(12, 15);
            this.phoneLabel.Name = "phoneLabel";
            this.phoneLabel.Size = new System.Drawing.Size(44, 15);
            this.phoneLabel.TabIndex = 0;
            this.phoneLabel.Text = "Phone:";
            // 
            // phoneMaskedTextBox
            // 
            this.phoneMaskedTextBox.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Right)));
            this.phoneMaskedTextBox.Location = new System.Drawing.Point(90, 12);
            this.phoneMaskedTextBox.Mask = "(999) 000-0000";
            this.phoneMaskedTextBox.Name = "phoneMaskedTextBox";
            this.phoneMaskedTextBox.Size = new System.Drawing.Size(120, 23);
            this.phoneMaskedTextBox.TabIndex = 1;
            // 
            // birthLabel
            // 
            this.birthLabel.AutoSize = true;
            this.birthLabel.Location = new System.Drawing.Point(12, 44);
            this.birthLabel.Name = "birthLabel";
            this.birthLabel.Size = new System.Drawing.Size(54, 15);
            this.birthLabel.TabIndex = 2;
            this.birthLabel.Text = "Birthday:";
            // 
            // birthPicker
            // 
            this.birthPicker.Format = System.Windows.Forms.DateTimePickerFormat.Short;
            this.birthPicker.Location = new System.Drawing.Point(90, 41);
            this.birthPicker.Name = "birthPicker";
            this.birthPicker.Size = new System.Drawing.Size(120, 23);
            this.birthPicker.TabIndex = 3;
            // 
            // commentTextBox
            // 
            this.commentTextBox.Anchor = ((System.Windows.Forms.AnchorStyles)((((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Bottom) | System.Windows.Forms.AnchorStyles.Left) | System.Windows.Forms.AnchorStyles.Right)));
            this.commentTextBox.Location = new System.Drawing.Point(12, 76);
            this.commentTextBox.Multiline = true;
            this.commentTextBox.Name = "commentTextBox";
            this.commentTextBox.Size = new System.Drawing.Size(320, 120);
            this.commentTextBox.TabIndex = 4;
            // 
            // DataEntryForm
            // 
            this.AutoScaleDimensions = new System.Drawing.SizeF(7F, 15F);
            this.AutoScaleMode = System.Windows.Forms.AutoScaleMode.Font;
            this.ClientSize = new System.Drawing.Size(344, 208);
            this.Controls.Add(this.commentTextBox);
            this.Controls.Add(this.birthPicker);
            this.Controls.Add(this.birthLabel);
            this.Controls.Add(this.phoneMaskedTextBox);
            this.Controls.Add(this.phoneLabel);
            this.Name = "DataEntryForm";
            this.Text = "Contact";
            this.ResumeLayout(false);
            this.PerformLayout();

        }

        #endregion

        private System.Windows.Forms.Label phoneLabel;
        private System.Windows.Forms.MaskedTextBox phoneMaskedTextBox;
        private System.Windows.Forms.Label birthLabel;
        private System.Windows.Forms.DateTimePicker birthPicker;
        private System.Windows.Forms.TextBox commentTextBox;
    }
}
