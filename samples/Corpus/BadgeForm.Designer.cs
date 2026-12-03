namespace Corpus
{
    partial class BadgeForm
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
            this.inboxBadge = new Corpus.Controls.Badge();
            this.SuspendLayout();
            // 
            // inboxBadge
            // 
            this.inboxBadge.BackColor = System.Drawing.Color.OrangeRed;
            this.inboxBadge.Count = 3;
            this.inboxBadge.ForeColor = System.Drawing.Color.White;
            this.inboxBadge.Location = new System.Drawing.Point(12, 12);
            this.inboxBadge.Name = "inboxBadge";
            this.inboxBadge.Size = new System.Drawing.Size(120, 32);
            this.inboxBadge.TabIndex = 0;
            this.inboxBadge.Text = "Inbox";
            // 
            // BadgeForm
            // 
            this.AutoScaleDimensions = new System.Drawing.SizeF(7F, 15F);
            this.AutoScaleMode = System.Windows.Forms.AutoScaleMode.Font;
            this.ClientSize = new System.Drawing.Size(200, 60);
            this.Controls.Add(this.inboxBadge);
            this.Name = "BadgeForm";
            this.Text = "Badge";
            this.ResumeLayout(false);

        }

        #endregion

        private Corpus.Controls.Badge inboxBadge;
    }
}
