namespace Corpus
{
    partial class InheritedListsBaseForm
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
            this.itemsList = new System.Windows.Forms.ListBox();
            this.columnsView = new System.Windows.Forms.ListView();
            this.nameColumn = new System.Windows.Forms.ColumnHeader();
            this.sizeColumn = new System.Windows.Forms.ColumnHeader();
            this.ordersGrid = new System.Windows.Forms.DataGridView();
            this.idColumn = new System.Windows.Forms.DataGridViewTextBoxColumn();
            this.pagesTab = new System.Windows.Forms.TabControl();
            this.firstPage = new System.Windows.Forms.TabPage();
            this.noteLabel = new System.Windows.Forms.Label();
            this.closeButton = new System.Windows.Forms.Button();
            ((System.ComponentModel.ISupportInitialize)(this.ordersGrid)).BeginInit();
            this.pagesTab.SuspendLayout();
            this.SuspendLayout();
            // 
            // itemsList
            // 
            this.itemsList.FormattingEnabled = true;
            this.itemsList.ItemHeight = 15;
            this.itemsList.Items.AddRange(new object[] {
            "One",
            "Two"});
            this.itemsList.Location = new System.Drawing.Point(12, 12);
            this.itemsList.Name = "itemsList";
            this.itemsList.Size = new System.Drawing.Size(120, 94);
            this.itemsList.TabIndex = 0;
            // 
            // columnsView
            // 
            this.columnsView.Columns.AddRange(new System.Windows.Forms.ColumnHeader[] {
            this.nameColumn,
            this.sizeColumn});
            this.columnsView.Location = new System.Drawing.Point(144, 12);
            this.columnsView.Name = "columnsView";
            this.columnsView.Size = new System.Drawing.Size(244, 94);
            this.columnsView.TabIndex = 1;
            this.columnsView.UseCompatibleStateImageBehavior = false;
            this.columnsView.View = System.Windows.Forms.View.Details;
            // 
            // nameColumn
            // 
            this.nameColumn.Text = "Name";
            this.nameColumn.Width = 120;
            // 
            // sizeColumn
            // 
            this.sizeColumn.Text = "Size";
            // 
            // ordersGrid
            // 
            this.ordersGrid.Columns.AddRange(new System.Windows.Forms.DataGridViewColumn[] {
            this.idColumn});
            this.ordersGrid.Location = new System.Drawing.Point(12, 116);
            this.ordersGrid.Name = "ordersGrid";
            this.ordersGrid.Size = new System.Drawing.Size(200, 100);
            this.ordersGrid.TabIndex = 2;
            // 
            // idColumn
            // 
            this.idColumn.HeaderText = "Id";
            this.idColumn.Name = "idColumn";
            // 
            // pagesTab
            // 
            this.pagesTab.Controls.Add(this.firstPage);
            this.pagesTab.Location = new System.Drawing.Point(224, 116);
            this.pagesTab.Name = "pagesTab";
            this.pagesTab.SelectedIndex = 0;
            this.pagesTab.Size = new System.Drawing.Size(164, 100);
            this.pagesTab.TabIndex = 3;
            // 
            // firstPage
            // 
            this.firstPage.Location = new System.Drawing.Point(4, 24);
            this.firstPage.Name = "firstPage";
            this.firstPage.Padding = new System.Windows.Forms.Padding(3);
            this.firstPage.Size = new System.Drawing.Size(156, 72);
            this.firstPage.TabIndex = 0;
            this.firstPage.Text = "First";
            this.firstPage.UseVisualStyleBackColor = true;
            // 
            // noteLabel
            // 
            this.noteLabel.AutoSize = true;
            this.noteLabel.Location = new System.Drawing.Point(12, 230);
            this.noteLabel.Name = "noteLabel";
            this.noteLabel.Size = new System.Drawing.Size(33, 15);
            this.noteLabel.TabIndex = 4;
            this.noteLabel.Text = "Note";
            // 
            // closeButton
            // 
            this.closeButton.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Bottom | System.Windows.Forms.AnchorStyles.Right)));
            this.closeButton.Location = new System.Drawing.Point(313, 265);
            this.closeButton.Name = "closeButton";
            this.closeButton.Size = new System.Drawing.Size(75, 23);
            this.closeButton.TabIndex = 5;
            this.closeButton.Text = "Close";
            this.closeButton.UseVisualStyleBackColor = true;
            // 
            // InheritedListsBaseForm
            // 
            this.AutoScaleDimensions = new System.Drawing.SizeF(7F, 15F);
            this.AutoScaleMode = System.Windows.Forms.AutoScaleMode.Font;
            this.ClientSize = new System.Drawing.Size(400, 300);
            this.Controls.Add(this.closeButton);
            this.Controls.Add(this.noteLabel);
            this.Controls.Add(this.pagesTab);
            this.Controls.Add(this.ordersGrid);
            this.Controls.Add(this.columnsView);
            this.Controls.Add(this.itemsList);
            this.Name = "InheritedListsBaseForm";
            this.Text = "InheritedListsBaseForm";
            ((System.ComponentModel.ISupportInitialize)(this.ordersGrid)).EndInit();
            this.pagesTab.ResumeLayout(false);
            this.ResumeLayout(false);
            this.PerformLayout();

        }

        #endregion

        protected System.Windows.Forms.ListBox itemsList;
        protected System.Windows.Forms.ListView columnsView;
        private System.Windows.Forms.ColumnHeader nameColumn;
        private System.Windows.Forms.ColumnHeader sizeColumn;
        protected System.Windows.Forms.DataGridView ordersGrid;
        private System.Windows.Forms.DataGridViewTextBoxColumn idColumn;
        protected System.Windows.Forms.TabControl pagesTab;
        private System.Windows.Forms.TabPage firstPage;
        protected System.Windows.Forms.Label noteLabel;
        protected System.Windows.Forms.Button closeButton;
    }
}
