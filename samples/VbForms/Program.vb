Friend Module Program
    ''' <summary>Runs a form of the sample by name (MainForm by default): VbForms LoginForm.</summary>
    <STAThread()>
    Friend Sub Main(args As String())
        Application.EnableVisualStyles()
        Application.SetCompatibleTextRenderingDefault(False)
        Dim form As Form
        Select Case If(args.Length > 0, args(0), "MainForm")
            Case "LoginForm" : form = New LoginForm()
            Case "ListsForm" : form = New ListsForm()
            Case "LocalizedForm" : form = New LocalizedForm()
            Case "DerivedForm" : form = New DerivedForm()
            Case "HandEditedForm" : form = New HandEditedForm()
            Case "ContactForm" : form = New ContactForm()
            Case Else : form = New MainForm()
        End Select
        Application.Run(form)
    End Sub
End Module
