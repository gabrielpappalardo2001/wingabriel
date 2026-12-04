' ============================================================================================
' WGEditorNascosto - l'editor online (Euro-Office) aperto in una scheda del browser che non si vede
' ============================================================================================
'
' Per il tempo reale l'editor vero si apre in una scheda nascosta del browser di WinGabriel, collegata al documento come un utente
' qualsiasi, e lo si comanda con l'Office JS API documentata (WGEditorMotore.js e WGEditorPlugin.html in WGBrowser). Qui ci sono i tre
' agganci che il programma principale imposta, perché il browser è in un'altra libreria:
'
'   Apri    configurazione dell'editor (JSON di Nextcloud) -> "" se l'editor è pronto e risponde alla prova di funzionamento, altrimenti il motivo
'   Esegui  espressione JavaScript sulla pagina che ospita l'editor -> il risultato come testo (anche dopo un'attesa), Nothing se non risponde
'   Chiudi  lascia il documento (la scheda resta, vuota)
'
' Se manca uno degli agganci o l'apertura non riesce, la collaborazione usa il vecchio sistema (WGEuroOfficeSessione).
' ============================================================================================
Imports System.Threading.Tasks

Public NotInheritable Class WGEditorNascosto

    Private Shared ReadOnly log As New Logger()

    Private Sub New()
    End Sub

    Public Shared Property Apri As Func(Of String, Task(Of String))
    Public Shared Property Esegui As Func(Of String, Task(Of String))
    Public Shared Property Chiudi As Func(Of Task)

    Public Shared ReadOnly Property Disponibile As Boolean
        Get
            Return Apri IsNot Nothing AndAlso Esegui IsNot Nothing AndAlso Chiudi IsNot Nothing
        End Get
    End Property

    ' Chi ha aperto l'editor (la scheda è una sola): solo lui può chiuderlo, così una sessione già finita non chiude quella nuova.
    Private Shared _proprietario As Object = Nothing

    Friend Shared Function EProprietario(gettone As Object) As Boolean
        Return ReferenceEquals(_proprietario, gettone)
    End Function

    Friend Shared Async Function ApriAsync(configurazione As String, gettone As Object) As Task(Of String)
        Try
            _proprietario = gettone
            If Apri Is Nothing Then Return "il browser non è disponibile."
            Return Await Apri.Invoke(configurazione).ConfigureAwait(False)
        Catch ex As Exception
            log.ScriviLog("WGEditorNascosto.ApriAsync: " & ex.Message & Environment.NewLine & ex.StackTrace)
            Return "apertura dell'editor non riuscita."
        End Try
    End Function

    Friend Shared Async Function EseguiAsync(script As String) As Task(Of String)
        Try
            If Esegui Is Nothing Then Return Nothing
            Return Await Esegui.Invoke(script).ConfigureAwait(False)
        Catch ex As Exception
            log.ScriviLog("WGEditorNascosto.EseguiAsync: " & ex.Message)
            Return Nothing
        End Try
    End Function

    Friend Shared Async Function ChiudiAsync(gettone As Object) As Task
        Try
            If Chiudi Is Nothing OrElse Not ReferenceEquals(_proprietario, gettone) Then Return
            _proprietario = Nothing
            Await Chiudi.Invoke().ConfigureAwait(False)
        Catch ex As Exception
            log.ScriviLog("WGEditorNascosto.ChiudiAsync: " & ex.Message)
        End Try
    End Function

End Class
