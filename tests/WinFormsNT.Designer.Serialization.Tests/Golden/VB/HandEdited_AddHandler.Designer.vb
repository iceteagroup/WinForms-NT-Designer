<Global.Microsoft.VisualBasic.CompilerServices.DesignerGenerated()>
Partial Class HandEditedForm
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

#Region "Designer code, edited by hand"
    ' A form someone edited: other spellings, an AddHandler, a With block, a loop.
    <System.Diagnostics.DebuggerStepThrough()>
    Private Sub InitializeComponent()
        me.titleLabel = New Label()
        Me.ItemsList = New ListBox
        Me.addButton = New Button()
        Me.SuspendLayout()
        '
        'titleLabel
        '
        ME.TitleLabel.Location = New Point(12, 9)
        Me.titleLabel.Name = "titleLabel"
        Me.titleLabel.Size = New Size(200, 20)
        Me.titleLabel.Text = "Items: " & 3
        Me.titleLabel.Font = New Font("Segoe UI", 10.5!, FontStyle.Bold)
        '
        'ItemsList
        '
        With Me.ItemsList
            .Location = New Point(12, 32)
            .Size = New Size(200, 94)
        End With
        Me.ItemsList.Name = "ItemsList"
        For i As Integer = 1 To 3
            Me.ItemsList.Items.Add("Item " & i)
        Next
        Me.ItemsList.TabIndex = 0
        '
        'addButton
        '
        Me.addButton.Location = New System.Drawing.Point(137, 132) : Me.addButton.Size = New System.Drawing.Size(75, 23)
        Me.addButton.Name = "addButton"
        Me.addButton.TabIndex = 1
        Me.addButton.Text = "Add"
        AddHandler Me.addButton.Click, AddressOf Me.AddItem
        AddHandler Me.addButton.MouseEnter, AddressOf Me.AddItem
        '
        'HandEditedForm
        '
        Me.ClientSize = New Size(224, 167)
        Me.Controls.AddRange(New Control() {Me.addButton, Me.ItemsList, Me.titleLabel})
        Me.Name = "HandEditedForm"
        Me.Text = "Edited by hand"
        Me.ResumeLayout(False)
    End Sub
#End Region

    Friend WithEvents TitleLabel As Label
    Friend WithEvents ItemsList As ListBox
    Private addButton As Button
End Class
