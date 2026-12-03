namespace Corpus
{
    partial class NestedContainersForm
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
            this.outerTabs = new System.Windows.Forms.TabControl();
            this.pageOne = new System.Windows.Forms.TabPage();
            this.innerGroup = new System.Windows.Forms.GroupBox();
            this.innerPanel = new System.Windows.Forms.Panel();
            this.deepButton = new System.Windows.Forms.Button();
            this.deepCheckBox = new System.Windows.Forms.CheckBox();
            this.panel1 = new System.Windows.Forms.Panel();
            this.button1 = new System.Windows.Forms.Button();
            this.checkBox1 = new System.Windows.Forms.CheckBox();
            this.outerTabs.SuspendLayout();
            this.pageOne.SuspendLayout();
            this.innerGroup.SuspendLayout();
            this.innerPanel.SuspendLayout();
            this.SuspendLayout();
            // 
            // outerTabs
            // 
            this.outerTabs.Controls.Add(this.pageOne);
            this.outerTabs.Dock = System.Windows.Forms.DockStyle.Fill;
            this.outerTabs.Location = new System.Drawing.Point(0, 0);
            this.outerTabs.Name = "outerTabs";
            this.outerTabs.SelectedIndex = 0;
            this.outerTabs.Size = new System.Drawing.Size(360, 240);
            this.outerTabs.TabIndex = 0;
            // 
            // pageOne
            // 
            this.pageOne.Controls.Add(this.innerGroup);
            this.pageOne.Location = new System.Drawing.Point(4, 24);
            this.pageOne.Name = "pageOne";
            this.pageOne.Size = new System.Drawing.Size(352, 212);
            this.pageOne.TabIndex = 0;
            this.pageOne.Text = "Page one";
            this.pageOne.UseVisualStyleBackColor = true;
            // 
            // innerGroup
            // 
            this.innerGroup.Controls.Add(this.innerPanel);
            this.innerGroup.Location = new System.Drawing.Point(8, 8);
            this.innerGroup.Name = "innerGroup";
            this.innerGroup.Size = new System.Drawing.Size(336, 196);
            this.innerGroup.TabIndex = 0;
            this.innerGroup.TabStop = false;
            this.innerGroup.Text = "Group";
            // 
            // innerPanel
            // 
            this.innerPanel.Controls.Add(this.deepCheckBox);
            this.innerPanel.Controls.Add(this.deepButton);
            this.innerPanel.BackColor = System.Drawing.SystemColors.Info;
            this.innerPanel.Location = new System.Drawing.Point(12, 24);
            this.innerPanel.Name = "innerPanel";
            this.innerPanel.Size = new System.Drawing.Size(312, 160);
            this.innerPanel.TabIndex = 0;
            // 
            // deepButton
            // 
            this.deepButton.Location = new System.Drawing.Point(12, 12);
            this.deepButton.Name = "deepButton";
            this.deepButton.Size = new System.Drawing.Size(100, 23);
            this.deepButton.TabIndex = 0;
            this.deepButton.Text = "Deep button";
            this.deepButton.UseVisualStyleBackColor = true;
            // 
            // deepCheckBox
            // 
            this.deepCheckBox.AutoSize = true;
            this.deepCheckBox.Location = new System.Drawing.Point(12, 44);
            this.deepCheckBox.Name = "deepCheckBox";
            this.deepCheckBox.Size = new System.Drawing.Size(110, 19);
            this.deepCheckBox.TabIndex = 1;
            this.deepCheckBox.Text = "Deep check box";
            this.deepCheckBox.UseVisualStyleBackColor = true;
            // 
            // panel1
            // 
            this.panel1.Controls.Add(this.checkBox1);
            this.panel1.Controls.Add(this.button1);
            this.panel1.BackColor = System.Drawing.SystemColors.Info;
            this.panel1.Location = new System.Drawing.Point(24, 40);
            this.panel1.Name = "panel1";
            this.panel1.Size = new System.Drawing.Size(312, 160);
            this.panel1.TabIndex = 1;
            // 
            // button1
            // 
            this.button1.Location = new System.Drawing.Point(12, 12);
            this.button1.Name = "button1";
            this.button1.Size = new System.Drawing.Size(100, 23);
            this.button1.TabIndex = 0;
            this.button1.Text = "Deep button";
            this.button1.UseVisualStyleBackColor = true;
            // 
            // checkBox1
            // 
            this.checkBox1.AutoSize = true;
            this.checkBox1.Location = new System.Drawing.Point(12, 44);
            this.checkBox1.Name = "checkBox1";
            this.checkBox1.Size = new System.Drawing.Size(110, 19);
            this.checkBox1.TabIndex = 1;
            this.checkBox1.Text = "Deep check box";
            this.checkBox1.UseVisualStyleBackColor = true;
            // 
            // NestedContainersForm
            // 
            this.AutoScaleDimensions = new System.Drawing.SizeF(7F, 15F);
            this.AutoScaleMode = System.Windows.Forms.AutoScaleMode.Font;
            this.ClientSize = new System.Drawing.Size(360, 240);
            this.Controls.Add(this.panel1);
            this.Controls.Add(this.outerTabs);
            this.Name = "NestedContainersForm";
            this.Text = "Nested";
            this.outerTabs.ResumeLayout(false);
            this.pageOne.ResumeLayout(false);
            this.innerGroup.ResumeLayout(false);
            this.innerPanel.ResumeLayout(false);
            this.innerPanel.PerformLayout();
            this.ResumeLayout(false);

        }

        #endregion

        private System.Windows.Forms.TabControl outerTabs;
        private System.Windows.Forms.TabPage pageOne;
        private System.Windows.Forms.GroupBox innerGroup;
        private System.Windows.Forms.Panel innerPanel;
        private System.Windows.Forms.Button deepButton;
        private System.Windows.Forms.CheckBox deepCheckBox;
        private System.Windows.Forms.Panel panel1;
        private System.Windows.Forms.Button button1;
        private System.Windows.Forms.CheckBox checkBox1;
    }
}
