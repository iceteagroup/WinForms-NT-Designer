''' <summary>A form kept in one file: InitializeComponent beside the user's code, as older projects wrote it.</summary>
Public Class OneFileForm
    Inherits System.Windows.Forms.Form

    Public Sub New()
        InitializeComponent()
    End Sub

    Friend WithEvents TitleLabel As System.Windows.Forms.Label
    Friend WithEvents GreetButton As System.Windows.Forms.Button

    <System.Diagnostics.DebuggerStepThrough()>
    Private Sub InitializeComponent()
        Me.TitleLabel = New System.Windows.Forms.Label()
        Me.GreetButton = New System.Windows.Forms.Button()
        Me.SuspendLayout()
        '
        'TitleLabel
        '
        Me.TitleLabel.Location = New System.Drawing.Point(12, 12)
        Me.TitleLabel.Name = "TitleLabel"
        Me.TitleLabel.Size = New System.Drawing.Size(120, 23)
        Me.TitleLabel.TabIndex = 0
        Me.TitleLabel.Text = "One file"
        '
        'GreetButton
        '
        Me.GreetButton.Location = New System.Drawing.Point(12, 48)
        Me.GreetButton.Name = "GreetButton"
        Me.GreetButton.Size = New System.Drawing.Size(75, 23)
        Me.GreetButton.TabIndex = 1
        Me.GreetButton.Text = "Greet"
        '
        'OneFileForm
        '
        Me.ClientSize = New System.Drawing.Size(240, 120)
        Me.Controls.Add(Me.GreetButton)
        Me.Controls.Add(Me.TitleLabel)
        Me.Name = "OneFileForm"
        Me.Text = "One file"
        Me.ResumeLayout(False)
    End Sub

    Private Sub GreetButton_Click(sender As Object, e As EventArgs) Handles GreetButton.Click
        TitleLabel.Text = "Hello"
    End Sub
End Class
