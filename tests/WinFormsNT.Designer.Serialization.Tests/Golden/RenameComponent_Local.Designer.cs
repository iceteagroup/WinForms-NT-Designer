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
            System.Windows.Forms.Label nameLabel = new System.Windows.Forms.Label();
            System.Windows.Forms.ToolTip tips = new System.Windows.Forms.ToolTip(this.components);
            System.Windows.Forms.ListViewItem listViewItem1 = new System.Windows.Forms.ListViewItem("First");
            var glyphs = new System.Windows.Forms.ImageList(this.components);
            System.Windows.Forms.NumericUpDown countUpDown = new System.Windows.Forms.NumericUpDown();
            System.Windows.Forms.Panel actions = new System.Windows.Forms.Panel();
            this.nameTextBox = new System.Windows.Forms.TextBox();
            this.itemsListView = new System.Windows.Forms.ListView();
            this.okButton = new System.Windows.Forms.Button();
            ((System.ComponentModel.ISupportInitialize)(countUpDown)).BeginInit();
            actions.SuspendLayout();
            this.SuspendLayout();
            // 
            // nameLabel
            // 
            nameLabel.AutoSize = true;
            nameLabel.Location = new System.Drawing.Point(12, 15);
            nameLabel.Name = "nameLabel";
            nameLabel.Size = new System.Drawing.Size(42, 15);
            nameLabel.TabIndex = 0;
            nameLabel.Text = "Name:";
            tips.SetToolTip(nameLabel, "What to call you");
            // 
            // nameTextBox
            // 
            this.nameTextBox.Location = new System.Drawing.Point(70, 12);
            this.nameTextBox.Name = "nameTextBox";
            this.nameTextBox.Size = new System.Drawing.Size(200, 23);
            this.nameTextBox.TabIndex = 1;
            tips.SetToolTip(this.nameTextBox, "Your name");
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
            // glyphs
            // 
            glyphs.ColorDepth = System.Windows.Forms.ColorDepth.Depth32Bit;
            glyphs.ImageSize = new System.Drawing.Size(16, 16);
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
            // actions
            // 
            actions.Controls.Add(this.okButton);
            actions.Location = new System.Drawing.Point(98, 110);
            actions.Name = "actions";
            actions.Size = new System.Drawing.Size(172, 29);
            actions.TabIndex = 4;
            // 
            // okButton
            // 
            this.okButton.ImageList = glyphs;
            this.okButton.Location = new System.Drawing.Point(94, 3);
            this.okButton.Name = "okButton";
            this.okButton.Size = new System.Drawing.Size(75, 23);
            this.okButton.TabIndex = 0;
            this.okButton.Text = "OK";
            this.okButton.UseVisualStyleBackColor = true;
            this.okButton.Click += new System.EventHandler(this.okButton_Click);
            // 
            // LocalsForm
            // 
            this.AcceptButton = this.okButton;
            this.AutoScaleDimensions = new System.Drawing.SizeF(7F, 15F);
            this.AutoScaleMode = System.Windows.Forms.AutoScaleMode.Font;
            this.ClientSize = new System.Drawing.Size(282, 148);
            this.Controls.Add(actions);
            this.Controls.Add(countUpDown);
            this.Controls.Add(this.itemsListView);
            this.Controls.Add(this.nameTextBox);
            this.Controls.Add(nameLabel);
            this.Name = "LocalsForm";
            this.Text = "Locals";
            ((System.ComponentModel.ISupportInitialize)(countUpDown)).EndInit();
            actions.ResumeLayout(false);
            this.ResumeLayout(false);
            this.PerformLayout();

        }

        #endregion

        private System.Windows.Forms.TextBox nameTextBox;
        private System.Windows.Forms.ListView itemsListView;
        private System.Windows.Forms.Button okButton;
    }
}
