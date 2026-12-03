Public Class HandEditedForm

    Private Sub AddItem(sender As Object, e As EventArgs)
        EntriesList.Items.Add("Item " & (EntriesList.Items.Count + 1))
    End Sub

    Private Sub ItemsList_DoubleClick(sender As Object, e As EventArgs) Handles EntriesList.DoubleClick
        EntriesList.Items.Clear()
    End Sub
End Class
