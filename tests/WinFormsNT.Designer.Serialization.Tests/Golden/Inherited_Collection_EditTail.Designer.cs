namespace Corpus
{
    partial class InheritedListsForm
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
            this.SuspendLayout();
            this.closeButton.Text = "Done";
            // 
            // itemsList
            // 
            this.itemsList.Items.AddRange(new object[] {
                        "Four",
                        "Five",
                        "Six"});
            this.itemsList.Sorted = false;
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
