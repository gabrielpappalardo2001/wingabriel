Imports wgcontrols
Imports System
Imports System.IO
Imports System.Reflection

''' <summary>
''' Il componente WinGabriel Scuola (WGScuola.dll): materie, diario e ripasso. Non è un riferimento fisso: WinGabriel lo carica
''' solo se il file c'è nella cartella Scuola (scaricato da Impostazioni) e lo aggancia ai suoi controlli come ogni altro menu.
''' </summary>
Friend NotInheritable Class ComponenteScuola

    Private Const NomeFile As String = "WGScuola.dll"
    Private Const NomeTipo As String = "WGScuola.IngressoScuola"

    Private Shared ReadOnly log As New Logger()
    Private Shared _tipo As Type = Nothing

    Private Sub New()
    End Sub

    ''' <summary>La cartella dove WinGabriel mette WinGabriel Scuola (separata dai file di WinGabriel).</summary>
    Friend Shared Function Cartella() As String
        Return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Scuola")
    End Function

    Friend Shared Function Percorso() As String
        Return Path.Combine(Cartella(), NomeFile)
    End Function

    ''' <summary>Vero se il componente è nella cartella Scuola.</summary>
    Friend Shared ReadOnly Property Installato As Boolean
        Get
            Try
                Return File.Exists(Percorso())
            Catch
                Return False
            End Try
        End Get
    End Property

    Private Shared Function Tipo() As Type
        Try
            If _tipo IsNot Nothing Then Return _tipo
            If Not Installato Then Return Nothing
            Dim assembly As Assembly = Assembly.LoadFrom(Percorso())
            _tipo = assembly.GetType(NomeTipo, False)
            Return _tipo
        Catch ex As Exception
            log.ScriviLog("ComponenteScuola.Tipo: " & ex.ToString())
            Return Nothing
        End Try
    End Function

    ''' <summary>Esegue una funzione del componente (Materie, Diario, Ripasso, Allinea). Falso se il componente non c'è o non risponde.</summary>
    Friend Shared Function Esegui(nome As String) As Boolean
        Try
            Dim t As Type = Tipo()
            If t Is Nothing Then Return False
            Dim metodo As MethodInfo = t.GetMethod(nome, BindingFlags.Public Or BindingFlags.Static)
            If metodo Is Nothing Then Return False
            metodo.Invoke(Nothing, Nothing)
            Return True
        Catch ex As Exception
            log.ScriviLog("ComponenteScuola.Esegui " & nome & ": " & ex.ToString())
            Return False
        End Try
    End Function

End Class
