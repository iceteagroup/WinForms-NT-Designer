namespace Corpus
{
    partial class LayoutForm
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
            this.firstButton = new System.Windows.Forms.Button();
            this.secondButton = new System.Windows.Forms.Button();
            this.thirdButton = new System.Windows.Forms.Button();
            this.SuspendLayout();
            // 
            // firstButton
            // 
            this.firstButton.Location = new System.Drawing.Point(100, 15);
            this.firstButton.Name = "firstButton";
            this.firstButton.Size = new System.Drawing.Size(75, 23);
            this.firstButton.TabIndex = 0;
            this.firstButton.Text = "First";
            this.firstButton.UseVisualStyleBackColor = true;
            // 
            // secondButton
            // 
            this.secondButton.Location = new System.Drawing.Point(100, 41);
            this.secondButton.Name = "secondButton";
            this.secondButton.Size = new System.Drawing.Size(90, 30);
            this.secondButton.TabIndex = 1;
            this.secondButton.Text = "Second";
            this.secondButton.UseVisualStyleBackColor = true;
            // 
            // thirdButton
            // 
            this.thirdButton.Location = new System.Drawing.Point(100, 80);
            this.thirdButton.Name = "thirdButton";
            this.thirdButton.Size = new System.Drawing.Size(60, 25);
            this.thirdButton.TabIndex = 2;
            this.thirdButton.Text = "Third";
            this.thirdButton.UseVisualStyleBackColor = true;
            // 
            // LayoutForm
            // 
            this.AutoScaleDimensions = new System.Drawing.SizeF(7F, 15F);
            this.AutoScaleMode = System.Windows.Forms.AutoScaleMode.Font;
            this.ClientSize = new System.Drawing.Size(300, 130);
            this.Controls.Add(this.thirdButton);
            this.Controls.Add(this.secondButton);
            this.Controls.Add(this.firstButton);
            this.Name = "LayoutForm";
            this.Text = "Layout";
            this.ResumeLayout(false);

        }

        #endregion

        private System.Windows.Forms.Button firstButton;
        private System.Windows.Forms.Button secondButton;
        private System.Windows.Forms.Button thirdButton;
    }
}
