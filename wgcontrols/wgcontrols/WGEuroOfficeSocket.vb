Imports System.Collections.Generic
Imports System.Net.WebSockets
Imports System.Text
Imports System.Threading
Imports System.Threading.Tasks
Imports Newtonsoft.Json.Linq

' Collegamento in tempo reale con il server di Euro-Office: è lo stesso collegamento (Socket.IO su WebSocket) che usa l'editor nel browser.
' Questa classe conosce solo il trasporto: apre il WebSocket, risponde ai controlli di presenza e consegna i messaggi del server come JSON.
Friend NotInheritable Class WGEuroOfficeSocket
    Implements IDisposable

    Private ReadOnly _log As New Logger()
    Private _ws As ClientWebSocket = Nothing
    Private _cts As CancellationTokenSource = Nothing
    Private _inviaBlocco As New SemaphoreSlim(1, 1)
    Private _connesso As New TaskCompletionSource(Of Boolean)(TaskCreationOptions.RunContinuationsAsynchronously)
    Private _chiuso As Boolean = False

    ' Un messaggio arrivato dal server (il corpo dell'evento "message").
    Public Event MessaggioRicevuto(messaggio As JObject)
    ' La connessione si è chiusa (o il server l'ha rifiutata). Il testo spiega il motivo.
    Public Event Chiusa(motivo As String)

    Public ReadOnly Property Aperta As Boolean
        Get
            Return _ws IsNot Nothing AndAlso _ws.State = WebSocketState.Open AndAlso Not _chiuso
        End Get
    End Property

    ' Apre il collegamento. baseUrl è l'indirizzo del server di Euro-Office (es. https://cloud.example.net/eurooffice/), chiaveDocumento la chiave
    ' del documento, autenticazione i dati di accesso inviati insieme alla richiesta di connessione.
    Public Async Function ConnettiAsync(baseUrl As String, chiaveDocumento As String, autenticazione As JObject, token As CancellationToken) As Task(Of Boolean)
        Try
            Dim b As String = If(baseUrl, "").Trim()
            If Not b.EndsWith("/") Then b &= "/"
            Dim ws As String = If(b.StartsWith("https://", StringComparison.OrdinalIgnoreCase), "wss://" & b.Substring(8), If(b.StartsWith("http://", StringComparison.OrdinalIgnoreCase), "ws://" & b.Substring(7), b))
            Dim url As String = ws & "doc/" & Uri.EscapeDataString(chiaveDocumento) & "/c/?EIO=4&transport=websocket"

            _cts = CancellationTokenSource.CreateLinkedTokenSource(token)
            _ws = New ClientWebSocket()
            Await _ws.ConnectAsync(New Uri(url), _cts.Token).ConfigureAwait(False)
            Dim unused As Task = Task.Run(Function() CicloLetturaAsync(autenticazione))
            Dim finito As Task = Await Task.WhenAny(_connesso.Task, Task.Delay(15000, _cts.Token)).ConfigureAwait(False)
            If finito IsNot _connesso.Task Then Return False
            Return _connesso.Task.Result
        Catch ex As Exception
            _log.ScriviLog("WGEuroOfficeSocket.ConnettiAsync: " & ex.Message)
            Return False
        End Try
    End Function

    ' Manda un messaggio al server (l'evento "message" di Socket.IO).
    Public Async Function InviaAsync(messaggio As JObject) As Task(Of Boolean)
        Try
            If Not Aperta Then Return False
            Dim testo As String = "42" & New JArray("message", messaggio).ToString(Newtonsoft.Json.Formatting.None)
            Return Await ScriviTestoAsync(testo).ConfigureAwait(False)
        Catch ex As Exception
            _log.ScriviLog("WGEuroOfficeSocket.InviaAsync: " & ex.Message)
            Return False
        End Try
    End Function

    Private Async Function ScriviTestoAsync(testo As String) As Task(Of Boolean)
        Await _inviaBlocco.WaitAsync().ConfigureAwait(False)
        Try
            If _ws Is Nothing OrElse _ws.State <> WebSocketState.Open Then Return False
            Dim dati As Byte() = Encoding.UTF8.GetBytes(testo)
            Await _ws.SendAsync(New ArraySegment(Of Byte)(dati), WebSocketMessageType.Text, True, _cts.Token).ConfigureAwait(False)
            Return True
        Catch ex As Exception
            _log.ScriviLog("WGEuroOfficeSocket.ScriviTestoAsync: " & ex.Message)
            Return False
        Finally
            _inviaBlocco.Release()
        End Try
    End Function

    Private Async Function CicloLetturaAsync(autenticazione As JObject) As Task
        Dim motivo As String = "collegamento chiuso"
        Try
            Dim buffer(16383) As Byte
            Dim accumulo As New List(Of Byte)()
            While _ws.State = WebSocketState.Open AndAlso Not _cts.IsCancellationRequested
                Dim r As WebSocketReceiveResult = Await _ws.ReceiveAsync(New ArraySegment(Of Byte)(buffer), _cts.Token).ConfigureAwait(False)
                If r.MessageType = WebSocketMessageType.Close Then
                    WGTracciaLive.Aggiungi("collegamento chiuso dal server: " & r.CloseStatus.ToString() & " " & If(r.CloseStatusDescription, ""))
                    Exit While
                End If
                If r.Count > 0 Then
                    Dim pezzo(r.Count - 1) As Byte
                    Array.Copy(buffer, pezzo, r.Count)
                    accumulo.AddRange(pezzo)
                End If
                If Not r.EndOfMessage Then Continue While
                Dim testo As String = Encoding.UTF8.GetString(accumulo.ToArray())
                accumulo.Clear()
                If r.MessageType = WebSocketMessageType.Text Then
                    Dim fine As String = Await ElaboraAsync(testo, autenticazione).ConfigureAwait(False)
                    If fine <> "" Then
                        motivo = fine
                        Exit While
                    End If
                End If
            End While
        Catch ex As OperationCanceledException
            motivo = "collegamento interrotto"
        Catch ex As Exception
            _log.ScriviLog("WGEuroOfficeSocket.CicloLetturaAsync: " & ex.Message)
            WGTracciaLive.Aggiungi("errore di rete nel collegamento: " & ex.Message)
            motivo = "errore di rete"
        Finally
            _chiuso = True
            _connesso.TrySetResult(False)
            Try
                RaiseEvent Chiusa(motivo)
            Catch ex As Exception
                _log.ScriviLog("WGEuroOfficeSocket.CicloLetturaAsync (chiusura): " & ex.Message)
            End Try
        End Try
    End Function

    ' Interpreta un pacchetto. Restituisce un testo non vuoto se il collegamento va chiuso.
    Private Async Function ElaboraAsync(testo As String, autenticazione As JObject) As Task(Of String)
        Try
            If testo.Length = 0 Then Return ""
            Select Case testo(0)
                Case "0"c
                    ' apertura del trasporto: si chiede di entrare nello spazio principale portando i dati di accesso
                    Dim richiesta As New JObject()
                    richiesta("data") = autenticazione
                    Dim tk As JToken = autenticazione("jwtOpen")
                    If tk IsNot Nothing Then richiesta("token") = tk
                    Await ScriviTestoAsync("40" & richiesta.ToString(Newtonsoft.Json.Formatting.None)).ConfigureAwait(False)
                Case "1"c
                    Return "il server ha chiuso il collegamento"
                Case "2"c
                    ' ping di Engine.IO: si risponde con lo stesso payload (pong)
                    Dim coda As String = If(testo.Length > 1, testo.Substring(1), "")
                    Dim pongOk As Boolean = Await ScriviTestoAsync("3" & coda).ConfigureAwait(False)
                    If WGTracciaLive.Dettaglio Then WGTracciaLive.Aggiungi("ping del server, risposta " & If(pongOk, "inviata", "NON inviata"))
                Case "4"c
                    If testo.Length < 2 Then Return ""
                    Select Case testo(1)
                        Case "0"c
                            _connesso.TrySetResult(True)
                        Case "1"c
                            Return "il server ha chiuso il collegamento"
                        Case "4"c
                            _connesso.TrySetResult(False)
                            Return "il server ha rifiutato la connessione"
                        Case "2"c
                            Dim json As String = testo.Substring(2)
                            Dim inizio As Integer = json.IndexOf("["c)
                            If inizio < 0 Then Return ""
                            Dim a As JArray = JArray.Parse(json.Substring(inizio))
                            If a.Count >= 2 AndAlso CStr(a(0)) = "message" Then
                                Dim o As JObject = TryCast(a(1), JObject)
                                If o IsNot Nothing Then RaiseEvent MessaggioRicevuto(o)
                            End If
                    End Select
            End Select
            Return ""
        Catch ex As Exception
            _log.ScriviLog("WGEuroOfficeSocket.ElaboraAsync: " & ex.Message)
            Return ""
        End Try
    End Function

    Public Sub Chiudi()
        Try
            _chiuso = True
            If _ws IsNot Nothing AndAlso _ws.State = WebSocketState.Open Then
                Dim t As Task = _ws.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "", CancellationToken.None)
                t.Wait(2000)
            End If
        Catch ex As Exception
            _log.ScriviLog("WGEuroOfficeSocket.Chiudi: " & ex.Message)
        End Try
        Try
            If _cts IsNot Nothing Then _cts.Cancel()
        Catch ex As Exception
        End Try
    End Sub

    Public Sub Dispose() Implements IDisposable.Dispose
        Try
            Chiudi()
            If _ws IsNot Nothing Then _ws.Dispose()
            If _cts IsNot Nothing Then _cts.Dispose()
        Catch ex As Exception
            _log.ScriviLog("WGEuroOfficeSocket.Dispose: " & ex.Message)
        End Try
    End Sub
End Class
