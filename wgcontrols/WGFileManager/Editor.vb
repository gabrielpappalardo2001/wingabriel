Imports System.Diagnostics.Eventing.Reader
Imports wgcontrols

' Editor di testi a schede per WinGabriel, con supporto a vari formati, controllo della memoria e funzioni di esportazione.
Public Class editor
    Private log As New Logger()
    Private menusalvataggiogiaaperto As Boolean = False
    Private editorfile As New EditorSystem
    Private WithEvents campo As WGCampo
    Private WithEvents sceltadirectory As WGFileDialog
    Private WithEvents campi As Campi
    Private percorsosalvataggio As String = ""
    Private testosalvato As String = ""
    Private WithEvents domanda As WGDomanda
    Private isWordMode As Boolean = False
    Private _solaLettura As Boolean = False
    Private _chiudiCampoDopoSalvataggio As Boolean = False

    Private menuFormati As WGMenuLista
    Private _tempDirectory As String = ""
    Private _nomeFileTemporaneo As String = ""
    Private _formatoScelto As String = ""
    Private WithEvents _domandaFormattazione As WGDomanda
    Private _tipoEsportazione As String = ""

    Private WithEvents _domandaTxt As WGDomanda
    Private WithEvents _domandaPdfImport As WGDomanda
    Private _percorsoPdfDaImportare As String = ""
    Private _percorsoFileDaAprire As String = ""

    ''' <summary>
    ''' Sollevato ogni volta che un file di testo viene scritto con successo su disco
    ''' (sia con "Salva" sia con "Salva con nome"). L'editor non sa nulla dell'origine
    ''' del file: è compito di chi lo usa decidere se e come sincronizzare altrove.
    ''' </summary>
    Public Event FileSalvato(percorsoLocale As String)

    ''' <summary>Sollevato quando il documento aperto si è chiuso davvero (non quando viene sostituito da un altro): chi ha aperto l'editor può riprendere il fuoco.</summary>
    Public Event Chiuso()

    Public Sub avvia(Optional percorsofile As String = "", Optional testo As String = "", Optional solalettura As Boolean = False)
        Try
            _solaLettura = solalettura
            If percorsofile <> "" Then
                Dim estensione As String = System.IO.Path.GetExtension(percorsofile).ToLowerInvariant()
                If solalettura Then
                    ApriFileDiretto(percorsofile, estensione, True)
                Else
                    MostraMenuAperturaFile(percorsofile, estensione)
                End If
            ElseIf testo <> "" Then
                If campo IsNot Nothing Then
                    campo.Dispose()
                    campo = Nothing
                End If
                campo = New WGCampo()
                isWordMode = False
                testosalvato = testo
                campo.init("Editor", testo, True, False)
                ImpostaOpzioniEAvvia()
            Else
                Dim menu As New WGMenu()
                menu.aggiungi("Nuovo testo", AddressOf nuovotesto)
                menu.aggiungi("Nuovo Documento Di Microsoft Word", AddressOf word)
                menu.Avvia("Menù creazione nuovo testo", True)
            End If
        Catch ex As Exception
            log.ScriviLog(ex.Message)
        End Try
    End Sub

    ''' <summary>Apre il file direttamente in modifica, senza chiedere come aprirlo (per i documenti appena creati, per esempio nelle materie).</summary>
    Public Sub ApriInModifica(percorsofile As String)
        Try
            If String.IsNullOrWhiteSpace(percorsofile) Then Return
            _solaLettura = False
            _percorsoFileDaAprire = percorsofile
            ApriFileDiretto(percorsofile, System.IO.Path.GetExtension(percorsofile).ToLowerInvariant(), False)
        Catch ex As Exception
            log.ScriviLog("editor.ApriInModifica: " & ex.Message)
        End Try
    End Sub

    Private Sub MostraMenuAperturaFile(percorsofile As String, estensione As String)
        Try
            _percorsoFileDaAprire = percorsofile
            _percorsoPdfDaImportare = percorsofile

            Dim menuApertura As New WGMenu()
            menuApertura.aggiungi("Apri in sola lettura", AddressOf ApriFileSolaLettura)
            menuApertura.aggiungi("Apri in modifica", AddressOf ApriFileModifica)
            menuApertura.Avvia("scegli come aprire il file", True)
        Catch ex As Exception
            log.ScriviLog(ex.Message)
        End Try
    End Sub

    Private Sub ApriFileSolaLettura()
        Try
            _solaLettura = True
            Dim estensione As String = System.IO.Path.GetExtension(_percorsoFileDaAprire).ToLowerInvariant()
            ApriFileDiretto(_percorsoFileDaAprire, estensione, True)
        Catch ex As Exception
            log.ScriviLog(ex.Message)
        End Try
    End Sub

    Private Sub ApriFileModifica()
        Try
            _solaLettura = False
            Dim estensione As String = System.IO.Path.GetExtension(_percorsoFileDaAprire).ToLowerInvariant()
            If estensione = ".pdf" Then
                _domandaPdfImport = New WGDomanda()
                _domandaPdfImport.avvia("Verrà importato il file PDF, ma dovrà essere creato un nuovo documento. I salvataggi successivi creeranno un nuovo file senza sovrascrivere l'originale. Vuoi procedere?", True)
            Else
                ApriFileDiretto(_percorsoFileDaAprire, estensione, False)
            End If
        Catch ex As Exception
            log.ScriviLog(ex.Message)
        End Try
    End Sub

    ' Prima di aprire il documento si controlla la lingua: l'eventuale scelta di tradurlo compare prima, e una volta aperto il documento non compare più.
    Private Async Sub ApriFileDiretto(percorsofile As String, estensione As String, solalettura As Boolean)
        Try
            Dim aprire As Boolean = True
            Try
                aprire = Await ControllaLinguaPrimaDiAprire(percorsofile)
            Catch exLingua As Exception
                log.ScriviLog("editor.ApriFileDiretto (lingua): " & exLingua.Message)
            End Try
            If aprire Then ApriFileDirettoEffettivo(percorsofile, estensione, solalettura)
        Catch ex As Exception
            log.ScriviLog("editor.ApriFileDiretto: " & ex.Message)
        End Try
    End Sub

    Private Sub ApriFileDirettoEffettivo(percorsofile As String, estensione As String, solalettura As Boolean)
        Try
            If WGDb.WGScuolaNucleo.PercorsoVietato(percorsofile) Then
                Dim vietato As New WGMessaggi()
                vietato.Messaggio(WGDb.WGScuolaNucleo.TestoCartellaVietata)
                vietato.ShowDialog()
                Return
            End If
            If campo IsNot Nothing Then
                campo.Dispose()
                campo = Nothing
            End If
            campo = New WGCampo()

            If estensione = ".docx" Then
                isWordMode = True
                percorsosalvataggio = percorsofile
                campo.CaricaWord("Editor", percorsofile, solalettura)
                ImpostaOpzioniEAvvia()
            ElseIf estensione = ".pdf" Then
                percorsosalvataggio = ""
                isWordMode = True
                campo.ApriPdf(percorsofile, "Editor", solalettura)
                ImpostaOpzioniEAvvia()
            ElseIf estensione = ".rtf" Then
                percorsosalvataggio = percorsofile
                isWordMode = False
                If solalettura Then
                    campo.Initrtf("Editor", "", True, True)
                End If
                campo.LoadFile(percorsofile)
                ' Senza questo riferimento ogni .rtf aperto risulterebbe "modificato" e alla chiusura verrebbe chiesto di salvarlo.
                Try
                    testosalvato = campo.ottienitesto()
                Catch ex As Exception
                    log.ScriviLog("editor.ApriFileDiretto (rtf) - testo di riferimento non letto: " & ex.Message)
                End Try
                ImpostaOpzioniEAvvia()
            Else
                percorsosalvataggio = percorsofile
                isWordMode = False
                Dim testocampo As String = ""
                If Not editorfile.LeggiFile(percorsofile, testocampo) Then
                    ' LeggiFile ha già mostrato il motivo. Aprire comunque un testo vuoto con il percorso del file originale
                    ' farebbe sovrascrivere il file con un documento vuoto al primo salvataggio.
                    campo.Dispose()
                    campo = Nothing
                    percorsosalvataggio = ""
                    Return
                End If
                testosalvato = testocampo
                campo.init("Editor", testocampo, True, solalettura)
                ImpostaOpzioniEAvvia()
            End If
        Catch ex As Exception
            log.ScriviLog(ex.Message)
        End Try
    End Sub

    ''' <summary>Se il rilevamento della lingua è attivo e il file (non nuovo, non pdf) risulta in una lingua diversa da
    ''' quella di destinazione, offre la scelta: tradurlo, leggerlo nella lingua originale (cambiando voce e tabella
    ''' braille da sole, se le impostazioni lo prevedono) o lasciarlo com'è. Pensato per chi studia in più lingue.</summary>
    Private Async Function ControllaLinguaPrimaDiAprire(percorsofile As String) As Task(Of Boolean)
        Try
            If Not WGTraduttore.RilevamentoAttivo OrElse Not WGTraduttore.FileTraducibile(percorsofile) Then Return True
            Dim testo As String = WGTraduttore.EstraiTestoDaFile(percorsofile)
            If String.IsNullOrWhiteSpace(testo) Then Return True
            Dim lingua As String
            If WGTraduttore.FunzioniAttive Then
                ' In rete: se la risposta tarda, il documento si apre senza aspettarla.
                Dim richiesta As Task(Of String) = WGTraduttore.RilevaLinguaAsync(testo)
                Dim primo As Task = Await Task.WhenAny(richiesta, Task.Delay(4000))
                If Not Object.ReferenceEquals(primo, richiesta) Then Return True
                lingua = Await richiesta
            Else
                ' Nella scuola il traduttore è spento: la lingua si riconosce sul computer, senza rete, solo per leggere con la voce giusta.
                lingua = WGTraduttore.RilevaLinguaLocale(If(testo.Length > 400, testo.Substring(0, 400), testo))
            End If
            If lingua = "" OrElse WGTraduttore.StessaLingua(lingua, WGTraduttore.LinguaDestinazione) Then Return True
            If Not WGTraduttore.FunzioniAttive OrElse WGTraduttore.LinguaEsclusa(lingua) Then
                WGTraduttore.ApplicaLinguaLettura(lingua)
                Return True
            End If
            Dim nomeFile As String = System.IO.Path.GetFileName(percorsofile)
            ' La scelta si ricorda soltanto: il documento si apre (o la traduzione compare) dopo che il menu si è chiuso davvero, altrimenti
            ' l'elenco da cui si arriva perde il fuoco quando il documento si chiude.
            Dim esito As New TaskCompletionSource(Of Boolean)()
            Dim scelta As Integer = 2
            Dim menu As New WGMenu()
            menu.aggiungi("Traduci questo documento", Sub(s, e)
                                                          scelta = 0
                                                          menu.abbandona()
                                                      End Sub)
            menu.aggiungi("Leggilo in lingua originale", Sub(s, e)
                                                             scelta = 1
                                                             menu.abbandona()
                                                         End Sub)
            menu.aggiungi("Non tradurre", Sub(s, e)
                                              scelta = 2
                                              menu.abbandona()
                                          End Sub)
            ' Con Esc il menu si chiude senza una scelta: il documento si apre lo stesso.
            AddHandler menu.abbandonato, Sub(s, e)
                                             Task.Delay(300).ContinueWith(Sub(t) esito.TrySetResult(True))
                                         End Sub
            menu.avvia("Documento " & WGTraduttore.ALingua(lingua) & ": tradurlo " & WGTraduttore.ALingua(WGTraduttore.LinguaDestinazione) & "?", True)
            Await esito.Task
            If scelta = 0 Then
                WGTraduttore.TraduciEMostra(testo, "Traduzione di " & nomeFile, percorsofile)
                Return False
            End If
            If scelta = 1 Then WGTraduttore.ApplicaLinguaLettura(lingua)
            Return True
        Catch ex As Exception
            log.ScriviLog("editor.ControllaLinguaPrimaDiAprire: " & ex.Message)
            Return True
        End Try
    End Function

    Private WithEvents _timerAvvioPdf As System.Windows.Forms.Timer

    Private Sub _domandaPdfImport_rispostadomanda(risposta As DialogResult) Handles _domandaPdfImport.rispostadomanda
        Try
            If risposta = DialogResult.Yes Then
                _timerAvvioPdf = New System.Windows.Forms.Timer()
                _timerAvvioPdf.Interval = 50
                _timerAvvioPdf.Start()
            Else
                If campo IsNot Nothing Then
                    campo.chiudi()
                End If
            End If
        Catch ex As Exception
            log.ScriviLog(ex.Message)
        End Try
    End Sub

    Private Sub _timerAvvioPdf_Tick(sender As Object, e As EventArgs) Handles _timerAvvioPdf.Tick
        Try
            _timerAvvioPdf.Stop()
            _timerAvvioPdf.Dispose()
            _timerAvvioPdf = Nothing

            If campo IsNot Nothing Then
                campo.Dispose()
                campo = Nothing
            End If
            campo = New WGCampo()
            percorsosalvataggio = ""
            isWordMode = True
            campo.ApriPdf(_percorsoPdfDaImportare, "Editor", False)
            ImpostaOpzioniEAvvia()
        Catch ex As Exception
            log.ScriviLog(ex.Message)
        End Try
    End Sub

    Private Sub ImpostaOpzioniEAvvia()
        Try
            If isWordMode Then
                campo.WordSolaLettura = _solaLettura
            End If

            If Not _solaLettura Then
                campo.aggiungiopzione("Salva", AddressOf SalvaDaMenu)
                campo.aggiungiopzione("Salva con nome", AddressOf SalvaNomeDaMenu)
            End If

            If isWordMode Then
                campo.aggiungiopzione("Menù esportazione documento word", AddressOf apriMenuEsportazione)
            End If
            campo.aggiungiopzione("Apri nuovo testo", AddressOf ApriNuovoTesto)

            ' Ogni testo è un documento dell'editor: Control Tab passa da uno all'altro.
            campo.EDocumento = True
            AggiornaNomeDocumento()

            AddHandler campo.chiusura, AddressOf chiuditesto
            Dim questoCampo As WGCampo = campo
            AddHandler questoCampo.Disposed, AddressOf CampoChiuso
            campo.avvia()
        Catch ex As Exception
            log.ScriviLog(ex.Message)
        End Try
    End Sub

    Private Async Sub CampoChiuso(sender As Object, e As EventArgs)
        Try
            Dim chiuso As Object = sender
            ' Se il campo è stato sostituito da un altro documento nello stesso editor, non è una chiusura.
            Await Task.Delay(400)
            If Object.ReferenceEquals(chiuso, campo) Then RaiseEvent Chiuso()
        Catch ex As Exception
            log.ScriviLog("editor.CampoChiuso: " & ex.Message)
        End Try
    End Sub

    Private Shared _nuoviTesti As Integer = 0

    Private Sub AggiornaNomeDocumento()
        Try
            If campo Is Nothing Then Return
            If percorsosalvataggio <> "" Then
                campo.NomeDocumento = System.IO.Path.GetFileName(percorsosalvataggio)
            ElseIf campo.NomeDocumento = "" OrElse campo.NomeDocumento = "Editor" Then
                _nuoviTesti += 1
                campo.NomeDocumento = If(isWordMode, "Nuovo documento ", "Nuovo testo ") & _nuoviTesti
            End If
        Catch ex As Exception
            log.ScriviLog("editor.AggiornaNomeDocumento: " & ex.Message)
        End Try
    End Sub

    ' Prima di aprire un altro testo si controlla la memoria: i documenti Word grandi ne usano molta.
    ' Nessun limite al numero di testi, ma sotto una soglia di memoria libera non se ne aprono altri.
    Private Shared Function MemoriaSufficiente() As Boolean
        Try
            Dim info As New Microsoft.VisualBasic.Devices.ComputerInfo()
            Dim liberaMb As Double = info.AvailablePhysicalMemory / 1048576.0
            If liberaMb < 700 Then Return False
            ' In un processo a 32 bit il limite vero è lo spazio di indirizzi, non la memoria del computer.
            If Not Environment.Is64BitProcess Then
                Using processoCorrente As System.Diagnostics.Process = System.Diagnostics.Process.GetCurrentProcess()
                    Dim usataMb As Double = processoCorrente.PrivateMemorySize64 / 1048576.0
                    If usataMb > 1400 Then Return False
                End Using
            End If
            Return True
        Catch ex As Exception
            Dim registro As New Logger()
            registro.ScriviLog("editor.MemoriaSufficiente: " & ex.Message)
            Return True
        End Try
    End Function

    Private Sub ApriNuovoTesto()
        Try
            If Not MemoriaSufficiente() Then
                Dim messaggio As New WGMessaggi()
                messaggio.Messaggio("La memoria del computer sta per esaurirsi: non è possibile aprire un altro testo. Chiudere qualche testo o programma e riprovare.")
                messaggio.ShowDialog()
                Return
            End If
            Dim menu As New WGMenu()
            menu.aggiungi("Nuovo testo", Sub(s, e) Call New editor().ApriTestoVuoto(False))
            menu.aggiungi("Nuovo documento di Microsoft Word", Sub(s, e) Call New editor().ApriTestoVuoto(True))
            menu.aggiungi("Apri un testo esistente", Sub(s, e) ScegliTestoEsistente())
            menu.avvia("Apri nuovo testo", True)
        Catch ex As Exception
            log.ScriviLog("editor.ApriNuovoTesto: " & ex.Message)
        End Try
    End Sub

    ''' <summary>Apre un testo vuoto con tutte le funzioni dell'editor, compresi Salva e Salva con nome.</summary>
    Public Sub ApriTestoVuoto(documentoWord As Boolean)
        If documentoWord Then word() Else nuovotesto()
    End Sub

    Private Sub ScegliTestoEsistente()
        Try
            Dim dialogo As New WGFileDialog()
            dialogo.MultiselezioneConsentita = False
            dialogo.allowedExtensions.AddRange({".txt", ".docx", ".rtf", ".pdf", ".md", ".odt", ".html", ".htm", ".xml", ".json", ".log", ".ini", ".csv"})
            Dim apri As Action(Of String) = Sub(percorso As String)
                                                If String.IsNullOrEmpty(percorso) OrElse Not WGRete.EsisteFile(percorso, 8000) Then Return
                                                Dim nuovo As New editor()
                                                nuovo.avvia(percorso)
                                            End Sub
            AddHandler dialogo.singolaselezione, Sub(elemento As String) apri(elemento)
            AddHandler dialogo.selezioneterminata, Sub(elementi As List(Of String))
                                                       If elementi IsNot Nothing AndAlso elementi.Count > 0 Then apri(elementi(0))
                                                   End Sub
            dialogo.Avvia()
        Catch ex As Exception
            log.ScriviLog("editor.ScegliTestoEsistente: " & ex.Message)
        End Try
    End Sub

    Private Sub apriMenuEsportazione()
        Try
            Dim menuE As New WGMenu()
            menuE.aggiungi("Esporta in html", AddressOf esportahtml)
            menuE.aggiungi("Esporta in pdf", AddressOf esportapdf)
            menuE.aggiungi("Esporta in rtf", AddressOf Esportartf)
            menuE.aggiungi("Esporta in txt", AddressOf Esportatxt)
            menuE.aggiungi("Esporta in md", AddressOf Esportamd)
            menuE.aggiungi("Esporta in odt", AddressOf Esportaodt)
            menuE.aggiungi("Esporta in epub", AddressOf Esportaepub)
            menuE.Avvia("Menù esportazione documento word", True)
        Catch ex As Exception
            log.ScriviLog(ex.Message)
        End Try
    End Sub

    Private Sub nuovotesto()
        Try
            If campo IsNot Nothing Then
                campo.Dispose()
                campo = Nothing
            End If
            campo = New WGCampo()
            isWordMode = False
            testosalvato = ""
            _solaLettura = False
            campo.init("Editor", "", True, False)
            ImpostaOpzioniEAvvia()
        Catch ex As Exception
            log.ScriviLog(ex.Message)
        End Try
    End Sub

    Private Sub word()
        Try
            If campo IsNot Nothing Then
                campo.Dispose()
                campo = Nothing
            End If
            campo = New WGCampo()
            isWordMode = True
            _solaLettura = False
            campo.NuovoWord("Editor", False)
            ImpostaOpzioniEAvvia()
        Catch ex As Exception
            log.ScriviLog(ex.Message)
        End Try
    End Sub

    Private _ultimoSalvataggioRiuscito As Boolean = False

    ' Le voci di menu "Salva" e "Salva con nome" sono richieste dell'utente: una chiusura rimasta in sospeso da una
    ' richiesta di salvataggio annullata non deve far chiudere il testo a un salvataggio fatto più tardi.
    Private Sub SalvaDaMenu()
        _chiudiCampoDopoSalvataggio = False
        salva()
    End Sub

    Private Sub SalvaNomeDaMenu()
        _chiudiCampoDopoSalvataggio = False
        salvanome()
    End Sub

    ' "Sì, salva" alla chiusura di un testo nuovo: dopo la scelta del nome e del formato il testo si chiude solo se il salvataggio è riuscito.
    Private Sub ChiudiCampoSeRichiesto()
        Try
            If Not _chiudiCampoDopoSalvataggio Then Return
            _chiudiCampoDopoSalvataggio = False
            If _ultimoSalvataggioRiuscito AndAlso campo IsNot Nothing Then campo.chiudi()
        Catch ex As Exception
            log.ScriviLog("editor.ChiudiCampoSeRichiesto: " & ex.Message)
        End Try
    End Sub

    Private Sub salva()
        Try
            _ultimoSalvataggioRiuscito = False
            If _solaLettura Then Return
            If percorsosalvataggio = "" Then
                salvanome()
            Else
                If isWordMode Then
                    Try
                        campo.SalvaWord(percorsosalvataggio)
                        _ultimoSalvataggioRiuscito = True
                        Dim messaggio As New WGMessaggi()
                        messaggio.Messaggio("Salvataggio completato")
                        messaggio.ShowDialog()
                    Catch ex As Exception
                        log.ScriviLog(ex.Message)
                        Dim messaggio As New WGMessaggi()
                        messaggio.Messaggio("Durante il salvataggio si è verificato un errore, prego controllare il log.")
                        messaggio.ShowDialog()
                    End Try
                Else
                    Dim risultatosalvataggio As Boolean
                    Dim testoDaSalvare As String = ""
                    Dim rtfSalvatoDalCampo As Boolean = False

                    Try
                        If percorsosalvataggio.ToLowerInvariant().EndsWith(".rtf") Then
                            Try
                                campo.SaveFile(percorsosalvataggio)
                                rtfSalvatoDalCampo = True
                            Catch
                                testoDaSalvare = campo.ottienitesto()
                            End Try
                        Else
                            testoDaSalvare = campo.ottienitesto()
                        End If
                    Catch
                        testoDaSalvare = campo.ottienitesto()
                    End Try

                    ' Se il campo ha già scritto l'RTF con la formattazione, riscriverlo come testo semplice la distruggerebbe.
                    If rtfSalvatoDalCampo Then
                        risultatosalvataggio = True
                    Else
                        risultatosalvataggio = editorfile.ScriviFile(percorsosalvataggio, testoDaSalvare)
                    End If

                    If risultatosalvataggio = True Then
                        _ultimoSalvataggioRiuscito = True
                        testosalvato = campo.ottienitesto()
                        AggiornaNomeDocumento()
                        Dim messaggio As New WGMessaggi()
                        messaggio.Messaggio("Salvataggio completato")
                        messaggio.ShowDialog()
                        RaiseEvent FileSalvato(percorsosalvataggio)
                    Else
                        Dim messaggio As New WGMessaggi()
                        messaggio.Messaggio("Durante il salvataggio si è verificato un errore, prego controllare il log presente nella root dell'applicazione o nella cartella dati")
                        messaggio.ShowDialog()
                    End If
                End If
            End If
        Catch ex As Exception
            log.ScriviLog(ex.Message)
        End Try
    End Sub

    Private Sub salvanome()
        Try
            If _solaLettura Then Return
            ' Un'esportazione annullata lasciava il tipo impostato: il "Salva con nome" successivo esportava invece di salvare.
            _tipoEsportazione = ""
            ChiediDoveSalvare("")
        Catch ex As Exception
            log.ScriviLog(ex.Message)
        End Try
    End Sub

    ' In modalità scuola, se ci sono materie, si sceglie prima dove salvare: in una materia o in un altro percorso. Vale per "Salva con
    ' nome", per la domanda alla chiusura e per il salvataggio dei documenti Word.
    Private Sub ChiediDoveSalvare(nomeSuggerito As String)
        Try
            If WGDb.WGScuolaNucleo.Livello = WGDb.LivelloScuola.Scuola AndAlso MaterieScuola().Count > 0 Then
                Dim dove As New WGMenu()
                dove.aggiungi("Salva nella materia", Sub() ScegliMateriaPerSalvare(nomeSuggerito))
                dove.aggiungi("Salva in altro percorso", Sub() ScegliPercorsoPerSalvare(nomeSuggerito))
                dove.avvia("Salvataggio", True)
                Return
            End If
            ScegliPercorsoPerSalvare(nomeSuggerito)
        Catch ex As Exception
            log.ScriviLog("editor.ChiediDoveSalvare: " & ex.Message)
        End Try
    End Sub

    ' Le materie della modalità scuola: le cartelle (non nascoste) di Documenti\Scuola, in ordine alfabetico.
    Private Function MaterieScuola() As List(Of String)
        Dim l As New List(Of String)()
        Try
            Dim radice As String = WGDb.WGScuolaNucleo.CartellaMaterie()
            If radice = "" OrElse Not System.IO.Directory.Exists(radice) Then Return l
            For Each d As String In System.IO.Directory.GetDirectories(radice)
                Dim info As New System.IO.DirectoryInfo(d)
                If (info.Attributes And System.IO.FileAttributes.Hidden) = System.IO.FileAttributes.Hidden Then Continue For
                l.Add(info.Name)
            Next
            l.Sort(StringComparer.Create(New Globalization.CultureInfo("it-IT"), True))
        Catch ex As Exception
            log.ScriviLog("editor.MaterieScuola: " & ex.Message)
        End Try
        Return l
    End Function

    Private Sub ScegliMateriaPerSalvare(nomeSuggerito As String)
        Try
            Dim materie As New WGMenu()
            For Each m As String In MaterieScuola()
                Dim cartella As String = System.IO.Path.Combine(WGDb.WGScuolaNucleo.CartellaMaterie(), m)
                materie.aggiungi(m, Sub() selezioneterminata(cartella, nomeSuggerito))
            Next
            materie.avvia("Materia", True)
        Catch ex As Exception
            log.ScriviLog("editor.ScegliMateriaPerSalvare: " & ex.Message)
        End Try
    End Sub

    Private Sub ScegliPercorsoPerSalvare(nomeSuggerito As String)
        Try
            sceltadirectory = New WGFileDialog()
            AddHandler sceltadirectory.singolaselezione, Sub(percorsoScelto As String) selezioneterminata(percorsoScelto, nomeSuggerito)
            sceltadirectory.MultiselezioneConsentita = False
            sceltadirectory.Avvia()
        Catch ex As Exception
            log.ScriviLog(ex.Message)
        End Try
    End Sub

    Private Sub selezioneterminata(e As String, Optional nomeSuggerito As String = "")
        Try
            _tempDirectory = e
            campi = New Campi()
            Dim promptNome As String = "Scrivi il nome che vuoi dare al file"
            If _tipoEsportazione = "HTML" Then
                promptNome = "Scrivi il nome che vuoi dare al file HTML"
            ElseIf _tipoEsportazione = "PDF" Then
                promptNome = "Scrivi il nome che vuoi dare al file PDF"
            ElseIf _tipoEsportazione = "RTF" Then
                promptNome = "Scrivi il nome che vuoi dare al file RTF"
            ElseIf _tipoEsportazione = "TXT" Then
                promptNome = "Scrivi il nome che vuoi dare al file di testo"
            ElseIf _tipoEsportazione = "MD" Then
                promptNome = "Scrivi il nome che vuoi dare al file Markdown"
            ElseIf _tipoEsportazione = "ODT" Then
                promptNome = "Scrivi il nome che vuoi dare al file ODT"
            ElseIf _tipoEsportazione = "EPUB" Then
                promptNome = "Scrivi il nome che vuoi dare al file EPUB"
            End If

            campi.Aggiungi(promptNome, "v.filename", True,, nomeSuggerito)
            AddHandler campi.Fine, AddressOf chiudicampi
            campi.avvia()
        Catch ex As Exception
            log.ScriviLog(ex.Message)
        End Try
    End Sub

    Private Sub campo_RichiediNuovoPercorsoSalvataggio(nomeSuggerito As String) Handles campo.RichiediNuovoPercorsoSalvataggio
        Try
            _tipoEsportazione = ""
            ChiediDoveSalvare(nomeSuggerito)
        Catch ex As Exception
            log.ScriviLog("campo_RichiediNuovoPercorsoSalvataggio eccezione: " & ex.Message)
        End Try
    End Sub

    Private Sub esportahtml()
        Try
            _tipoEsportazione = "HTML"
            sceltadirectory = New WGFileDialog()
            AddHandler sceltadirectory.singolaselezione, AddressOf selezioneterminata
            sceltadirectory.MultiselezioneConsentita = False
            sceltadirectory.Avvia()
        Catch ex As Exception
            _tipoEsportazione = ""
            log.ScriviLog(ex.Message)
            Dim messaggio As New WGMessaggi()
            messaggio.Messaggio("Errore nell'apertura della finestra di esportazione: " & ex.Message)
            messaggio.ShowDialog()
        End Try
    End Sub

    Private Sub esportapdf()
        Try
            _tipoEsportazione = "PDF"
            sceltadirectory = New WGFileDialog()
            AddHandler sceltadirectory.singolaselezione, AddressOf selezioneterminata
            sceltadirectory.MultiselezioneConsentita = False
            sceltadirectory.Avvia()
        Catch ex As Exception
            _tipoEsportazione = ""
            log.ScriviLog(ex.Message)
            Dim messaggio As New WGMessaggi()
            messaggio.Messaggio("Errore nell'apertura della finestra di esportazione: " & ex.Message)
            messaggio.ShowDialog()
        End Try
    End Sub

    Private Sub Esportartf()
        Try
            _tipoEsportazione = "RTF"
            sceltadirectory = New WGFileDialog()
            AddHandler sceltadirectory.singolaselezione, AddressOf selezioneterminata
            sceltadirectory.MultiselezioneConsentita = False
            sceltadirectory.Avvia()
        Catch ex As Exception
            _tipoEsportazione = ""
            log.ScriviLog(ex.Message)
            Dim messaggio As New WGMessaggi()
            messaggio.Messaggio("Errore nell'apertura della finestra di esportazione: " & ex.Message)
            messaggio.ShowDialog()
        End Try
    End Sub

    Private Sub Esportatxt()
        Try
            _domandaTxt = New WGDomanda()
            _domandaTxt.avvia("Sei sicuro di voler esportare in formato testo? Tutta la formattazione andrà persa in modo definitivo.", True)
        Catch ex As Exception
            log.ScriviLog(ex.Message)
        End Try
    End Sub

    Private Sub Esportamd()
        Try
            _tipoEsportazione = "MD"
            sceltadirectory = New WGFileDialog()
            AddHandler sceltadirectory.singolaselezione, AddressOf selezioneterminata
            sceltadirectory.MultiselezioneConsentita = False
            sceltadirectory.Avvia()
        Catch ex As Exception
            _tipoEsportazione = ""
            log.ScriviLog(ex.Message)
            Dim messaggio As New WGMessaggi()
            messaggio.Messaggio("Errore nell'apertura della finestra di esportazione: " & ex.Message)
            messaggio.ShowDialog()
        End Try
    End Sub

    Private Sub Esportaodt()
        Try
            _tipoEsportazione = "ODT"
            sceltadirectory = New WGFileDialog()
            AddHandler sceltadirectory.singolaselezione, AddressOf selezioneterminata
            sceltadirectory.MultiselezioneConsentita = False
            sceltadirectory.Avvia()
        Catch ex As Exception
            _tipoEsportazione = ""
            log.ScriviLog(ex.Message)
            Dim messaggio As New WGMessaggi()
            messaggio.Messaggio("Errore nell'apertura della finestra di esportazione: " & ex.Message)
            messaggio.ShowDialog()
        End Try
    End Sub

    Private Sub Esportaepub()
        Try
            _tipoEsportazione = "EPUB"
            sceltadirectory = New WGFileDialog()
            AddHandler sceltadirectory.singolaselezione, AddressOf selezioneterminata
            sceltadirectory.MultiselezioneConsentita = False
            sceltadirectory.Avvia()
        Catch ex As Exception
            _tipoEsportazione = ""
            log.ScriviLog(ex.Message)
            Dim messaggio As New WGMessaggi()
            messaggio.Messaggio("Errore nell'apertura della finestra di esportazione: " & ex.Message)
            messaggio.ShowDialog()
        End Try
    End Sub

    Private Sub _domandaTxt_rispostadomanda(risposta As DialogResult) Handles _domandaTxt.rispostadomanda
        If risposta = DialogResult.Yes Then
            Try
                _tipoEsportazione = "TXT"
                sceltadirectory = New WGFileDialog()
                AddHandler sceltadirectory.singolaselezione, AddressOf selezioneterminata
                sceltadirectory.MultiselezioneConsentita = False
                sceltadirectory.Avvia()
            Catch ex As Exception
                _tipoEsportazione = ""
                log.ScriviLog(ex.Message)
                Dim messaggio As New WGMessaggi()
                messaggio.Messaggio("Errore nell'apertura della finestra di esportazione: " & ex.Message)
                messaggio.ShowDialog()
            End Try
        End If
    End Sub

    Private Sub chiudicampi()
        Try
            Dim nome As String = campi.RecuperaValore("v.filename")
            campi = Nothing

            If String.IsNullOrWhiteSpace(nome) Then
                _tipoEsportazione = ""
                Return
            End If

            ' Path.Combine con un nome assoluto ignorerebbe la cartella scelta, e ".." porterebbe fuori da essa.
            nome = System.IO.Path.GetFileName(nome.Trim())
            For Each carattere As Char In System.IO.Path.GetInvalidFileNameChars()
                nome = nome.Replace(carattere, "_"c)
            Next
            If String.IsNullOrWhiteSpace(nome) OrElse nome = "." OrElse nome = ".." Then
                _tipoEsportazione = ""
                Return
            End If

            If _tipoEsportazione <> "" Then
                Dim tipoCurrent As String = _tipoEsportazione
                _tipoEsportazione = ""

                Dim estensione As String = "." & tipoCurrent.ToLowerInvariant()
                If Not nome.ToLowerInvariant().EndsWith(estensione) AndAlso Not (tipoCurrent = "HTML" AndAlso nome.ToLowerInvariant().EndsWith(".htm")) Then
                    nome &= estensione
                End If

                Dim percorsoOut As String = System.IO.Path.Combine(_tempDirectory, nome)
                Try
                    If tipoCurrent = "HTML" Then
                        campo.EsportaHtml(percorsoOut)
                    ElseIf tipoCurrent = "PDF" Then
                        campo.EsportaPdf(percorsoOut)
                    ElseIf tipoCurrent = "RTF" Then
                        campo.EsportaRtf(percorsoOut)
                    ElseIf tipoCurrent = "TXT" Then
                        campo.EsportaTxt(percorsoOut)
                    ElseIf tipoCurrent = "MD" Then
                        campo.EsportaMd(percorsoOut)
                    ElseIf tipoCurrent = "ODT" Then
                        campo.EsportaOdt(percorsoOut)
                    ElseIf tipoCurrent = "EPUB" Then
                        campo.EsportaEpub(percorsoOut)
                    End If
                Catch ex As Exception
                    log.ScriviLog(ex.Message)
                    Dim messaggio As New WGMessaggi()
                    messaggio.Messaggio("Durante l'esportazione si è verificato un errore, prego controllare il log.")
                    messaggio.ShowDialog()
                End Try
                Return
            End If

            If isWordMode Then
                Dim percorsoBase As String = System.IO.Path.Combine(_tempDirectory, nome)
                Dim chiudiDopo As Boolean = _chiudiCampoDopoSalvataggio
                _chiudiCampoDopoSalvataggio = False
                campo.SalvaDocumento(percorsoBase, chiudiDopo)
            Else
                _nomeFileTemporaneo = nome
                MostraMenuFormati()
            End If
        Catch ex As Exception
            log.ScriviLog(ex.Message)
        End Try
    End Sub

    Private Sub MostraMenuFormati()
        Try
            If menuFormati IsNot Nothing Then
                menuFormati.abbandona()
            End If
            menuFormati = New WGMenuLista()
            menuFormati.impostaTitolo("Scegli il formato di salvataggio")
            menuFormati.multiselezioneConsentita = False
            menuFormati.aggiungiElemento("Testo normale (.txt)", ".txt")
            menuFormati.aggiungiElemento("Rich Text Format (.rtf)", ".rtf")
            menuFormati.aggiungiElemento("Pagina Web (.html)", ".html")
            menuFormati.aggiungiElemento("Visual Basic (.vb)", ".vb")
            menuFormati.aggiungiElemento("C# (.cs)", ".cs")
            menuFormati.aggiungiElemento("Log (.log)", ".log")
            menuFormati.aggiungiElemento("File INI (.ini)", ".ini")
            AddHandler menuFormati.ElementoSelezionato, AddressOf FormatoSelezionato
            AddHandler menuFormati.escPremuto, AddressOf AnnullaSceltaFormato
            menuFormati.avvia()
        Catch ex As Exception
            log.ScriviLog("editor.MostraMenuFormati: " & ex.Message)
        End Try
    End Sub

    Private Sub FormatoSelezionato()
        Try
            Dim ids As List(Of String) = menuFormati.ottieniElementi()
            If ids.Count > 0 Then
                _formatoScelto = ids(0)
                menuFormati.abbandona()

                If _formatoScelto <> ".rtf" AndAlso HaFormattazioneRtf() Then
                    _domandaFormattazione = New WGDomanda()
                    _domandaFormattazione.avvia("Il testo contiene elementi del formato RTF (ad esempio tabelle, elenchi, grassetto o collegamenti) che il formato " & _formatoScelto & " non può conservare. Sì: salva in " & _formatoScelto & " senza questi elementi. No: scegli un altro formato. Annulla: non salvare.", True)
                Else
                    SalvaTestoFormato()
                End If
            End If
        Catch ex As Exception
            log.ScriviLog(ex.Message)
        End Try
    End Sub

    Private Sub AnnullaSceltaFormato()
        Try
            _chiudiCampoDopoSalvataggio = False
            If menuFormati IsNot Nothing Then
                menuFormati.abbandona()
                menuFormati = Nothing
            End If
        Catch ex As Exception
            log.ScriviLog(ex.Message)
        End Try
    End Sub

    ''' <summary>True solo se il testo contiene elementi RTF che un file di testo semplice non può conservare (tabelle,
    ''' elenchi, grassetto, immagini, collegamenti...). Il campo è sempre un controllo RTF, anche quando si scrive testo normale
    ''' o codice HTML: contano gli elementi presenti nel contenuto, non il tipo di controllo.</summary>
    Private Function HaFormattazioneRtf() As Boolean
        Dim percorsoTemporaneo As String = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "wg_verifica_" & Guid.NewGuid().ToString("N") & ".rtf")
        Try
            Dim contenutoRtf As String = ""
            Try
                campo.SaveFile(percorsoTemporaneo)
                If System.IO.File.Exists(percorsoTemporaneo) Then contenutoRtf = System.IO.File.ReadAllText(percorsoTemporaneo, System.Text.Encoding.ASCII)
            Catch exSalva As Exception
                log.ScriviLog("editor.HaFormattazioneRtf - SaveFile non riuscito: " & exSalva.Message)
            End Try

            If contenutoRtf = "" Then
                Try
                    campo.EsportaRtf(percorsoTemporaneo)
                    If System.IO.File.Exists(percorsoTemporaneo) Then contenutoRtf = System.IO.File.ReadAllText(percorsoTemporaneo, System.Text.Encoding.ASCII)
                Catch exEsporta As Exception
                    log.ScriviLog("editor.HaFormattazioneRtf - EsportaRtf non riuscito: " & exEsporta.Message)
                End Try
            End If

            If contenutoRtf <> "" Then Return EditorSystem.RtfHaElementiNonTestuali(contenutoRtf)

            ' Il contenuto RTF non è disponibile: ci si affida all'indicazione del controllo.
            Return campo.HaFormattazioniAttive()
        Catch ex As Exception
            log.ScriviLog("editor.HaFormattazioneRtf: " & ex.Message)
            Return False
        Finally
            Try
                If System.IO.File.Exists(percorsoTemporaneo) Then System.IO.File.Delete(percorsoTemporaneo)
            Catch
            End Try
        End Try
    End Function

    Private Sub _domandaFormattazione_rispostadomanda(risposta As DialogResult) Handles _domandaFormattazione.rispostadomanda
        Try
            If risposta = DialogResult.Yes Then
                SalvaTestoFormato()
            ElseIf risposta = DialogResult.No Then
                ' Prima "No" salvava in RTF un file che l'utente aveva scelto in un altro formato (ad esempio HTML).
                ' Ora si torna alla scelta del formato: l'RTF si scrive solo se lo sceglie l'utente.
                MostraMenuFormati()
            Else
                _chiudiCampoDopoSalvataggio = False
            End If
        Catch ex As Exception
            log.ScriviLog(ex.Message)
        End Try
    End Sub

    Private WithEvents _domandaSovrascrivi As WGDomanda
    Private _percorsoDaSovrascrivere As String = ""

    Private Sub _domandaSovrascrivi_rispostadomanda(risposta As DialogResult) Handles _domandaSovrascrivi.rispostadomanda
        Try
            If risposta = DialogResult.Yes AndAlso _percorsoDaSovrascrivere <> "" Then
                percorsosalvataggio = _percorsoDaSovrascrivere
                salva()
                ChiudiCampoSeRichiesto()
            Else
                _chiudiCampoDopoSalvataggio = False
            End If
            _percorsoDaSovrascrivere = ""
        Catch ex As Exception
            log.ScriviLog(ex.Message)
        End Try
    End Sub

    Private Sub SalvaTestoFormato()
        Try
            If Not _nomeFileTemporaneo.ToLowerInvariant().EndsWith(_formatoScelto) Then
                Dim ext As String = System.IO.Path.GetExtension(_nomeFileTemporaneo)
                If Not String.IsNullOrEmpty(ext) Then
                    _nomeFileTemporaneo = _nomeFileTemporaneo.Substring(0, _nomeFileTemporaneo.Length - ext.Length)
                End If
                _nomeFileTemporaneo &= _formatoScelto
            End If

            Dim percorsoDestinazione As String = System.IO.Path.Combine(_tempDirectory, _nomeFileTemporaneo)
            ' Salvare su un file diverso da quello già aperto ma esistente lo sostituirebbe senza avviso.
            If Not String.Equals(percorsoDestinazione, percorsosalvataggio, StringComparison.OrdinalIgnoreCase) AndAlso WGRete.EsisteFile(percorsoDestinazione, 8000) Then
                _percorsoDaSovrascrivere = percorsoDestinazione
                _domandaSovrascrivi = New WGDomanda()
                _domandaSovrascrivi.avvia("Esiste già un file con questo nome. Vuoi sostituirlo?")
                Return
            End If
            percorsosalvataggio = percorsoDestinazione
            salva()
            ChiudiCampoSeRichiesto()
        Catch ex As Exception
            log.ScriviLog(ex.Message)
        End Try
    End Sub

    Private Sub chiuditesto(sender As Object, e As EventArgs)
        Try
            campo.SopprimiChiusuraAutomatica = True

            If _solaLettura Then
                campo.chiudi()
                Return
            End If

            Dim ciSonoModifiche As Boolean = False

            If isWordMode Then
                ciSonoModifiche = campo.HaModifiche()
            Else
                ciSonoModifiche = (testosalvato <> campo.ottienitesto())
            End If

            If Not ciSonoModifiche Then
                campo.chiudi()
            Else
                If menusalvataggiogiaaperto = True Then
                    Exit Sub
                Else
                    menusalvataggiogiaaperto = True
                    domanda = New WGDomanda
                    domanda.avvia("Ci sono delle modifiche al testo non salvate, si vogliono salvare?", True)
                End If
            End If
        Catch ex As Exception
            log.ScriviLog(ex.Message)
        End Try
    End Sub

    Private Sub campo_SalvataggioCompletato(percorso As String) Handles campo.SalvataggioCompletato
        Try
            percorsosalvataggio = percorso
            AggiornaNomeDocumento()
        Catch ex As Exception
            log.ScriviLog(ex.Message)
        End Try
    End Sub

    Private Sub risposta(rispostadom As DialogResult) Handles domanda.rispostadomanda
        Try
            menusalvataggiogiaaperto = False
            If rispostadom = DialogResult.Yes Then
                If percorsosalvataggio = "" Then
                    _chiudiCampoDopoSalvataggio = True
                    salvanome()
                Else
                    salva()
                    ' Se il salvataggio è fallito il testo non va chiuso: l'utente perderebbe le modifiche.
                    If _ultimoSalvataggioRiuscito Then campo.chiudi()
                End If
            ElseIf rispostadom = DialogResult.No Then
                campo.chiudi()
            End If
        Catch ex As Exception
            log.ScriviLog(ex.Message)
        End Try
    End Sub
End Class