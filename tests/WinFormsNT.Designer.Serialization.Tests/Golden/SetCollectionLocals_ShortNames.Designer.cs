using System.Drawing;
using System.Windows.Forms;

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
            this.produceList = new ListView();
            this.nameColumn = new ColumnHeader();
            this.plainList = new ListView();
            ListViewGroup listViewGroup1 = new ListViewGroup("Fruit", HorizontalAlignment.Left);
            ListViewGroup listViewGroup2 = new ListViewGroup("Vegetables", HorizontalAlignment.Left);
            ListViewGroup listViewGroup3 = new ListViewGroup("Herbs", HorizontalAlignment.Left);
            this.SuspendLayout();
            //
            // produceList
            //
            this.produceList.Columns.AddRange(new ColumnHeader[] {
                        this.nameColumn});
            listViewGroup1.Name = "listViewGroup1";
            listViewGroup2.Name = "listViewGroup2";
            this.produceList.Groups.AddRange(new ListViewGroup[] {
                        listViewGroup1,
                        listViewGroup2,
                        listViewGroup3});
            this.produceList.Items.AddRange(new ListViewItem[] {
                        new ListViewItem("Apple", listViewGroup1),
                        new ListViewItem("Carrot", listViewGroup2),
                        new ListViewItem("Salt")});
            this.produceList.Location = new Point(12, 12);
            this.produceList.Name = "produceList";
            this.produceList.Size = new Size(200, 160);
            this.produceList.TabIndex = 0;
            this.produceList.UseCompatibleStateImageBehavior = false;
            this.produceList.View = View.Details;
            //
            // nameColumn
            //
            this.nameColumn.Text = "Name";
            this.nameColumn.Width = 160;
            //
            // plainList
            //
            this.plainList.Items.AddRange(new ListViewItem[] {
                        new ListViewItem("One"),
                        new ListViewItem("Two")});
            this.plainList.Location = new Point(224, 12);
            this.plainList.Name = "plainList";
            this.plainList.Size = new Size(120, 160);
            this.plainList.TabIndex = 1;
            this.plainList.UseCompatibleStateImageBehavior = false;
            this.plainList.View = View.List;
            //
            // ListGroupsForm
            //
            this.AutoScaleDimensions = new SizeF(7F, 15F);
            this.AutoScaleMode = AutoScaleMode.Font;
            this.ClientSize = new Size(356, 184);
            this.Controls.Add(this.plainList);
            this.Controls.Add(this.produceList);
            this.Name = "ListGroupsForm";
            this.Text = "Groups of a list";
            this.ResumeLayout(false);

        }

        #endregion

        private ListView produceList;
        private ColumnHeader nameColumn;
        private ListView plainList;
    }
}
