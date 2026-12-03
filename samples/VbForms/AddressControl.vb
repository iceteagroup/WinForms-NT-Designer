Public Class AddressControl

    ''' <summary>The street and the city, on one line.</summary>
    Public ReadOnly Property Address As String
        Get
            Return StreetTextBox.Text & ", " & CityTextBox.Text
        End Get
    End Property
End Class
