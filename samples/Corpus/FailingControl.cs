using System;
using System.Windows.Forms;

namespace Corpus.Controls
{
    /// <summary>
    ///  A control whose constructor throws, as a control does that needs what the designer does not have (a license, a
    ///  connection): the designer shows a placeholder in its place and keeps its code.
    /// </summary>
    public class FailingControl : Control
    {
        public FailingControl()
        {
            throw new InvalidOperationException("The license file was not found.");
        }

        /// <summary>A property of its own: the statement that sets it is kept as written.</summary>
        public int Level { get; set; }
    }
}
