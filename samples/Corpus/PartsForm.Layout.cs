namespace Corpus
{
    partial class PartsForm
    {
        private void InitializeComponent()
        {
            this.okButton = new System.Windows.Forms.Button();
            this.SuspendLayout();
            // 
            // okButton
            // 
            this.okButton.Location = new System.Drawing.Point(12, 12);
            this.okButton.Name = "okButton";
            this.okButton.Size = new System.Drawing.Size(100, 30);
            this.okButton.TabIndex = 0;
            this.okButton.Text = "OK";
            // 
            // PartsForm
            // 
            this.ClientSize = new System.Drawing.Size(240, 120);
            this.Controls.Add(this.okButton);
            this.Name = "PartsForm";
            this.Text = "Parts";
            this.ResumeLayout(false);
        }

        private System.Windows.Forms.Button okButton;
    }
}
