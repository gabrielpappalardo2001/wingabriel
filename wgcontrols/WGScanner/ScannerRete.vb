Imports WGOcr
Imports System.IO
Imports System.Net
Imports System.Net.Http
Imports System.Net.Security
Imports System.Net.Sockets
Imports System.Security.Cryptography.X509Certificates
Imports System.Text
Imports System.Xml.Linq

''' <summary>
''' Gli scanner e le multifunzione in rete che parlano eSCL (AirScan, lo stesso sistema di iPhone e Mac): si trovano da soli con mDNS
''' (_uscan._tcp e _uscans._tcp) o si aggiungono con l'indirizzo, e si usano senza installare driver.
''' </summary>
Friend NotInheritable Class ScannerRete

    Private Shared ReadOnly log As New wgcontrols.Logger()
    Private Shared ReadOnly SpazioScan As XNamespace = "http://schemas.hp.com/imaging/escl/2011/05/03"
    Private Shared ReadOnly SpazioPwg As XNamespace = "http://www.pwg.org/schemas/2010/12/sm"

    Private Sub New()
    End Sub

#Region "Ricerca in rete (mDNS)"

    Public Shared Async Function Cerca(Optional millisecondi As Integer = 2500) As Task(Of List(Of DispositivoScanner))
        Dim trovati As New List(Of DispositivoScanner)()
        Try
            Using udp As New UdpClient(AddressFamily.InterNetwork)
                udp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, True)
                udp.Client.Bind(New IPEndPoint(IPAddress.Any, 0))
                Dim destinazione As New IPEndPoint(IPAddress.Parse("224.0.0.251"), 5353)
                For Each servizio As String In {"_uscan._tcp.local", "_uscans._tcp.local"}
                    Dim domanda As Byte() = DomandaPtr(servizio)
                    Await udp.SendAsync(domanda, domanda.Length, destinazione)
                Next
                Dim limite As DateTime = DateTime.Now.AddMilliseconds(millisecondi)
                Dim record As New List(Of RecordDns)()
                While DateTime.Now < limite
                    Dim attesa As Task(Of UdpReceiveResult) = udp.ReceiveAsync()
                    Dim rimasto As Integer = CInt(Math.Max(1, (limite - DateTime.Now).TotalMilliseconds))
                    If Await Task.WhenAny(attesa, Task.Delay(rimasto)) IsNot attesa Then
                        ' La ricezione in sospeso finisce in errore quando il socket si chiude: si osserva, altrimenti
                        ' l'eccezione risale come «task non osservato».
                        Dim abbandonata As Task = attesa.ContinueWith(Function(t) t.Exception, TaskContinuationOptions.OnlyOnFaulted Or TaskContinuationOptions.ExecuteSynchronously)
                        Exit While
                    End If
                    Try
                        Dim risposta As UdpReceiveResult = attesa.Result
                        record.AddRange(LeggiRisposta(risposta.Buffer, risposta.RemoteEndPoint.Address))
                    Catch exRisposta As Exception
                        log.ScriviLog("ScannerRete.Cerca (risposta): " & exRisposta.Message)
                    End Try
                End While
                trovati = DispositiviDaRecord(record)
            End Using
        Catch ex As Exception
            log.ScriviLog("ScannerRete.Cerca: " & ex.Message)
        End Try
        Return trovati
    End Function

    Private Class RecordDns
        Public Nome As String = ""
        Public Tipo As Integer
        Public Valore As String = ""
        Public Porta As Integer
        Public Testi As New Dictionary(Of String, String)(StringComparer.OrdinalIgnoreCase)
        Public Mittente As IPAddress
    End Class

    Private Shared Function DomandaPtr(servizio As String) As Byte()
        Dim flusso As New MemoryStream()
        ' intestazione: id 0, nessun flag, una domanda
        flusso.Write(New Byte() {0, 0, 0, 0, 0, 1, 0, 0, 0, 0, 0, 0}, 0, 12)
        For Each etichetta As String In servizio.Split("."c)
            Dim b As Byte() = Encoding.UTF8.GetBytes(etichetta)
            flusso.WriteByte(CByte(b.Length))
            flusso.Write(b, 0, b.Length)
        Next
        flusso.WriteByte(0)
        ' tipo PTR (12), classe IN con la richiesta di risposta diretta (QU)
        flusso.Write(New Byte() {0, 12, &H80, 1}, 0, 4)
        Return flusso.ToArray()
    End Function

    Private Shared Function LeggiNome(dati As Byte(), ByRef posizione As Integer) As String
        Dim parti As New List(Of String)()
        Dim saltato As Boolean = False
        Dim ritorno As Integer = posizione
        Dim passi As Integer = 0
        While posizione < dati.Length AndAlso passi < 128
            passi += 1
            Dim lunghezza As Integer = dati(posizione)
            If lunghezza = 0 Then
                posizione += 1
                Exit While
            End If
            If (lunghezza And &HC0) = &HC0 Then
                Dim puntatore As Integer = ((lunghezza And &H3F) << 8) Or dati(posizione + 1)
                If Not saltato Then ritorno = posizione + 2
                saltato = True
                posizione = puntatore
                Continue While
            End If
            parti.Add(Encoding.UTF8.GetString(dati, posizione + 1, lunghezza))
            posizione += 1 + lunghezza
        End While
        If saltato Then posizione = ritorno
        Return String.Join(".", parti)
    End Function

    Private Shared Function Leggi16(dati As Byte(), posizione As Integer) As Integer
        Return (CInt(dati(posizione)) << 8) Or dati(posizione + 1)
    End Function

    Private Shared Function LeggiRisposta(dati As Byte(), mittente As IPAddress) As List(Of RecordDns)
        Dim record As New List(Of RecordDns)()
        Try
            If dati.Length < 12 Then Return record
            Dim domande As Integer = Leggi16(dati, 4)
            Dim totale As Integer = Leggi16(dati, 6) + Leggi16(dati, 8) + Leggi16(dati, 10)
            Dim p As Integer = 12
            For i As Integer = 1 To domande
                LeggiNome(dati, p)
                p += 4
            Next
            For i As Integer = 1 To totale
                If p >= dati.Length Then Exit For
                Dim r As New RecordDns With {.Mittente = mittente}
                r.Nome = LeggiNome(dati, p)
                r.Tipo = Leggi16(dati, p)
                Dim lunghezza As Integer = Leggi16(dati, p + 8)
                Dim inizio As Integer = p + 10
                Select Case r.Tipo
                    Case 12 ' PTR
                        Dim q As Integer = inizio
                        r.Valore = LeggiNome(dati, q)
                    Case 33 ' SRV
                        r.Porta = Leggi16(dati, inizio + 4)
                        Dim q As Integer = inizio + 6
                        r.Valore = LeggiNome(dati, q)
                    Case 16 ' TXT
                        Dim q As Integer = inizio
                        While q < inizio + lunghezza
                            Dim l As Integer = dati(q)
                            Dim coppia As String = Encoding.UTF8.GetString(dati, q + 1, l)
                            Dim uguale As Integer = coppia.IndexOf("="c)
                            If uguale > 0 Then r.Testi(coppia.Substring(0, uguale)) = coppia.Substring(uguale + 1)
                            q += 1 + l
                        End While
                    Case 1 ' A
                        If lunghezza = 4 Then r.Valore = New IPAddress(New Byte() {dati(inizio), dati(inizio + 1), dati(inizio + 2), dati(inizio + 3)}).ToString()
                End Select
                record.Add(r)
                p = inizio + lunghezza
            Next
        Catch ex As Exception
            log.ScriviLog("ScannerRete.LeggiRisposta: " & ex.Message)
        End Try
        Return record
    End Function

    Private Shared Function DispositiviDaRecord(record As List(Of RecordDns)) As List(Of DispositivoScanner)
        Dim risultato As New List(Of DispositivoScanner)()
        Try
            For Each ptr As RecordDns In record.Where(Function(r) r.Tipo = 12 AndAlso r.Nome.StartsWith("_uscan", StringComparison.OrdinalIgnoreCase))
                Dim istanza As String = ptr.Valore
                Dim srv As RecordDns = record.FirstOrDefault(Function(r) r.Tipo = 33 AndAlso String.Equals(r.Nome, istanza, StringComparison.OrdinalIgnoreCase))
                If srv Is Nothing Then Continue For
                Dim txt As RecordDns = record.FirstOrDefault(Function(r) r.Tipo = 16 AndAlso String.Equals(r.Nome, istanza, StringComparison.OrdinalIgnoreCase))
                Dim a As RecordDns = record.FirstOrDefault(Function(r) r.Tipo = 1 AndAlso String.Equals(r.Nome, srv.Valore, StringComparison.OrdinalIgnoreCase))
                Dim host As String = If(a IsNot Nothing, a.Valore, ptr.Mittente.ToString())
                Dim sicuro As Boolean = ptr.Nome.StartsWith("_uscans", StringComparison.OrdinalIgnoreCase)
                Dim percorso As String = "eSCL"
                If txt IsNot Nothing AndAlso txt.Testi.ContainsKey("rs") Then percorso = txt.Testi("rs").Trim("/"c)
                Dim indirizzo As String = If(sicuro, "https://", "http://") & host & ":" & srv.Porta.ToString() & "/" & percorso
                Dim nome As String = If(txt IsNot Nothing AndAlso txt.Testi.ContainsKey("ty"), txt.Testi("ty"), istanza.Split("."c)(0))
                ' Lo stesso scanner annunciato con e senza https: basta una volta, meglio quello normale.
                If risultato.Any(Function(d) String.Equals(d.Nome, nome, StringComparison.OrdinalIgnoreCase)) Then Continue For
                risultato.Add(New DispositivoScanner With {.Nome = nome, .Indirizzo = indirizzo, .Protocollo = ProtocolloScanner.Rete})
            Next
        Catch ex As Exception
            log.ScriviLog("ScannerRete.DispositiviDaRecord: " & ex.Message)
        End Try
        Return risultato
    End Function

#End Region

#Region "eSCL"

    ' Vero per un apparecchio della rete di casa: indirizzo IP privato o locale, nome che finisce in .local, nome senza punti.
    Private Shared Function IndirizzoLocale(host As String) As Boolean
        Try
            Dim h As String = If(host, "").Trim().Trim("["c, "]"c).ToLowerInvariant()
            If h = "" Then Return False
            Dim ip As IPAddress = Nothing
            If IPAddress.TryParse(h, ip) Then
                If IPAddress.IsLoopback(ip) Then Return True
                If ip.AddressFamily = AddressFamily.InterNetworkV6 Then
                    Return ip.IsIPv6LinkLocal OrElse ip.IsIPv6SiteLocal OrElse (ip.GetAddressBytes()(0) And &HFE) = &HFC
                End If
                Dim b As Byte() = ip.GetAddressBytes()
                Return b(0) = 10 OrElse (b(0) = 172 AndAlso b(1) >= 16 AndAlso b(1) <= 31) OrElse (b(0) = 192 AndAlso b(1) = 168) OrElse (b(0) = 169 AndAlso b(1) = 254)
            End If
            Return h.EndsWith(".local", StringComparison.Ordinal) OrElse Not h.Contains(".")
        Catch ex As Exception
            log.ScriviLog("ScannerRete.IndirizzoLocale: " & ex.Message)
            Return False
        End Try
    End Function

    Private Shared Function NuovoClient(Optional secondi As Integer = 30) As HttpClient
        Dim gestore As New HttpClientHandler()
        ' Gli scanner in rete hanno certificati fatti da sé: si accettano, ma solo per un apparecchio della rete di casa (indirizzo privato,
        ' nome .local o senza punti). Verso un indirizzo su internet vale il controllo normale del certificato.
        gestore.ServerCertificateCustomValidationCallback = Function(messaggio As HttpRequestMessage, certificato As X509Certificate2, catena As X509Chain, errori As SslPolicyErrors)
                                                                If errori = SslPolicyErrors.None Then Return True
                                                                Return messaggio IsNot Nothing AndAlso messaggio.RequestUri IsNot Nothing AndAlso IndirizzoLocale(messaggio.RequestUri.Host)
                                                            End Function
        Dim client As New HttpClient(gestore)
        client.Timeout = TimeSpan.FromSeconds(secondi)
        Return client
    End Function

    ''' <summary>
    ''' Controlla un indirizzo scritto dall'utente (numero IP, nome o indirizzo completo) e restituisce lo scanner con il suo nome, o Nothing se
    ''' a quell'indirizzo non risponde uno scanner eSCL.
    ''' </summary>
    Public Shared Async Function Verifica(scritto As String) As Task(Of DispositivoScanner)
        Try
            Dim testo As String = If(scritto, "").Trim().TrimEnd("/"c)
            If testo = "" Then Return Nothing
            Dim candidati As New List(Of String)()
            If testo.StartsWith("http://", StringComparison.OrdinalIgnoreCase) OrElse testo.StartsWith("https://", StringComparison.OrdinalIgnoreCase) Then
                candidati.Add(testo)
                If Not testo.EndsWith("/eSCL", StringComparison.OrdinalIgnoreCase) Then candidati.Add(testo & "/eSCL")
            Else
                candidati.Add("http://" & testo & "/eSCL")
                candidati.Add("https://" & testo & "/eSCL")
                candidati.Add("http://" & testo & ":8080/eSCL")
            End If
            For Each indirizzo As String In candidati
                Dim capacita As XDocument = Await CapacitaAsync(indirizzo, 6)
                If capacita Is Nothing Then Continue For
                Dim nome As String = If(capacita.Descendants(SpazioPwg + "MakeAndModel").Select(Function(x) x.Value).FirstOrDefault(), "")
                If nome.Trim() = "" Then nome = testo
                Return New DispositivoScanner With {.Nome = nome.Trim(), .Indirizzo = indirizzo, .Protocollo = ProtocolloScanner.Rete}
            Next
        Catch ex As Exception
            log.ScriviLog("ScannerRete.Verifica: " & ex.Message)
        End Try
        Return Nothing
    End Function

    Private Shared Async Function CapacitaAsync(indirizzo As String, secondi As Integer) As Task(Of XDocument)
        Try
            Using client As HttpClient = NuovoClient(secondi)
                Dim xml As String = Await client.GetStringAsync(indirizzo & "/ScannerCapabilities")
                Return XDocument.Parse(xml)
            End Using
        Catch ex As Exception
            log.ScriviLog("ScannerRete.CapacitaAsync " & indirizzo & ": " & ex.Message)
            Return Nothing
        End Try
    End Function

    ''' <summary>Risoluzioni, colori e alimentatore dichiarati dallo scanner (ScannerCapabilities); Nothing se non risponde.</summary>
    Public Shared Async Function Capacita(scanner As DispositivoScanner) As Task(Of CapacitaScanner)
        Try
            Dim xml As XDocument = Await CapacitaAsync(scanner.Indirizzo, 15)
            If xml Is Nothing Then Return Nothing
            Dim risultato As New CapacitaScanner()
            Dim piano As XElement = xml.Descendants(SpazioScan + "Platen").FirstOrDefault()
            Dim zona As XElement = If(piano, xml.Root)
            Dim dichiarate As New List(Of Integer)()
            For Each x As XElement In zona.Descendants(SpazioScan + "XResolution")
                Dim n As Integer
                If Integer.TryParse(x.Value, n) Then dichiarate.Add(n)
            Next
            ' Alcuni scanner dichiarano un intervallo invece dell'elenco.
            For Each intervallo As XElement In zona.Descendants(SpazioScan + "XResolutionRange")
                Dim minimo As Integer, massimo As Integer
                If Integer.TryParse(intervallo.Descendants(SpazioScan + "Min").Select(Function(m) m.Value).FirstOrDefault(), minimo) AndAlso
                   Integer.TryParse(intervallo.Descendants(SpazioScan + "Max").Select(Function(m) m.Value).FirstOrDefault(), massimo) Then
                    dichiarate.AddRange(CapacitaScanner.RisoluzioniComuni.Where(Function(r) r >= minimo AndAlso r <= massimo))
                End If
            Next
            risultato.Risoluzioni = CapacitaScanner.FiltraRisoluzioni(dichiarate)
            Dim modi As List(Of String) = zona.Descendants(SpazioScan + "ColorMode").Select(Function(m) m.Value.Trim()).ToList()
            If modi.Contains("RGB24") OrElse modi.Contains("RGB48") Then risultato.Colori.Add("colori")
            If modi.Contains("Grayscale8") OrElse modi.Contains("Grayscale16") Then risultato.Colori.Add("grigi")
            If modi.Contains("BlackAndWhite1") Then risultato.Colori.Add("biancoenero")
            risultato.Alimentatore = xml.Descendants(SpazioScan + "Adf").Any()
            Return risultato
        Catch ex As Exception
            log.ScriviLog("ScannerRete.Capacita: " & ex.ToString())
            Return Nothing
        End Try
    End Function

    Public Shared Async Function Scansiona(scanner As DispositivoScanner, cartella As String, fase As Action(Of String)) As Task(Of List(Of String))
        Dim pagine As New List(Of String)()
        Try
            fase(TestiOcr.Componi(TestiOcr.FaseMiCollego, "nome", scanner.Nome))
            Dim capacita As XDocument = Await CapacitaAsync(scanner.Indirizzo, 15)
            If capacita Is Nothing Then Throw New ErroreScansione(TestiOcr.Componi(TestiOcr.ErrNonRispondeRete, "nome", scanner.Nome))

            Dim alimentatore As Boolean = ImpostazioniScanner.DaAlimentatore
            If alimentatore AndAlso Not capacita.Descendants(SpazioScan + "Adf").Any() Then
                fase(TestiOcr.FaseSenzaAlimentatore)
                alimentatore = False
            End If
            ' Un foglio A4, o quello che lo scanner permette (misure in trecentesimi di pollice).
            Dim zona As XElement = capacita.Descendants(SpazioScan + If(alimentatore, "Adf", "Platen")).FirstOrDefault()
            Dim larghezza As Integer = 2480
            Dim altezza As Integer = 3508
            If zona IsNot Nothing Then
                Dim massimaL As Integer, massimaA As Integer
                If Integer.TryParse(zona.Descendants(SpazioScan + "MaxWidth").Select(Function(x) x.Value).FirstOrDefault(), massimaL) AndAlso massimaL > 0 Then larghezza = Math.Min(larghezza, massimaL)
                If Integer.TryParse(zona.Descendants(SpazioScan + "MaxHeight").Select(Function(x) x.Value).FirstOrDefault(), massimaA) AndAlso massimaA > 0 Then altezza = Math.Min(altezza, massimaA)
            End If
            Dim colore As String
            Select Case ImpostazioniScanner.Colore
                Case "grigi" : colore = "Grayscale8"
                Case "biancoenero" : colore = "BlackAndWhite1"
                Case Else : colore = "RGB24"
            End Select
            ' La risoluzione scelta, o la più vicina tra quelle che lo scanner dichiara.
            Dim valoreRisoluzione As Integer = ImpostazioniScanner.Risoluzione
            If zona IsNot Nothing Then
                Dim dichiarate As List(Of Integer) = zona.Descendants(SpazioScan + "XResolution").Select(Function(x)
                                                                                                             Dim n As Integer
                                                                                                             Return If(Integer.TryParse(x.Value, n), n, 0)
                                                                                                         End Function).Where(Function(n) n > 0).Distinct().ToList()
                If dichiarate.Count > 0 AndAlso Not dichiarate.Contains(valoreRisoluzione) Then
                    Dim richiesta As Integer = valoreRisoluzione
                    valoreRisoluzione = dichiarate.OrderBy(Function(n) Math.Abs(n - richiesta)).First()
                End If
            End If
            Dim risoluzione As String = valoreRisoluzione.ToString()
            Dim impostazioni As New XDocument(New XDeclaration("1.0", "UTF-8", Nothing),
                New XElement(SpazioScan + "ScanSettings",
                    New XAttribute(XNamespace.Xmlns + "scan", SpazioScan.NamespaceName),
                    New XAttribute(XNamespace.Xmlns + "pwg", SpazioPwg.NamespaceName),
                    New XElement(SpazioPwg + "Version", "2.6"),
                    New XElement(SpazioPwg + "ScanRegions",
                        New XElement(SpazioPwg + "ScanRegion",
                            New XElement(SpazioPwg + "Height", altezza),
                            New XElement(SpazioPwg + "ContentRegionUnits", "escl:ThreeHundredthsOfInches"),
                            New XElement(SpazioPwg + "Width", larghezza),
                            New XElement(SpazioPwg + "XOffset", 0),
                            New XElement(SpazioPwg + "YOffset", 0))),
                    New XElement(SpazioPwg + "InputSource", If(alimentatore, "Feeder", "Platen")),
                    New XElement(SpazioScan + "ColorMode", colore),
                    New XElement(SpazioScan + "XResolution", risoluzione),
                    New XElement(SpazioScan + "YResolution", risoluzione),
                    New XElement(SpazioPwg + "DocumentFormat", "image/jpeg"),
                    New XElement(SpazioScan + "DocumentFormatExt", "image/jpeg")))

            Using client As HttpClient = NuovoClient(180)
                ' Prima di partire si aspetta che lo scanner sia pronto (riscaldamento, lavoro di prima) e si controlla l'alimentatore.
                Await AttendiProntoAsync(client, scanner.Indirizzo, alimentatore, fase)
                fase(If(alimentatore, TestiOcr.Componi(TestiOcr.FaseScansioneFoglio, "numero", "1"), TestiOcr.FaseScansione))
                Dim lavoro As String = ""
                Dim erroreLavoro As Runtime.ExceptionServices.ExceptionDispatchInfo = Nothing
                Try
                    Dim xmlImpostazioni As String = impostazioni.Declaration.ToString() & impostazioni.Root.ToString(SaveOptions.DisableFormatting)
                    Dim limiteAvvio As DateTime = DateTime.Now.AddSeconds(SecondiAttesaPronto)
                    Do
                        Using corpo As New StringContent(xmlImpostazioni, Encoding.UTF8, "text/xml")
                            Using risposta As HttpResponseMessage = Await client.PostAsync(scanner.Indirizzo & "/ScanJobs", corpo)
                                ' Occupato o in riscaldamento: si riprova, come fanno i programmi di scansione.
                                If risposta.StatusCode = HttpStatusCode.ServiceUnavailable Then
                                    If DateTime.Now > limiteAvvio Then Throw New ErroreScansione(TestiOcr.ErrOccupato)
                                    fase(TestiOcr.FaseScannerOccupato)
                                    Await Task.Delay(AttesaSuggerita(risposta, 2000))
                                    Continue Do
                                End If
                                If risposta.StatusCode = HttpStatusCode.Conflict Then Throw New ErroreScansione(TestiOcr.ErrReteNonParte)
                                If Not risposta.IsSuccessStatusCode OrElse risposta.Headers.Location Is Nothing Then
                                    Throw New ErroreScansione(TestiOcr.Componi(TestiOcr.ErrRifiutata, "errore", CInt(risposta.StatusCode).ToString()))
                                End If
                                Dim posizione As Uri = risposta.Headers.Location
                                lavoro = If(posizione.IsAbsoluteUri, posizione.ToString(), New Uri(New Uri(scanner.Indirizzo), posizione).ToString())
                                Exit Do
                            End Using
                        End Using
                    Loop
                    Do
                        Dim numero As Integer = pagine.Count + 1
                        Dim dati As Byte() = Nothing
                        Dim finito As Boolean = False
                        ' Il primo foglio può tardare parecchio (lampada da riscaldare, risoluzione alta): tre minuti; i successivi due.
                        Dim limitePagina As DateTime = DateTime.Now.AddSeconds(If(numero = 1, 180, 120))
                        Dim avvisatoRiscaldamento As Boolean = False
                        While DateTime.Now < limitePagina
                            Using risposta As HttpResponseMessage = Await client.GetAsync(lavoro.TrimEnd("/"c) & "/NextDocument")
                                If risposta.IsSuccessStatusCode Then
                                    dati = Await risposta.Content.ReadAsByteArrayAsync()
                                    Exit While
                                ElseIf risposta.StatusCode = HttpStatusCode.NotFound OrElse risposta.StatusCode = HttpStatusCode.Gone Then
                                    finito = True
                                    Exit While
                                ElseIf risposta.StatusCode = HttpStatusCode.ServiceUnavailable Then
                                    If numero = 1 AndAlso Not avvisatoRiscaldamento AndAlso Await InRiscaldamentoAsync(client, scanner.Indirizzo) Then
                                        avvisatoRiscaldamento = True
                                        fase(TestiOcr.FaseRiscaldamento)
                                    End If
                                    Await Task.Delay(AttesaSuggerita(risposta, 1000))
                                Else
                                    Throw New ErroreScansione(TestiOcr.Componi(TestiOcr.ErrInterrotta, "errore", CInt(risposta.StatusCode).ToString()))
                                End If
                            End Using
                        End While
                        If dati Is Nothing AndAlso Not finito AndAlso pagine.Count = 0 Then Throw New ErroreScansione(TestiOcr.ErrTempoScaduto)
                        If finito OrElse dati Is Nothing Then Exit Do
                        fase(If(alimentatore, TestiOcr.Componi(TestiOcr.FaseFoglioAcquisito, "numero", numero.ToString()), TestiOcr.FaseRicevoImmagine))
                        Dim percorso As String = Path.Combine(cartella, "pagina-" & numero.ToString() & ".jpg")
                        File.WriteAllBytes(percorso, dati)
                        pagine.Add(percorso)
                        If Not alimentatore Then Exit Do
                        fase(TestiOcr.Componi(TestiOcr.FaseScansioneFoglio, "numero", (numero + 1).ToString()))
                    Loop
                Catch exLavoro As Exception
                    erroreLavoro = Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(exLavoro)
                End Try
                ' Il lavoro si chiude sempre, anche dopo un errore: altrimenti lo scanner resta occupato per la scansione successiva.
                If lavoro <> "" Then
                    Try
                        Using risposta As HttpResponseMessage = Await client.DeleteAsync(lavoro)
                        End Using
                    Catch exChiusura As Exception
                        log.ScriviLog("ScannerRete.Scansiona (chiusura del lavoro): " & exChiusura.Message)
                    End Try
                End If
                If erroreLavoro IsNot Nothing Then erroreLavoro.Throw()
            End Using
            If pagine.Count = 0 Then Throw New ErroreScansione(If(alimentatore, TestiOcr.ErrAlimentatoreVuoto, TestiOcr.MsgNessunaImmagine))
        Catch exScansione As ErroreScansione
            Throw
        Catch ex As Exception
            log.ScriviLog("ScannerRete.Scansiona: " & ex.ToString())
            Throw New ErroreScansione(TestiOcr.Componi(TestiOcr.MsgScansioneNonRiuscita, "errore", ex.Message))
        End Try
        Return pagine
    End Function

    ' Quanto si aspetta uno scanner in riscaldamento o occupato, come fanno i programmi di scansione.
    Private Const SecondiAttesaPronto As Integer = 120

    ''' <summary>Il tempo indicato dallo scanner con Retry-After (tra uno e dieci secondi), oppure quello predefinito.</summary>
    Private Shared Function AttesaSuggerita(risposta As HttpResponseMessage, predefinito As Integer) As Integer
        Try
            If risposta.Headers.RetryAfter IsNot Nothing AndAlso risposta.Headers.RetryAfter.Delta.HasValue Then
                Return CInt(Math.Max(1000, Math.Min(10000, risposta.Headers.RetryAfter.Delta.Value.TotalMilliseconds)))
            End If
        Catch ex As Exception
            log.ScriviLog("ScannerRete.AttesaSuggerita: " & ex.Message)
        End Try
        Return predefinito
    End Function

    ''' <summary>Lo stato dello scanner (ScannerStatus): pwg:State e scan:AdfState. Nothing se lo scanner non lo dà.</summary>
    Private Shared Async Function LeggiStatoAsync(client As HttpClient, indirizzo As String) As Task(Of Tuple(Of String, String))
        Try
            Using risposta As HttpResponseMessage = Await client.GetAsync(indirizzo & "/ScannerStatus")
                If Not risposta.IsSuccessStatusCode Then Return Nothing
                Dim xml As XDocument = XDocument.Parse(Await risposta.Content.ReadAsStringAsync())
                Dim stato As String = If(xml.Descendants(SpazioPwg + "State").Select(Function(x) x.Value.Trim()).FirstOrDefault(), "")
                Dim alimentatore As String = If(xml.Descendants(SpazioScan + "AdfState").Select(Function(x) x.Value.Trim()).FirstOrDefault(), "")
                Return Tuple.Create(stato, alimentatore)
            End Using
        Catch ex As Exception
            log.ScriviLog("ScannerRete.LeggiStatoAsync: " & ex.Message)
            Return Nothing
        End Try
    End Function

    Private Shared Async Function InRiscaldamentoAsync(client As HttpClient, indirizzo As String) As Task(Of Boolean)
        Dim stato As Tuple(Of String, String) = Await LeggiStatoAsync(client, indirizzo)
        Return stato IsNot Nothing AndAlso String.Equals(stato.Item1, "Testing", StringComparison.OrdinalIgnoreCase)
    End Function

    ''' <summary>
    ''' Aspetta che lo scanner sia libero (Idle) per due minuti al massimo, dicendo se si sta riscaldando (Testing) o è occupato (Processing).
    ''' Con l'alimentatore controlla che ci siano fogli e che non siano inceppati. Se lo scanner non dà il suo stato si prosegue.
    ''' </summary>
    Private Shared Async Function AttendiProntoAsync(client As HttpClient, indirizzo As String, alimentatore As Boolean, fase As Action(Of String)) As Task
        Dim limite As DateTime = DateTime.Now.AddSeconds(SecondiAttesaPronto)
        Do
            Dim stato As Tuple(Of String, String) = Await LeggiStatoAsync(client, indirizzo)
            If stato Is Nothing Then Return
            Dim statoLibero As Boolean = stato.Item1 = "" OrElse String.Equals(stato.Item1, "Idle", StringComparison.OrdinalIgnoreCase)
            Dim statoFermo As Boolean = String.Equals(stato.Item1, "Stopped", StringComparison.OrdinalIgnoreCase)
            If alimentatore AndAlso (statoLibero OrElse statoFermo) Then
                Select Case stato.Item2
                    Case "ScannerAdfEmpty" : Throw New ErroreScansione(TestiOcr.ErrAlimentatoreVuoto)
                    Case "ScannerAdfJam", "ScannerAdfMispick", "ScannerAdfMultipickDetected" : Throw New ErroreScansione(TestiOcr.ErrFoglioInceppato)
                    Case "ScannerAdfHatchOpen", "ScannerAdfDoorOpen" : Throw New ErroreScansione(TestiOcr.ErrCoperchio)
                End Select
            End If
            Select Case stato.Item1.ToLowerInvariant()
                Case "idle", ""
                    Return
                Case "testing"
                    fase(TestiOcr.FaseRiscaldamento)
                Case "processing"
                    fase(TestiOcr.FaseScannerOccupato)
                Case "stopped"
                    Throw New ErroreScansione(TestiOcr.ErrNonParte)
                Case "down"
                    Throw New ErroreScansione(TestiOcr.ErrSpento)
                Case Else
                    fase(TestiOcr.FaseAttesaPronto)
            End Select
            If DateTime.Now > limite Then Throw New ErroreScansione(TestiOcr.ErrOccupato)
            Await Task.Delay(2000)
        Loop
    End Function

#End Region

End Class
