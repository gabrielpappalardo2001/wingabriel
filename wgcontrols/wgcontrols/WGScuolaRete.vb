Imports System
Imports System.Collections.Generic
Imports System.IO
Imports System.Net
Imports System.Net.Sockets
Imports System.Text
Imports System.Threading
Imports System.Threading.Tasks
Imports WGDb

''' <summary>
''' Internet chiuso in modalità scuola (se l'insegnante non l'ha acceso), verifica e stretta. Un solo punto per tutto il programma: ogni
''' richiesta che passa da HttpClient, WebClient o HttpWebRequest chiede al proxy di sistema dove andare, e qui la risposta è un indirizzo che
''' non risponde, a meno che
'''   - la destinazione sia il computer stesso (127.0.0.1, localhost), che serve a parti interne del programma;
'''   - l'insegnante abbia acceso l'intelligenza artificiale: allora si aprono i server dei servizi di intelligenza artificiale;
'''   - in modalità scuola (non in verifica e in stretta), la destinazione sia un servizio della sincronizzazione scelto dallo studente: Filen
'''     e i server degli account di Nextcloud salvati (più, per il tempo dell'accesso, il server di un account che si sta aggiungendo);
'''   - in modalità scuola, la richiesta venga dal programma (non dal browser) e vada ai server degli aggiornamenti di WinGabriel.
''' Il browser integrato (WebView2) passa da un piccolo proxy su questo computer (ProxyLocale) che fa gli stessi controlli a ogni connessione:
''' così anche quello che si apre durante la sessione, come l'accesso a un account nuovo, segue le stesse regole. In verifica e in stretta il
''' browser ha un proxy che non risponde. Le connessioni dirette (posta, FTP, SSH) non passano da qui.
'''
'''   WGScuolaRete.Applica()   ' una volta all'avvio, il prima possibile
''' </summary>
Public NotInheritable Class WGScuolaRete

    ' Una porta che non risponde: 9 (discard) su questo computer.
    Private Shared ReadOnly IndirizzoMorto As New Uri("http://127.0.0.1:9")

    Private Shared ReadOnly ServerIa As String() = {"generativelanguage.googleapis.com", "api.groq.com", "oai.endpoints.kepler.ai.cloud.ovh.net", "oai.aihorde.net"}
    ' La sincronizzazione con Filen: tutti i server stanno sotto filen.io.
    Private Const DominioFilen As String = "filen.io"
    ' Gli aggiornamenti di WinGabriel: il sito e i rilasci su GitHub (con i file che GitHub serve da githubusercontent.com).
    Private Shared ReadOnly ServerAggiornamenti As String() = {"wingabriel.net", "api.github.com", "github.com", "githubusercontent.com"}

    Private Shared _applicato As Boolean

    ' Gli indirizzi degli account di Nextcloud, letti al massimo ogni 30 secondi.
    Private Shared ReadOnly _bloccoNc As New Object()
    Private Shared _hostNextcloud As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)
    Private Shared _hostNextcloudLetti As DateTime = DateTime.MinValue
    Private Shared ReadOnly _temporanei As New Dictionary(Of String, DateTime)(StringComparer.OrdinalIgnoreCase)

    Private Sub New()
    End Sub

    Private NotInheritable Class ProxyChiuso
        Implements IWebProxy

        Public Property Credentials As ICredentials Implements IWebProxy.Credentials

        Public Function GetProxy(destination As Uri) As Uri Implements IWebProxy.GetProxy
            Try
                If Consentito(destination) Then Return destination
            Catch ex As Exception
                RegistroErroriRete("ProxyChiuso.GetProxy", ex)
            End Try
            Return IndirizzoMorto
        End Function

        Public Function IsBypassed(host As Uri) As Boolean Implements IWebProxy.IsBypassed
            Try
                Return Consentito(host)
            Catch ex As Exception
                RegistroErroriRete("ProxyChiuso.IsBypassed", ex)
                Return False
            End Try
        End Function
    End Class

    ''' <summary>Mette il blocco, se la modalità lo richiede. Si chiama all'avvio, prima di qualunque richiesta.</summary>
    Public Shared Sub Applica()
        Try
            If _applicato Then Return
            If Not WGScuolaNucleo.Attiva OrElse WGScuolaNucleo.InternetConsentito Then Return
            _applicato = True
            WebRequest.DefaultWebProxy = New ProxyChiuso()
            ' Le connessioni già aperte non devono sopravvivere al cambio.
            ServicePointManager.DnsRefreshTimeout = 0
        Catch ex As Exception
            RegistroErroriRete("WGScuolaRete.Applica", ex)
        End Try
    End Sub

    ''' <summary>Vero se la destinazione si può raggiungere in questa sessione. dalBrowser: la richiesta viene dal browser integrato.</summary>
    Public Shared Function Consentito(destinazione As Uri, Optional dalBrowser As Boolean = False) As Boolean
        Try
            If Not WGScuolaNucleo.Attiva Then Return True
            If WGScuolaNucleo.InternetConsentito Then Return True
            If destinazione Is Nothing Then Return False
            If destinazione.IsLoopback Then Return True
            Dim host As String = destinazione.Host
            If String.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase) Then Return True
            If WGScuolaNucleo.IaConsentita AndAlso UgualeA(host, ServerIa, False) Then Return True
            If WGScuolaNucleo.Livello <> LivelloScuola.Scuola Then Return False
            ' Sincronizzazione scelta dallo studente.
            If StessoDominio(host, DominioFilen) Then Return True
            If HostNextcloud(host) Then Return True
            ' Aggiornamenti, solo per il programma.
            If Not dalBrowser AndAlso UgualeA(host, ServerAggiornamenti, True) Then Return True
            Return False
        Catch ex As Exception
            RegistroErroriRete("WGScuolaRete.Consentito", ex)
            Return False
        End Try
    End Function

    ''' <summary>
    ''' Apre per poco tempo il server di un account di Nextcloud che si sta aggiungendo (l'accesso passa dal browser). Se l'accesso riesce
    ''' l'account viene salvato e il server resta aperto perché è tra gli account; se non riesce si chiude con Chiudi.
    ''' </summary>
    Public Shared Sub ApriPerAccesso(indirizzo As String, durata As TimeSpan)
        Try
            Dim host As String = HostDi(indirizzo)
            If host = "" Then Return
            SyncLock _bloccoNc
                _temporanei(host) = DateTime.UtcNow.Add(durata)
            End SyncLock
        Catch ex As Exception
            RegistroErroriRete("WGScuolaRete.ApriPerAccesso", ex)
        End Try
    End Sub

    Public Shared Sub ChiudiAccesso(indirizzo As String)
        Try
            Dim host As String = HostDi(indirizzo)
            If host = "" Then Return
            SyncLock _bloccoNc
                _temporanei.Remove(host)
                _hostNextcloudLetti = DateTime.MinValue
            End SyncLock
        Catch ex As Exception
            RegistroErroriRete("WGScuolaRete.ChiudiAccesso", ex)
        End Try
    End Sub

    ''' <summary>L'argomento di avvio del browser integrato: il proxy locale che controlla ogni connessione, o vuoto se non serve.</summary>
    Public Shared Function ArgomentoBrowser() As String
        Try
            If Not WGScuolaNucleo.Attiva OrElse WGScuolaNucleo.InternetConsentito Then Return ""
            If WGScuolaNucleo.Livello = LivelloScuola.Scuola Then
                Dim porta As Integer = ProxyLocale.Avvia()
                If porta > 0 Then Return "--proxy-server=127.0.0.1:" & porta.ToString(Globalization.CultureInfo.InvariantCulture)
            End If
            Return "--proxy-server=127.0.0.1:9"
        Catch ex As Exception
            RegistroErroriRete("WGScuolaRete.ArgomentoBrowser", ex)
            Return "--proxy-server=127.0.0.1:9"
        End Try
    End Function

#Region "Aiuti"

    Private Shared Function HostDi(indirizzo As String) As String
        Try
            Dim t As String = If(indirizzo, "").Trim()
            If t = "" Then Return ""
            If Not t.Contains("://") Then t = "https://" & t
            Dim u As Uri = Nothing
            If Not Uri.TryCreate(t, UriKind.Absolute, u) Then Return ""
            Return u.Host
        Catch ex As Exception
            RegistroErroriRete("WGScuolaRete.HostDi", ex)
            Return ""
        End Try
    End Function

    Private Shared Function StessoDominio(host As String, dominio As String) As Boolean
        Return String.Equals(host, dominio, StringComparison.OrdinalIgnoreCase) OrElse host.EndsWith("." & dominio, StringComparison.OrdinalIgnoreCase)
    End Function

    Private Shared Function UgualeA(host As String, elenco As String(), conSottodomini As Boolean) As Boolean
        For Each s As String In elenco
            If conSottodomini Then
                If StessoDominio(host, s) Then Return True
            ElseIf String.Equals(host, s, StringComparison.OrdinalIgnoreCase) Then
                Return True
            End If
        Next
        Return False
    End Function

    Private Shared Function HostNextcloud(host As String) As Boolean
        Try
            SyncLock _bloccoNc
                Dim scadenza As DateTime
                If _temporanei.TryGetValue(host, scadenza) Then
                    If scadenza > DateTime.UtcNow Then Return True
                    _temporanei.Remove(host)
                End If
                If (DateTime.UtcNow - _hostNextcloudLetti).TotalSeconds > 30 Then
                    Dim nuovi As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)
                    For Each a As WGAccountNextcloud.AccountNc In WGAccountNextcloud.Tutti()
                        Dim h As String = HostDi(a.Indirizzo)
                        If h <> "" Then nuovi.Add(h)
                    Next
                    _hostNextcloud = nuovi
                    _hostNextcloudLetti = DateTime.UtcNow
                End If
                Return _hostNextcloud.Contains(host)
            End SyncLock
        Catch ex As Exception
            RegistroErroriRete("WGScuolaRete.HostNextcloud", ex)
            Return False
        End Try
    End Function

    Private Shared Sub RegistroErroriRete(dove As String, ex As Exception)
        Try
            Dim registro As New Logger()
            registro.ScriviLog(dove & ": " & ex.Message)
        Catch
            ' il registro non deve mai far fallire quello che sta registrando
        End Try
    End Sub

#End Region

#Region "Proxy locale per il browser"

    ''' <summary>
    ''' Un proxy su questo computer, solo per il browser integrato in modalità scuola: per ogni connessione chiede a Consentito se la destinazione
    ''' si può raggiungere; se sì la collega, se no risponde 403. Gestisce CONNECT (https) e le richieste http semplici.
    ''' </summary>
    Private NotInheritable Class ProxyLocale

        Private Shared ReadOnly _blocco As New Object()
        Private Shared _ascolto As TcpListener
        Private Shared _porta As Integer
        Private Const MassimoIntestazione As Integer = 65536

        Private Sub New()
        End Sub

        Friend Shared Function Avvia() As Integer
            Try
                SyncLock _blocco
                    If _porta > 0 Then Return _porta
                    _ascolto = New TcpListener(IPAddress.Loopback, 0)
                    _ascolto.Start()
                    _porta = CType(_ascolto.LocalEndpoint, IPEndPoint).Port
                End SyncLock
                Dim ignora As Task = Task.Run(AddressOf AscoltaAsync)
                Return _porta
            Catch ex As Exception
                RegistroErroriRete("ProxyLocale.Avvia", ex)
                Return 0
            End Try
        End Function

        Private Shared Async Function AscoltaAsync() As Task
            While True
                Try
                    Dim cliente As TcpClient = Await _ascolto.AcceptTcpClientAsync().ConfigureAwait(False)
                    Dim ignora As Task = Task.Run(Function() ServiAsync(cliente))
                Catch ex As ObjectDisposedException
                    Return
                Catch ex As Exception
                    RegistroErroriRete("ProxyLocale.AscoltaAsync", ex)
                    Thread.Sleep(200)
                End Try
            End While
        End Function

        Private Shared Async Function ServiAsync(cliente As TcpClient) As Task
            Dim remoto As TcpClient = Nothing
            Try
                Using cliente
                    Dim flussoCliente As NetworkStream = cliente.GetStream()
                    ' L'intestazione fino alla riga vuota; quello che arriva dopo (il corpo) si passa così com'è.
                    Dim dati As New List(Of Byte)()
                    Dim buf(4095) As Byte
                    Dim fine As Integer = -1
                    While fine < 0
                        Dim n As Integer = Await flussoCliente.ReadAsync(buf, 0, buf.Length).ConfigureAwait(False)
                        If n <= 0 Then Return
                        For i As Integer = 0 To n - 1
                            dati.Add(buf(i))
                        Next
                        fine = FineIntestazione(dati)
                        If fine < 0 AndAlso dati.Count > MassimoIntestazione Then Return
                    End While
                    Dim intestazione As String = Encoding.ASCII.GetString(dati.ToArray(), 0, fine)
                    Dim resto As Byte() = dati.GetRange(fine, dati.Count - fine).ToArray()
                    Dim primaRiga As String = intestazione.Split(New String() {vbCrLf}, StringSplitOptions.None)(0)
                    Dim pezzi As String() = primaRiga.Split(" "c)
                    If pezzi.Length < 3 Then Return
                    Dim metodo As String = pezzi(0)
                    Dim destinazione As String = pezzi(1)

                    If String.Equals(metodo, "CONNECT", StringComparison.OrdinalIgnoreCase) Then
                        Dim u As Uri = Nothing
                        If Not Uri.TryCreate("https://" & destinazione, UriKind.Absolute, u) OrElse Not Consentito(u, True) Then
                            Await RispondiAsync(flussoCliente, "HTTP/1.1 403 Forbidden").ConfigureAwait(False)
                            Return
                        End If
                        remoto = New TcpClient()
                        Await remoto.ConnectAsync(u.Host, u.Port).ConfigureAwait(False)
                        Dim ok As Byte() = Encoding.ASCII.GetBytes("HTTP/1.1 200 Connection Established" & vbCrLf & vbCrLf)
                        Await flussoCliente.WriteAsync(ok, 0, ok.Length).ConfigureAwait(False)
                        Dim flussoRemoto As NetworkStream = remoto.GetStream()
                        If resto.Length > 0 Then Await flussoRemoto.WriteAsync(resto, 0, resto.Length).ConfigureAwait(False)
                        Await CollegaAsync(flussoCliente, flussoRemoto).ConfigureAwait(False)
                        Return
                    End If

                    ' Richiesta http semplice: "GET http://host/percorso HTTP/1.1".
                    Dim indirizzo As Uri = Nothing
                    If Not Uri.TryCreate(destinazione, UriKind.Absolute, indirizzo) OrElse Not Consentito(indirizzo, True) Then
                        Await RispondiAsync(flussoCliente, "HTTP/1.1 403 Forbidden").ConfigureAwait(False)
                        Return
                    End If
                    remoto = New TcpClient()
                    Await remoto.ConnectAsync(indirizzo.Host, indirizzo.Port).ConfigureAwait(False)
                    Dim nuovaPrima As String = metodo & " " & indirizzo.PathAndQuery & " " & pezzi(pezzi.Length - 1)
                    Dim nuovaIntestazione As Byte() = Encoding.ASCII.GetBytes(nuovaPrima & intestazione.Substring(primaRiga.Length))
                    Dim flussoR As NetworkStream = remoto.GetStream()
                    Await flussoR.WriteAsync(nuovaIntestazione, 0, nuovaIntestazione.Length).ConfigureAwait(False)
                    If resto.Length > 0 Then Await flussoR.WriteAsync(resto, 0, resto.Length).ConfigureAwait(False)
                    Await CollegaAsync(flussoCliente, flussoR).ConfigureAwait(False)
                End Using
            Catch ex As IOException
                ' connessione chiusa da una delle due parti: normale
            Catch ex As SocketException
                ' destinazione non raggiungibile o connessione interrotta: normale
            Catch ex As ObjectDisposedException
                ' chiusura durante la copia: normale
            Catch ex As Exception
                RegistroErroriRete("ProxyLocale.ServiAsync", ex)
            Finally
                Try
                    If remoto IsNot Nothing Then remoto.Close()
                Catch
                End Try
            End Try
        End Function

        ' La posizione subito dopo la riga vuota che chiude l'intestazione, -1 se non è ancora arrivata.
        Private Shared Function FineIntestazione(dati As List(Of Byte)) As Integer
            For i As Integer = 3 To dati.Count - 1
                If dati(i - 3) = 13 AndAlso dati(i - 2) = 10 AndAlso dati(i - 1) = 13 AndAlso dati(i) = 10 Then Return i + 1
            Next
            Return -1
        End Function

        Private Shared Async Function RispondiAsync(flusso As NetworkStream, stato As String) As Task
            Dim b As Byte() = Encoding.ASCII.GetBytes(stato & vbCrLf & "Content-Length: 0" & vbCrLf & "Connection: close" & vbCrLf & vbCrLf)
            Await flusso.WriteAsync(b, 0, b.Length).ConfigureAwait(False)
        End Function

        ' Copia nei due sensi finché una delle due parti chiude.
        Private Shared Async Function CollegaAsync(a As NetworkStream, b As NetworkStream) As Task
            Dim versoB As Task = a.CopyToAsync(b)
            Dim versoA As Task = b.CopyToAsync(a)
            Await Task.WhenAny(versoB, versoA).ConfigureAwait(False)
        End Function

    End Class

#End Region

End Class
