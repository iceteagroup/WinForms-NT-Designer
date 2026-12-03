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
        Me.userLabel = New System.Windows.Forms.Label()
        Me.userTextBox = New System.Windows.Forms.TextBox()
        Me.passwordLabel = New System.Windows.Forms.Label()
        Me.passwordTextBox = New System.Windows.Forms.TextBox()
        Me.rememberCheckBox = New System.Windows.Forms.CheckBox()
        Me.okButton = New System.Windows.Forms.Button()
        Me.cancelButton_ = New System.Windows.Forms.Button()
        Me.helpButton = New System.Windows.Forms.Button()
        Me.idleTimer = New System.Windows.Forms.Timer(Me.components)
        Me.SuspendLayout()
        '
        'userLabel
        '
        Me.userLabel.AutoSize = True
        Me.userLabel.Location = New System.Drawing.Point(12, 15)
        Me.userLabel.Name = "userLabel"
        Me.userLabel.Size = New System.Drawing.Size(63, 15)
        Me.userLabel.TabIndex = 0
        Me.userLabel.Text = "User name:"
        '
        'userTextBox
        '
        Me.userTextBox.Anchor = CType((System.Windows.Forms.AnchorStyles.Top Or System.Windows.Forms.AnchorStyles.Left) Or System.Windows.Forms.AnchorStyles.Right, System.Windows.Forms.AnchorStyles)
        Me.userTextBox.Location = New System.Drawing.Point(100, 12)
        Me.userTextBox.Name = "userTextBox"
        Me.userTextBox.Size = New System.Drawing.Size(220, 23)
        Me.userTextBox.TabIndex = 1
        '
        'passwordLabel
        '
        Me.passwordLabel.AutoSize = True
        Me.passwordLabel.Location = New System.Drawing.Point(12, 44)
        Me.passwordLabel.Name = "passwordLabel"
        Me.passwordLabel.Size = New System.Drawing.Size(60, 15)
        Me.passwordLabel.TabIndex = 2
        Me.passwordLabel.Text = "Password:"
        '
        'passwordTextBox
        '
        Me.passwordTextBox.Anchor = CType((System.Windows.Forms.AnchorStyles.Top Or System.Windows.Forms.AnchorStyles.Left) Or System.Windows.Forms.AnchorStyles.Right, System.Windows.Forms.AnchorStyles)
        Me.passwordTextBox.Location = New System.Drawing.Point(100, 41)
        Me.passwordTextBox.Name = "passwordTextBox"
        Me.passwordTextBox.PasswordChar = Global.Microsoft.VisualBasic.ChrW(42)
        Me.passwordTextBox.Size = New System.Drawing.Size(220, 23)
        Me.passwordTextBox.TabIndex = 3
        Me.passwordTextBox.UseSystemPasswordChar = True
        '
        'rememberCheckBox
        '
        Me.rememberCheckBox.AutoSize = True
        Me.rememberCheckBox.Checked = True
        Me.rememberCheckBox.CheckState = System.Windows.Forms.CheckState.Checked
        Me.rememberCheckBox.Location = New System.Drawing.Point(100, 70)
        Me.rememberCheckBox.Name = "rememberCheckBox"
        Me.rememberCheckBox.Size = New System.Drawing.Size(104, 19)
        Me.rememberCheckBox.TabIndex = 4
        Me.rememberCheckBox.Text = "Remember me"
        Me.rememberCheckBox.UseVisualStyleBackColor = True
        '
        'okButton
        '
        Me.okButton.Anchor = CType(System.Windows.Forms.AnchorStyles.Bottom Or System.Windows.Forms.AnchorStyles.Right, System.Windows.Forms.AnchorStyles)
        Me.okButton.DialogResult = System.Windows.Forms.DialogResult.OK
        Me.okButton.Location = New System.Drawing.Point(164, 104)
        Me.okButton.Name = "okButton"
        Me.okButton.Size = New System.Drawing.Size(75, 23)
        Me.okButton.TabIndex = 5
        Me.okButton.Text = "Sign in"
        Me.okButton.UseVisualStyleBackColor = True
        '
        'cancelButton_
        '
        Me.cancelButton_.Anchor = CType(System.Windows.Forms.AnchorStyles.Bottom Or System.Windows.Forms.AnchorStyles.Right, System.Windows.Forms.AnchorStyles)
        Me.cancelButton_.DialogResult = System.Windows.Forms.DialogResult.Cancel
        Me.cancelButton_.Location = New System.Drawing.Point(245, 104)
        Me.cancelButton_.Name = "cancelButton_"
        Me.cancelButton_.Size = New System.Drawing.Size(75, 23)
        Me.cancelButton_.TabIndex = 6
        Me.cancelButton_.Text = "Cancel"
        Me.cancelButton_.UseVisualStyleBackColor = True
        '
        'helpButton
        '
        Me.helpButton.Location = New System.Drawing.Point(12, 104)
        Me.helpButton.Name = "helpButton"
        Me.helpButton.Size = New System.Drawing.Size(75, 23)
        Me.helpButton.TabIndex = 7
        Me.helpButton.Text = "Help"
        Me.helpButton.UseVisualStyleBackColor = True
        '
        'idleTimer
        '
        Me.idleTimer.Interval = 60000
        '
        'LoginForm
        '
        Me.AcceptButton = Me.okButton
        Me.AutoScaleDimensions = New System.Drawing.SizeF(7.0!, 15.0!)
        Me.AutoScaleMode = System.Windows.Forms.AutoScaleMode.Font
        Me.CancelButton = Me.cancelButton_
        Me.ClientSize = New System.Drawing.Size(332, 139)
        Me.Controls.Add(Me.helpButton)
        Me.Controls.Add(Me.cancelButton_)
        Me.Controls.Add(Me.okButton)
        Me.Controls.Add(Me.rememberCheckBox)
        Me.Controls.Add(Me.passwordTextBox)
        Me.Controls.Add(Me.passwordLabel)
        Me.Controls.Add(Me.userTextBox)
        Me.Controls.Add(Me.userLabel)
        Me.FormBorderStyle = System.Windows.Forms.FormBorderStyle.FixedDialog
        Me.MaximizeBox = False
        Me.MinimizeBox = False
        Me.Name = "LoginForm"
        Me.StartPosition = System.Windows.Forms.FormStartPosition.CenterParent
        Me.Text = "Sign in"
        Me.ResumeLayout(False)
        Me.PerformLayout()

    End Sub

    Friend WithEvents userLabel As System.Windows.Forms.Label
    Friend WithEvents userTextBox As System.Windows.Forms.TextBox
    Friend WithEvents passwordLabel As System.Windows.Forms.Label
    Friend WithEvents passwordTextBox As System.Windows.Forms.TextBox
    Friend WithEvents rememberCheckBox As System.Windows.Forms.CheckBox
    Friend WithEvents okButton As System.Windows.Forms.Button
    Friend WithEvents cancelButton_ As System.Windows.Forms.Button
    Friend WithEvents helpButton As System.Windows.Forms.Button
    Friend WithEvents idleTimer As System.Windows.Forms.Timer
End Class
