namespace Corpus
{
    partial class InheritedListsForm
    {
        /// <summary>
        /// The components that need disposing with the form.
        /// </summary>
        private System.ComponentModel.IContainer components = null;
        private System.Windows.Forms.TabPage tabPage1;
        private System.Windows.Forms.TabPage tabPage2;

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
            this.tabPage1 = new System.Windows.Forms.TabPage();
            this.tabPage2 = new System.Windows.Forms.TabPage();
            this.SuspendLayout();
            this.closeButton.Text = "Done";
            // 
            // tabPage1
            // 
            this.tabPage1.Name = "tabPage1";
            this.tabPage1.Text = "tabPage1";
            // 
            // pagesTab
            // 
            this.pagesTab.Controls.Add(this.tabPage1);
            this.pagesTab.Controls.Add(this.tabPage2);
            // 
            // tabPage2
            // 
            this.tabPage2.Name = "tabPage2";
            this.tabPage2.Text = "tabPage2";
            // 
            // InheritedListsForm
            // 
            this.BackColor = System.Drawing.Color.WhiteSmoke;
            this.ClientSize = new System.Drawing.Size(460, 340);
            this.ForeColor = System.Drawing.Color.Navy;
            this.Name = "InheritedListsForm";
            this.Text = "InheritedListsForm";
            this.ResumeLayout(false);
            this.PerformLayout();

        }

        #endregion
    }
}
