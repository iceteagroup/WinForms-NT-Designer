namespace Corpus
{
    partial class LocalsForm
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
            this.components = new System.ComponentModel.Container();
            this.captionLabel = new System.Windows.Forms.Label();
            System.Windows.Forms.ToolTip hintToolTip = new System.Windows.Forms.ToolTip(this.components);
            System.Windows.Forms.ListViewItem listViewItem1 = new System.Windows.Forms.ListViewItem("First");
            var icons = new System.Windows.Forms.ImageList(this.components);
            System.Windows.Forms.NumericUpDown countUpDown = new System.Windows.Forms.NumericUpDown();
            System.Windows.Forms.Panel buttonPanel = new System.Windows.Forms.Panel();
            nameTextBox = new System.Windows.Forms.TextBox();
            System.Windows.Forms.ListView itemsListView = new System.Windows.Forms.ListView();
            okButton = new System.Windows.Forms.Button();
            ((System.ComponentModel.ISupportInitialize)(countUpDown)).BeginInit();
            buttonPanel.SuspendLayout();
            this.SuspendLayout();
            // 
            // captionLabel
            // 
            this.captionLabel.AutoSize = true;
            this.captionLabel.Location = new System.Drawing.Point(12, 15);
            this.captionLabel.Name = "captionLabel";
            this.captionLabel.Size = new System.Drawing.Size(42, 15);
            this.captionLabel.TabIndex = 0;
            this.captionLabel.Text = "Name:";
            hintToolTip.SetToolTip(this.captionLabel, "What to call you");
            // 
            // nameTextBox
            // 
            nameTextBox.Location = new System.Drawing.Point(70, 12);
            this.nameTextBox.MaxLength = 20;
            nameTextBox.Name = "nameTextBox";
            nameTextBox.Size = new System.Drawing.Size(200, 23);
            nameTextBox.TabIndex = 1;
            hintToolTip.SetToolTip(nameTextBox, "Your name");
            // 
            // itemsListView
            // 
            itemsListView.Items.AddRange(new System.Windows.Forms.ListViewItem[] {
            listViewItem1});
            itemsListView.Location = new System.Drawing.Point(12, 44);
            itemsListView.Name = "itemsListView";
            itemsListView.Size = new System.Drawing.Size(258, 60);
            itemsListView.TabIndex = 2;
            itemsListView.UseCompatibleStateImageBehavior = false;
            // 
            // icons
            // 
            icons.ColorDepth = System.Windows.Forms.ColorDepth.Depth32Bit;
            icons.ImageSize = new System.Drawing.Size(16, 16);
            // 
            // countUpDown
            // 
            countUpDown.Location = new System.Drawing.Point(12, 113);
            countUpDown.Maximum = new decimal(new int[] {
            10,
            0,
            0,
            0});
            countUpDown.Minimum = new decimal(new int[] {1, 0, 0, 0});
            countUpDown.Name = "countUpDown";
            countUpDown.Size = new System.Drawing.Size(80, 23);
            countUpDown.TabIndex = 3;
            // 
            // buttonPanel
            // 
            buttonPanel.Controls.Add(okButton);
            buttonPanel.Location = new System.Drawing.Point(98, 110);
            buttonPanel.Name = "buttonPanel";
            buttonPanel.Size = new System.Drawing.Size(172, 29);
            buttonPanel.TabIndex = 4;
            // 
            // okButton
            // 
            okButton.ImageList = icons;
            okButton.Location = new System.Drawing.Point(94, 3);
            okButton.Name = "okButton";
            okButton.Size = new System.Drawing.Size(75, 23);
            okButton.TabIndex = 0;
            okButton.Text = "OK";
            okButton.UseVisualStyleBackColor = true;
            okButton.Click += new System.EventHandler(this.okButton_Click);
            // 
            // LocalsForm
            // 
            this.AcceptButton = okButton;
            this.AutoScaleDimensions = new System.Drawing.SizeF(7F, 15F);
            this.AutoScaleMode = System.Windows.Forms.AutoScaleMode.Font;
            this.ClientSize = new System.Drawing.Size(282, 148);
            this.Controls.Add(buttonPanel);
            this.Controls.Add(countUpDown);
            this.Controls.Add(itemsListView);
            this.Controls.Add(nameTextBox);
            this.Controls.Add(this.captionLabel);
            this.Name = "LocalsForm";
            this.Text = "Locals";
            ((System.ComponentModel.ISupportInitialize)(countUpDown)).EndInit();
            buttonPanel.ResumeLayout(false);
            this.ResumeLayout(false);
            this.PerformLayout();

        }

        #endregion

        private System.Windows.Forms.TextBox nameTextBox;
        private System.Windows.Forms.Button okButton;
        private System.Windows.Forms.Label captionLabel;
    }
}
