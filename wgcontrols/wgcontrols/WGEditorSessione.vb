Imports System.Collections.Generic
Imports System.Threading
Imports System.Threading.Tasks
Imports Newtonsoft.Json
Imports Newtonsoft.Json.Linq

' Esito dell'avvio della sessione con l'editor nascosto: la sessione oppure il motivo per cui non è partita.
Friend NotInheritable Class WGEoEsitoEditor
    Public Property Sessione As WGEditorSessione = Nothing
    Public Property Errore As String = ""
End Class

' Sessione di tempo reale che usa un editor vero aperto in una scheda nascosta del browser (WGEditorNascosto): lo si legge con ToJSON e lo si
' modifica con il plugin di sistema (callCommand), quindi le modifiche arrivano agli altri utenti come quelle scritte a mano.
Friend NotInheritable Class WGEditorSessione
    Implements IDisposable

    Private Const PausaControlloMs As Integer = 250
    Private Const ErroriPrimaDiPerdere As Integer = 6

    Private ReadOnly _log As New Logger()
    Private ReadOnly _fine As New CancellationTokenSource()
    Private _persa As Boolean = False
    Private ReadOnly _gettone As Object
    Private _chiusa As Boolean = False
    Private _stili As New Dictionary(Of String, String)
    Private _nomiStili As New Dictionary(Of String, String)(StringComparer.OrdinalIgnoreCase)

    ''' <summary>Altri utenti (o noi) hanno cambiato il documento nell'editor.</summary>
    Public Event Cambiata()
    ''' <summary>L'editor non risponde più: da qui in poi non si può più usare.</summary>
    Public Event Persa(motivo As String)

    Private Sub New(gettone As Object)
        _gettone = gettone
    End Sub

    Public ReadOnly Property Attiva As Boolean
        Get
            Return Not _persa AndAlso Not _chiusa
        End Get
    End Property

    ''' <summary>Id dello stile -> nome (per esempio "139" -> "Heading 1").</summary>
    Public ReadOnly Property Stili As Dictionary(Of String, String)
        Get
            Return _stili
        End Get
    End Property

    ''' <summary>Id dello stile dal nome, "" se non c'è.</summary>
    Public Function IdStile(nome As String) As String
        Dim id As String = Nothing
        If _nomiStili.TryGetValue(nome, id) Then Return id
        Return ""
    End Function

    Public Shared Async Function AvviaAsync(dav As WGNextcloudDav, percorso As String, token As CancellationToken) As Task(Of WGEoEsitoEditor)
        Dim esito As New WGEoEsitoEditor()
        Try
            If Not WGEditorNascosto.Disponibile Then
                esito.Errore = "il browser nascosto non è disponibile."
                Return esito
            End If
            Dim idFile As Long = Await dav.IdFileAsync(percorso, token).ConfigureAwait(False)
            If idFile = 0 Then
                esito.Errore = If(dav.UltimoStatoIdFile = 404, "File non trovato su Nextcloud", "Nextcloud non ha risposto alla richiesta del file (stato " & dav.UltimoStatoIdFile.ToString() & ")")
                Return esito
            End If
            Dim cfg As JObject = Await dav.ConfigurazioneEditorAsync(idFile, token).ConfigureAwait(False)
            If cfg Is Nothing Then
                esito.Errore = "L'editor online non è disponibile su questo Nextcloud"
                Return esito
            End If
            Dim gettone As New Object()
            Dim errore As String = Await WGEditorNascosto.ApriAsync(cfg.ToString(Formatting.None), gettone).ConfigureAwait(False)
            If errore <> "" Then
                Await WGEditorNascosto.ChiudiAsync(gettone).ConfigureAwait(False)
                esito.Errore = errore
                Return esito
            End If
            Dim s As New WGEditorSessione(gettone)
            Dim carica As Boolean = Await s.CaricaStiliAsync().ConfigureAwait(False)
            If Not carica Then
                s.Dispose()
                esito.Errore = "l'editor nascosto non risponde."
                Return esito
            End If
            Task.Run(Function() s.ControlloAsync())
            esito.Sessione = s
        Catch ex As Exception
            Dim l As New Logger()
            l.ScriviLog("WGEditorSessione.AvviaAsync: " & ex.Message & Environment.NewLine & ex.StackTrace)
            esito.Errore = "Collegamento all'editor online non riuscito"
        End Try
        Return esito
    End Function

    Private Shared Function Letterale(s As String) As String
        Return JsonConvert.ToString(s)
    End Function

    ''' <summary>Il documento (JSON dell'API) o un testo che comincia con "!" se qualcosa non va, Nothing se l'editor non risponde.</summary>
    Public Async Function LeggiAsync() As Task(Of String)
        Return Await WGEditorNascosto.EseguiAsync("window.wg.leggi()").ConfigureAwait(False)
    End Function

    ''' <summary>
    ''' Applica le operazioni (JSON). "ok", "!cambiato" (nel frattempo il documento è cambiato: non si è applicato niente), "!" e il motivo,
    ''' Nothing se l'editor non risponde. Con "controlla" si rifiuta di applicare se il documento non è più quello dell'ultima lettura.
    ''' </summary>
    Public Async Function ApplicaAsync(operazioni As String, controlla As Boolean) As Task(Of String)
        Return Await WGEditorNascosto.EseguiAsync("window.wg.applica(" & Letterale(operazioni) & "," & If(controlla, "true", "false") & ")").ConfigureAwait(False)
    End Function

    ''' <summary>Rilegge i nomi degli stili (compaiono nel documento man mano che qualcuno li usa).</summary>
    Public Async Function CaricaStiliAsync() As Task(Of Boolean)
        Try
            Dim r As String = Await WGEditorNascosto.EseguiAsync("window.wg.stili()").ConfigureAwait(False)
            If r Is Nothing OrElse r.StartsWith("!") Then Return False
            Dim o As JObject = JObject.Parse(r)
            Dim nuovi As New Dictionary(Of String, String)
            Dim nomi As New Dictionary(Of String, String)(StringComparer.OrdinalIgnoreCase)
            For Each p As JProperty In o.Properties()
                nuovi(p.Name) = CStr(p.Value)
                nomi(CStr(p.Value)) = p.Name
            Next
            _stili = nuovi
            _nomiStili = nomi
            Return True
        Catch ex As Exception
            _log.ScriviLog("WGEditorSessione.CaricaStiliAsync: " & ex.Message)
            Return False
        End Try
    End Function

    ' Guarda ogni tanto se il documento è cambiato (anche per le modifiche degli altri) e lo segnala.
    Private Async Function ControlloAsync() As Task
        Dim errori As Integer = 0
        While Not _chiusa AndAlso Not _fine.IsCancellationRequested
            Dim pausa As Boolean = False
            Try
                Dim inizio As DateTime = DateTime.UtcNow
                If Not WGEditorNascosto.EProprietario(_gettone) Then
                    _persa = True
                    RaiseEvent Persa("l'editor nascosto è stato usato per un altro documento.")
                    Return
                End If
                Dim r As String = Await WGEditorNascosto.EseguiAsync("window.wg.cambiato()").ConfigureAwait(False)
                If r Is Nothing OrElse r.StartsWith("!") Then
                    errori += 1
                    If errori >= ErroriPrimaDiPerdere Then
                        _persa = True
                        RaiseEvent Persa("l'editor nascosto non risponde.")
                        Return
                    End If
                Else
                    errori = 0
                    If r = "c" Then RaiseEvent Cambiata()
                End If
                Dim durata As Double = (DateTime.UtcNow - inizio).TotalMilliseconds
                Await Task.Delay(CInt(Math.Max(PausaControlloMs, durata * 3)), _fine.Token).ConfigureAwait(False)
            Catch ex As OperationCanceledException
                Return
            Catch ex As Exception
                _log.ScriviLog("WGEditorSessione.ControlloAsync: " & ex.Message)
                pausa = True
            End Try
            If pausa Then
                Try
                    Await Task.Delay(1000, _fine.Token).ConfigureAwait(False)
                Catch
                    Return
                End Try
            End If
        End While
    End Function

    Public Sub Dispose() Implements IDisposable.Dispose
        Try
            If _chiusa Then Return
            _chiusa = True
            _fine.Cancel()
            Dim g As Object = _gettone
            Task.Run(Function() WGEditorNascosto.ChiudiAsync(g))
        Catch ex As Exception
            _log.ScriviLog("WGEditorSessione.Dispose: " & ex.Message)
        End Try
    End Sub

End Class
