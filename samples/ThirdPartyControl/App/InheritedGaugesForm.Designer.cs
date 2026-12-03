namespace App
{
    partial class InheritedGaugesForm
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
            //
            // InheritedGaugesForm
            //
            this.ClientSize = new System.Drawing.Size(240, 120);
            this.Name = "InheritedGaugesForm";
            this.Text = "Inherited gauges";
            this.ResumeLayout(false);

        }

        #endregion
    }
}
