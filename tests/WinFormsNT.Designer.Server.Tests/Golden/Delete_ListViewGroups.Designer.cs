namespace Corpus
{
    partial class ListGroupsForm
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
            this.nameColumn = new System.Windows.Forms.ColumnHeader();
            this.plainList = new System.Windows.Forms.ListView();
            this.SuspendLayout();
            //
            // nameColumn
            //
            this.nameColumn.Text = "Name";
            this.nameColumn.Width = 160;
            //
            // plainList
            //
            this.plainList.Items.AddRange(new System.Windows.Forms.ListViewItem[] {
                        new System.Windows.Forms.ListViewItem("One"),
                        new System.Windows.Forms.ListViewItem("Two")});
            this.plainList.Location = new System.Drawing.Point(224, 12);
            this.plainList.Name = "plainList";
            this.plainList.Size = new System.Drawing.Size(120, 160);
            this.plainList.TabIndex = 1;
            this.plainList.UseCompatibleStateImageBehavior = false;
            this.plainList.View = System.Windows.Forms.View.List;
            //
            // ListGroupsForm
            //
            this.AutoScaleDimensions = new System.Drawing.SizeF(7F, 15F);
            this.AutoScaleMode = System.Windows.Forms.AutoScaleMode.Font;
            this.ClientSize = new System.Drawing.Size(356, 184);
            this.Controls.Add(this.plainList);
            this.Name = "ListGroupsForm";
            this.Text = "Groups of a list";
            this.ResumeLayout(false);

        }

        #endregion

        private System.Windows.Forms.ColumnHeader nameColumn;
        private System.Windows.Forms.ListView plainList;
    }
}
