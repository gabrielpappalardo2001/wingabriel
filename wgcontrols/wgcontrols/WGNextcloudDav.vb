Imports System.Collections.Generic
Imports System.Linq
Imports System.Net
Imports System.Net.Http
Imports System.Net.Http.Headers
Imports System.Text
Imports System.Threading
Imports System.Threading.Tasks
Imports System.Xml.Linq
Imports Newtonsoft.Json.Linq

' Accesso a Nextcloud con WebDAV e con l'interfaccia OCS delle condivisioni: lettura e scrittura condizionata dei file, elenco delle cartelle e inviti.
Public NotInheritable Class WGNextcloudDav

    Public NotInheritable Class RisultatoDav
        Public Property Stato As Integer = 0
        Public Property Dati As Byte() = New Byte() {}
        Public Property Etag As String = ""
        Public Property OraServer As DateTime = DateTime.MinValue
        Public Property Messaggio As String = ""

        Public ReadOnly Property Riuscito As Boolean
            Get
                Return Stato >= 200 AndAlso Stato < 300
            End Get
        End Property

        Public ReadOnly Property NonModificato As Boolean
            Get
                Return Stato = 304
            End Get
        End Property

        Public ReadOnly Property Conflitto As Boolean
            Get
                Return Stato = 412
            End Get
        End Property

        Public Function Testo() As String
            If Dati Is Nothing OrElse Dati.Length = 0 Then Return ""
            Return Encoding.UTF8.GetString(Dati)
        End Function
    End Class

    Public NotInheritable Class VoceDav
        Public Property Nome As String = ""
        Public Property EraCartella As Boolean = False
        Public Property Modificato As DateTime = DateTime.MinValue
    End Class

    ''' <summary>Accesso da browser in corso: l'indirizzo da aprire e i dati per sapere quando l'utente ha confermato.</summary>
    Public NotInheritable Class AccessoBrowser
        Public Property UrlAccesso As String = ""
        Public Property EndpointAttesa As String = ""
        Public Property TokenAttesa As String = ""
    End Class

    ''' <summary>Credenziali consegnate da Nextcloud al termine dell'accesso da browser.</summary>
    Public NotInheritable Class CredenzialiBrowser
        Public Property Indirizzo As String = ""
        Public Property Utente As String = ""
        Public Property Password As String = ""
    End Class

    Private Shared ReadOnly _client As HttpClient = CreaClient()
    Private Shared ReadOnly _clientSenzaRedirect As HttpClient = CreaClientSenzaRedirect()

    ' .NET Framework non segue i reindirizzamenti 308 e trasforma in GET quelli 301 e 302: per l'accesso da browser si seguono a mano.
    Private Shared Function CreaClientSenzaRedirect() As HttpClient
        Try
            ServicePointManager.SecurityProtocol = ServicePointManager.SecurityProtocol Or SecurityProtocolType.Tls12
            Dim gestore As New HttpClientHandler()
            gestore.UseCookies = False
            gestore.AllowAutoRedirect = False
            Dim c As New HttpClient(gestore)
            c.Timeout = TimeSpan.FromSeconds(25)
            Return c
        Catch ex As Exception
            Dim log As New Logger()
            log.ScriviLog("WGNextcloudDav.CreaClientSenzaRedirect: " & ex.Message)
            Return New HttpClient()
        End Try
    End Function

    ''' <summary>Indirizzo completo: aggiunge https:// se manca e la barra finale (basta scrivere "casadema.net").</summary>
    Friend Shared Function NormalizzaIndirizzo(indirizzo As String) As String
        Dim b As String = If(indirizzo, "").Trim()
        If b = "" Then Return ""
        If b.IndexOf("://", StringComparison.Ordinal) < 0 Then b = "https://" & b
        If Not b.EndsWith("/") Then b &= "/"
        Return b
    End Function
    Private Shared ReadOnly _log As New Logger()

    Private ReadOnly _base As String
    Private ReadOnly _utente As String
    Private ReadOnly _password As String

    Private Shared Function CreaClient() As HttpClient
        Try
            ServicePointManager.SecurityProtocol = ServicePointManager.SecurityProtocol Or SecurityProtocolType.Tls12
            Dim gestore As New HttpClientHandler()
            gestore.UseCookies = False
            gestore.AutomaticDecompression = DecompressionMethods.None
            Dim c As New HttpClient(gestore)
            c.Timeout = TimeSpan.FromSeconds(25)
            Return c
        Catch ex As Exception
            Dim log As New Logger()
            log.ScriviLog("WGNextcloudDav.CreaClient: " & ex.Message)
            Return New HttpClient()
        End Try
    End Function

    Public Sub New(indirizzo As String, utente As String, password As String)
        Try
            _base = NormalizzaIndirizzo(indirizzo)
            _utente = If(utente, "").Trim()
            _password = If(password, "")
        Catch ex As Exception
            _log.ScriviLog("WGNextcloudDav.New: " & ex.Message)
        End Try
    End Sub

    Public ReadOnly Property Indirizzo As String
        Get
            Return _base
        End Get
    End Property

    Public ReadOnly Property Utente As String
        Get
            Return _utente
        End Get
    End Property

    ''' <summary>
    ''' Avvia l'accesso da browser (Login Flow v2 di Nextcloud): l'utente entra nella pagina di Nextcloud con la sua password e la verifica in due passaggi,
    ''' e Nextcloud consegna al programma una chiave propria, senza che l'utente debba crearla o copiarla. Nullo se il server non risponde.
    ''' </summary>
    Public Shared Async Function AvviaAccessoBrowserAsync(indirizzo As String, token As CancellationToken) As Task(Of AccessoBrowser)
        Try
            Dim b As String = NormalizzaIndirizzo(indirizzo)
            If b = "" Then Return Nothing
            Dim url As String = b & "index.php/login/v2"
            For salto As Integer = 0 To 5
                Using r As New HttpRequestMessage(HttpMethod.Post, url)
                    r.Headers.TryAddWithoutValidation("User-Agent", "WinGabriel")
                    r.Content = New StringContent("", Encoding.UTF8, "application/x-www-form-urlencoded")
                    Using risposta As HttpResponseMessage = Await _clientSenzaRedirect.SendAsync(r, token).ConfigureAwait(False)
                        Dim codice As Integer = CInt(risposta.StatusCode)
                        If codice = 301 OrElse codice = 302 OrElse codice = 303 OrElse codice = 307 OrElse codice = 308 Then
                            Dim destinazione As Uri = risposta.Headers.Location
                            If destinazione Is Nothing Then Return Nothing
                            url = If(destinazione.IsAbsoluteUri, destinazione.ToString(), New Uri(New Uri(url), destinazione).ToString())
                            Continue For
                        End If
                        If Not risposta.IsSuccessStatusCode Then Return Nothing
                        Dim json As JObject = JObject.Parse(Await risposta.Content.ReadAsStringAsync().ConfigureAwait(False))
                        Dim esito As New AccessoBrowser()
                        esito.UrlAccesso = CStr(json("login"))
                        esito.EndpointAttesa = CStr(json.SelectToken("poll.endpoint"))
                        esito.TokenAttesa = CStr(json.SelectToken("poll.token"))
                        If esito.UrlAccesso = "" OrElse esito.EndpointAttesa = "" OrElse esito.TokenAttesa = "" Then Return Nothing
                        Return esito
                    End Using
                End Using
            Next
            Return Nothing
        Catch ex As OperationCanceledException
            Return Nothing
        Catch ex As Exception
            _log.ScriviLog("WGNextcloudDav.AvviaAccessoBrowserAsync: " & ex.Message)
            Return Nothing
        End Try
    End Function

    ''' <summary>Aspetta che l'utente confermi l'accesso nel browser. Nullo se scade, si annulla o fallisce.</summary>
    Public Shared Async Function AttendiAccessoBrowserAsync(accesso As AccessoBrowser, token As CancellationToken) As Task(Of CredenzialiBrowser)
        Try
            While Not token.IsCancellationRequested
                Await Task.Delay(2000, token).ConfigureAwait(False)
                Using r As New HttpRequestMessage(HttpMethod.Post, accesso.EndpointAttesa)
                    r.Headers.TryAddWithoutValidation("User-Agent", "WinGabriel")
                    Dim campi As New List(Of KeyValuePair(Of String, String))()
                    campi.Add(New KeyValuePair(Of String, String)("token", accesso.TokenAttesa))
                    r.Content = New FormUrlEncodedContent(campi)
                    Using risposta As HttpResponseMessage = Await _client.SendAsync(r, token).ConfigureAwait(False)
                        If risposta.StatusCode = HttpStatusCode.NotFound Then Continue While
                        If Not risposta.IsSuccessStatusCode Then Return Nothing
                        Dim json As JObject = JObject.Parse(Await risposta.Content.ReadAsStringAsync().ConfigureAwait(False))
                        Dim cred As New CredenzialiBrowser()
                        cred.Indirizzo = CStr(json("server"))
                        cred.Utente = CStr(json("loginName"))
                        cred.Password = CStr(json("appPassword"))
                        If cred.Indirizzo = "" OrElse cred.Utente = "" OrElse cred.Password = "" Then Return Nothing
                        Return cred
                    End Using
                End Using
            End While
            Return Nothing
        Catch ex As OperationCanceledException
            Return Nothing
        Catch ex As Exception
            _log.ScriviLog("WGNextcloudDav.AttendiAccessoBrowserAsync: " & ex.Message)
            Return Nothing
        End Try
    End Function

    Private Function CodificaPercorso(percorso As String) As String
        Dim parti As New List(Of String)()
        For Each s As String In If(percorso, "").Split("/"c)
            If s.Length > 0 Then parti.Add(Uri.EscapeDataString(s))
        Next
        Return String.Join("/", parti)
    End Function

    Private Function UrlFile(percorso As String) As String
        Return _base & "remote.php/dav/files/" & Uri.EscapeDataString(_utente) & "/" & CodificaPercorso(percorso)
    End Function

    Private Function Richiesta(metodo As HttpMethod, url As String) As HttpRequestMessage
        Dim r As New HttpRequestMessage(metodo, url)
        r.Headers.Authorization = New AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes(_utente & ":" & _password)))
        r.Headers.TryAddWithoutValidation("OCS-APIRequest", "true")
        Return r
    End Function

    Private Shared Function NormalizzaEtag(e As String) As String
        If String.IsNullOrEmpty(e) Then Return ""
        If e.StartsWith("W/") Then e = e.Substring(2)
        Return e.Replace("-gzip""", """")
    End Function

    Private Shared Function LeggiEtag(r As HttpResponseMessage) As String
        Try
            Dim e As String = ""
            If r.Headers.ETag IsNot Nothing Then e = r.Headers.ETag.Tag
            If e = "" Then
                Dim valori As IEnumerable(Of String) = Nothing
                If r.Headers.TryGetValues("OC-ETag", valori) Then e = valori.FirstOrDefault()
            End If
            Return NormalizzaEtag(e)
        Catch ex As Exception
            Return ""
        End Try
    End Function

    Private Async Function InviaAsync(r As HttpRequestMessage, token As CancellationToken) As Task(Of RisultatoDav)
        Dim esito As New RisultatoDav()
        Try
            Using risposta As HttpResponseMessage = Await _client.SendAsync(r, HttpCompletionOption.ResponseContentRead, token).ConfigureAwait(False)
                esito.Stato = CInt(risposta.StatusCode)
                esito.Etag = LeggiEtag(risposta)
                If risposta.Headers.Date.HasValue Then esito.OraServer = risposta.Headers.Date.Value.UtcDateTime
                If risposta.Content IsNot Nothing Then esito.Dati = Await risposta.Content.ReadAsByteArrayAsync().ConfigureAwait(False)
            End Using
        Catch ex As OperationCanceledException
            esito.Stato = 0
            esito.Messaggio = "annullato"
        Catch ex As Exception
            esito.Stato = 0
            esito.Messaggio = ex.Message
            _log.ScriviLog("WGNextcloudDav.InviaAsync: " & ex.GetType().Name & ": " & ex.Message)
        End Try
        Return esito
    End Function

    ''' <summary>Legge un file. Con etagNota diverso da vuoto il server risponde 304 se il file non è cambiato.</summary>
    Public Async Function LeggiAsync(percorso As String, token As CancellationToken, Optional etagNota As String = "") As Task(Of RisultatoDav)
        Try
            Using r As HttpRequestMessage = Richiesta(HttpMethod.Get, UrlFile(percorso))
                If Not String.IsNullOrEmpty(etagNota) Then r.Headers.TryAddWithoutValidation("If-None-Match", etagNota)
                Return Await InviaAsync(r, token).ConfigureAwait(False)
            End Using
        Catch ex As Exception
            _log.ScriviLog("WGNextcloudDav.LeggiAsync: " & ex.Message)
            Return New RisultatoDav() With {.Messaggio = ex.Message}
        End Try
    End Function

    ''' <summary>Scrive un file. Con ifMatch la scrittura riesce solo se il file non è cambiato (412 altrimenti); con soloSeNuovo solo se il file non esiste.</summary>
    Public Async Function ScriviAsync(percorso As String, dati As Byte(), token As CancellationToken, Optional ifMatch As String = "", Optional soloSeNuovo As Boolean = False, Optional modificatoUnix As Long = 0) As Task(Of RisultatoDav)
        Try
            Using r As HttpRequestMessage = Richiesta(HttpMethod.Put, UrlFile(percorso))
                If modificatoUnix > 0 Then r.Headers.TryAddWithoutValidation("X-OC-Mtime", modificatoUnix.ToString())
                r.Content = New ByteArrayContent(If(dati, New Byte() {}))
                r.Content.Headers.ContentType = New MediaTypeHeaderValue("application/octet-stream")
                If Not String.IsNullOrEmpty(ifMatch) Then r.Headers.TryAddWithoutValidation("If-Match", ifMatch)
                If soloSeNuovo Then r.Headers.TryAddWithoutValidation("If-None-Match", "*")
                Return Await InviaAsync(r, token).ConfigureAwait(False)
            End Using
        Catch ex As Exception
            _log.ScriviLog("WGNextcloudDav.ScriviAsync: " & ex.Message)
            Return New RisultatoDav() With {.Messaggio = ex.Message}
        End Try
    End Function

    Public Async Function CreaCartellaAsync(percorso As String, token As CancellationToken) As Task(Of RisultatoDav)
        Try
            Using r As HttpRequestMessage = Richiesta(New HttpMethod("MKCOL"), UrlFile(percorso))
                Dim esito As RisultatoDav = Await InviaAsync(r, token).ConfigureAwait(False)
                ' 405: la cartella esiste già, va bene lo stesso.
                If esito.Stato = 405 Then esito.Stato = 200
                Return esito
            End Using
        Catch ex As Exception
            _log.ScriviLog("WGNextcloudDav.CreaCartellaAsync: " & ex.Message)
            Return New RisultatoDav() With {.Messaggio = ex.Message}
        End Try
    End Function

    Public Async Function EliminaAsync(percorso As String, token As CancellationToken) As Task(Of RisultatoDav)
        Try
            Using r As HttpRequestMessage = Richiesta(HttpMethod.Delete, UrlFile(percorso))
                Return Await InviaAsync(r, token).ConfigureAwait(False)
            End Using
        Catch ex As Exception
            _log.ScriviLog("WGNextcloudDav.EliminaAsync: " & ex.Message)
            Return New RisultatoDav() With {.Messaggio = ex.Message}
        End Try
    End Function

    ''' <summary>Controlla l'indirizzo, il nome utente e la password: 207 se l'accesso è valido, 401 se i dati non sono giusti.</summary>
    Public Async Function VerificaAccessoAsync(token As CancellationToken) As Task(Of RisultatoDav)
        Try
            Using r As HttpRequestMessage = Richiesta(New HttpMethod("PROPFIND"), UrlFile(""))
                r.Headers.TryAddWithoutValidation("Depth", "0")
                r.Content = New StringContent("<?xml version=""1.0""?><d:propfind xmlns:d=""DAV:""><d:prop><d:resourcetype/></d:prop></d:propfind>", Encoding.UTF8, "application/xml")
                Return Await InviaAsync(r, token).ConfigureAwait(False)
            End Using
        Catch ex As Exception
            _log.ScriviLog("WGNextcloudDav.VerificaAccessoAsync: " & ex.Message)
            Return New RisultatoDav() With {.Messaggio = ex.Message}
        End Try
    End Function

    ''' <summary>Elenca il contenuto di una cartella (un solo livello). Il risultato è nullo se la richiesta non riesce.</summary>
    Public Async Function ElencaAsync(percorso As String, token As CancellationToken) As Task(Of List(Of VoceDav))
        Try
            Using r As HttpRequestMessage = Richiesta(New HttpMethod("PROPFIND"), UrlFile(percorso))
                r.Headers.TryAddWithoutValidation("Depth", "1")
                r.Content = New StringContent("<?xml version=""1.0""?><d:propfind xmlns:d=""DAV:""><d:prop><d:resourcetype/><d:getlastmodified/></d:prop></d:propfind>", Encoding.UTF8, "application/xml")
                Dim esito As RisultatoDav = Await InviaAsync(r, token).ConfigureAwait(False)
                If esito.Stato <> 207 Then Return Nothing

                Dim d As XNamespace = XNamespace.Get("DAV:")
                Dim documento As XDocument = XDocument.Parse(esito.Testo())
                Dim voci As New List(Of VoceDav)()
                Dim primo As Boolean = True
                For Each risposta As XElement In documento.Descendants(d + "response")
                    If primo Then
                        primo = False
                        Continue For
                    End If
                    Dim href As XElement = risposta.Element(d + "href")
                    If href Is Nothing Then Continue For
                    Dim parti() As String = href.Value.TrimEnd("/"c).Split("/"c)
                    Dim voce As New VoceDav()
                    voce.Nome = Uri.UnescapeDataString(parti(parti.Length - 1))
                    voce.EraCartella = risposta.Descendants(d + "collection").Any()
                    Dim ultima As XElement = risposta.Descendants(d + "getlastmodified").FirstOrDefault()
                    Dim quando As DateTime
                    If ultima IsNot Nothing AndAlso DateTime.TryParse(ultima.Value, Globalization.CultureInfo.InvariantCulture, Globalization.DateTimeStyles.AdjustToUniversal, quando) Then voce.Modificato = quando
                    voci.Add(voce)
                Next
                Return voci
            End Using
        Catch ex As Exception
            _log.ScriviLog("WGNextcloudDav.ElencaAsync: " & ex.Message)
            Return Nothing
        End Try
    End Function

    ''' <summary>Numero con cui Nextcloud identifica il file (serve all'editor online). Zero se non lo trova.</summary>
    Public Async Function IdFileAsync(percorso As String, token As CancellationToken) As Task(Of Long)
        ' Nextcloud può rispondere male per un istante (occupato, file bloccato mentre l'editor salva, troppe richieste): si riprova prima di dire
        ' che il file non c'è. UltimoStatoIdFile dice com'è andata l'ultima richiesta (404 = il file non c'è davvero).
        For tentativo As Integer = 1 To 4
            Try
                Using r As HttpRequestMessage = Richiesta(New HttpMethod("PROPFIND"), UrlFile(percorso))
                    r.Headers.TryAddWithoutValidation("Depth", "0")
                    r.Content = New StringContent("<?xml version=""1.0""?><d:propfind xmlns:d=""DAV:"" xmlns:oc=""http://owncloud.org/ns""><d:prop><oc:fileid/></d:prop></d:propfind>", Encoding.UTF8, "application/xml")
                    Dim esito As RisultatoDav = Await InviaAsync(r, token).ConfigureAwait(False)
                    UltimoStatoIdFile = esito.Stato
                    If esito.Stato = 404 Then Return 0
                    If esito.Stato = 207 Then
                        Dim oc As XNamespace = XNamespace.Get("http://owncloud.org/ns")
                        For Each id As XElement In XDocument.Parse(esito.Testo()).Descendants(oc + "fileid")
                            Dim valore As Long = 0
                            If Long.TryParse(id.Value, valore) AndAlso valore > 0 Then Return valore
                        Next
                    End If
                End Using
            Catch ex As OperationCanceledException
                Throw
            Catch ex As Exception
                _log.ScriviLog("WGNextcloudDav.IdFileAsync: " & ex.Message)
            End Try
            If tentativo < 4 Then Await Task.Delay(400 * tentativo, token).ConfigureAwait(False)
        Next
        Return 0
    End Function

    ''' <summary>Stato HTTP dell'ultima richiesta dell'identificativo di un file (0 se non c'è stata risposta).</summary>
    Public Property UltimoStatoIdFile As Integer = 0

    ''' <summary>Configurazione con cui l'editor online apre il file (indirizzo del server, chiave del documento, chiave di accesso firmata). Nulla se non disponibile.</summary>
    Public Async Function ConfigurazioneEditorAsync(idFile As Long, token As CancellationToken) As Task(Of JObject)
        Try
            Using r As HttpRequestMessage = Richiesta(HttpMethod.Get, _base & "ocs/v2.php/apps/eurooffice/api/v1/config/" & idFile.ToString(Globalization.CultureInfo.InvariantCulture) & "?format=json")
                r.Headers.TryAddWithoutValidation("Accept", "application/json")
                Dim esito As RisultatoDav = Await InviaAsync(r, token).ConfigureAwait(False)
                If esito.Stato <> 200 Then Return Nothing
                Dim j As JObject = JObject.Parse(esito.Testo())
                Dim dati As JToken = j("ocs")
                If dati IsNot Nothing Then dati = dati("data") Else dati = j
                Return TryCast(dati, JObject)
            End Using
        Catch ex As Exception
            _log.ScriviLog("WGNextcloudDav.ConfigurazioneEditorAsync: " & ex.Message)
            Return Nothing
        End Try
    End Function

    ''' <summary>Condivide una cartella con un altro utente di Nextcloud, con permesso di lettura e scrittura. Stato 200 se riesce; il messaggio spiega gli errori.</summary>
    Public Async Function CondividiConUtenteAsync(percorso As String, utenteDestinazione As String, token As CancellationToken, Optional permessi As Integer = 15) As Task(Of RisultatoDav)
        Try
            Using r As HttpRequestMessage = Richiesta(HttpMethod.Post, _base & "ocs/v2.php/apps/files_sharing/api/v1/shares?format=json")
                r.Headers.Accept.Add(New MediaTypeWithQualityHeaderValue("application/json"))
                Dim campi As New List(Of KeyValuePair(Of String, String))()
                campi.Add(New KeyValuePair(Of String, String)("path", "/" & percorso.Trim("/"c)))
                campi.Add(New KeyValuePair(Of String, String)("shareType", "0"))
                campi.Add(New KeyValuePair(Of String, String)("shareWith", utenteDestinazione))
                campi.Add(New KeyValuePair(Of String, String)("permissions", permessi.ToString()))
                r.Content = New FormUrlEncodedContent(campi)
                Dim esito As RisultatoDav = Await InviaAsync(r, token).ConfigureAwait(False)
                Try
                    Dim json As JObject = JObject.Parse(esito.Testo())
                    Dim meta As JToken = json.SelectToken("ocs.meta")
                    If meta IsNot Nothing Then esito.Messaggio = CStr(meta("message"))
                Catch
                End Try
                Return esito
            End Using
        Catch ex As Exception
            _log.ScriviLog("WGNextcloudDav.CondividiConUtenteAsync: " & ex.Message)
            Return New RisultatoDav() With {.Messaggio = ex.Message}
        End Try
    End Function

    ' ---------- Gestione dei file (elenco, trasferimenti, copia e sposta, condivisioni, cestino) ----------

    ''' <summary>Un file o una cartella di Nextcloud (anche del cestino).</summary>
    Public NotInheritable Class ElementoNc
        ''' <summary>Il nome com'è mostrato (nel cestino, quello di prima dell'eliminazione).</summary>
        Public Property Nome As String = ""
        ''' <summary>Percorso nei file dell'utente, senza barra iniziale (vuoto per la cartella principale). Nel cestino è l'indirizzo dell'elemento nel cestino.</summary>
        Public Property Percorso As String = ""
        Public Property EraCartella As Boolean = False
        Public Property Dimensione As Long = 0
        Public Property Modificato As DateTime = DateTime.MinValue
        Public Property IdFile As Long = 0
        Public Property Permessi As String = ""
        ''' <summary>Solo per il cestino: dov'era il file prima di essere eliminato.</summary>
        Public Property Origine As String = ""
        ''' <summary>Solo per il cestino: quando è stato eliminato.</summary>
        Public Property Eliminato As DateTime = DateTime.MinValue
        ''' <summary>Vero se l'elemento è condiviso con qualcuno o con un collegamento.</summary>
        Public Property Condiviso As Boolean = False
        Public Property Preferito As Boolean = False
        ''' <summary>Il segno di versione del file sul server: serve a capire se qualcuno l'ha cambiato.</summary>
        Public Property Etag As String = ""
    End Class

    ''' <summary>Una condivisione di un file o di una cartella.</summary>
    Public NotInheritable Class CondivisioneNc
        Public Property Id As String = ""
        ''' <summary>Percorso dell'elemento nei file dell'utente (senza barra iniziale).</summary>
        Public Property Percorso As String = ""
        Public Property Nome As String = ""
        Public Property EraCartella As Boolean = False
        ''' <summary>Con chi è condiviso (condivisioni fatte da me) o da chi arriva (condivisioni ricevute).</summary>
        Public Property Altro As String = ""
        Public Property Modificabile As Boolean = False
        Public Property Ricevuta As Boolean = False
        Public Property Tipo As Integer = 0
        Public Property Quando As DateTime = DateTime.MinValue
        ''' <summary>I permessi come numero: 1 lettura, 2 modifica, 4 creazione, 8 eliminazione, 16 condivisione.</summary>
        Public Property Permessi As Integer = 1
        ''' <summary>L'indirizzo del collegamento pubblico (solo per le condivisioni di tipo 3).</summary>
        Public Property Url As String = ""
    End Class

    Private Shared ReadOnly _clientTrasferimenti As HttpClient = CreaClientTrasferimenti()

    Private Shared Function CreaClientTrasferimenti() As HttpClient
        Try
            ServicePointManager.SecurityProtocol = ServicePointManager.SecurityProtocol Or SecurityProtocolType.Tls12
            Dim gestore As New HttpClientHandler()
            gestore.UseCookies = False
            gestore.AutomaticDecompression = DecompressionMethods.None
            Dim c As New HttpClient(gestore)
            c.Timeout = System.Threading.Timeout.InfiniteTimeSpan
            Return c
        Catch ex As Exception
            Dim log As New Logger()
            log.ScriviLog("WGNextcloudDav.CreaClientTrasferimenti: " & ex.Message)
            Return New HttpClient()
        End Try
    End Function

    Private Function PrefissoFile() As String
        Return "/remote.php/dav/files/" & Uri.EscapeDataString(_utente) & "/"
    End Function

    ' Dal indirizzo (href) di una risposta al percorso relativo ai file dell'utente.
    Private Function PercorsoDaHref(href As String) As String
        Dim h As String = href
        Try
            If h.StartsWith("http", StringComparison.OrdinalIgnoreCase) Then h = New Uri(h).AbsolutePath
        Catch
        End Try
        Dim chiave As String = "/remote.php/dav/files/"
        Dim i As Integer = h.IndexOf(chiave, StringComparison.OrdinalIgnoreCase)
        If i >= 0 Then
            h = h.Substring(i + chiave.Length)
            Dim barra As Integer = h.IndexOf("/"c)
            h = If(barra >= 0, h.Substring(barra + 1), "")
        End If
        Return Uri.UnescapeDataString(h).Trim("/"c)
    End Function

    Private Shared Function LeggiData(testo As String) As DateTime
        Dim quando As DateTime
        If Not String.IsNullOrEmpty(testo) AndAlso DateTime.TryParse(testo, Globalization.CultureInfo.InvariantCulture, Globalization.DateTimeStyles.AdjustToUniversal, quando) Then Return quando
        Return DateTime.MinValue
    End Function

    ''' <summary>Elenca il contenuto di una cartella con tutti i dettagli. Nullo se la richiesta non riesce.</summary>
    Public Async Function ElencoDettagliatoAsync(percorso As String, token As CancellationToken) As Task(Of List(Of ElementoNc))
        Try
            Using r As HttpRequestMessage = Richiesta(New HttpMethod("PROPFIND"), UrlFile(percorso))
                r.Headers.TryAddWithoutValidation("Depth", "1")
                r.Content = New StringContent("<?xml version=""1.0""?><d:propfind xmlns:d=""DAV:"" xmlns:oc=""http://owncloud.org/ns""><d:prop><d:resourcetype/><d:getlastmodified/><d:getcontentlength/><oc:fileid/><oc:permissions/><oc:share-types/><oc:favorite/><d:getetag/></d:prop></d:propfind>", Encoding.UTF8, "application/xml")
                Dim esito As RisultatoDav = Await InviaAsync(r, token).ConfigureAwait(False)
                If esito.Stato <> 207 Then Return Nothing
                Dim d As XNamespace = XNamespace.Get("DAV:")
                Dim oc As XNamespace = XNamespace.Get("http://owncloud.org/ns")
                Dim elenco As New List(Of ElementoNc)()
                Dim primo As Boolean = True
                For Each risposta As XElement In XDocument.Parse(esito.Testo()).Descendants(d + "response")
                    If primo Then
                        primo = False
                        Continue For
                    End If
                    Dim href As XElement = risposta.Element(d + "href")
                    If href Is Nothing Then Continue For
                    Dim e As New ElementoNc()
                    e.Percorso = PercorsoDaHref(href.Value)
                    Dim parti() As String = e.Percorso.Split("/"c)
                    e.Nome = parti(parti.Length - 1)
                    e.EraCartella = risposta.Descendants(d + "collection").Any()
                    Dim lunghezza As XElement = risposta.Descendants(d + "getcontentlength").FirstOrDefault()
                    Dim n As Long = 0
                    If lunghezza IsNot Nothing AndAlso Long.TryParse(lunghezza.Value, n) Then e.Dimensione = n
                    e.Modificato = LeggiData(If(risposta.Descendants(d + "getlastmodified").FirstOrDefault()?.Value, ""))
                    Dim id As XElement = risposta.Descendants(oc + "fileid").FirstOrDefault()
                    Dim idn As Long = 0
                    If id IsNot Nothing AndAlso Long.TryParse(id.Value, idn) Then e.IdFile = idn
                    Dim perm As XElement = risposta.Descendants(oc + "permissions").FirstOrDefault()
                    If perm IsNot Nothing Then e.Permessi = perm.Value
                    e.Condiviso = risposta.Descendants(oc + "share-type").Any()
                    Dim favorito As XElement = risposta.Descendants(oc + "favorite").FirstOrDefault()
                    e.Preferito = favorito IsNot Nothing AndAlso favorito.Value = "1"
                    Dim segno As XElement = risposta.Descendants(d + "getetag").FirstOrDefault()
                    If segno IsNot Nothing Then e.Etag = NormalizzaEtag(segno.Value)
                    elenco.Add(e)
                Next
                Return elenco
            End Using
        Catch ex As Exception
            _log.ScriviLog("WGNextcloudDav.ElencoDettagliatoAsync: " & ex.Message)
            Return Nothing
        End Try
    End Function

    ''' <summary>Scarica un file su disco, a pezzi (anche file grandi). progresso: byte scaricati e totale (0 se non noto).</summary>
    ''' <summary>Apre il contenuto di un file come flusso (per la riproduzione in streaming). La risposta va chiusa da chi la chiede. Con intervallo si legge solo una parte ("bytes=0-1023").</summary>
    Public Async Function ApriFlussoAsync(percorso As String, intervallo As String, soloIntestazioni As Boolean, token As CancellationToken) As Task(Of HttpResponseMessage)
        Dim r As HttpRequestMessage = Richiesta(If(soloIntestazioni, HttpMethod.Head, HttpMethod.Get), UrlFile(percorso))
        Try
            If Not String.IsNullOrEmpty(intervallo) Then r.Headers.TryAddWithoutValidation("Range", intervallo)
            Return Await _clientTrasferimenti.SendAsync(r, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(False)
        Finally
            r.Dispose()
        End Try
    End Function

    Public Async Function ScaricaSuFileAsync(percorso As String, destinazione As String, token As CancellationToken, Optional progresso As Action(Of Long, Long) = Nothing) As Task(Of RisultatoDav)
        Dim esito As New RisultatoDav()
        Try
            Using r As HttpRequestMessage = Richiesta(HttpMethod.Get, UrlFile(percorso))
                Using risposta As HttpResponseMessage = Await _clientTrasferimenti.SendAsync(r, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(False)
                    esito.Stato = CInt(risposta.StatusCode)
                    esito.Etag = LeggiEtag(risposta)
                    If Not risposta.IsSuccessStatusCode Then Return esito
                    Dim totale As Long = If(risposta.Content.Headers.ContentLength.HasValue, risposta.Content.Headers.ContentLength.Value, 0)
                    Dim cartella As String = System.IO.Path.GetDirectoryName(destinazione)
                    If Not String.IsNullOrEmpty(cartella) Then System.IO.Directory.CreateDirectory(cartella)
                    Using sorgente As System.IO.Stream = Await risposta.Content.ReadAsStreamAsync().ConfigureAwait(False)
                        Using file As New System.IO.FileStream(destinazione, System.IO.FileMode.Create, System.IO.FileAccess.Write, System.IO.FileShare.None, 81920, True)
                            Dim buffer(81919) As Byte
                            Dim letti As Long = 0
                            Dim n As Integer = Await sorgente.ReadAsync(buffer, 0, buffer.Length, token).ConfigureAwait(False)
                            While n > 0
                                Await file.WriteAsync(buffer, 0, n, token).ConfigureAwait(False)
                                letti += n
                                If progresso IsNot Nothing Then progresso(letti, totale)
                                n = Await sorgente.ReadAsync(buffer, 0, buffer.Length, token).ConfigureAwait(False)
                            End While
                        End Using
                    End Using
                End Using
            End Using
        Catch ex As OperationCanceledException
            esito.Stato = 0
            esito.Messaggio = "annullato"
        Catch ex As Exception
            esito.Stato = 0
            esito.Messaggio = ex.Message
            _log.ScriviLog("WGNextcloudDav.ScaricaSuFileAsync: " & ex.Message)
        End Try
        Return esito
    End Function

    ''' <summary>Carica un file da disco, a pezzi (anche file grandi). Con soloSeNuovo non sovrascrive un file che esiste già (412).</summary>
    Public Async Function CaricaDaFileAsync(origine As String, percorso As String, token As CancellationToken, Optional soloSeNuovo As Boolean = False, Optional modificatoUnix As Long = 0, Optional ifMatch As String = "") As Task(Of RisultatoDav)
        Dim esito As New RisultatoDav()
        Try
            If Not soloSeNuovo AndAlso New System.IO.FileInfo(origine).Length > SogliaPezzi Then Return Await CaricaAPezziAsync(origine, percorso, token, modificatoUnix, ifMatch).ConfigureAwait(False)
            Using flusso As New System.IO.FileStream(origine, System.IO.FileMode.Open, System.IO.FileAccess.Read, System.IO.FileShare.Read, 81920, True)
                Using r As HttpRequestMessage = Richiesta(HttpMethod.Put, UrlFile(percorso))
                    If modificatoUnix > 0 Then r.Headers.TryAddWithoutValidation("X-OC-Mtime", modificatoUnix.ToString())
                    r.Content = New StreamContent(flusso, 81920)
                    r.Content.Headers.ContentType = New MediaTypeHeaderValue("application/octet-stream")
                    If soloSeNuovo Then r.Headers.TryAddWithoutValidation("If-None-Match", "*")
                    If Not String.IsNullOrEmpty(ifMatch) Then r.Headers.TryAddWithoutValidation("If-Match", ifMatch)
                    Using risposta As HttpResponseMessage = Await _clientTrasferimenti.SendAsync(r, HttpCompletionOption.ResponseContentRead, token).ConfigureAwait(False)
                        esito.Stato = CInt(risposta.StatusCode)
                        esito.Etag = LeggiEtag(risposta)
                    End Using
                End Using
            End Using
        Catch ex As OperationCanceledException
            esito.Stato = 0
            esito.Messaggio = "annullato"
        Catch ex As Exception
            esito.Stato = 0
            esito.Messaggio = ex.Message
            _log.ScriviLog("WGNextcloudDav.CaricaDaFileAsync: " & ex.Message)
        End Try
        Return esito
    End Function

    Private Async Function CopiaOSpostaAsync(metodo As String, da As String, a As String, token As CancellationToken) As Task(Of RisultatoDav)
        Try
            Using r As HttpRequestMessage = Richiesta(New HttpMethod(metodo), UrlFile(da))
                r.Headers.TryAddWithoutValidation("Destination", UrlFile(a))
                r.Headers.TryAddWithoutValidation("Overwrite", "F")
                Return Await InviaAsync(r, token).ConfigureAwait(False)
            End Using
        Catch ex As Exception
            _log.ScriviLog("WGNextcloudDav." & metodo & ": " & ex.Message)
            Return New RisultatoDav() With {.Messaggio = ex.Message}
        End Try
    End Function

    ''' <summary>Copia un file o una cartella (sul server, senza scaricarla). Non sovrascrive: 412 se la destinazione esiste.</summary>
    Public Function CopiaAsync(da As String, a As String, token As CancellationToken) As Task(Of RisultatoDav)
        Return CopiaOSpostaAsync("COPY", da, a, token)
    End Function

    ''' <summary>Sposta o rinomina un file o una cartella. Non sovrascrive: 412 se la destinazione esiste.</summary>
    Public Function SpostaAsync(da As String, a As String, token As CancellationToken) As Task(Of RisultatoDav)
        Return CopiaOSpostaAsync("MOVE", da, a, token)
    End Function

    ' ---------- Condivisioni ----------

    Private Async Function LeggiCondivisioniAsync(ricevute As Boolean, token As CancellationToken) As Task(Of List(Of CondivisioneNc))
        Try
            Using r As HttpRequestMessage = Richiesta(HttpMethod.Get, _base & "ocs/v2.php/apps/files_sharing/api/v1/shares?format=json&include_tags=false" & If(ricevute, "&shared_with_me=true", ""))
                r.Headers.TryAddWithoutValidation("Accept", "application/json")
                Dim esito As RisultatoDav = Await InviaAsync(r, token).ConfigureAwait(False)
                If esito.Stato <> 200 Then Return Nothing
                Dim dati As JArray = TryCast(JObject.Parse(esito.Testo()).SelectToken("ocs.data"), JArray)
                Dim elenco As New List(Of CondivisioneNc)()
                If dati Is Nothing Then Return elenco
                For Each x As JToken In dati
                    Dim c As New CondivisioneNc()
                    c.Id = CStr(x("id"))
                    c.Ricevuta = ricevute
                    Dim percorso As String = If(ricevute, CStr(x("file_target")), CStr(x("path")))
                    c.Percorso = If(percorso, "").Trim("/"c)
                    Dim parti() As String = c.Percorso.Split("/"c)
                    c.Nome = parti(parti.Length - 1)
                    c.EraCartella = (CStr(x("item_type")) = "folder")
                    c.Tipo = If(x("share_type") Is Nothing, 0, CInt(x("share_type")))
                    c.Altro = If(ricevute, If(CStr(x("displayname_owner")), CStr(x("uid_owner"))), If(CStr(x("share_with_displayname")), If(CStr(x("share_with")), If(c.Tipo = 3, "collegamento pubblico", ""))))
                    Dim perm As Integer = If(x("permissions") Is Nothing, 1, CInt(x("permissions")))
                    c.Modificabile = (perm And 2) <> 0
                    Dim stime As Long = If(x("stime") Is Nothing, 0, CLng(x("stime")))
                    If stime > 0 Then c.Quando = New DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds(stime)
                    elenco.Add(c)
                Next
                Return elenco
            End Using
        Catch ex As Exception
            _log.ScriviLog("WGNextcloudDav.LeggiCondivisioniAsync: " & ex.Message)
            Return Nothing
        End Try
    End Function

    ''' <summary>Quello che gli altri hanno condiviso con l'utente.</summary>
    Public Function CondivisioniRicevuteAsync(token As CancellationToken) As Task(Of List(Of CondivisioneNc))
        Return LeggiCondivisioniAsync(True, token)
    End Function

    ''' <summary>Quello che l'utente ha condiviso con altri.</summary>
    Public Function CondivisioniFatteAsync(token As CancellationToken) As Task(Of List(Of CondivisioneNc))
        Return LeggiCondivisioniAsync(False, token)
    End Function

    ''' <summary>Toglie una condivisione (fatta dall'utente) o la smette di ricevere (ricevuta).</summary>
    Public Async Function TogliCondivisioneAsync(id As String, token As CancellationToken) As Task(Of RisultatoDav)
        Try
            Using r As HttpRequestMessage = Richiesta(HttpMethod.Delete, _base & "ocs/v2.php/apps/files_sharing/api/v1/shares/" & Uri.EscapeDataString(id) & "?format=json")
                Return Await InviaAsync(r, token).ConfigureAwait(False)
            End Using
        Catch ex As Exception
            _log.ScriviLog("WGNextcloudDav.TogliCondivisioneAsync: " & ex.Message)
            Return New RisultatoDav() With {.Messaggio = ex.Message}
        End Try
    End Function

    ' ---------- Gestione delle condivisioni di un elemento: utenti, collegamenti, permessi ----------

    ''' <summary>Un utente di Nextcloud trovato con la ricerca.</summary>
    Public NotInheritable Class UtenteNc
        Public Property Id As String = ""
        Public Property Nome As String = ""
    End Class

    ''' <summary>Il risultato della creazione di una condivisione: la condivisione nuova, oppure il motivo dell'errore.</summary>
    Public NotInheritable Class EsitoCondivisione
        Public Property Condivisione As CondivisioneNc
        Public Property Messaggio As String = ""
        Public ReadOnly Property Riuscita As Boolean
            Get
                Return Condivisione IsNot Nothing
            End Get
        End Property
    End Class

    Private Shared Function LeggiCondivisione(x As JToken, ricevute As Boolean) As CondivisioneNc
        Dim c As New CondivisioneNc()
        c.Id = CStr(x("id"))
        c.Ricevuta = ricevute
        Dim percorso As String = If(ricevute, CStr(x("file_target")), CStr(x("path")))
        c.Percorso = If(percorso, "").Trim("/"c)
        Dim parti() As String = c.Percorso.Split("/"c)
        c.Nome = parti(parti.Length - 1)
        c.EraCartella = (CStr(x("item_type")) = "folder")
        c.Tipo = If(x("share_type") Is Nothing, 0, CInt(x("share_type")))
        c.Altro = If(ricevute, If(CStr(x("displayname_owner")), CStr(x("uid_owner"))), If(CStr(x("share_with_displayname")), If(CStr(x("share_with")), If(c.Tipo = 3, "collegamento pubblico", ""))))
        c.Permessi = If(x("permissions") Is Nothing, 1, CInt(x("permissions")))
        c.Modificabile = (c.Permessi And 2) <> 0
        c.Url = If(CStr(x("url")), "")
        Dim stime As Long = If(x("stime") Is Nothing, 0, CLng(x("stime")))
        If stime > 0 Then c.Quando = New DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds(stime)
        Return c
    End Function

    ''' <summary>Le condivisioni fatte di un file o di una cartella (con utenti e collegamenti). Nullo se la richiesta non riesce.</summary>
    Public Async Function CondivisioniDelPercorsoAsync(percorso As String, token As CancellationToken) As Task(Of List(Of CondivisioneNc))
        Try
            Using r As HttpRequestMessage = Richiesta(HttpMethod.Get, _base & "ocs/v2.php/apps/files_sharing/api/v1/shares?format=json&reshares=false&path=" & Uri.EscapeDataString("/" & percorso.Trim("/"c)))
                r.Headers.TryAddWithoutValidation("Accept", "application/json")
                Dim esito As RisultatoDav = Await InviaAsync(r, token).ConfigureAwait(False)
                If esito.Stato <> 200 Then Return Nothing
                Dim dati As JArray = TryCast(JObject.Parse(esito.Testo()).SelectToken("ocs.data"), JArray)
                Dim elenco As New List(Of CondivisioneNc)()
                If dati Is Nothing Then Return elenco
                For Each x As JToken In dati
                    Dim tipo As Integer = If(x("share_type") Is Nothing, 0, CInt(x("share_type")))
                    If tipo = 0 OrElse tipo = 3 Then elenco.Add(LeggiCondivisione(x, False))
                Next
                Return elenco
            End Using
        Catch ex As Exception
            _log.ScriviLog("WGNextcloudDav.CondivisioniDelPercorsoAsync: " & ex.Message)
            Return Nothing
        End Try
    End Function

    ''' <summary>Cerca gli utenti il cui nome contiene il testo. Nullo se la richiesta non riesce.</summary>
    Public Async Function CercaUtentiAsync(testo As String, token As CancellationToken) As Task(Of List(Of UtenteNc))
        Try
            Using r As HttpRequestMessage = Richiesta(HttpMethod.Get, _base & "ocs/v2.php/apps/files_sharing/api/v1/sharees?format=json&itemType=file&lookup=false&perPage=25&search=" & Uri.EscapeDataString(testo))
                r.Headers.TryAddWithoutValidation("Accept", "application/json")
                Dim esito As RisultatoDav = Await InviaAsync(r, token).ConfigureAwait(False)
                If esito.Stato <> 200 Then Return Nothing
                Dim dati As JToken = JObject.Parse(esito.Testo()).SelectToken("ocs.data")
                Dim risultato As New List(Of UtenteNc)()
                Dim visti As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)
                If dati Is Nothing Then Return risultato
                For Each gruppo As JToken In New JToken() {dati.SelectToken("exact.users"), dati.SelectToken("users")}
                    Dim voci As JArray = TryCast(gruppo, JArray)
                    If voci Is Nothing Then Continue For
                    For Each voce As JToken In voci
                        Dim id As String = CStr(voce.SelectToken("value.shareWith"))
                        If String.IsNullOrEmpty(id) OrElse Not visti.Add(id) Then Continue For
                        Dim nome As String = CStr(voce("label"))
                        risultato.Add(New UtenteNc() With {.Id = id, .Nome = If(String.IsNullOrEmpty(nome), id, nome)})
                    Next
                Next
                Return risultato
            End Using
        Catch ex As Exception
            _log.ScriviLog("WGNextcloudDav.CercaUtentiAsync: " & ex.Message)
            Return Nothing
        End Try
    End Function

    ''' <summary>Crea una condivisione: tipo 0 con un utente (conChi è il suo identificativo), tipo 3 con un collegamento pubblico. Con permessi si decide cosa si può fare (1 lettura, 2 modifica, 4 creazione, 8 eliminazione, 16 condivisione).</summary>
    Public Async Function CreaCondivisioneAsync(percorso As String, tipo As Integer, conChi As String, permessi As Integer, token As CancellationToken) As Task(Of EsitoCondivisione)
        Dim risultato As New EsitoCondivisione()
        Try
            Using r As HttpRequestMessage = Richiesta(HttpMethod.Post, _base & "ocs/v2.php/apps/files_sharing/api/v1/shares?format=json")
                r.Headers.Accept.Add(New MediaTypeWithQualityHeaderValue("application/json"))
                Dim campi As New List(Of KeyValuePair(Of String, String))()
                campi.Add(New KeyValuePair(Of String, String)("path", "/" & percorso.Trim("/"c)))
                campi.Add(New KeyValuePair(Of String, String)("shareType", tipo.ToString()))
                If tipo = 0 Then campi.Add(New KeyValuePair(Of String, String)("shareWith", conChi))
                campi.Add(New KeyValuePair(Of String, String)("permissions", permessi.ToString()))
                r.Content = New FormUrlEncodedContent(campi)
                Dim esito As RisultatoDav = Await InviaAsync(r, token).ConfigureAwait(False)
                Try
                    Dim json As JObject = JObject.Parse(esito.Testo())
                    Dim meta As JToken = json.SelectToken("ocs.meta")
                    If meta IsNot Nothing Then risultato.Messaggio = CStr(meta("message"))
                    If esito.Riuscito Then
                        Dim dati As JToken = json.SelectToken("ocs.data")
                        If dati IsNot Nothing AndAlso dati.Type = JTokenType.Object Then risultato.Condivisione = LeggiCondivisione(dati, False)
                    End If
                Catch
                End Try
                If risultato.Condivisione Is Nothing AndAlso risultato.Messaggio = "" Then risultato.Messaggio = "Nextcloud ha risposto " & esito.Stato.ToString() & "."
            End Using
        Catch ex As Exception
            _log.ScriviLog("WGNextcloudDav.CreaCondivisioneAsync: " & ex.Message)
            risultato.Messaggio = ex.Message
        End Try
        Return risultato
    End Function

    ''' <summary>Cambia i permessi di una condivisione. Stato 200 se riesce.</summary>
    Public Async Function ImpostaPermessiAsync(id As String, permessi As Integer, token As CancellationToken) As Task(Of RisultatoDav)
        Try
            Using r As HttpRequestMessage = Richiesta(HttpMethod.Put, _base & "ocs/v2.php/apps/files_sharing/api/v1/shares/" & Uri.EscapeDataString(id) & "?format=json")
                r.Headers.Accept.Add(New MediaTypeWithQualityHeaderValue("application/json"))
                r.Content = New FormUrlEncodedContent(New KeyValuePair(Of String, String)() {New KeyValuePair(Of String, String)("permissions", permessi.ToString())})
                Dim esito As RisultatoDav = Await InviaAsync(r, token).ConfigureAwait(False)
                Try
                    Dim meta As JToken = JObject.Parse(esito.Testo()).SelectToken("ocs.meta")
                    If meta IsNot Nothing Then esito.Messaggio = CStr(meta("message"))
                Catch
                End Try
                Return esito
            End Using
        Catch ex As Exception
            _log.ScriviLog("WGNextcloudDav.ImpostaPermessiAsync: " & ex.Message)
            Return New RisultatoDav() With {.Messaggio = ex.Message}
        End Try
    End Function

    ' ---------- Versioni, ricerca, preferiti, informazioni sull'account, notifiche, attività, caricamento a pezzi ----------

    Private Shared ReadOnly NsDav As XNamespace = XNamespace.Get("DAV:")
    Private Shared ReadOnly NsOc As XNamespace = XNamespace.Get("http://owncloud.org/ns")
    Private Const ProprietaElemento As String = "<d:resourcetype/><d:getlastmodified/><d:getcontentlength/><d:getetag/><oc:fileid/><oc:permissions/><oc:share-types/><oc:favorite/>"

    Private Function LeggiElementi(xml As String, saltaPrimo As Boolean) As List(Of ElementoNc)
        Dim elenco As New List(Of ElementoNc)()
        Dim primo As Boolean = saltaPrimo
        For Each risposta As XElement In XDocument.Parse(xml).Descendants(NsDav + "response")
            If primo Then
                primo = False
                Continue For
            End If
            Dim href As XElement = risposta.Element(NsDav + "href")
            If href Is Nothing Then Continue For
            Dim e As New ElementoNc()
            e.Percorso = PercorsoDaHref(href.Value)
            Dim parti() As String = e.Percorso.Split("/"c)
            e.Nome = parti(parti.Length - 1)
            e.EraCartella = risposta.Descendants(NsDav + "collection").Any()
            Dim lunghezza As XElement = risposta.Descendants(NsDav + "getcontentlength").FirstOrDefault()
            Dim n As Long = 0
            If lunghezza IsNot Nothing AndAlso Long.TryParse(lunghezza.Value, n) Then e.Dimensione = n
            e.Modificato = LeggiData(If(risposta.Descendants(NsDav + "getlastmodified").FirstOrDefault()?.Value, ""))
            Dim id As XElement = risposta.Descendants(NsOc + "fileid").FirstOrDefault()
            Dim idn As Long = 0
            If id IsNot Nothing AndAlso Long.TryParse(id.Value, idn) Then e.IdFile = idn
            Dim perm As XElement = risposta.Descendants(NsOc + "permissions").FirstOrDefault()
            If perm IsNot Nothing Then e.Permessi = perm.Value
            Dim etag As XElement = risposta.Descendants(NsDav + "getetag").FirstOrDefault()
            If etag IsNot Nothing Then e.Etag = NormalizzaEtag(etag.Value)
            Dim pref As XElement = risposta.Descendants(NsOc + "favorite").FirstOrDefault()
            e.Preferito = pref IsNot Nothing AndAlso pref.Value = "1"
            e.Condiviso = risposta.Descendants(NsOc + "share-type").Any()
            elenco.Add(e)
        Next
        Return elenco
    End Function

    ' ----- Ricerca -----

    ''' <summary>Cerca in tutti i file e le cartelle dell'account quelli il cui nome contiene il testo (al massimo cento). Nullo se la richiesta non riesce.</summary>
    Public Async Function CercaAsync(testo As String, token As CancellationToken) As Task(Of List(Of ElementoNc))
        Try
            Using r As HttpRequestMessage = Richiesta(New HttpMethod("SEARCH"), _base & "remote.php/dav/")
                Dim cerca As String = If(testo, "").Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;")
                Dim corpo As String = "<?xml version=""1.0"" encoding=""UTF-8""?><d:searchrequest xmlns:d=""DAV:"" xmlns:oc=""http://owncloud.org/ns""><d:basicsearch><d:select><d:prop>" & ProprietaElemento & "</d:prop></d:select>" &
                    "<d:from><d:scope><d:href>/files/" & _utente & "</d:href><d:depth>infinity</d:depth></d:scope></d:from>" &
                    "<d:where><d:like><d:prop><d:displayname/></d:prop><d:literal>%" & cerca & "%</d:literal></d:like></d:where><d:orderby/><d:limit><d:nresults>100</d:nresults></d:limit></d:basicsearch></d:searchrequest>"
                r.Content = New StringContent(corpo, Encoding.UTF8, "text/xml")
                Dim esito As RisultatoDav = Await InviaAsync(r, token).ConfigureAwait(False)
                If esito.Stato <> 207 Then Return Nothing
                Return LeggiElementi(esito.Testo(), False)
            End Using
        Catch ex As Exception
            _log.ScriviLog("WGNextcloudDav.CercaAsync: " & ex.Message)
            Return Nothing
        End Try
    End Function

    ' ----- Preferiti -----

    ''' <summary>I file e le cartelle messi tra i preferiti. Nullo se la richiesta non riesce.</summary>
    Public Async Function PreferitiAsync(token As CancellationToken) As Task(Of List(Of ElementoNc))
        Try
            Using r As HttpRequestMessage = Richiesta(New HttpMethod("REPORT"), _base & "remote.php/dav/files/" & Uri.EscapeDataString(_utente) & "/")
                r.Content = New StringContent("<?xml version=""1.0""?><oc:filter-files xmlns:d=""DAV:"" xmlns:oc=""http://owncloud.org/ns""><d:prop>" & ProprietaElemento & "</d:prop><oc:filter-rules><oc:favorite>1</oc:favorite></oc:filter-rules></oc:filter-files>", Encoding.UTF8, "text/xml")
                Dim esito As RisultatoDav = Await InviaAsync(r, token).ConfigureAwait(False)
                If esito.Stato <> 207 Then Return Nothing
                Return LeggiElementi(esito.Testo(), False)
            End Using
        Catch ex As Exception
            _log.ScriviLog("WGNextcloudDav.PreferitiAsync: " & ex.Message)
            Return Nothing
        End Try
    End Function

    Public Async Function ImpostaPreferitoAsync(percorso As String, preferito As Boolean, token As CancellationToken) As Task(Of RisultatoDav)
        Try
            Using r As HttpRequestMessage = Richiesta(New HttpMethod("PROPPATCH"), UrlFile(percorso))
                r.Content = New StringContent("<?xml version=""1.0""?><d:propertyupdate xmlns:d=""DAV:"" xmlns:oc=""http://owncloud.org/ns""><d:set><d:prop><oc:favorite>" & If(preferito, "1", "0") & "</oc:favorite></d:prop></d:set></d:propertyupdate>", Encoding.UTF8, "text/xml")
                Return Await InviaAsync(r, token).ConfigureAwait(False)
            End Using
        Catch ex As Exception
            _log.ScriviLog("WGNextcloudDav.ImpostaPreferitoAsync: " & ex.Message)
            Return New RisultatoDav() With {.Messaggio = ex.Message}
        End Try
    End Function

    ' ----- Versioni dei file -----

    Public NotInheritable Class VersioneNc
        Public Property Nome As String = ""
        Public Property Quando As DateTime = DateTime.MinValue
        Public Property Dimensione As Long = 0
    End Class

    Private Function UrlVersioni(idFile As Long, Optional nome As String = "") As String
        Return _base & "remote.php/dav/versions/" & Uri.EscapeDataString(_utente) & "/versions/" & idFile.ToString() & If(nome = "", "", "/" & Uri.EscapeDataString(nome))
    End Function

    ''' <summary>Le versioni precedenti di un file (dalla più recente). Nullo se la richiesta non riesce; vuoto se non ce ne sono.</summary>
    Public Async Function VersioniAsync(idFile As Long, token As CancellationToken) As Task(Of List(Of VersioneNc))
        Try
            Using r As HttpRequestMessage = Richiesta(New HttpMethod("PROPFIND"), UrlVersioni(idFile))
                r.Headers.TryAddWithoutValidation("Depth", "1")
                r.Content = New StringContent("<?xml version=""1.0""?><d:propfind xmlns:d=""DAV:""><d:prop><d:getcontentlength/><d:getlastmodified/></d:prop></d:propfind>", Encoding.UTF8, "text/xml")
                Dim esito As RisultatoDav = Await InviaAsync(r, token).ConfigureAwait(False)
                If esito.Stato = 404 Then Return New List(Of VersioneNc)()
                If esito.Stato <> 207 Then Return Nothing
                Dim elenco As New List(Of VersioneNc)()
                Dim primo As Boolean = True
                For Each risposta As XElement In XDocument.Parse(esito.Testo()).Descendants(NsDav + "response")
                    If primo Then
                        primo = False
                        Continue For
                    End If
                    Dim href As XElement = risposta.Element(NsDav + "href")
                    If href Is Nothing Then Continue For
                    Dim v As New VersioneNc()
                    v.Nome = Uri.UnescapeDataString(href.Value.TrimEnd("/"c).Split("/"c).Last())
                    Dim secondi As Long = 0
                    If Long.TryParse(v.Nome, secondi) Then v.Quando = New DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds(secondi)
                    If v.Quando = DateTime.MinValue Then v.Quando = LeggiData(If(risposta.Descendants(NsDav + "getlastmodified").FirstOrDefault()?.Value, ""))
                    Dim lunghezza As XElement = risposta.Descendants(NsDav + "getcontentlength").FirstOrDefault()
                    Dim n As Long = 0
                    If lunghezza IsNot Nothing AndAlso Long.TryParse(lunghezza.Value, n) Then v.Dimensione = n
                    elenco.Add(v)
                Next
                elenco.Sort(Function(a, b) b.Quando.CompareTo(a.Quando))
                Return elenco
            End Using
        Catch ex As Exception
            _log.ScriviLog("WGNextcloudDav.VersioniAsync: " & ex.Message)
            Return Nothing
        End Try
    End Function

    ''' <summary>Rimette al posto del file attuale una sua versione precedente.</summary>
    Public Async Function RipristinaVersioneAsync(idFile As Long, nome As String, token As CancellationToken) As Task(Of RisultatoDav)
        Try
            Using r As HttpRequestMessage = Richiesta(New HttpMethod("MOVE"), UrlVersioni(idFile, nome))
                r.Headers.TryAddWithoutValidation("Destination", _base & "remote.php/dav/versions/" & Uri.EscapeDataString(_utente) & "/restore/target")
                Return Await InviaAsync(r, token).ConfigureAwait(False)
            End Using
        Catch ex As Exception
            _log.ScriviLog("WGNextcloudDav.RipristinaVersioneAsync: " & ex.Message)
            Return New RisultatoDav() With {.Messaggio = ex.Message}
        End Try
    End Function

    ''' <summary>Scarica una versione precedente di un file nel percorso indicato (per leggerla senza ripristinarla).</summary>
    Public Async Function ScaricaVersioneAsync(idFile As Long, nome As String, destinazione As String, token As CancellationToken) As Task(Of RisultatoDav)
        Dim esito As New RisultatoDav()
        Try
            Using r As HttpRequestMessage = Richiesta(HttpMethod.Get, UrlVersioni(idFile, nome))
                Using risposta As HttpResponseMessage = Await _clientTrasferimenti.SendAsync(r, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(False)
                    esito.Stato = CInt(risposta.StatusCode)
                    If Not risposta.IsSuccessStatusCode Then Return esito
                    Dim cartella As String = System.IO.Path.GetDirectoryName(destinazione)
                    If Not String.IsNullOrEmpty(cartella) Then System.IO.Directory.CreateDirectory(cartella)
                    Using sorgente As System.IO.Stream = Await risposta.Content.ReadAsStreamAsync().ConfigureAwait(False)
                        Using file As New System.IO.FileStream(destinazione, System.IO.FileMode.Create, System.IO.FileAccess.Write, System.IO.FileShare.None, 81920, True)
                            Await sorgente.CopyToAsync(file, 81920, token).ConfigureAwait(False)
                        End Using
                    End Using
                End Using
            End Using
        Catch ex As OperationCanceledException
            esito.Stato = 0
            esito.Messaggio = "annullato"
        Catch ex As Exception
            esito.Stato = 0
            esito.Messaggio = ex.Message
            _log.ScriviLog("WGNextcloudDav.ScaricaVersioneAsync: " & ex.Message)
        End Try
        Return esito
    End Function

    ' ----- Informazioni sull'account -----

    Public NotInheritable Class InfoAccountNc
        Public Property Nome As String = ""
        Public Property Email As String = ""
        Public Property Utente As String = ""
        Public Property Usato As Long = 0
        Public Property Libero As Long = 0
        Public Property Totale As Long = 0
        Public Property SenzaLimite As Boolean = False
        Public Property Gruppi As New List(Of String)
        Public Property Lingua As String = ""
    End Class

    Public Async Function InfoAccountAsync(token As CancellationToken) As Task(Of InfoAccountNc)
        Try
            Using r As HttpRequestMessage = Richiesta(HttpMethod.Get, _base & "ocs/v2.php/cloud/user?format=json")
                r.Headers.TryAddWithoutValidation("Accept", "application/json")
                Dim esito As RisultatoDav = Await InviaAsync(r, token).ConfigureAwait(False)
                If esito.Stato <> 200 Then Return Nothing
                Dim d As JToken = JObject.Parse(esito.Testo()).SelectToken("ocs.data")
                If d Is Nothing Then Return Nothing
                Dim i As New InfoAccountNc()
                i.Utente = If(CStr(d("id")), _utente)
                i.Nome = If(CStr(d("display-name")), If(CStr(d("displayname")), i.Utente))
                i.Email = If(CStr(d("email")), "")
                i.Lingua = If(CStr(d("language")), "")
                Dim q As JToken = d("quota")
                If q IsNot Nothing Then
                    i.Usato = If(q("used") Is Nothing, 0, CLng(q("used")))
                    i.Libero = If(q("free") Is Nothing, 0, CLng(q("free")))
                    Dim totale As JToken = q("total")
                    If totale IsNot Nothing AndAlso totale.Type <> JTokenType.Null Then i.Totale = CLng(totale)
                    Dim quota As JToken = q("quota")
                    i.SenzaLimite = quota Is Nothing OrElse quota.Type = JTokenType.Null OrElse (quota.Type = JTokenType.Integer AndAlso CLng(quota) < 0) OrElse CStr(quota) = "none"
                End If
                Dim gruppi As JArray = TryCast(d("groups"), JArray)
                If gruppi IsNot Nothing Then
                    For Each g As JToken In gruppi
                        i.Gruppi.Add(CStr(g))
                    Next
                End If
                Return i
            End Using
        Catch ex As Exception
            _log.ScriviLog("WGNextcloudDav.InfoAccountAsync: " & ex.Message)
            Return Nothing
        End Try
    End Function

    ' ----- Notifiche e attività -----

    Public NotInheritable Class NotificaNc
        Public Property Id As String = ""
        Public Property App As String = ""
        Public Property Quando As DateTime = DateTime.MinValue
        Public Property Soggetto As String = ""
        Public Property Messaggio As String = ""
        Public Property Link As String = ""
    End Class

    Public Async Function NotificheAsync(token As CancellationToken) As Task(Of List(Of NotificaNc))
        Try
            Using r As HttpRequestMessage = Richiesta(HttpMethod.Get, _base & "ocs/v2.php/apps/notifications/api/v2/notifications?format=json")
                r.Headers.TryAddWithoutValidation("Accept", "application/json")
                Dim esito As RisultatoDav = Await InviaAsync(r, token).ConfigureAwait(False)
                If esito.Stato = 204 Then Return New List(Of NotificaNc)()
                If esito.Stato <> 200 Then Return Nothing
                Dim dati As JArray = TryCast(JObject.Parse(esito.Testo()).SelectToken("ocs.data"), JArray)
                Dim elenco As New List(Of NotificaNc)()
                If dati Is Nothing Then Return elenco
                For Each x As JToken In dati
                    Dim n As New NotificaNc()
                    n.Id = CStr(x("notification_id"))
                    n.App = If(CStr(x("app")), "")
                    n.Soggetto = If(CStr(x("subject")), "")
                    n.Messaggio = If(CStr(x("message")), "")
                    n.Link = If(CStr(x("link")), "")
                    Dim dt As DateTime
                    If DateTime.TryParse(CStr(x("datetime")), Globalization.CultureInfo.InvariantCulture, Globalization.DateTimeStyles.AdjustToUniversal, dt) Then n.Quando = dt
                    elenco.Add(n)
                Next
                Return elenco
            End Using
        Catch ex As Exception
            _log.ScriviLog("WGNextcloudDav.NotificheAsync: " & ex.Message)
            Return Nothing
        End Try
    End Function

    Public Async Function EliminaNotificaAsync(id As String, token As CancellationToken) As Task(Of RisultatoDav)
        Try
            Using r As HttpRequestMessage = Richiesta(HttpMethod.Delete, _base & "ocs/v2.php/apps/notifications/api/v2/notifications/" & Uri.EscapeDataString(id) & "?format=json")
                Return Await InviaAsync(r, token).ConfigureAwait(False)
            End Using
        Catch ex As Exception
            _log.ScriviLog("WGNextcloudDav.EliminaNotificaAsync: " & ex.Message)
            Return New RisultatoDav() With {.Messaggio = ex.Message}
        End Try
    End Function

    Public NotInheritable Class AttivitaNc
        Public Property Id As String = ""
        Public Property Quando As DateTime = DateTime.MinValue
        Public Property Soggetto As String = ""
        Public Property Messaggio As String = ""
        Public Property Utente As String = ""
    End Class

    ''' <summary>Le ultime attività dell'account (file creati, cambiati, condivisi...). Nullo se la richiesta non riesce.</summary>
    Public Async Function AttivitaAsync(limite As Integer, token As CancellationToken) As Task(Of List(Of AttivitaNc))
        Try
            Using r As HttpRequestMessage = Richiesta(HttpMethod.Get, _base & "ocs/v2.php/apps/activity/api/v2/activity?format=json&limit=" & limite.ToString())
                r.Headers.TryAddWithoutValidation("Accept", "application/json")
                Dim esito As RisultatoDav = Await InviaAsync(r, token).ConfigureAwait(False)
                If esito.Stato = 304 Then Return New List(Of AttivitaNc)()
                If esito.Stato <> 200 Then Return Nothing
                Dim dati As JArray = TryCast(JObject.Parse(esito.Testo()).SelectToken("ocs.data"), JArray)
                Dim elenco As New List(Of AttivitaNc)()
                If dati Is Nothing Then Return elenco
                For Each x As JToken In dati
                    Dim a As New AttivitaNc()
                    a.Id = If(CStr(x("activity_id")), "")
                    a.Soggetto = If(CStr(x("subject")), "")
                    a.Messaggio = If(CStr(x("message")), "")
                    a.Utente = If(CStr(x("user")), "")
                    Dim dt As DateTime
                    If DateTime.TryParse(CStr(x("datetime")), Globalization.CultureInfo.InvariantCulture, Globalization.DateTimeStyles.AdjustToUniversal, dt) Then a.Quando = dt
                    elenco.Add(a)
                Next
                Return elenco
            End Using
        Catch ex As Exception
            _log.ScriviLog("WGNextcloudDav.AttivitaAsync: " & ex.Message)
            Return Nothing
        End Try
    End Function

    ' ----- Collegamenti: password e scadenza -----

    Private Async Function ImpostaCampoCondivisioneAsync(id As String, campo As String, valore As String, token As CancellationToken) As Task(Of RisultatoDav)
        Try
            Using r As HttpRequestMessage = Richiesta(HttpMethod.Put, _base & "ocs/v2.php/apps/files_sharing/api/v1/shares/" & Uri.EscapeDataString(id) & "?format=json")
                r.Headers.Accept.Add(New MediaTypeWithQualityHeaderValue("application/json"))
                r.Content = New FormUrlEncodedContent(New KeyValuePair(Of String, String)() {New KeyValuePair(Of String, String)(campo, valore)})
                Dim esito As RisultatoDav = Await InviaAsync(r, token).ConfigureAwait(False)
                Try
                    Dim meta As JToken = JObject.Parse(esito.Testo()).SelectToken("ocs.meta")
                    If meta IsNot Nothing Then esito.Messaggio = CStr(meta("message"))
                Catch
                End Try
                Return esito
            End Using
        Catch ex As Exception
            _log.ScriviLog("WGNextcloudDav.ImpostaCampoCondivisioneAsync: " & ex.Message)
            Return New RisultatoDav() With {.Messaggio = ex.Message}
        End Try
    End Function

    ''' <summary>Mette una password al collegamento (vuota la toglie).</summary>
    Public Function ImpostaPasswordCondivisioneAsync(id As String, password As String, token As CancellationToken) As Task(Of RisultatoDav)
        Return ImpostaCampoCondivisioneAsync(id, "password", If(password, ""), token)
    End Function

    ''' <summary>Mette una scadenza al collegamento, nella forma aaaa-mm-gg (vuota la toglie).</summary>
    Public Function ImpostaScadenzaCondivisioneAsync(id As String, data As String, token As CancellationToken) As Task(Of RisultatoDav)
        Return ImpostaCampoCondivisioneAsync(id, "expireDate", If(data, ""), token)
    End Function

    ' ----- Caricamento a pezzi (file grandi) -----

    Private Const SogliaPezzi As Long = 80L * 1024L * 1024L
    Private Const DimensionePezzo As Integer = 20 * 1024 * 1024

    ''' <summary>Carica un file grande a pezzi di venti megabyte: ogni pezzo si riprova fino a tre volte, quindi una caduta di rete non fa ricominciare da capo.</summary>
    Private Async Function CaricaAPezziAsync(origine As String, percorso As String, token As CancellationToken, modificatoUnix As Long, ifMatch As String) As Task(Of RisultatoDav)
        Dim esito As New RisultatoDav()
        Dim cartellaCarico As String = _base & "remote.php/dav/uploads/" & Uri.EscapeDataString(_utente) & "/wg-" & Guid.NewGuid().ToString("N")
        Dim destinazione As String = UrlFile(percorso)
        Try
            Dim lunghezza As Long = New System.IO.FileInfo(origine).Length
            Using r As HttpRequestMessage = Richiesta(New HttpMethod("MKCOL"), cartellaCarico)
                r.Headers.TryAddWithoutValidation("Destination", destinazione)
                r.Headers.TryAddWithoutValidation("OC-Total-Length", lunghezza.ToString())
                Dim creata As RisultatoDav = Await InviaAsync(r, token).ConfigureAwait(False)
                If Not creata.Riuscito Then Return creata
            End Using
            Using flusso As New System.IO.FileStream(origine, System.IO.FileMode.Open, System.IO.FileAccess.Read, System.IO.FileShare.ReadWrite, 81920, True)
                Dim blocco(DimensionePezzo - 1) As Byte
                Dim numero As Integer = 1
                Dim letti As Long = 0
                While letti < lunghezza
                    token.ThrowIfCancellationRequested()
                    Dim previsti As Integer = CInt(Math.Min(CLng(DimensionePezzo), lunghezza - letti))
                    Dim ottenuti As Integer = 0
                    While ottenuti < previsti
                        Dim n As Integer = Await flusso.ReadAsync(blocco, ottenuti, previsti - ottenuti, token).ConfigureAwait(False)
                        If n <= 0 Then Exit While
                        ottenuti += n
                    End While
                    Dim dati(ottenuti - 1) As Byte
                    Buffer.BlockCopy(blocco, 0, dati, 0, ottenuti)
                    Dim riuscito As Boolean = False
                    For tentativo As Integer = 1 To 3
                        Using r As HttpRequestMessage = Richiesta(HttpMethod.Put, cartellaCarico & "/" & numero.ToString("00000"))
                            r.Headers.TryAddWithoutValidation("Destination", destinazione)
                            r.Headers.TryAddWithoutValidation("OC-Total-Length", lunghezza.ToString())
                            r.Content = New ByteArrayContent(dati)
                            Dim pezzo As RisultatoDav = Await InviaPezzoAsync(r, token).ConfigureAwait(False)
                            esito = pezzo
                            If pezzo.Riuscito Then
                                riuscito = True
                                Exit For
                            End If
                        End Using
                        Await Task.Delay(1500 * tentativo, token).ConfigureAwait(False)
                    Next
                    If Not riuscito Then Return esito
                    letti += ottenuti
                    numero += 1
                End While
            End Using
            Using r As HttpRequestMessage = Richiesta(New HttpMethod("MOVE"), cartellaCarico & "/.file")
                r.Headers.TryAddWithoutValidation("Destination", destinazione)
                r.Headers.TryAddWithoutValidation("OC-Total-Length", lunghezza.ToString())
                If modificatoUnix > 0 Then r.Headers.TryAddWithoutValidation("X-OC-Mtime", modificatoUnix.ToString())
                If Not String.IsNullOrEmpty(ifMatch) Then r.Headers.TryAddWithoutValidation("If-Match", ifMatch)
                esito = Await InviaPezzoAsync(r, token).ConfigureAwait(False)
            End Using
        Catch ex As OperationCanceledException
            esito.Stato = 0
            esito.Messaggio = "annullato"
        Catch ex As Exception
            esito.Stato = 0
            esito.Messaggio = ex.Message
            _log.ScriviLog("WGNextcloudDav.CaricaAPezziAsync: " & ex.Message)
        End Try
        If Not esito.Riuscito Then
            Try
                Using r As HttpRequestMessage = Richiesta(HttpMethod.Delete, cartellaCarico)
                    Await InviaPezzoAsync(r, CancellationToken.None).ConfigureAwait(False)
                End Using
            Catch
            End Try
        End If
        Return esito
    End Function

    ' Come InviaAsync ma con il client dei trasferimenti (nessun limite di tempo di 25 secondi).
    Private Async Function InviaPezzoAsync(r As HttpRequestMessage, token As CancellationToken) As Task(Of RisultatoDav)
        Dim esito As New RisultatoDav()
        Try
            Using risposta As HttpResponseMessage = Await _clientTrasferimenti.SendAsync(r, HttpCompletionOption.ResponseContentRead, token).ConfigureAwait(False)
                esito.Stato = CInt(risposta.StatusCode)
                esito.Etag = LeggiEtag(risposta)
                If risposta.Content IsNot Nothing Then esito.Dati = Await risposta.Content.ReadAsByteArrayAsync().ConfigureAwait(False)
            End Using
        Catch ex As OperationCanceledException
            esito.Stato = 0
            esito.Messaggio = "annullato"
        Catch ex As Exception
            esito.Stato = 0
            esito.Messaggio = ex.Message
        End Try
        Return esito
    End Function

    ' ---------- Cestino ----------

    Private Function UrlCestino(Optional parte As String = "trash") As String
        Return _base & "remote.php/dav/trashbin/" & Uri.EscapeDataString(_utente) & "/" & parte
    End Function

    ''' <summary>Gli elementi del cestino. Nullo se la richiesta non riesce.</summary>
    Public Async Function ElencoCestinoAsync(token As CancellationToken) As Task(Of List(Of ElementoNc))
        Try
            Using r As HttpRequestMessage = Richiesta(New HttpMethod("PROPFIND"), UrlCestino("trash"))
                r.Headers.TryAddWithoutValidation("Depth", "1")
                r.Content = New StringContent("<?xml version=""1.0""?><d:propfind xmlns:d=""DAV:"" xmlns:nc=""http://nextcloud.org/ns"" xmlns:oc=""http://owncloud.org/ns""><d:prop><d:resourcetype/><d:getcontentlength/><nc:trashbin-filename/><nc:trashbin-original-location/><nc:trashbin-deletion-time/></d:prop></d:propfind>", Encoding.UTF8, "application/xml")
                Dim esito As RisultatoDav = Await InviaAsync(r, token).ConfigureAwait(False)
                If esito.Stato <> 207 Then Return Nothing
                Dim d As XNamespace = XNamespace.Get("DAV:")
                Dim nc As XNamespace = XNamespace.Get("http://nextcloud.org/ns")
                Dim elenco As New List(Of ElementoNc)()
                Dim primo As Boolean = True
                For Each risposta As XElement In XDocument.Parse(esito.Testo()).Descendants(d + "response")
                    If primo Then
                        primo = False
                        Continue For
                    End If
                    Dim href As XElement = risposta.Element(d + "href")
                    If href Is Nothing Then Continue For
                    Dim e As New ElementoNc()
                    ' l'indirizzo dell'elemento nel cestino (col suffisso .dNNN) serve per ripristinarlo o eliminarlo
                    Dim h As String = href.Value
                    Dim k As Integer = h.IndexOf("/trashbin/", StringComparison.OrdinalIgnoreCase)
                    e.Percorso = If(k >= 0, h.Substring(k), h)
                    Dim nome As XElement = risposta.Descendants(nc + "trashbin-filename").FirstOrDefault()
                    e.Nome = If(nome IsNot Nothing, nome.Value, Uri.UnescapeDataString(h.TrimEnd("/"c).Split("/"c).Last()))
                    e.EraCartella = risposta.Descendants(d + "collection").Any()
                    Dim lunghezza As XElement = risposta.Descendants(d + "getcontentlength").FirstOrDefault()
                    Dim n As Long = 0
                    If lunghezza IsNot Nothing AndAlso Long.TryParse(lunghezza.Value, n) Then e.Dimensione = n
                    Dim origine As XElement = risposta.Descendants(nc + "trashbin-original-location").FirstOrDefault()
                    If origine IsNot Nothing Then e.Origine = origine.Value
                    Dim tempo As XElement = risposta.Descendants(nc + "trashbin-deletion-time").FirstOrDefault()
                    Dim secondi As Long = 0
                    If tempo IsNot Nothing AndAlso Long.TryParse(tempo.Value, secondi) Then e.Eliminato = New DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds(secondi)
                    elenco.Add(e)
                Next
                Return elenco
            End Using
        Catch ex As Exception
            _log.ScriviLog("WGNextcloudDav.ElencoCestinoAsync: " & ex.Message)
            Return Nothing
        End Try
    End Function

    ''' <summary>Rimette un elemento del cestino dov'era.</summary>
    Public Async Function RipristinaAsync(elementoCestino As ElementoNc, token As CancellationToken) As Task(Of RisultatoDav)
        Try
            Dim nomeNelCestino As String = elementoCestino.Percorso.TrimEnd("/"c).Split("/"c).Last()
            Using r As HttpRequestMessage = Richiesta(New HttpMethod("MOVE"), New Uri(New Uri(_base), elementoCestino.Percorso).ToString())
                r.Headers.TryAddWithoutValidation("Destination", UrlCestino("restore/" & nomeNelCestino))
                Return Await InviaAsync(r, token).ConfigureAwait(False)
            End Using
        Catch ex As Exception
            _log.ScriviLog("WGNextcloudDav.RipristinaAsync: " & ex.Message)
            Return New RisultatoDav() With {.Messaggio = ex.Message}
        End Try
    End Function

    ''' <summary>Elimina per sempre un elemento del cestino.</summary>
    Public Async Function EliminaDalCestinoAsync(elementoCestino As ElementoNc, token As CancellationToken) As Task(Of RisultatoDav)
        Try
            Using r As HttpRequestMessage = Richiesta(HttpMethod.Delete, New Uri(New Uri(_base), elementoCestino.Percorso).ToString())
                Return Await InviaAsync(r, token).ConfigureAwait(False)
            End Using
        Catch ex As Exception
            _log.ScriviLog("WGNextcloudDav.EliminaDalCestinoAsync: " & ex.Message)
            Return New RisultatoDav() With {.Messaggio = ex.Message}
        End Try
    End Function

    ''' <summary>Svuota il cestino.</summary>
    Public Async Function SvuotaCestinoAsync(token As CancellationToken) As Task(Of RisultatoDav)
        Try
            Using r As HttpRequestMessage = Richiesta(HttpMethod.Delete, UrlCestino("trash"))
                Return Await InviaAsync(r, token).ConfigureAwait(False)
            End Using
        Catch ex As Exception
            _log.ScriviLog("WGNextcloudDav.SvuotaCestinoAsync: " & ex.Message)
            Return New RisultatoDav() With {.Messaggio = ex.Message}
        End Try
    End Function

End Class
