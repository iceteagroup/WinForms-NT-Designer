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
            System.Windows.Forms.Label captionLabel = new System.Windows.Forms.Label();
            System.Windows.Forms.ToolTip hintToolTip = new System.Windows.Forms.ToolTip(this.components);
            System.Windows.Forms.ListViewItem listViewItem1 = new System.Windows.Forms.ListViewItem("First");
            var icons = new System.Windows.Forms.ImageList(this.components);
            System.Windows.Forms.NumericUpDown countUpDown = new System.Windows.Forms.NumericUpDown();
            System.Windows.Forms.Panel buttonPanel = new System.Windows.Forms.Panel();
            this.nameTextBox = new System.Windows.Forms.TextBox();
            this.itemsListView = new System.Windows.Forms.ListView();
            this.okButton = new System.Windows.Forms.Button();
            this.button1 = new System.Windows.Forms.Button();
            System.Windows.Forms.ImageList imageList1 = new System.Windows.Forms.ImageList(this.components);
            ((System.ComponentModel.ISupportInitialize)(countUpDown)).BeginInit();
            buttonPanel.SuspendLayout();
            this.SuspendLayout();
            // 
            // captionLabel
            // 
            captionLabel.AutoSize = true;
            captionLabel.Location = new System.Drawing.Point(12, 15);
            captionLabel.Name = "captionLabel";
            captionLabel.Size = new System.Drawing.Size(42, 15);
            captionLabel.TabIndex = 0;
            captionLabel.Text = "Name:";
            hintToolTip.SetToolTip(captionLabel, "What to call you");
            // 
            // nameTextBox
            // 
            this.nameTextBox.Location = new System.Drawing.Point(70, 12);
            this.nameTextBox.Name = "nameTextBox";
            this.nameTextBox.Size = new System.Drawing.Size(200, 23);
            this.nameTextBox.TabIndex = 1;
            hintToolTip.SetToolTip(this.nameTextBox, "Your name");
            // 
            // itemsListView
            // 
            this.itemsListView.Items.AddRange(new System.Windows.Forms.ListViewItem[] {
            listViewItem1});
            this.itemsListView.Location = new System.Drawing.Point(12, 44);
            this.itemsListView.Name = "itemsListView";
            this.itemsListView.Size = new System.Drawing.Size(258, 60);
            this.itemsListView.TabIndex = 2;
            this.itemsListView.UseCompatibleStateImageBehavior = false;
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
            countUpDown.Name = "countUpDown";
            countUpDown.Size = new System.Drawing.Size(80, 23);
            countUpDown.TabIndex = 3;
            // 
            // buttonPanel
            // 
            buttonPanel.Controls.Add(this.button1);
            buttonPanel.Controls.Add(this.okButton);
            buttonPanel.Location = new System.Drawing.Point(98, 110);
            buttonPanel.Name = "buttonPanel";
            buttonPanel.Size = new System.Drawing.Size(172, 29);
            buttonPanel.TabIndex = 4;
            // 
            // okButton
            // 
            this.okButton.ImageList = icons;
            this.okButton.Location = new System.Drawing.Point(94, 3);
            this.okButton.Name = "okButton";
            this.okButton.Size = new System.Drawing.Size(75, 23);
            this.okButton.TabIndex = 0;
            this.okButton.Text = "OK";
            this.okButton.UseVisualStyleBackColor = true;
            this.okButton.Click += new System.EventHandler(this.okButton_Click);
            // 
            // button1
            // 
            this.button1.ImageList = imageList1;
            this.button1.Location = new System.Drawing.Point(102, 11);
            this.button1.Name = "button1";
            this.button1.Size = new System.Drawing.Size(75, 23);
            this.button1.TabIndex = 1;
            this.button1.Text = "OK";
            this.button1.UseVisualStyleBackColor = true;
            // 
            // imageList1
            // 
            imageList1.ColorDepth = System.Windows.Forms.ColorDepth.Depth32Bit;
            imageList1.ImageSize = new System.Drawing.Size(16, 16);
            // 
            // LocalsForm
            // 
            this.AcceptButton = this.okButton;
            this.AutoScaleDimensions = new System.Drawing.SizeF(7F, 15F);
            this.AutoScaleMode = System.Windows.Forms.AutoScaleMode.Font;
            this.ClientSize = new System.Drawing.Size(282, 148);
            this.Controls.Add(buttonPanel);
            this.Controls.Add(countUpDown);
            this.Controls.Add(this.itemsListView);
            this.Controls.Add(this.nameTextBox);
            this.Controls.Add(captionLabel);
            this.Name = "LocalsForm";
            this.Text = "Locals";
            ((System.ComponentModel.ISupportInitialize)(countUpDown)).EndInit();
            buttonPanel.ResumeLayout(false);
            this.ResumeLayout(false);
            this.PerformLayout();

        }

        #endregion

        private System.Windows.Forms.TextBox nameTextBox;
        private System.Windows.Forms.ListView itemsListView;
        private System.Windows.Forms.Button okButton;
        private System.Windows.Forms.Button button1;
    }
}
