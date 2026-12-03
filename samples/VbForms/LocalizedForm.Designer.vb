<Global.Microsoft.VisualBasic.CompilerServices.DesignerGenerated()>
Partial Class LocalizedForm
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
        Dim resources As System.ComponentModel.ComponentResourceManager = New System.ComponentModel.ComponentResourceManager(GetType(LocalizedForm))
        Me.greetingLabel = New System.Windows.Forms.Label()
        Me.nameTextBox = New System.Windows.Forms.TextBox()
        Me.helloButton = New System.Windows.Forms.Button()
        Me.SuspendLayout()
        '
        'greetingLabel
        '
        resources.ApplyResources(Me.greetingLabel, "greetingLabel")
        Me.greetingLabel.Name = "greetingLabel"
        '
        'nameTextBox
        '
        resources.ApplyResources(Me.nameTextBox, "nameTextBox")
        Me.nameTextBox.Name = "nameTextBox"
        '
        'helloButton
        '
        resources.ApplyResources(Me.helloButton, "helloButton")
        Me.helloButton.Name = "helloButton"
        Me.helloButton.UseVisualStyleBackColor = True
        '
        'LocalizedForm
        '
        resources.ApplyResources(Me, "$this")
        Me.AutoScaleMode = System.Windows.Forms.AutoScaleMode.Font
        Me.Controls.Add(Me.helloButton)
        Me.Controls.Add(Me.nameTextBox)
        Me.Controls.Add(Me.greetingLabel)
        Me.Name = "LocalizedForm"
        Me.ResumeLayout(False)
        Me.PerformLayout()

    End Sub

    Friend WithEvents greetingLabel As System.Windows.Forms.Label
    Friend WithEvents nameTextBox As System.Windows.Forms.TextBox
    Friend WithEvents helloButton As System.Windows.Forms.Button
End Class
