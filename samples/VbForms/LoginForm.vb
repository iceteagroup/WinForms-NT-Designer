Public Class LoginForm

    Private Sub OkButton_Click(sender As Object, e As EventArgs) Handles OkButton.Click
        If UserTextBox.Text.Length = 0 Then
            DialogResult = DialogResult.None
        End If
    End Sub

    Private Sub Credentials_TextChanged(sender As Object, e As EventArgs) Handles UserTextBox.TextChanged, PasswordTextBox.TextChanged
        OkButton.Enabled = UserTextBox.Text.Length > 0
    End Sub

    Private Sub IdleTimer_Tick(sender As Object, e As EventArgs) Handles IdleTimer.Tick
        Close()
    End Sub

    Private Sub LoginForm_FormClosing(sender As Object, e As FormClosingEventArgs) Handles Me.FormClosing
        IdleTimer.Stop()
    End Sub
End Class
