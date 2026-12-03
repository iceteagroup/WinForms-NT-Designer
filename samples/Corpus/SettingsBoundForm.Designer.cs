namespace Corpus
{
    partial class SettingsBoundForm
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
            this.userTextBox = new System.Windows.Forms.TextBox();
            this.SuspendLayout();
            // 
            // userTextBox
            // 
            this.userTextBox.DataBindings.Add(new System.Windows.Forms.Binding("Text", global::Corpus.Properties.Settings.Default, "UserName", true, System.Windows.Forms.DataSourceUpdateMode.OnPropertyChanged));
            this.userTextBox.Location = new System.Drawing.Point(12, 12);
            this.userTextBox.Name = "userTextBox";
            this.userTextBox.Size = new System.Drawing.Size(200, 23);
            this.userTextBox.TabIndex = 0;
            this.userTextBox.Text = global::Corpus.Properties.Settings.Default.UserName;
            // 
            // SettingsBoundForm
            // 
            this.ClientSize = new System.Drawing.Size(284, 61);
            this.Controls.Add(this.userTextBox);
            this.Name = "SettingsBoundForm";
            this.Text = "Settings";
            this.ResumeLayout(false);
            this.PerformLayout();

        }

        #endregion

        private System.Windows.Forms.TextBox userTextBox;
    }
}
