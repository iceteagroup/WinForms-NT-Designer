using System.Windows.Forms;

namespace Corpus
{
    /// <summary>
    /// A base form with filled collections (the items of a list, the columns of a list view and of a grid, the pages
    /// of a tab control) and a button anchored to the bottom right: the forms derived from it add to the collections
    /// and can be larger.
    /// </summary>
    public partial class InheritedListsBaseForm : Form
    {
        public InheritedListsBaseForm()
        {
            InitializeComponent();
        }
    }
}
