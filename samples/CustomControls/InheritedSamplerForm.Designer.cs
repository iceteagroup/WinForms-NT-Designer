namespace CustomControls
{
    partial class InheritedSamplerForm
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
            // InheritedSamplerForm
            //
            this.ClientSize = new System.Drawing.Size(264, 100);
            this.Name = "InheritedSamplerForm";
            this.Text = "Inherited sampler";
            this.ResumeLayout(false);

        }

        #endregion
    }
}
