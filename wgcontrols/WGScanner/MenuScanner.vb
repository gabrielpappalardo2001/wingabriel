Imports WGOcr
Imports System.IO
Imports wgcontrols

''' <summary>
''' Il menu Scanner: Nuova scansione (la prima voce) e Configurazione. La scansione si segue nell'attesa, che dice cosa sta succedendo; alla
''' fine si sceglie se riconoscere il testo (con il sistema scelto nelle impostazioni, Riconoscimento caratteri), salvare l'immagine o fare
''' un'altra scansione, che si aggiunge in coda a quelle già fatte: salvataggio e riconoscimento usano tutte le pagine, nell'ordine di arrivo.
''' </summary>
Public Class MenuScanner

    Private Shared ReadOnly log As New Logger()

    Private _menu As WGMenu
    Private _campoTesto As WGCampo
    Private _editor As Global.WGFileManager.editor
    ' Lo scanner dell'ultima scansione: le scansioni aggiunte dal menu della scansione si fanno con lo stesso.
    Private _scanner As DispositivoScanner
    ' La cartella in cui va il risultato quando la scansione parte da una materia della scuola; vuota per la scansione di sempre.
    Private _cartellaDestinazione As String = ""

    ''' <summary>
    ''' La scansione per una cartella (le materie della scuola): parte subito, il testo riconosciuto diventa sempre un documento Word salvato
    ''' nella cartella e aperto in modifica nell'editor, e anche le immagini si salvano lì.
    ''' </summary>
    Public Sub AvviaNellaCartella(cartella As String)
        Try
            _cartellaDestinazione = If(cartella, "")
            NuovaScansione()
        Catch ex As Exception
            log.ScriviLog("MenuScanner.AvviaNellaCartella: " & ex.ToString())
        End Try
    End Sub

    Private Function CartellaSalvataggio() As String
        If _cartellaDestinazione <> "" Then Return _cartellaDestinazione
        Return ImpostazioniScanner.Cartella
    End Function

    Public Sub Avvia()
        Try
            _menu = New WGMenu()
            _menu.aggiungi(TestiOcr.MenuNuovaScansione, Sub() NuovaScansione())
            _menu.aggiungi(TestiOcr.MenuConfigurazione, Sub() ConfigurazioneScanner.Mostra())
            _menu.avvia("Scanner")
        Catch ex As Exception
            log.ScriviLog("MenuScanner.Avvia: " & ex.ToString())
        End Try
    End Sub

    Private Async Sub NuovaScansione()
        Try
            Dim scanner As DispositivoScanner = ImpostazioniScanner.ScannerPredefinito()
            If scanner IsNot Nothing Then
                Await ScansionaAsync(scanner)
                Return
            End If
            ' Nessuno scanner scelto: se ce n'è uno solo si usa quello; altrimenti si sceglie dall'elenco, che in fondo ha anche
            ' la voce per aggiungere uno scanner in rete con l'indirizzo (c'è anche quando non si è trovato niente).
            Dim elenco As List(Of DispositivoScanner) = Await WGProcessoInCorso.EseguiAsync(TestiOcr.AttesaCercoScanner, Function() GestoreScanner.ElencaTuttiAsync())
            Dim continua As Action(Of DispositivoScanner) = Async Sub(scelto As DispositivoScanner)
                                                                Try
                                                                    Await ScansionaAsync(scelto)
                                                                Catch exScelta As Exception
                                                                    log.ScriviLog("MenuScanner.NuovaScansione (scelta): " & exScelta.ToString())
                                                                End Try
                                                            End Sub
            If elenco.Count = 1 Then
                ConfigurazioneScanner.ImpostaEContinua(elenco(0), continua)
                Return
            End If
            ConfigurazioneScanner.ScegliDaElenco(elenco, continua)
        Catch ex As Exception
            log.ScriviLog("MenuScanner.NuovaScansione: " & ex.ToString())
            Messaggio(TestiOcr.Componi(TestiOcr.MsgScansioneNonRiuscita, "errore", ex.Message))
        End Try
    End Sub

    Private Async Function ScansionaAsync(scanner As DispositivoScanner) As Task
        Dim cartella As String = ""
        Try
            _scanner = scanner
            cartella = GestoreScanner.NuovaCartellaLavoro()
            Dim lavoro As String = cartella
            Dim pagine As List(Of String) = Await WGProcessoInCorso.EseguiConFasiAsync(TestiOcr.AttesaPreparoScansione,
                                                Function(fase As Action(Of String)) GestoreScanner.ScansionaAsync(scanner, lavoro, fase))
            If pagine Is Nothing OrElse pagine.Count = 0 Then
                GestoreScanner.TogliCartellaLavoro(cartella)
                Messaggio(TestiOcr.MsgNessunaImmagine)
                Return
            End If
            MostraScansione(pagine, cartella)
        Catch exScansione As ErroreScansione
            GestoreScanner.TogliCartellaLavoro(cartella)
            Messaggio(exScansione.Message)
        Catch ex As Exception
            log.ScriviLog("MenuScanner.ScansionaAsync: " & ex.ToString())
            GestoreScanner.TogliCartellaLavoro(cartella)
            Messaggio(TestiOcr.Componi(TestiOcr.MsgScansioneNonRiuscita, "errore", ex.Message))
        End Try
    End Function

    ''' <summary>Lo stato del menu di una scansione: quando il menu si sostituisce con quello che ha anche le pagine nuove, la cartella resta.</summary>
    Private NotInheritable Class StatoScansione
        Public Menu As WGMenu
        Public Sostituito As Boolean
        Public Aggiunte As Integer
    End Class

    ''' <summary>
    ''' Dopo la scansione: riconoscere il testo, salvare l'immagine o fare un'altra scansione da aggiungere. Il menu resta aperto per fare anche
    ''' le altre cose; con Esc si chiude.
    ''' </summary>
    Private Sub MostraScansione(pagine As List(Of String), cartella As String, Optional aggiunte As Integer = 0)
        Try
            Dim stato As New StatoScansione With {.Aggiunte = aggiunte}
            Dim menu As New WGMenu()
            stato.Menu = menu
            menu.aggiungi(TestiOcr.MenuRiconosci, Sub() RiconosciTesto(pagine))
            menu.aggiungi(If(pagine.Count = 1, TestiOcr.MenuSalvaUna, TestiOcr.MenuSalvaPiu), Sub() SalvaImmagini(pagine))
            menu.aggiungi(TestiOcr.MenuNuovaScansione, Sub() AggiungiScansione(pagine, cartella, stato))
            AddHandler menu.abbandonato, Sub(mittente As Object, e As EventArgs)
                                             If Not stato.Sostituito Then GestoreScanner.TogliCartellaLavoro(cartella)
                                         End Sub
            menu.avvia(If(pagine.Count = 1, TestiOcr.TitoloScansioneUna, TestiOcr.Componi(TestiOcr.TitoloScansionePiu, "numero", pagine.Count.ToString())))
        Catch ex As Exception
            log.ScriviLog("MenuScanner.MostraScansione: " & ex.ToString())
        End Try
    End Sub

    ''' <summary>
    ''' Un'altra scansione con lo stesso scanner: le pagine nuove vanno in coda a quelle di prima, in una sottocartella propria (ogni scansione
    ''' numera le sue pagine da 1). Il menu si sostituisce con uno nuovo che ha tutte le pagine nel titolo.
    ''' </summary>
    Private Async Sub AggiungiScansione(pagine As List(Of String), cartella As String, stato As StatoScansione)
        Dim sottocartella As String = ""
        Try
            Dim scanner As DispositivoScanner = _scanner
            If scanner Is Nothing Then scanner = ImpostazioniScanner.ScannerPredefinito()
            If scanner Is Nothing Then
                Messaggio(TestiOcr.MsgNessunoScanner)
                Return
            End If
            sottocartella = Path.Combine(cartella, "scansione-" & (stato.Aggiunte + 2).ToString())
            Directory.CreateDirectory(sottocartella)
            Dim lavoro As String = sottocartella
            Dim nuove As List(Of String) = Await WGProcessoInCorso.EseguiConFasiAsync(TestiOcr.AttesaPreparoScansione,
                                                Function(fase As Action(Of String)) GestoreScanner.ScansionaAsync(scanner, lavoro, fase))
            If nuove Is Nothing OrElse nuove.Count = 0 Then
                GestoreScanner.TogliCartellaLavoro(sottocartella)
                Messaggio(TestiOcr.MsgNessunaImmagine)
                Return
            End If
            Dim tutte As New List(Of String)(pagine)
            tutte.AddRange(nuove)
            stato.Sostituito = True
            MostraScansione(tutte, cartella, stato.Aggiunte + 1)
            Try
                stato.Menu.chiudi()
            Catch exChiudi As Exception
                log.ScriviLog("MenuScanner.AggiungiScansione (chiusura del menu di prima): " & exChiudi.ToString())
            End Try
        Catch exScansione As ErroreScansione
            GestoreScanner.TogliCartellaLavoro(sottocartella)
            Messaggio(exScansione.Message)
        Catch ex As Exception
            log.ScriviLog("MenuScanner.AggiungiScansione: " & ex.ToString())
            GestoreScanner.TogliCartellaLavoro(sottocartella)
            Messaggio(TestiOcr.Componi(TestiOcr.MsgScansioneNonRiuscita, "errore", ex.Message))
        End Try
    End Sub

    Private Async Sub RiconosciTesto(pagine As List(Of String))
        Try
            Dim ocr As New Global.WGOcr.CLSOcr()
            Dim risultato As Global.WGOcr.RisultatoOcr = Await WGProcessoInCorso.EseguiConFasiAsync(TestiOcr.AttesaRiconosco,
                                                            Function(fase As Action(Of String)) ocr.RiconosciAsync(pagine, fase))
            If risultato Is Nothing OrElse risultato.ModelliInScaricamento Then Return
            If risultato.Errore <> "" Then
                Messaggio(risultato.Errore)
                Return
            End If
            If Not risultato.HaTesto Then
                Messaggio(TestiOcr.MsgNessunTestoScansione)
                Return
            End If
            Dim nome As String = "Scansione " & DateTime.Now.ToString("yyyy-MM-dd HH.mm")
            If _cartellaDestinazione <> "" Then
                ' Dalla materia: sempre un documento Word nella cartella della materia, aperto in modifica.
                If String.IsNullOrWhiteSpace(risultato.Html) Then risultato.Html = HtmlDaTesto(risultato.Testo)
                Dim destinazione As String = _cartellaDestinazione
                Dim creato As String = Await WGProcessoInCorso.EseguiAsync(TestiOcr.AttesaDocumentoWord,
                                                Function() Task.Run(Function() Global.WGOcr.CLSOcr.SalvaComeDocumentoWord(risultato, Path.Combine(destinazione, nome))))
                If creato = "" Then
                    Messaggio(TestiOcr.MsgWordNonRiuscito)
                    MostraTesto(nome, risultato.Testo)
                    Return
                End If
                _editor = New Global.WGFileManager.editor()
                _editor.ApriInModifica(creato)
                Return
            End If
            If risultato.HaTabelle Then
                ' Con le tabelle il testo va in un documento Word, che si apre nell'editor.
                Dim cartella As String = CartellaSalvataggio()
                Dim documento As String = Await WGProcessoInCorso.EseguiAsync(TestiOcr.AttesaDocumentoWord,
                                                Function() Task.Run(Function() Global.WGOcr.CLSOcr.SalvaComeDocumentoWord(risultato, Path.Combine(cartella, nome))))
                If documento = "" Then
                    Messaggio(TestiOcr.MsgWordNonRiuscito)
                    MostraTesto(nome, risultato.Testo)
                    Return
                End If
                _editor = New Global.WGFileManager.editor()
                _editor.avvia(documento)
                Return
            End If
            MostraTesto(TestiOcr.TitoloTestoScansione, risultato.Testo)
        Catch ex As Exception
            log.ScriviLog("MenuScanner.RiconosciTesto: " & ex.ToString())
            Messaggio(TestiOcr.Componi(TestiOcr.MsgRiconoscimentoNonRiuscito, "errore", ex.Message))
        End Try
    End Sub

    ' Il testo semplice in paragrafi HTML, per il documento Word quando il riconoscimento non ha dato l'HTML.
    Private Shared Function HtmlDaTesto(testo As String) As String
        Dim sb As New System.Text.StringBuilder()
        Try
            For Each riga As String In If(testo, "").Replace(vbCrLf, vbLf).Split(ChrW(10))
                sb.Append("<p>").Append(System.Net.WebUtility.HtmlEncode(riga)).Append("</p>")
            Next
        Catch ex As Exception
            log.ScriviLog("MenuScanner.HtmlDaTesto: " & ex.ToString())
        End Try
        Return sb.ToString()
    End Function

    Private Sub MostraTesto(titolo As String, testo As String)
        Try
            _campoTesto = New WGCampo()
            _campoTesto.init(titolo, testo, True, True, False, False)
            _campoTesto.avvia()
        Catch ex As Exception
            log.ScriviLog("MenuScanner.MostraTesto: " & ex.ToString())
        End Try
    End Sub

    Private Sub SalvaImmagini(pagine As List(Of String))
        Try
            Dim predefinito As String = "Scansione " & DateTime.Now.ToString("yyyy-MM-dd HH.mm")
            AiutoRevisione.ChiediTesto(TestiOcr.CampoNomeScansione, predefinito,
                Async Sub(testo As String)
                    Try
                        Dim nome As String = NomeFileSicuro(testo)
                        If nome = "" Then nome = predefinito
                        Dim cartella As String = CartellaSalvataggio()
                        Dim creati As List(Of String) = Await WGProcessoInCorso.EseguiAsync(TestiOcr.AttesaSalvo,
                                                            Function() Task.Run(Function() GestoreScanner.SalvaPagine(pagine, cartella, nome)))
                        If creati.Count = 1 Then
                            Messaggio(TestiOcr.Componi(TestiOcr.MsgScansioneSalvata, "percorso", creati(0)))
                        Else
                            Messaggio(TestiOcr.Componi(TestiOcr.MsgImmaginiSalvate, "numero", creati.Count.ToString(), "cartella", cartella))
                        End If
                    Catch exSalva As Exception
                        log.ScriviLog("MenuScanner.SalvaImmagini (salvataggio): " & exSalva.ToString())
                        Messaggio(TestiOcr.Componi(TestiOcr.MsgSalvataggioNonRiuscito, "errore", exSalva.Message))
                    End Try
                End Sub)
        Catch ex As Exception
            log.ScriviLog("MenuScanner.SalvaImmagini: " & ex.ToString())
        End Try
    End Sub

    Private Shared Function NomeFileSicuro(testo As String) As String
        Dim nome As String = If(testo, "").Trim()
        For Each c As Char In Path.GetInvalidFileNameChars()
            nome = nome.Replace(c, " "c)
        Next
        Return nome.Trim()
    End Function

    Friend Shared Sub Messaggio(testo As String)
        Try
            Dim m As New WGMessaggi()
            m.Messaggio(testo)
            m.ShowDialog()
        Catch ex As Exception
            log.ScriviLog("MenuScanner.Messaggio: " & ex.Message)
        End Try
    End Sub

End Class
