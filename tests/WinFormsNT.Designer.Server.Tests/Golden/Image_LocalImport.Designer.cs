namespace Corpus
{
    partial class ImageForm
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
        /// The designer's method: do not change it with the code editor.
        /// </summary>
        private void InitializeComponent()
        {
            System.ComponentModel.ComponentResourceManager resources = new System.ComponentModel.ComponentResourceManager(typeof(ImageForm));
            this.pictureBox1 = new System.Windows.Forms.PictureBox();
            this.logoButton = new System.Windows.Forms.Button();
            this.plainButton = new System.Windows.Forms.Button();
            ((System.ComponentModel.ISupportInitialize)(this.pictureBox1)).BeginInit();
            this.SuspendLayout();
            // 
            // pictureBox1
            // 
            this.pictureBox1.Image = ((System.Drawing.Image)(resources.GetObject("pictureBox1.Image")));
            this.pictureBox1.Location = new System.Drawing.Point(12, 12);
            this.pictureBox1.Name = "pictureBox1";
            this.pictureBox1.Size = new System.Drawing.Size(48, 32);
            this.pictureBox1.SizeMode = System.Windows.Forms.PictureBoxSizeMode.StretchImage;
            this.pictureBox1.TabIndex = 0;
            this.pictureBox1.TabStop = false;
            // 
            // logoButton
            // 
            this.logoButton.Image = global::Corpus.Properties.Resources.logo;
            this.logoButton.ImageAlign = System.Drawing.ContentAlignment.MiddleLeft;
            this.logoButton.Location = new System.Drawing.Point(12, 56);
            this.logoButton.Name = "logoButton";
            this.logoButton.Size = new System.Drawing.Size(100, 28);
            this.logoButton.TabIndex = 1;
            this.logoButton.Text = "Logo";
            this.logoButton.UseVisualStyleBackColor = true;
            // 
            // plainButton
            // 
            this.plainButton.Image = ((System.Drawing.Image)(resources.GetObject("plainButton.Image")));
            this.plainButton.Location = new System.Drawing.Point(124, 56);
            this.plainButton.Name = "plainButton";
            this.plainButton.Size = new System.Drawing.Size(100, 28);
            this.plainButton.TabIndex = 2;
            this.plainButton.Text = "Plain";
            this.plainButton.UseVisualStyleBackColor = true;
            // 
            // ImageForm
            // 
            this.AutoScaleDimensions = new System.Drawing.SizeF(7F, 15F);
            this.AutoScaleMode = System.Windows.Forms.AutoScaleMode.Font;
            this.ClientSize = new System.Drawing.Size(240, 100);
            this.Controls.Add(this.plainButton);
            this.Controls.Add(this.logoButton);
            this.Controls.Add(this.pictureBox1);
            this.Name = "ImageForm";
            this.Text = "Images";
            ((System.ComponentModel.ISupportInitialize)(this.pictureBox1)).EndInit();
            this.ResumeLayout(false);

        }

        #endregion

        private System.Windows.Forms.PictureBox pictureBox1;
        private System.Windows.Forms.Button logoButton;
        private System.Windows.Forms.Button plainButton;
    }
}
