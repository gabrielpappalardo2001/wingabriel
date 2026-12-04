Imports System.IO
Imports System.Net
Imports System.Net.Http
Imports System.Text
Imports System.Text.RegularExpressions
Imports System.Threading
Imports System.Threading.Tasks
Imports Newtonsoft.Json.Linq

''' <summary>
''' Un gruppo di modelli che si scaricano e si aggiornano insieme (per esempio i modelli di PaddleOCR). Elementi restituisce l'elenco di
''' adesso: può anche cercare in rete l'ultima versione (i modelli il cui nome contiene il numero di versione).
''' </summary>
Public Class GruppoModelli
    Public Property Chiave As String = ""
    Public Property Descrizione As String = ""
    ''' <summary>Per l'installazione diretta: ogni file scaricato va in questa cartella con il suo nome (che può contenere sottocartelle).</summary>
    Public Property CartellaDestinazione As String = ""
    Public Property Elementi As Func(Of List(Of ElementoModello))
    ''' <summary>Vero se il gruppo è installato: solo i gruppi installati si controllano per gli aggiornamenti.</summary>
    Public Property Installato As Func(Of Boolean)
    ''' <summary>Facoltativo: installa i file scaricati nella cartella temporanea (gli archivi, per esempio). Restituisce "" se è riuscito.</summary>
    Public Property Installa As Func(Of String, List(Of ElementoModello), String)
    ''' <summary>Facoltativo: dopo l'installazione (per esempio per liberare i modelli caricati in memoria).</summary>
    Public Property DopoInstallazione As Action
End Class

''' <summary>
''' Lo scaricamento e l'aggiornamento automatico dei modelli di intelligenza artificiale, senza versioni fissate. Di ogni file si ricorda la
''' firma che aveva sul server quando è stato scaricato (l'impronta SHA-256 dei file grandi di Hugging Face, altrimenti ETag e dimensione).
''' All'avvio e poi ogni sei ore, una volta al giorno al massimo, si chiede al server la firma di adesso, senza scaricare: i file cambiati
''' si scaricano di nuovo dal centro di controllo, controllando l'impronta quando il server la dichiara.
''' </summary>
Public NotInheritable Class AggiornamentoModelli

    Private Shared ReadOnly log As New Logger()
    Private Shared ReadOnly _blocco As New Object()
    Private Shared ReadOnly _gruppi As New Dictionary(Of String, GruppoModelli)(StringComparer.OrdinalIgnoreCase)
    Private Shared ReadOnly _inPreparazione As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)
    Private Shared _timer As System.Threading.Timer
    Private Shared _controlloInCorso As Integer

    Private Const OreTraControlli As Integer = 24

    ' I testi dell'aggiornamento: impersonali, riveduti da Gemini.
    Public Shared TestoAggiornamentoInCorso As String = "Aggiornamento in corso dal centro di controllo: {descrizione}."
    Public Shared TestoAggiornamentoCompletato As String = "Aggiornamento completato: {descrizione}."

    Private Sub New()
    End Sub

    Private Shared Function FileFirme() As String
        Return Path.Combine(WGDb.WGPercorsiApplicazione.CartellaModelli(), "aggiornamenti-modelli.json")
    End Function

    Public Shared Sub Registra(gruppo As GruppoModelli)
        Try
            If gruppo Is Nothing OrElse String.IsNullOrWhiteSpace(gruppo.Chiave) Then Return
            SyncLock _blocco
                _gruppi(gruppo.Chiave) = gruppo
            End SyncLock
        Catch ex As Exception
            log.ScriviLog("AggiornamentoModelli.Registra: " & ex.Message)
        End Try
    End Sub

    Public Shared Function Gruppo(chiave As String) As GruppoModelli
        SyncLock _blocco
            Dim g As GruppoModelli = Nothing
            _gruppi.TryGetValue(chiave, g)
            Return g
        End SyncLock
    End Function

#Region "Firme"

    Private Shared Function LeggiFirme() As JObject
        Try
            Dim f As String = FileFirme()
            If File.Exists(f) Then Return JObject.Parse(File.ReadAllText(f, Encoding.UTF8))
        Catch ex As Exception
            log.ScriviLog("AggiornamentoModelli.LeggiFirme: " & ex.Message)
        End Try
        Return New JObject()
    End Function

    Private Shared Sub ScriviFirme(dati As JObject)
        Try
            Dim f As String = FileFirme()
            Directory.CreateDirectory(Path.GetDirectoryName(f))
            Dim temporaneo As String = f & ".nuovo"
            File.WriteAllText(temporaneo, dati.ToString(), New UTF8Encoding(False))
            If File.Exists(f) Then File.Delete(f)
            File.Move(temporaneo, f)
        Catch ex As Exception
            log.ScriviLog("AggiornamentoModelli.ScriviFirme: " & ex.Message)
        End Try
    End Sub

    Private Shared Function ChiaveFirma(gruppo As String, nomeFile As String) As String
        Return gruppo & "|" & nomeFile
    End Function

    Private Shared Sub SalvaFirme(gruppo As String, firme As Dictionary(Of String, String))
        SyncLock _blocco
            Dim dati As JObject = LeggiFirme()
            For Each voce As KeyValuePair(Of String, String) In firme
                If voce.Value <> "" Then dati(ChiaveFirma(gruppo, voce.Key)) = voce.Value
            Next
            ScriviFirme(dati)
        End SyncLock
    End Sub

    ''' <summary>
    ''' La firma del file sul server, senza scaricarlo: l'impronta dei file grandi di Hugging Face (intestazione X-Linked-Etag), altrimenti
    ''' ETag o data di modifica, con la dimensione. Insieme all'indirizzo, così un file che cambia nome (nuova versione) cambia firma.
    ''' Restituisce "" se il server non risponde. impronta riceve lo SHA-256 dichiarato da Hugging Face (X-Linked-Etag), se c'è.
    ''' </summary>
    Public Shared Function Firma(indirizzo As String, ByRef impronta As String) As String
        impronta = ""
        Try
            ServicePointManager.SecurityProtocol = ServicePointManager.SecurityProtocol Or SecurityProtocolType.Tls12
            Dim gestore As New HttpClientHandler() With {.AllowAutoRedirect = False}
            Using client As New HttpClient(gestore)
                client.Timeout = TimeSpan.FromSeconds(30)
                client.DefaultRequestHeaders.UserAgent.ParseAdd("WinGabriel")
                Dim attuale As String = indirizzo
                For passo As Integer = 1 To 6
                    Using richiesta As New HttpRequestMessage(HttpMethod.Head, attuale)
                        Using risposta As HttpResponseMessage = client.SendAsync(richiesta).GetAwaiter().GetResult()
                            Dim collegata As String = Intestazione(risposta, "X-Linked-Etag")
                            If collegata <> "" Then
                                Dim pulita As String = PulisciEtag(collegata)
                                If Regex.IsMatch(pulita, "^[0-9a-f]{64}$") Then impronta = pulita
                                Return indirizzo & "|" & pulita & "|" & Intestazione(risposta, "X-Linked-Size")
                            End If
                            Dim codice As Integer = CInt(risposta.StatusCode)
                            If codice >= 300 AndAlso codice < 400 AndAlso risposta.Headers.Location IsNot Nothing Then
                                attuale = If(risposta.Headers.Location.IsAbsoluteUri, risposta.Headers.Location.ToString(), New Uri(New Uri(attuale), risposta.Headers.Location).ToString())
                                Continue For
                            End If
                            If Not risposta.IsSuccessStatusCode Then Return ""
                            Dim etag As String = If(risposta.Headers.ETag IsNot Nothing, PulisciEtag(risposta.Headers.ETag.Tag), "")
                            Dim lunghezza As String = If(risposta.Content.Headers.ContentLength.HasValue, risposta.Content.Headers.ContentLength.Value.ToString(), "")
                            Dim modifica As String = If(risposta.Content.Headers.LastModified.HasValue, risposta.Content.Headers.LastModified.Value.ToUniversalTime().ToString("o"), "")
                            ' L'ETag qui serve solo da firma, mai da impronta: anche quando ha 64 cifre esadecimali (raw.githubusercontent.com)
                            ' non è lo SHA-256 del file, e i file scaricati verrebbero scartati come rovinati. L'impronta vera c'è solo in X-Linked-Etag.
                            Return indirizzo & "|" & If(etag <> "", etag, modifica) & "|" & lunghezza
                        End Using
                    End Using
                Next
            End Using
        Catch ex As Exception
            log.ScriviLog("AggiornamentoModelli.Firma " & indirizzo & ": " & ex.Message)
        End Try
        Return ""
    End Function

    Private Shared Function Intestazione(risposta As HttpResponseMessage, nome As String) As String
        Dim valori As IEnumerable(Of String) = Nothing
        If risposta.Headers.TryGetValues(nome, valori) Then Return If(valori.FirstOrDefault(), "")
        If risposta.Content IsNot Nothing AndAlso risposta.Content.Headers.TryGetValues(nome, valori) Then Return If(valori.FirstOrDefault(), "")
        Return ""
    End Function

    Private Shared Function PulisciEtag(etag As String) As String
        Dim t As String = If(etag, "").Trim()
        If t.StartsWith("W/", StringComparison.Ordinal) Then t = t.Substring(2)
        Return t.Trim(""""c).Trim()
    End Function

#End Region

#Region "Scaricamento"

    ''' <summary>
    ''' Scarica gli elementi indicati del gruppo dal centro di controllo, prendendo prima dal server le firme e le impronte (che si
    ''' controllano a scaricamento finito) e ricordandole a installazione riuscita. alTermine riceve "" se tutto è andato bene. Restituisce
    ''' falso se lo stesso gruppo è già in preparazione o in scaricamento.
    ''' </summary>
    Public Shared Function Scarica(gruppo As GruppoModelli, elementi As List(Of ElementoModello), Optional alTermine As Action(Of String) = Nothing, Optional avvisoInizio As String = "") As Boolean
        Try
            If gruppo Is Nothing OrElse elementi Is Nothing OrElse elementi.Count = 0 Then Return False
            Registra(gruppo)
            Dim centro As WGCentroDiControllo = WGCentroDiControllo.GetInstance()
            SyncLock _blocco
                If _inPreparazione.Contains(gruppo.Chiave) OrElse centro.ScaricamentoModelliInCorso(gruppo.Chiave) Then Return False
                _inPreparazione.Add(gruppo.Chiave)
            End SyncLock
            Task.Run(Sub()
                         Try
                             Dim firme As New Dictionary(Of String, String)(StringComparer.OrdinalIgnoreCase)
                             For Each e As ElementoModello In elementi
                                 Dim impronta As String = ""
                                 firme(e.NomeFile) = Firma(e.Indirizzo, impronta)
                                 If impronta <> "" Then e.ImprontaSha256 = impronta
                             Next
                             Dim installa As Func(Of String, String) =
                                 Function(temporanea As String) As String
                                     Try
                                         Dim esito As String = If(gruppo.Installa IsNot Nothing, gruppo.Installa.Invoke(temporanea, elementi), InstallaDiretta(gruppo, temporanea, elementi))
                                         If esito = "" Then
                                             SalvaFirme(gruppo.Chiave, firme)
                                             If gruppo.DopoInstallazione IsNot Nothing Then gruppo.DopoInstallazione.Invoke()
                                         End If
                                         Return esito
                                     Catch exInstalla As Exception
                                         log.ScriviLog("AggiornamentoModelli.Scarica (installazione " & gruppo.Chiave & "): " & exInstalla.ToString())
                                         Return exInstalla.Message
                                     End Try
                                 End Function
                             Dim avviato As Boolean = centro.AggiungiScaricamentoModelli(gruppo.Chiave, gruppo.Descrizione, elementi, installa,
                                 Sub(esito As String)
                                     If alTermine IsNot Nothing Then alTermine(esito)
                                 End Sub)
                             If avviato AndAlso avvisoInizio <> "" Then centro.AvvisaUtente(avvisoInizio)
                         Catch exPreparazione As Exception
                             log.ScriviLog("AggiornamentoModelli.Scarica (" & gruppo.Chiave & "): " & exPreparazione.ToString())
                         Finally
                             SyncLock _blocco
                                 _inPreparazione.Remove(gruppo.Chiave)
                             End SyncLock
                         End Try
                     End Sub)
            Return True
        Catch ex As Exception
            log.ScriviLog("AggiornamentoModelli.Scarica: " & ex.ToString())
            Return False
        End Try
    End Function

    Public Shared Function InPreparazione(chiave As String) As Boolean
        SyncLock _blocco
            If _inPreparazione.Contains(chiave) Then Return True
        End SyncLock
        Try
            Return WGCentroDiControllo.GetInstance().ScaricamentoModelliInCorso(chiave)
        Catch
            Return False
        End Try
    End Function

    ''' <summary>L'installazione più comune: ogni file scaricato va nella cartella del gruppo, al posto di quello di prima.</summary>
    Private Shared Function InstallaDiretta(gruppo As GruppoModelli, temporanea As String, elementi As List(Of ElementoModello)) As String
        Try
            For Each e As ElementoModello In elementi
                Dim origine As String = Path.Combine(temporanea, e.NomeFile)
                Dim destinazione As String = Path.Combine(gruppo.CartellaDestinazione, e.NomeFile)
                If Not File.Exists(origine) Then Return "Manca il file " & e.NomeFile & "."
                Directory.CreateDirectory(Path.GetDirectoryName(destinazione))
                If File.Exists(destinazione) Then File.Delete(destinazione)
                File.Move(origine, destinazione)
            Next
            Return ""
        Catch ex As Exception
            log.ScriviLog("AggiornamentoModelli.InstallaDiretta (" & gruppo.Chiave & "): " & ex.ToString())
            Return ex.Message
        End Try
    End Function

#End Region

#Region "Controllo degli aggiornamenti"

    ''' <summary>Fa partire la verifica degli aggiornamenti dei modelli all'avvio in sottofondo e poi periodicamente ogni sei ore (al massimo una volta al giorno).</summary>
    Public Shared Sub AvviaControlloPeriodico()
        Try
            SyncLock _blocco
                If _timer IsNot Nothing Then Return
                _timer = New System.Threading.Timer(Sub(stato As Object) ControllaSeServe(), Nothing, TimeSpan.FromSeconds(15), TimeSpan.FromHours(6))
            End SyncLock
        Catch ex As Exception
            log.ScriviLog("AggiornamentoModelli.AvviaControlloPeriodico: " & ex.Message)
        End Try
    End Sub

    ''' <summary>Avvia la verifica degli aggiornamenti dei modelli subito all'avvio dell'applicazione in un'attività in sottofondo.</summary>
    Public Shared Sub VerificaAggiornamentiAvvio()
        Task.Run(Sub()
                     Try
                         Thread.Sleep(5000)
                         ControllaSeServe()
                     Catch ex As Exception
                         log.ScriviLog("AggiornamentoModelli.VerificaAggiornamentiAvvio: " & ex.Message)
                     End Try
                 End Sub)
    End Sub

    Private Shared Sub ControllaSeServe()
        Try
            Dim dati As JObject = LeggiFirme()
            Dim ultimo As DateTime
            If DateTime.TryParse(dati.Value(Of String)("*ultimo-controllo"), Globalization.CultureInfo.InvariantCulture, Globalization.DateTimeStyles.RoundtripKind, ultimo) AndAlso
               (DateTime.UtcNow - ultimo).TotalHours < OreTraControlli Then Return
            Controlla()
        Catch ex As Exception
            log.ScriviLog("AggiornamentoModelli.ControllaSeServe: " & ex.Message)
        End Try
    End Sub

    ''' <summary>Controlla subito tutti i gruppi installati e scarica i file cambiati sul server.</summary>
    Public Shared Sub Controlla()
        If Interlocked.Exchange(_controlloInCorso, 1) = 1 Then Return
        Try
            If Not System.Net.NetworkInformation.NetworkInterface.GetIsNetworkAvailable() Then Return
            Dim gruppi As List(Of GruppoModelli)
            SyncLock _blocco
                gruppi = _gruppi.Values.ToList()
            End SyncLock
            Dim riuscito As Boolean = True
            For Each g As GruppoModelli In gruppi
                Try
                    If g.Installato Is Nothing OrElse Not g.Installato.Invoke() OrElse InPreparazione(g.Chiave) Then Continue For
                    Dim elementi As List(Of ElementoModello) = g.Elementi.Invoke()
                    If elementi Is Nothing OrElse elementi.Count = 0 Then Continue For
                    Dim dati As JObject = LeggiFirme()
                    Dim cambiati As New List(Of ElementoModello)()
                    Dim nuoveBasi As New Dictionary(Of String, String)(StringComparer.OrdinalIgnoreCase)
                    For Each e As ElementoModello In elementi
                        Dim impronta As String = ""
                        Dim firmaRemota As String = Firma(e.Indirizzo, impronta)
                        If firmaRemota = "" Then
                            riuscito = False
                            Continue For
                        End If
                        Dim salvata As String = dati.Value(Of String)(ChiaveFirma(g.Chiave, e.NomeFile))
                        If String.IsNullOrEmpty(salvata) Then
                            ' Installato prima che ci fossero le firme: questa è la versione da cui partire.
                            nuoveBasi(e.NomeFile) = firmaRemota
                        ElseIf salvata <> firmaRemota Then
                            cambiati.Add(e)
                        End If
                    Next
                    If nuoveBasi.Count > 0 Then SalvaFirme(g.Chiave, nuoveBasi)
                    If cambiati.Count > 0 Then
                        log.ScriviLog("AggiornamentoModelli.Controlla: " & g.Chiave & ", da aggiornare " & String.Join(", ", cambiati.Select(Function(e) e.NomeFile)))
                        Dim descrizione As String = g.Descrizione
                        Scarica(g, cambiati,
                                Sub(esito As String)
                                    If esito = "" Then WGCentroDiControllo.GetInstance().AvvisaUtente(TestoAggiornamentoCompletato.Replace("{descrizione}", descrizione))
                                End Sub,
                                TestoAggiornamentoInCorso.Replace("{descrizione}", descrizione))
                    End If
                Catch exGruppo As Exception
                    riuscito = False
                    log.ScriviLog("AggiornamentoModelli.Controlla (" & g.Chiave & "): " & exGruppo.Message)
                End Try
            Next
            If riuscito Then
                SyncLock _blocco
                    Dim dati As JObject = LeggiFirme()
                    dati("*ultimo-controllo") = DateTime.UtcNow.ToString("o")
                    ScriviFirme(dati)
                End SyncLock
            End If
        Catch ex As Exception
            log.ScriviLog("AggiornamentoModelli.Controlla: " & ex.ToString())
        Finally
            Interlocked.Exchange(_controlloInCorso, 0)
        End Try
    End Sub

#End Region

End Class
