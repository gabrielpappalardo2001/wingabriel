Imports System
Imports System.IO
Imports System.Net
Imports System.Text
Imports System.Text.RegularExpressions
Imports System.Threading
Imports System.Threading.Tasks
Imports System.Windows.Forms
Imports Tesseract
Imports UglyToad.PdfPig

' Riconoscimento ottico dei caratteri per immagini e file PDF. Usa il sistema scelto nelle impostazioni (voce Riconoscimento caratteri):
' PaddleOCR con ONNX Runtime (predefinito, sul computer, riconosce anche titoli, paragrafi e tabelle), Tesseract (sul computer) o Gemini
' (intelligenza artificiale, se c'è la chiave).
Public Class CLSOcr

    Private Const NomeLinguaOcr As String = "ita"
    Private Const NomeFileLinguaOcr As String = "ita.traineddata"
    Private Const UrlDownloadLinguaOcr As String = "https://github.com/tesseract-ocr/tessdata_best/raw/main/ita.traineddata"

    Private Const IstruzioniGemini As String = TestiOcr.IstruzioniGemini

    Private Shared ReadOnly OggettoLock As New Object()

    Private ReadOnly PercorsoCartellaTessdata As String
    Private ReadOnly PercorsoFileLog As String

    ' La cartella dei log: con il programma installato (Programmi\WinGabriel) %LocalAppData%\WinGabriel\logs, con quello portatile logs
    ' nella cartella del programma. Lo stesso criterio di WGPercorsiApplicazione, che qui non si può usare.
    Private Shared Function CartellaLogApplicazione() As String
        Try
            Dim programma As String = AppDomain.CurrentDomain.BaseDirectory.TrimEnd("\"c)
            For Each cartella As Environment.SpecialFolder In New Environment.SpecialFolder() {Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86}
                If String.Equals(programma, Path.Combine(Environment.GetFolderPath(cartella), "WinGabriel").TrimEnd("\"c), StringComparison.OrdinalIgnoreCase) Then
                    Return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WinGabriel", "logs")
                End If
            Next
            Return Path.Combine(programma, "logs")
        Catch
            Return Path.Combine(Path.GetTempPath(), "WinGabriel")
        End Try
    End Function

    Public Sub New()
        Try
            ' la lingua di Tesseract è un modello di intelligenza artificiale: sta in models\tessdata (si scarica solo se Tesseract serve)
            PercorsoCartellaTessdata = Path.Combine(WGDb.WGPercorsiApplicazione.CartellaModelli(), "tessdata")
            PercorsoFileLog = Path.Combine(CartellaLogApplicazione(), "log.txt")
            ServicePointManager.SecurityProtocol = ServicePointManager.SecurityProtocol Or SecurityProtocolType.Tls12
        Catch ex As Exception
            ScriviLog("CLSOcr.New: " & ex.ToString())
        End Try
    End Sub

    ''' <summary>Le estensioni delle immagini da cui si può riconoscere il testo.</summary>
    Public Shared ReadOnly EstensioniImmagine As String() = {".png", ".jpg", ".jpeg", ".bmp", ".gif", ".tif", ".tiff", ".webp"}

    Public Shared Function EImmagine(percorso As String) As Boolean
        Try
            Return EstensioniImmagine.Contains(Path.GetExtension(If(percorso, "")).ToLowerInvariant())
        Catch
            Return False
        End Try
    End Function

#Region "Riconoscimento completo"

    ''' <summary>
    ''' Riconosce il testo di una o più immagini (le pagine di una scansione) con il sistema scelto nelle impostazioni. fase riceve le cose che
    ''' stanno succedendo, da mostrare nell'attesa. Il risultato ha il testo, l'HTML (con le tabelle) e l'eventuale errore da mostrare.
    ''' </summary>
    Public Async Function RiconosciAsync(percorsi As IList(Of String), Optional fase As Action(Of String) = Nothing) As Task(Of RisultatoOcr)
        Try
            Dim validi As List(Of String) = If(percorsi, New List(Of String)()).Where(Function(p) Not String.IsNullOrWhiteSpace(p) AndAlso File.Exists(p)).ToList()
            If validi.Count = 0 Then Return New RisultatoOcr With {.Errore = TestiOcr.ErrFileInesistente}
            Dim riporta As Action(Of String) = Sub(testo As String)
                                                   Try
                                                       If fase IsNot Nothing AndAlso Not String.IsNullOrWhiteSpace(testo) Then fase(Char.ToUpper(testo(0)) & testo.Substring(1))
                                                   Catch exFase As Exception
                                                       ScriviLog("CLSOcr.RiconosciAsync (fase): " & exFase.Message)
                                                   End Try
                                               End Sub
            ' I PDF hanno di solito il testo dentro: si legge quello, e solo se manca si riconoscono le immagini.
            If validi.Count = 1 AndAlso Path.GetExtension(validi(0)).Equals(".pdf", StringComparison.OrdinalIgnoreCase) Then
                riporta(TestiOcr.FaseLeggoPdf)
                Dim testoPdf As String = Await Task.Run(Function() EstraiTestoDaPdf(validi(0)))
                Return RisultatoDaTestoSemplice(testoPdf, ImpostazioniOcr.SistemaScelto())
            End If
            Dim sistema As SistemaOcr = ImpostazioniOcr.SistemaScelto()
            Select Case sistema
                Case SistemaOcr.Gemini
                    Return Await RiconosciConGeminiAsync(validi, riporta)
                Case SistemaOcr.Tesseract
                    Return Await Task.Run(Function() RiconosciConTesseract(validi, riporta))
                Case Else
                    Return Await Task.Run(Function() RiconosciConPaddle(validi, riporta))
            End Select
        Catch ex As Exception
            ScriviLog("CLSOcr.RiconosciAsync: " & ex.ToString())
            Return New RisultatoOcr With {.Errore = TestiOcr.Componi(TestiOcr.MsgRiconoscimentoNonRiuscito, "errore", ex.Message)}
        End Try
    End Function

    ''' <summary>Il testo della fase dopo l'indicazione della pagina: con la pagina davanti, la fase comincia con la minuscola.</summary>
    Friend Shared Function ConPrefisso(prefisso As String, fase As String) As String
        If String.IsNullOrEmpty(prefisso) OrElse String.IsNullOrEmpty(fase) Then Return If(prefisso, "") & If(fase, "")
        Return prefisso & Char.ToLower(fase(0)) & fase.Substring(1)
    End Function

    Private Shared Function PrefissoPagina(indice As Integer, totale As Integer) As String
        If totale <= 1 Then Return ""
        Return TestiOcr.Componi(TestiOcr.FasePaginaDi, "numero", (indice + 1).ToString(), "totale", totale.ToString())
    End Function

    Private Function RiconosciConPaddle(percorsi As List(Of String), fase As Action(Of String)) As RisultatoOcr
        Try
            If Not ModelliPaddle.Presenti() Then
                ModelliPaddle.AvviaScaricamento()
                Return New RisultatoOcr With {.ModelliInScaricamento = True, .SistemaUsato = SistemaOcr.PaddleOcr}
            End If
            Dim pagine As New List(Of List(Of ElementoOcr))()
            For i As Integer = 0 To percorsi.Count - 1
                Dim prefisso As String = PrefissoPagina(i, percorsi.Count)
                If fase IsNot Nothing Then fase(ConPrefisso(prefisso, TestiOcr.FaseCaricoImmagine))
                Dim immagine As ImmagineOcr = ImmagineOcr.DaFile(percorsi(i))
                If immagine Is Nothing Then
                    pagine.Add(New List(Of ElementoOcr)())
                    Continue For
                End If
                pagine.Add(MotorePaddle.RiconosciPagina(immagine, fase, prefisso))
            Next
            Dim risultato As RisultatoOcr = ComposizioneOcr.Componi(pagine)
            risultato.SistemaUsato = SistemaOcr.PaddleOcr
            Return risultato
        Catch ex As Exception
            ScriviLog("CLSOcr.RiconosciConPaddle: " & ex.ToString())
            Return New RisultatoOcr With {.Errore = TestiOcr.Componi(TestiOcr.ErrPaddle, "errore", ex.Message), .SistemaUsato = SistemaOcr.PaddleOcr}
        End Try
    End Function

    Private Function RiconosciConTesseract(percorsi As List(Of String), fase As Action(Of String)) As RisultatoOcr
        Try
            If Not ModelloTesseractPronto(avviaScaricamento:=True) Then
                Return New RisultatoOcr With {.ModelliInScaricamento = True, .SistemaUsato = SistemaOcr.Tesseract}
            End If
            Dim pagine As New List(Of List(Of ElementoOcr))()
            For i As Integer = 0 To percorsi.Count - 1
                If fase IsNot Nothing Then fase(ConPrefisso(PrefissoPagina(i, percorsi.Count), TestiOcr.FaseTesseract))
                pagine.Add(ParagrafiDaTesto(TestoConTesseract(percorsi(i))))
            Next
            Dim risultato As RisultatoOcr = ComposizioneOcr.Componi(pagine)
            risultato.SistemaUsato = SistemaOcr.Tesseract
            Return risultato
        Catch ex As Exception
            ScriviLog("CLSOcr.RiconosciConTesseract: " & ex.ToString())
            Return New RisultatoOcr With {.Errore = TestiOcr.Componi(TestiOcr.ErrTesseract, "errore", ex.Message), .SistemaUsato = SistemaOcr.Tesseract}
        End Try
    End Function

    Private Async Function RiconosciConGeminiAsync(percorsi As List(Of String), fase As Action(Of String)) As Task(Of RisultatoOcr)
        Try
            Dim pagine As New List(Of List(Of ElementoOcr))()
            For i As Integer = 0 To percorsi.Count - 1
                If fase IsNot Nothing Then fase(ConPrefisso(PrefissoPagina(i, percorsi.Count), TestiOcr.FaseGemini))
                Dim risposta As Tuple(Of String, String) = Await wgcontrols.WGAi.OttieniRispostaAsync(IstruzioniGemini, New List(Of String) From {percorsi(i)},
                                                                                                      wgcontrols.WGAi.ProviderAi.Gemini, Nothing, True)
                If risposta Is Nothing OrElse String.IsNullOrWhiteSpace(risposta.Item1) Then
                    Dim motivo As String = If(risposta IsNot Nothing AndAlso Not String.IsNullOrWhiteSpace(risposta.Item2), risposta.Item2, TestiOcr.ErrGeminiMuto)
                    Return New RisultatoOcr With {.Errore = TestiOcr.Componi(TestiOcr.ErrGemini, "errore", motivo), .SistemaUsato = SistemaOcr.Gemini}
                End If
                Dim html As String = PulisciHtmlGemini(risposta.Item1)
                Dim testo As String = TestoDaHtml(html)
                Dim elementi As New List(Of ElementoOcr)()
                If testo <> "" Then elementi.Add(New ElementoOcr With {.Tipo = ElementoOcr.TipoElemento.HtmlLibero, .Html = html, .Testo = testo})
                pagine.Add(elementi)
            Next
            Dim risultato As RisultatoOcr = ComposizioneOcr.Componi(pagine)
            risultato.SistemaUsato = SistemaOcr.Gemini
            Return risultato
        Catch ex As Exception
            ScriviLog("CLSOcr.RiconosciConGeminiAsync: " & ex.ToString())
            Return New RisultatoOcr With {.Errore = TestiOcr.Componi(TestiOcr.ErrGemini, "errore", ex.Message), .SistemaUsato = SistemaOcr.Gemini}
        End Try
    End Function

    ''' <summary>Toglie dalla risposta di Gemini i blocchi di codice e quello che sta fuori dal corpo; un testo senza marcatori diventa paragrafi.</summary>
    Private Function PulisciHtmlGemini(risposta As String) As String
        Try
            Dim html As String = risposta.Trim()
            html = Regex.Replace(html, "^```[a-zA-Z]*\s*", "")
            html = Regex.Replace(html, "\s*```\s*$", "")
            Dim corpo As Match = Regex.Match(html, "<body[^>]*>(.*)</body>", RegexOptions.IgnoreCase Or RegexOptions.Singleline)
            If corpo.Success Then html = corpo.Groups(1).Value
            html = Regex.Replace(html, "<(script|style|head)[^>]*>.*?</\1>", "", RegexOptions.IgnoreCase Or RegexOptions.Singleline)
            If Not Regex.IsMatch(html, "<(p|h[1-6]|table|ul|ol|div|br)\b", RegexOptions.IgnoreCase) Then
                Dim sb As New StringBuilder()
                For Each paragrafo As String In Regex.Split(html, "\r?\n\s*\r?\n")
                    If paragrafo.Trim() <> "" Then sb.Append("<p>").Append(WebUtility.HtmlEncode(paragrafo.Trim())).Append("</p>")
                Next
                html = sb.ToString()
            End If
            Return html.Trim()
        Catch ex As Exception
            ScriviLog("CLSOcr.PulisciHtmlGemini: " & ex.Message)
            Return risposta
        End Try
    End Function

    ''' <summary>Il testo semplice di un frammento HTML: un paragrafo, un titolo o una riga di tabella per riga, celle separate da tabulazione.</summary>
    Private Function TestoDaHtml(html As String) As String
        Try
            Dim t As String = html
            t = Regex.Replace(t, "</t[dh]>\s*<t[dh][^>]*>", vbTab, RegexOptions.IgnoreCase)
            t = Regex.Replace(t, "<br\s*/?>", vbCrLf, RegexOptions.IgnoreCase)
            t = Regex.Replace(t, "</(p|h[1-6]|tr|li|div|table|caption)>", vbCrLf, RegexOptions.IgnoreCase)
            t = Regex.Replace(t, "<[^>]+>", "")
            t = WebUtility.HtmlDecode(t)
            Dim righe As IEnumerable(Of String) = t.Replace(vbCrLf, vbLf).Split(ChrW(10)).Select(Function(r) r.Trim(" "c, ChrW(160))).Where(Function(r) r <> "")
            Return String.Join(vbCrLf, righe)
        Catch ex As Exception
            ScriviLog("CLSOcr.TestoDaHtml: " & ex.Message)
            Return Regex.Replace(If(html, ""), "<[^>]+>", " ").Trim()
        End Try
    End Function

    ''' <summary>Divide un testo semplice (Tesseract, PDF) in paragrafi: le righe vuote separano i paragrafi, le altre si uniscono.</summary>
    Private Shared Function ParagrafiDaTesto(testo As String) As List(Of ElementoOcr)
        Dim elementi As New List(Of ElementoOcr)()
        Try
            If String.IsNullOrWhiteSpace(testo) Then Return elementi
            For Each blocco As String In Regex.Split(testo.Replace(vbCrLf, vbLf).Replace(vbCr, vbLf), "\n\s*\n")
                Dim sb As New StringBuilder()
                For Each riga As String In blocco.Split(ChrW(10))
                    Dim pezzo As String = riga.Trim()
                    If pezzo = "" Then Continue For
                    If sb.Length > 1 AndAlso sb(sb.Length - 1) = "-"c AndAlso Char.IsLetter(sb(sb.Length - 2)) AndAlso Char.IsLower(pezzo(0)) Then
                        sb.Length -= 1
                        sb.Append(pezzo)
                    ElseIf sb.Length > 0 Then
                        sb.Append(" "c).Append(pezzo)
                    Else
                        sb.Append(pezzo)
                    End If
                Next
                If sb.Length > 0 Then elementi.Add(ElementoOcr.Paragrafo(sb.ToString()))
            Next
        Catch ex As Exception
            Call New wgcontrols.Logger().ScriviLog("CLSOcr.ParagrafiDaTesto: " & ex.Message)
        End Try
        Return elementi
    End Function

    Private Shared Function RisultatoDaTestoSemplice(testo As String, sistema As SistemaOcr) As RisultatoOcr
        Dim risultato As RisultatoOcr = ComposizioneOcr.Componi(New List(Of List(Of ElementoOcr)) From {ParagrafiDaTesto(testo)})
        risultato.SistemaUsato = sistema
        Return risultato
    End Function

    ''' <summary>
    ''' Salva il risultato come documento Word (serve quando ci sono tabelle). Restituisce il percorso usato: quello indicato o, se esiste già,
    ''' lo stesso nome con un numero. Vuoto se non è riuscito.
    ''' </summary>
    Public Shared Function SalvaComeDocumentoWord(risultato As RisultatoOcr, percorsoDesiderato As String) As String
        Try
            If risultato Is Nothing OrElse String.IsNullOrWhiteSpace(percorsoDesiderato) Then Return ""
            Dim cartella As String = Path.GetDirectoryName(percorsoDesiderato)
            Dim nome As String = Path.GetFileNameWithoutExtension(percorsoDesiderato)
            Directory.CreateDirectory(cartella)
            Dim destinazione As String = Path.Combine(cartella, nome & ".docx")
            Dim n As Integer = 2
            While File.Exists(destinazione)
                destinazione = Path.Combine(cartella, nome & " (" & n.ToString() & ").docx")
                n += 1
            End While
            Dim html As String = ComposizioneOcr.DocumentoHtml(risultato.Html, nome)
            If wgcontrols.WGWord.SalvaHtmlComeDocumento(html, destinazione) Then Return destinazione
            Return ""
        Catch ex As Exception
            Call New wgcontrols.Logger().ScriviLog("CLSOcr.SalvaComeDocumentoWord: " & ex.ToString())
            Return ""
        End Try
    End Function

#End Region

#Region "Funzioni di sempre"

    Public Function EstraiTesto(percorsoFile As String) As String
        Try
            If String.IsNullOrWhiteSpace(percorsoFile) Then
                Return String.Empty
            End If

            If Not File.Exists(percorsoFile) Then
                Return String.Empty
            End If

            Dim estensione As String = Path.GetExtension(percorsoFile).ToLowerInvariant()

            If estensione = ".pdf" Then
                Return EstraiTestoDaPdf(percorsoFile)
            End If

            Return EstraiTestoDaImmagine(percorsoFile)
        Catch ex As Exception
            ScriviLog("CLSOcr.EstraiTesto: " & ex.ToString())
            Return String.Empty
        End Try
    End Function

    ''' <summary>Il testo di un'immagine con il sistema scelto nelle impostazioni (si può chiamare da qualunque filo).</summary>
    Public Function EstraiTestoDaImmagine(percorsoImmagine As String) As String
        Try
            If String.IsNullOrWhiteSpace(percorsoImmagine) OrElse Not File.Exists(percorsoImmagine) Then
                Return String.Empty
            End If
            Dim risultato As RisultatoOcr = Task.Run(Function() RiconosciAsync(New List(Of String) From {percorsoImmagine})).GetAwaiter().GetResult()
            If risultato Is Nothing Then Return String.Empty
            Return If(risultato.Testo, String.Empty)
        Catch ex As Exception
            ScriviLog("CLSOcr.EstraiTestoDaImmagine: " & ex.ToString())
            Return String.Empty
        End Try
    End Function

    ''' <summary>Il testo di un'immagine letto da Tesseract.</summary>
    Private Function TestoConTesseract(percorsoImmagine As String) As String
        Dim testoRilevato As String = String.Empty
        Try
            If String.IsNullOrWhiteSpace(percorsoImmagine) OrElse Not File.Exists(percorsoImmagine) Then
                Return String.Empty
            End If

            If Not ModelloTesseractPronto(avviaScaricamento:=True) Then Return String.Empty

            Using motoreOcr As New TesseractEngine(PercorsoCartellaTessdata, NomeLinguaOcr, EngineMode.Default)
                Using immaginePix As Pix = Pix.LoadFromFile(percorsoImmagine)
                    Using paginaOcr As Tesseract.Page = motoreOcr.Process(immaginePix)
                        testoRilevato = paginaOcr.GetText()
                    End Using
                End Using
            End Using
        Catch ex As Exception
            ScriviLog("CLSOcr.TestoConTesseract: " & ex.ToString())
            testoRilevato = String.Empty
        End Try
        Return testoRilevato
    End Function

    Public Function EstraiTestoDaPdf(percorsoPdf As String) As String
        Dim generatoreTesto As New StringBuilder()
        Try
            If String.IsNullOrWhiteSpace(percorsoPdf) OrElse Not File.Exists(percorsoPdf) Then
                Return String.Empty
            End If

            Using documentoPdf As PdfDocument = PdfDocument.Open(percorsoPdf)
                For Each paginaPdf In documentoPdf.GetPages()
                    Try
                        generatoreTesto.AppendLine(paginaPdf.Text)
                    Catch exPagina As Exception
                        ScriviLog("CLSOcr.EstraiTestoDaPdf pagina: " & exPagina.ToString())
                    End Try
                Next
            End Using

            If String.IsNullOrWhiteSpace(generatoreTesto.ToString()) Then
                Return EstraiTestoDaPdfConOcr(percorsoPdf)
            End If
        Catch ex As Exception
            ScriviLog("CLSOcr.EstraiTestoDaPdf: " & ex.ToString())
            Try
                Return EstraiTestoDaPdfConOcr(percorsoPdf)
            Catch exOcr As Exception
                ScriviLog("CLSOcr.EstraiTestoDaPdf fallback ocr: " & exOcr.ToString())
                Return String.Empty
            End Try
        End Try
        Return generatoreTesto.ToString()
    End Function

    Private Function EstraiTestoDaPdfConOcr(percorsoPdf As String) As String
        Dim generatoreTesto As New StringBuilder()
        Dim cartellaTemporanea As String = String.Empty
        Try
            cartellaTemporanea = Path.Combine(Path.GetTempPath(), "CLSOcr_" & Guid.NewGuid().ToString("N"))
            Directory.CreateDirectory(cartellaTemporanea)

            Using documentoPdf As PdfDocument = PdfDocument.Open(percorsoPdf)
                Dim numeroPagina As Integer = 0
                For Each paginaPdf In documentoPdf.GetPages()
                    numeroPagina += 1
                    Try
                        Dim immagini = paginaPdf.GetImages()
                        For Each immaginePdf In immagini
                            Try
                                Dim bytesImmagine As Byte() = Nothing
                                Dim datiPng As Byte() = Nothing

                                If immaginePdf.TryGetPng(datiPng) Then
                                    bytesImmagine = datiPng
                                Else
                                    Dim memoriaImmagine As Memory(Of Byte) = Nothing
                                    If immaginePdf.TryGetBytesAsMemory(memoriaImmagine) Then
                                        bytesImmagine = memoriaImmagine.ToArray()
                                    End If
                                End If

                                If bytesImmagine Is Nothing OrElse bytesImmagine.Length = 0 Then Continue For

                                Dim percorsoImmagineTemp As String = Path.Combine(cartellaTemporanea, "pagina" & numeroPagina.ToString() & "_" & Guid.NewGuid().ToString("N") & ".png")
                                File.WriteAllBytes(percorsoImmagineTemp, bytesImmagine)

                                Dim testoPagina As String = EstraiTestoDaImmagine(percorsoImmagineTemp)
                                If Not String.IsNullOrWhiteSpace(testoPagina) Then
                                    generatoreTesto.AppendLine(testoPagina)
                                End If
                            Catch exImmagine As Exception
                                ScriviLog("CLSOcr.EstraiTestoDaPdfConOcr immagine pagina " & numeroPagina.ToString() & ": " & exImmagine.ToString())
                            End Try
                        Next
                    Catch exPagina As Exception
                        ScriviLog("CLSOcr.EstraiTestoDaPdfConOcr pagina " & numeroPagina.ToString() & ": " & exPagina.ToString())
                    End Try
                Next
            End Using
        Catch ex As Exception
            ScriviLog("CLSOcr.EstraiTestoDaPdfConOcr: " & ex.ToString())
        Finally
            Try
                If Not String.IsNullOrWhiteSpace(cartellaTemporanea) AndAlso Directory.Exists(cartellaTemporanea) Then
                    Directory.Delete(cartellaTemporanea, True)
                End If
            Catch exPulizia As Exception
                ScriviLog("CLSOcr.EstraiTestoDaPdfConOcr pulizia: " & exPulizia.ToString())
            End Try
        End Try
        Return generatoreTesto.ToString()
    End Function

#End Region

#Region "Modello di Tesseract"

    Private Sub AssicuraCartellaTessdata()
        Try
            If Not Directory.Exists(PercorsoCartellaTessdata) Then
                Directory.CreateDirectory(PercorsoCartellaTessdata)
            End If
        Catch ex As Exception
            ScriviLog("CLSOcr.AssicuraCartellaTessdata: " & ex.ToString())
        End Try
    End Sub

    ' La lingua italiana di Tesseract è un modello: se manca la scarica il centro di controllo, senza attese. Qui si risponde subito: vero
    ' se il modello c'è, falso se manca (e, se richiesto, è partito lo scaricamento con l'avviso all'utente).
    ' Il modello italiano di Tesseract (tessdata_best, ramo principale): si scarica e si aggiorna con AggiornamentoModelli.
    Friend Shared Function GruppoTesseract() As wgcontrols.GruppoModelli
        Dim cartella As String = Path.Combine(WGDb.WGPercorsiApplicazione.CartellaModelli(), "tessdata")
        Return New wgcontrols.GruppoModelli With {
            .Chiave = "ocr-italiano",
            .Descrizione = TestiOcr.ModelloTesseractDescrizione,
            .CartellaDestinazione = cartella,
            .Elementi = Function() New List(Of wgcontrols.ElementoModello) From {
                New wgcontrols.ElementoModello With {.Indirizzo = UrlDownloadLinguaOcr, .NomeFile = NomeFileLinguaOcr, .DimensioneMinima = 1000000L}},
            .Installato = Function() File.Exists(Path.Combine(cartella, NomeFileLinguaOcr))}
    End Function

    Friend Function ModelloTesseractPronto(avviaScaricamento As Boolean) As Boolean
        Try
            Dim percorsoFileLingua As String = Path.Combine(PercorsoCartellaTessdata, NomeFileLinguaOcr)
            If File.Exists(percorsoFileLingua) AndAlso New FileInfo(percorsoFileLingua).Length > 0 Then Return True
            If Not avviaScaricamento Then Return False

            AssicuraCartellaTessdata()
            Dim centro As wgcontrols.WGCentroDiControllo = wgcontrols.WGCentroDiControllo.GetInstance()
            Dim gruppo As wgcontrols.GruppoModelli = GruppoTesseract()
            wgcontrols.AggiornamentoModelli.Scarica(gruppo, gruppo.Elementi.Invoke(),
                Sub(esito As String)
                    If esito = "" Then centro.AvvisaUtente(TestiOcr.ModelloTesseractPronto)
                End Sub, TestiOcr.ModelloTesseractAssente)
            Return False
        Catch ex As Exception
            ScriviLog("CLSOcr.ModelloTesseractPronto: " & ex.ToString())
            Return False
        End Try
    End Function

#End Region

    Private Sub ScriviLog(messaggio As String)
        Try
            SyncLock OggettoLock
                Try
                    Dim cartellaLog As String = Path.GetDirectoryName(PercorsoFileLog)
                    If Not String.IsNullOrWhiteSpace(cartellaLog) AndAlso Not Directory.Exists(cartellaLog) Then
                        Directory.CreateDirectory(cartellaLog)
                    End If

                    Dim riga As String = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") & " - " & messaggio & Environment.NewLine
                    File.AppendAllText(PercorsoFileLog, riga, Encoding.UTF8)
                Catch
                End Try
            End SyncLock
        Catch
        End Try
    End Sub

End Class
