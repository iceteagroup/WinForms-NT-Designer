namespace Corpus
{
    partial class InheritedListsForm
    {
        /// <summary>
        /// The components that need disposing with the form.
        /// </summary>
        private System.ComponentModel.IContainer components = null;
        private System.Windows.Forms.ColumnHeader columnHeader1;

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
            this.columnHeader1 = new System.Windows.Forms.ColumnHeader();
            this.SuspendLayout();
            this.closeButton.Text = "Done";
            // 
            // columnHeader1
            // 
            this.columnHeader1.Text = "Date";
            // 
            // columnsView
            // 
            this.columnsView.Columns.AddRange(new System.Windows.Forms.ColumnHeader[] {
                        this.columnHeader1});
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
