<Global.Microsoft.VisualBasic.CompilerServices.DesignerGenerated()>
Partial Class LoginForm
    Inherits System.Windows.Forms.Form

    'Form overrides dispose to clean up the component list.
    <System.Diagnostics.DebuggerNonUserCode()>
    Protected Overrides Sub Dispose(ByVal disposing As Boolean)
        Try
            If disposing AndAlso components IsNot Nothing Then
                components.Dispose()
            End If
        Finally
            MyBase.Dispose(disposing)
        End Try
    End Sub

    'Required by the Windows Form Designer
    Private components As System.ComponentModel.IContainer

    'NOTE: The following procedure is required by the Windows Form Designer
    'It can be modified using the Windows Form Designer.  
    'Do not modify it using the code editor.
    <System.Diagnostics.DebuggerStepThrough()>
    Private Sub InitializeComponent()
        Me.components = New System.ComponentModel.Container()
        Me.UserLabel = New System.Windows.Forms.Label()
        Me.UserTextBox = New System.Windows.Forms.TextBox()
        Me.PasswordLabel = New System.Windows.Forms.Label()
        Me.PasswordTextBox = New System.Windows.Forms.TextBox()
        Me.RememberCheckBox = New System.Windows.Forms.CheckBox()
        Me.OkButton = New System.Windows.Forms.Button()
        Me.CancelButton_ = New System.Windows.Forms.Button()
        Me.HelpToolTip = New System.Windows.Forms.ToolTip(Me.components)
        Me.IdleTimer = New System.Windows.Forms.Timer(Me.components)
        Me.ButtonsPanel = New System.Windows.Forms.Panel()
        Me.ButtonsPanel.SuspendLayout()
        Me.SuspendLayout()
        '
        'UserLabel
        '
        Me.UserLabel.AutoSize = True
        Me.UserLabel.Location = New System.Drawing.Point(12, 15)
        Me.UserLabel.Name = "UserLabel"
        Me.UserLabel.Size = New System.Drawing.Size(63, 15)
        Me.UserLabel.TabIndex = 0
        Me.UserLabel.Text = "&User name:"
        '
        'UserTextBox
        '
        Me.UserTextBox.Anchor = CType(((System.Windows.Forms.AnchorStyles.Top Or System.Windows.Forms.AnchorStyles.Left) _
            Or System.Windows.Forms.AnchorStyles.Right), System.Windows.Forms.AnchorStyles)
        Me.UserTextBox.Location = New System.Drawing.Point(96, 12)
        Me.UserTextBox.MaxLength = 64
        Me.UserTextBox.Name = "UserTextBox"
        Me.UserTextBox.Size = New System.Drawing.Size(176, 23)
        Me.UserTextBox.TabIndex = 1
        Me.HelpToolTip.SetToolTip(Me.UserTextBox, "Your account's name")
        '
        'PasswordLabel
        '
        Me.PasswordLabel.AutoSize = True
        Me.PasswordLabel.Location = New System.Drawing.Point(12, 44)
        Me.PasswordLabel.Name = "PasswordLabel"
        Me.PasswordLabel.Size = New System.Drawing.Size(60, 15)
        Me.PasswordLabel.TabIndex = 2
        Me.PasswordLabel.Text = "&Password:"
        '
        'PasswordTextBox
        '
        Me.PasswordTextBox.Anchor = CType(((System.Windows.Forms.AnchorStyles.Top Or System.Windows.Forms.AnchorStyles.Left) _
            Or System.Windows.Forms.AnchorStyles.Right), System.Windows.Forms.AnchorStyles)
        Me.PasswordTextBox.Location = New System.Drawing.Point(96, 41)
        Me.PasswordTextBox.Name = "PasswordTextBox"
        Me.PasswordTextBox.PasswordChar = Global.Microsoft.VisualBasic.ChrW(42)
        Me.PasswordTextBox.Size = New System.Drawing.Size(176, 23)
        Me.PasswordTextBox.TabIndex = 3
        '
        'RememberCheckBox
        '
        Me.RememberCheckBox.AutoSize = True
        Me.RememberCheckBox.Checked = True
        Me.RememberCheckBox.CheckState = System.Windows.Forms.CheckState.Checked
        Me.RememberCheckBox.Location = New System.Drawing.Point(96, 70)
        Me.RememberCheckBox.Name = "RememberCheckBox"
        Me.RememberCheckBox.Size = New System.Drawing.Size(104, 19)
        Me.RememberCheckBox.TabIndex = 4
        Me.RememberCheckBox.Text = "&Remember me"
        Me.RememberCheckBox.UseVisualStyleBackColor = True
        '
        'OkButton
        '
        Me.OkButton.DialogResult = System.Windows.Forms.DialogResult.OK
        Me.OkButton.Location = New System.Drawing.Point(3, 3)
        Me.OkButton.Name = "OkButton"
        Me.OkButton.Size = New System.Drawing.Size(75, 23)
        Me.OkButton.TabIndex = 0
        Me.OkButton.Text = "Sign in"
        Me.OkButton.UseVisualStyleBackColor = True
        '
        'CancelButton_
        '
        Me.CancelButton_.DialogResult = System.Windows.Forms.DialogResult.Cancel
        Me.CancelButton_.Location = New System.Drawing.Point(84, 3)
        Me.CancelButton_.Name = "CancelButton_"
        Me.CancelButton_.Size = New System.Drawing.Size(75, 23)
        Me.CancelButton_.TabIndex = 1
        Me.CancelButton_.Text = "Cancel"
        Me.CancelButton_.UseVisualStyleBackColor = True
        '
        'IdleTimer
        '
        Me.IdleTimer.Interval = 60000
        '
        'ButtonsPanel
        '
        Me.ButtonsPanel.Anchor = CType((System.Windows.Forms.AnchorStyles.Bottom Or System.Windows.Forms.AnchorStyles.Right), System.Windows.Forms.AnchorStyles)
        Me.ButtonsPanel.Controls.Add(Me.OkButton)
        Me.ButtonsPanel.Controls.Add(Me.CancelButton_)
        Me.ButtonsPanel.Location = New System.Drawing.Point(110, 98)
        Me.ButtonsPanel.Name = "ButtonsPanel"
        Me.ButtonsPanel.Size = New System.Drawing.Size(162, 30)
        Me.ButtonsPanel.TabIndex = 5
        '
        'LoginForm
        '
        Me.AcceptButton = Me.OkButton
        Me.AutoScaleDimensions = New System.Drawing.SizeF(7.0!, 15.0!)
        Me.AutoScaleMode = System.Windows.Forms.AutoScaleMode.Font
        Me.CancelButton = Me.CancelButton_
        Me.ClientSize = New System.Drawing.Size(284, 140)
        Me.Controls.Add(Me.ButtonsPanel)
        Me.Controls.Add(Me.RememberCheckBox)
        Me.Controls.Add(Me.PasswordTextBox)
        Me.Controls.Add(Me.PasswordLabel)
        Me.Controls.Add(Me.UserTextBox)
        Me.Controls.Add(Me.UserLabel)
        Me.FormBorderStyle = System.Windows.Forms.FormBorderStyle.FixedDialog
        Me.MaximizeBox = False
        Me.MinimizeBox = False
        Me.Name = "LoginForm"
        Me.StartPosition = System.Windows.Forms.FormStartPosition.CenterScreen
        Me.Text = "Sign in"
        Me.ButtonsPanel.ResumeLayout(False)
        Me.ResumeLayout(False)
        Me.PerformLayout()

    End Sub

    Friend WithEvents UserLabel As System.Windows.Forms.Label
    Friend WithEvents UserTextBox As System.Windows.Forms.TextBox
    Friend WithEvents PasswordLabel As System.Windows.Forms.Label
    Friend WithEvents PasswordTextBox As System.Windows.Forms.TextBox
    Friend WithEvents RememberCheckBox As System.Windows.Forms.CheckBox
    Friend WithEvents OkButton As System.Windows.Forms.Button
    Friend WithEvents CancelButton_ As System.Windows.Forms.Button
    Friend WithEvents HelpToolTip As System.Windows.Forms.ToolTip
    Friend WithEvents IdleTimer As System.Windows.Forms.Timer
    Friend WithEvents ButtonsPanel As System.Windows.Forms.Panel
End Class
