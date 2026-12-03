using System;
using System.Windows.Forms;

namespace App.Forms
{
    public partial class LoginForm
    {
        // okButton is enabled once the name is typed.
        private void Validate(string name)
        {
            signInButton.Enabled = name.Length > 0;
            this.signInButton.Text = "okButton";
            var helper = new Helper();
            helper.okButton = signInButton;
        }

        private void Shadow(Button okButton)
        {
            okButton.Visible = true;
        }
    }

    partial class LoginForm
    {
        private bool Ready => signInButton.Enabled;

        private sealed class Inner
        {
            private readonly Button okButton = new Button();

            public void Press() => okButton.PerformClick();
        }
    }

    public class Helper
    {
        public Button okButton;

        public void Hide() => okButton.Hide();
    }
}

namespace App.Other
{
    public class LoginForm
    {
        private Button okButton = new Button();

        public void Show() => okButton.Show();
    }

    public partial class Unrelated
    {
        private partial class LoginForm
        {
            private Button okButton;

            private void Reset() => okButton = null;
        }
    }
}