Imports System.Collections.Concurrent
Imports System.Collections.Generic
Imports System.IO
Imports System.Net
Imports System.Net.Http
Imports System.Net.Sockets
Imports System.Text
Imports System.Threading
Imports System.Threading.Tasks

''' <summary>
''' Fa ascoltare e guardare i file di Nextcloud senza scaricarli: un piccolo server solo su questo computer (127.0.0.1, porta casuale) che
''' passa al lettore le richieste, anche a pezzi (per spostarsi nel brano), aggiungendo l'accesso all'account. Ogni file ha un indirizzo con
''' un codice casuale valido solo finché il programma è aperto.
''' </summary>
Public NotInheritable Class WGStreamingNextcloud

    Private NotInheritable Class Voce
        Public Dav As WGNextcloudDav
        Public Percorso As String = ""
    End Class

    Private Shared ReadOnly _log As New Logger()
    Private Shared ReadOnly _voci As New ConcurrentDictionary(Of String, Voce)()
    Private Shared ReadOnly _blocco As New Object()
    Private Shared _ascolto As TcpListener
    Private Shared _porta As Integer = 0

    Private Sub New()
    End Sub

    ''' <summary>L'indirizzo locale con cui un lettore può riprodurre il file di Nextcloud, oppure "" se il servizio non parte.</summary>
    Public Shared Function Indirizzo(dav As WGNextcloudDav, percorso As String) As String
        Try
            Avvia()
            If _porta = 0 Then Return ""
            Dim codice As String = Guid.NewGuid().ToString("N")
            _voci(codice) = New Voce() With {.Dav = dav, .Percorso = percorso}
            Dim nome As String = percorso.Substring(percorso.LastIndexOf("/"c) + 1)
            Return "http://127.0.0.1:" & _porta.ToString() & "/" & codice & "/" & Uri.EscapeDataString(nome)
        Catch ex As Exception
            _log.ScriviLog("WGStreamingNextcloud.Indirizzo: " & ex.Message)
            Return ""
        End Try
    End Function

    Private Shared Sub Avvia()
        SyncLock _blocco
            If _ascolto IsNot Nothing Then Return
            Try
                Dim a As New TcpListener(IPAddress.Loopback, 0)
                a.Start()
                _ascolto = a
                _porta = CType(a.LocalEndpoint, IPEndPoint).Port
                Dim t As New Thread(AddressOf Accetta)
                t.IsBackground = True
                t.Start()
            Catch ex As Exception
                _log.ScriviLog("WGStreamingNextcloud.Avvia: " & ex.Message)
                _ascolto = Nothing
                _porta = 0
            End Try
        End SyncLock
    End Sub

    Private Shared Sub Accetta()
        While True
            Try
                Dim cliente As TcpClient = _ascolto.AcceptTcpClient()
                Task.Run(Function() Servi(cliente))
            Catch ex As Exception
                _log.ScriviLog("WGStreamingNextcloud.Accetta: " & ex.Message)
                Return
            End Try
        End While
    End Sub

    Private Shared Async Function Servi(cliente As TcpClient) As Task
        Try
            Using cliente
                cliente.ReceiveTimeout = 30000
                cliente.SendTimeout = 60000
                Dim flusso As NetworkStream = cliente.GetStream()
                Dim testa As String = Await LeggiTestaAsync(flusso).ConfigureAwait(False)
                If testa Is Nothing Then Return
                Dim righe() As String = testa.Split(New String() {vbCrLf}, StringSplitOptions.None)
                Dim parti() As String = righe(0).Split(" "c)
                If parti.Length < 2 Then Return
                Dim metodo As String = parti(0).ToUpperInvariant()
                Dim segmenti() As String = parti(1).Split("/"c)
                Dim v As Voce = Nothing
                If segmenti.Length < 2 OrElse Not _voci.TryGetValue(segmenti(1), v) OrElse (metodo <> "GET" AndAlso metodo <> "HEAD") Then
                    Await ScriviStatoAsync(flusso, 404, "Not Found").ConfigureAwait(False)
                    Return
                End If
                Dim intervallo As String = ""
                For i As Integer = 1 To righe.Length - 1
                    If righe(i).StartsWith("Range:", StringComparison.OrdinalIgnoreCase) Then intervallo = righe(i).Substring(6).Trim()
                Next
                Using risposta As HttpResponseMessage = Await v.Dav.ApriFlussoAsync(v.Percorso, intervallo, metodo = "HEAD", CancellationToken.None).ConfigureAwait(False)
                    Dim intestazione As New StringBuilder()
                    intestazione.Append("HTTP/1.1 ").Append(CInt(risposta.StatusCode).ToString()).Append(" ").Append(If(risposta.ReasonPhrase, "OK")).Append(vbCrLf)
                    Dim tipo As String = If(risposta.Content.Headers.ContentType IsNot Nothing, risposta.Content.Headers.ContentType.ToString(), "application/octet-stream")
                    intestazione.Append("Content-Type: ").Append(tipo).Append(vbCrLf)
                    If risposta.Content.Headers.ContentLength.HasValue Then intestazione.Append("Content-Length: ").Append(risposta.Content.Headers.ContentLength.Value.ToString()).Append(vbCrLf)
                    If risposta.Content.Headers.ContentRange IsNot Nothing Then intestazione.Append("Content-Range: ").Append(risposta.Content.Headers.ContentRange.ToString()).Append(vbCrLf)
                    intestazione.Append("Accept-Ranges: bytes").Append(vbCrLf).Append("Connection: close").Append(vbCrLf).Append(vbCrLf)
                    Dim dati As Byte() = Encoding.ASCII.GetBytes(intestazione.ToString())
                    Await flusso.WriteAsync(dati, 0, dati.Length).ConfigureAwait(False)
                    If metodo = "HEAD" OrElse Not risposta.IsSuccessStatusCode Then Return
                    Using sorgente As Stream = Await risposta.Content.ReadAsStreamAsync().ConfigureAwait(False)
                        Dim buffer(81919) As Byte
                        Dim n As Integer = Await sorgente.ReadAsync(buffer, 0, buffer.Length).ConfigureAwait(False)
                        While n > 0
                            Await flusso.WriteAsync(buffer, 0, n).ConfigureAwait(False)
                            n = Await sorgente.ReadAsync(buffer, 0, buffer.Length).ConfigureAwait(False)
                        End While
                    End Using
                End Using
            End Using
        Catch ex As IOException
            ' il lettore ha chiuso la connessione (si è spostato nel brano o ha finito): normale
        Catch ex As Exception
            _log.ScriviLog("WGStreamingNextcloud.Servi: " & ex.Message)
        End Try
    End Function

    Private Shared Async Function LeggiTestaAsync(flusso As NetworkStream) As Task(Of String)
        Dim testo As New StringBuilder()
        Dim buffer(0) As Byte
        While testo.Length < 16384
            Dim n As Integer = Await flusso.ReadAsync(buffer, 0, 1).ConfigureAwait(False)
            If n <= 0 Then Return Nothing
            testo.Append(ChrW(buffer(0)))
            If testo.Length >= 4 AndAlso testo.ToString(testo.Length - 4, 4) = vbCrLf & vbCrLf Then Return testo.ToString()
        End While
        Return Nothing
    End Function

    Private Shared Async Function ScriviStatoAsync(flusso As NetworkStream, codice As Integer, testo As String) As Task
        Dim dati As Byte() = Encoding.ASCII.GetBytes("HTTP/1.1 " & codice.ToString() & " " & testo & vbCrLf & "Content-Length: 0" & vbCrLf & "Connection: close" & vbCrLf & vbCrLf)
        Await flusso.WriteAsync(dati, 0, dati.Length).ConfigureAwait(False)
    End Function

End Class
