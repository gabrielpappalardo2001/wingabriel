Imports System
Imports System.Collections.Generic
Imports System.Linq
Imports System.Windows.Forms

''' <summary>
''' Le impostazioni di lettura e scrittura (eco della digitazione, punteggiatura, maiuscole, controllo ortografico, salvataggio). Le usa anche WinGabriel Scuola.
''' </summary>
Public NotInheritable Class ImpostazioniLetturaScrittura

    Private configManager As New WGConfig()
    Private logger As New wgcontrols.Logger()
    Private impostazioniComuni As New WGImpostazioniComuni()

    Private Sub SalvaConfig(chiave As String, valore As String)
        Try
            If Not configManager.EsisteId(chiave) Then
                configManager.AggiungiValore(chiave, valore)
            Else
                configManager.ModificaValore(chiave, valore)
            End If
        Catch ex As Exception
            logger.ScriviLog("SalvaConfig eccezione: " & ex.Message & Environment.NewLine & ex.StackTrace)
        End Try
    End Sub

    Public Sub Mostra()
        Try
            Dim m As New WGMenu()
            m.aggiungi("Lettura", AddressOf MostraMenuLettura)
            m.aggiungi("Scrittura", AddressOf MostraMenuScrittura)
            m.avvia("Lettura e scrittura")
        Catch ex As Exception
            logger.ScriviLog("ImpostazioniLetturaScrittura.Mostra eccezione: " & ex.Message)
        End Try
    End Sub

    Private Sub MostraMenuScrittura()
        Try
            Dim menuScr As New WGMenu()
            menuScr.aggiungi("Eco digitazione", AddressOf MenuEcoDigitazione)
            menuScr.aggiungi("Lettura punteggiatura durante la scrittura", AddressOf MenuLetturaPunteggiaturaScritturaGenerale)
            menuScr.aggiungi("Controllo ortografico", AddressOf MenuControlloOrtografico)
            menuScr.aggiungi("Lettura password durante la digitazione", AddressOf MenuLetturaPassword)
            menuScr.aggiungi("Blocco note", AddressOf MostraMenuScritturaBloccoNote)
            menuScr.aggiungi("Word", AddressOf MostraMenuScritturaWord)
            menuScr.avvia("Scrittura")
        Catch ex As Exception
            logger.ScriviLog("MostraMenuScrittura eccezione: " & ex.Message)
        End Try
    End Sub

    Private Sub MostraMenuLettura()
        Try
            Dim menuLet As New WGMenu()
            menuLet.aggiungi("Lettura punteggiatura", AddressOf MenuLetturaPunteggiaturaGenerale)
            menuLet.aggiungi("Lettura dei numeri", AddressOf MenuModalitaLetturaNumeri)
            menuLet.aggiungi("Blocco note", AddressOf MostraMenuLetturaBloccoNote)
            menuLet.aggiungi("Word", AddressOf MostraMenuLetturaWord)
            menuLet.avvia("Lettura")
        Catch ex As Exception
            logger.ScriviLog("MostraMenuLettura eccezione: " & ex.Message)
        End Try
    End Sub

    Private Sub MostraMenuScritturaBloccoNote()
        Try
            Dim m As New WGMenu()
            m.aggiungi("Tipo di carattere", AddressOf MenuFontPredefinitoBloccoNote)
            m.aggiungi("Dimensione carattere", AddressOf MenuDimensionePredefinitaBloccoNote)
            m.aggiungi("Maiuscola automatica", AddressOf MenuMaiuscolaAutomaticaBloccoNote)
            m.aggiungi("Lettura punteggiatura durante la scrittura", AddressOf MenuLetturaPunteggiaturaScritturaBloccoNote)
            m.avvia("Blocco note")
        Catch ex As Exception
            logger.ScriviLog("MostraMenuScritturaBloccoNote eccezione: " & ex.Message)
        End Try
    End Sub

    Private Sub MostraMenuLetturaBloccoNote()
        Try
            Dim m As New WGMenu()
            m.aggiungi("Lettura punteggiatura", AddressOf MenuLetturaPunteggiaturaBloccoNote)
            m.aggiungi("Pausa tra le righe in lettura continua", AddressOf MenuPausaLetturaContinuaBloccoNote)
            m.avvia("Blocco note")
        Catch ex As Exception
            logger.ScriviLog("MostraMenuLetturaBloccoNote eccezione: " & ex.Message)
        End Try
    End Sub

    Private Sub MostraMenuScritturaWord()
        Try
            Dim menuWordS As New WGMenu()
            menuWordS.aggiungi("Documento e salvataggio", AddressOf MostraMenuWordDocumento)
            menuWordS.aggiungi("Carattere e paragrafo", AddressOf MostraMenuWordCarattere)
            menuWordS.aggiungi("Zoom", AddressOf MostraMenuWordZoom)
            menuWordS.aggiungi("Maiuscola automatica", AddressOf MenuMaiuscolaAutomaticaWordProcessor)
            menuWordS.aggiungi("Lettura punteggiatura durante la scrittura", AddressOf MenuLetturaPunteggiaturaScritturaWord)
            menuWordS.avvia("Word")
        Catch ex As Exception
            logger.ScriviLog("MostraMenuScritturaWord eccezione: " & ex.Message)
        End Try
    End Sub

    Private Sub MostraMenuLetturaWord()
        Try
            Dim m As New WGMenu()
            m.aggiungi("Lettura punteggiatura", AddressOf MenuLetturaPunteggiaturaWord)
            m.aggiungi("Lettura numero nota durante lo scorrimento", AddressOf MenuLeggiNumeroNotaScorrimento)
            m.aggiungi("Elimina nota quando elimino la parola collegata", AddressOf MenuEliminaNotaConParola)
            m.aggiungi("Apertura nota: nel documento o campo separato", AddressOf MenuModificaNoteNelDocumento)
            m.aggiungi("Annuncio formattazione", AddressOf MenuAnnuncioFormattazioneWord)
            m.aggiungi("Effetto sonoro al cambio pagina", AddressOf MenuFruscioPaginaWord)
            m.aggiungi("Lettura intestazione e piè di pagina al cambio pagina", AddressOf MenuLeggiIntestazioneCambioPagina)
            m.avvia("Word")
        Catch ex As Exception
            logger.ScriviLog("MostraMenuLetturaWord eccezione: " & ex.Message)
        End Try
    End Sub

    Private Sub MenuEcoDigitazione()
        Try
            Dim m As New WGMenu()
            m.aggiungi("Disattivato", Sub() ImpostaEcoDigitazione("0", "Eco di digitazione disattivato."))
            m.aggiungi("Solo caratteri", Sub() ImpostaEcoDigitazione("1", "Eco di digitazione impostato su: Solo caratteri."))
            m.aggiungi("Solo parole", Sub() ImpostaEcoDigitazione("2", "Eco di digitazione impostato su: Solo parole."))
            m.aggiungi("Caratteri e parole", Sub() ImpostaEcoDigitazione("3", "Eco di digitazione impostato su: Caratteri e parole."))
            Dim idxEco As Integer = 0
            Integer.TryParse(impostazioniComuni.EchoDigitazione, idxEco)
            If idxEco < 0 OrElse idxEco > 3 Then idxEco = 0
            m.posiziona(idxEco)
            m.avvia("Eco di digitazione", True)
        Catch ex As Exception
            logger.ScriviLog("MenuEcoDigitazione eccezione: " & ex.Message)
        End Try
    End Sub

    Private Sub ImpostaEcoDigitazione(valore As String, messaggioFeedback As String)
        Try
            impostazioniComuni.EchoDigitazione = valore
            Dim msg As New WGMessaggi()
            msg.Messaggio(messaggioFeedback)
            msg.ShowDialog()
        Catch ex As Exception
            logger.ScriviLog("ImpostaEcoDigitazione eccezione: " & ex.Message)
        End Try
    End Sub

    Private Sub MenuLetturaPunteggiaturaGenerale()
        Try
            Dim m As New WGMenu()
            m.aggiungi("Nessuna", Sub() SalvaConfigurazioneGenerica("livello_punteggiatura_lettura", "0", "La punteggiatura non verrà letta."))
            m.aggiungi("Poca", Sub() SalvaConfigurazioneGenerica("livello_punteggiatura_lettura", "1", "Verranno letti solo i simboli tecnici, come chiocciola, cancelletto e percentuale."))
            m.aggiungi("Molta", Sub() SalvaConfigurazioneGenerica("livello_punteggiatura_lettura", "2", "Verranno letti simboli tecnici, parentesi, virgolette, trattini, punto e virgola e due punti."))
            m.aggiungi("Tutta", Sub() SalvaConfigurazioneGenerica("livello_punteggiatura_lettura", "3", "Verrà letta tutta la punteggiatura, compresi punti, virgole e punti interrogativi."))
            m.posiziona(IndiceLivelloPunteggiatura())
            m.avvia("Lettura punteggiatura", True)
        Catch ex As Exception
            logger.ScriviLog("MenuLetturaPunteggiaturaGenerale eccezione: " & ex.Message)
        End Try
    End Sub

    Private Sub MenuLetturaPunteggiaturaScritturaGenerale()
        Try
            Dim m As New WGMenu()
            m.aggiungi("Nessuna", Sub() SalvaConfigurazioneGenerica("livello_punteggiatura_scrittura", "0", "Durante la scrittura non verranno letti simboli o punteggiatura."))
            m.aggiungi("Poca", Sub() SalvaConfigurazioneGenerica("livello_punteggiatura_scrittura", "1", "Durante la scrittura verranno letti solo i simboli tecnici, come chiocciola, cancelletto e percentuale."))
            m.aggiungi("Molta", Sub() SalvaConfigurazioneGenerica("livello_punteggiatura_scrittura", "2", "Durante la scrittura verranno letti simboli tecnici, parentesi, virgolette, trattini, punto e virgola e due punti."))
            m.aggiungi("Tutta", Sub() SalvaConfigurazioneGenerica("livello_punteggiatura_scrittura", "3", "Durante la scrittura verrà letta tutta la punteggiatura, compresi punti, virgole e punti interrogativi."))
            m.posiziona(IndiceLivelloPunteggiaturaScrittura())
            m.avvia("Lettura punteggiatura durante la scrittura", True)
        Catch ex As Exception
            logger.ScriviLog("MenuLetturaPunteggiaturaScritturaGenerale eccezione: " & ex.Message)
        End Try
    End Sub

    Private Sub MenuModificaNoteNelDocumento()
        Try
            Dim m As New WGMenu()
            m.aggiungi("Apri la nota nel documento", Sub() SalvaConfigurazioneGenerica("modifica_note_nel_documento", "1", "Quando confermi una nota con Invio, ti sposterai direttamente nel documento per modificarla."))
            m.aggiungi("Apri la nota nel suo campo separato", Sub() SalvaConfigurazioneGenerica("modifica_note_nel_documento", "0", "Quando confermi una nota con Invio, si aprirà il campo di modifica separato."))
            Dim impostazioni As New WGImpostazioniComuni()
            m.posiziona(If(impostazioni.ModificaNoteNelDocumento, 0, 1))
            m.avvia("Apertura nota: nel documento o campo separato", True)
        Catch ex As Exception
            logger.ScriviLog("MenuModificaNoteNelDocumento eccezione: " & ex.Message)
        End Try
    End Sub

    Private Sub MenuEliminaNotaConParola()
        Try
            Dim m As New WGMenu()
            m.aggiungi("Attiva", Sub() SalvaConfigurazioneGenerica("elimina_nota_con_parola", "1", "Cancellando la parola o il collegamento a cui è agganciata una nota, la nota verrà eliminata automaticamente."))
            m.aggiungi("Disattiva", Sub() SalvaConfigurazioneGenerica("elimina_nota_con_parola", "0", "Le note non verranno più eliminate automaticamente cancellando la parola a cui sono agganciate."))
            Dim impostazioni As New WGImpostazioniComuni()
            m.posiziona(If(impostazioni.EliminaNotaConParola, 0, 1))
            m.avvia("Elimina nota quando elimino la parola collegata", True)
        Catch ex As Exception
            logger.ScriviLog("MenuEliminaNotaConParola eccezione: " & ex.Message)
        End Try
    End Sub

    Private Sub MenuLeggiNumeroNotaScorrimento()
        Try
            Dim m As New WGMenu()
            m.aggiungi("Leggi il numero della nota", Sub() SalvaConfigurazioneGenerica("leggi_numero_nota_scorrimento", "1", "Durante lo scorrimento del testo con le frecce verrà annunciato il numero delle note incontrate."))
            m.aggiungi("Non leggere il numero della nota", Sub() SalvaConfigurazioneGenerica("leggi_numero_nota_scorrimento", "0", "Durante lo scorrimento del testo con le frecce le note non verranno più annunciate."))
            m.posiziona(IndiceBinario("leggi_numero_nota_scorrimento", "1", "1"))
            m.avvia("Lettura numero nota", True)
        Catch ex As Exception
            logger.ScriviLog("MenuLeggiNumeroNotaScorrimento eccezione: " & ex.Message)
        End Try
    End Sub

    Private Sub MenuMaiuscolaAutomaticaBloccoNote()
        Try
            Dim m As New WGMenu()
            m.aggiungi("Attiva maiuscola automatica", Sub() SalvaConfigurazioneGenerica("maiuscola_automatica_campo", "1", "Nel blocco note, l'inserimento automatico della maiuscola è attivo."))
            m.aggiungi("Disattiva maiuscola automatica", Sub() SalvaConfigurazioneGenerica("maiuscola_automatica_campo", "0", "Nel blocco note, l'inserimento automatico della maiuscola è disattivato."))
            m.posiziona(IndiceBinario("maiuscola_automatica_campo", "1", "1"))
            m.avvia("Maiuscola automatica", True)
        Catch ex As Exception
            logger.ScriviLog("MenuMaiuscolaAutomaticaBloccoNote eccezione: " & ex.Message)
        End Try
    End Sub

    Private Sub MenuMaiuscolaAutomaticaWordProcessor()
        Try
            Dim m As New WGMenu()
            m.aggiungi("Attiva maiuscola automatica", Sub() SalvaConfigurazioneGenerica("maiuscola_automatica", "1", "Nel word processor, l'inserimento automatico della maiuscola è attivo."))
            m.aggiungi("Disattiva maiuscola automatica", Sub() SalvaConfigurazioneGenerica("maiuscola_automatica", "0", "Nel word processor, l'inserimento automatico della maiuscola è disattivato."))
            m.posiziona(IndiceBinario("maiuscola_automatica", "1", "1"))
            m.avvia("Maiuscola automatica", True)
        Catch ex As Exception
            logger.ScriviLog("MenuMaiuscolaAutomaticaWordProcessor eccezione: " & ex.Message)
        End Try
    End Sub

    Private Sub MenuControlloOrtografico()
        Try
            Dim m As New WGMenu()
            m.aggiungi("Attiva controllo ortografico", Sub() ImpostaControlloOrtografico(True, "Controllo ortografico in background attivato."))
            m.aggiungi("Disattiva controllo ortografico", Sub() ImpostaControlloOrtografico(False, "Controllo ortografico in background disattivato."))
            m.posiziona(If(impostazioniComuni.AbilitaCorrettoreAttivo, 0, 1))
            m.avvia("Controllo ortografico", True)
        Catch ex As Exception
            logger.ScriviLog("MenuControlloOrtografico eccezione: " & ex.Message)
        End Try
    End Sub

    Private Sub ImpostaControlloOrtografico(attivo As Boolean, messaggioFeedback As String)
        Try
            impostazioniComuni.AbilitaCorrettoreAttivo = attivo
            Dim msg As New WGMessaggi()
            msg.Messaggio(messaggioFeedback)
            msg.ShowDialog()
        Catch ex As Exception
            logger.ScriviLog("ImpostaControlloOrtografico eccezione: " & ex.Message)
        End Try
    End Sub

    Private Sub MenuLetturaPassword()
        Try
            Dim m As New WGMenu()
            m.aggiungi("Annuncia ""asterisco"" (non leggere il carattere)", Sub() ImpostaLetturaPassword(False, "Durante la digitazione nei campi password verrà annunciato ""asterisco"" invece del carattere digitato."))
            m.aggiungi("Leggi il carattere digitato in chiaro", Sub() ImpostaLetturaPassword(True, "Durante la digitazione nei campi password verrà annunciato il carattere digitato in chiaro."))
            m.posiziona(If(impostazioniComuni.LeggiPasswordAttivo, 1, 0))
            m.avvia("Lettura password durante la digitazione", True)
        Catch ex As Exception
            logger.ScriviLog("MenuLetturaPassword eccezione: " & ex.Message)
        End Try
    End Sub

    Private Sub ImpostaLetturaPassword(attiva As Boolean, messaggioFeedback As String)
        Try
            impostazioniComuni.LeggiPasswordAttivo = attiva
            Dim msg As New WGMessaggi()
            msg.Messaggio(messaggioFeedback)
            msg.ShowDialog()
        Catch ex As Exception
            logger.ScriviLog("ImpostaLetturaPassword eccezione: " & ex.Message)
        End Try
    End Sub

    Private Sub MenuSalvataggioAutomaticoWord()
        Dim m As New WGMenu()
        m.aggiungi("Disattivato", Sub() SalvaConfigurazioneGenerica("intervallo_salvataggio", "0", "Salvataggio automatico disattivato."))
        m.aggiungi("Ogni minuto", Sub() SalvaConfigurazioneGenerica("intervallo_salvataggio", "60000", "Salvataggio automatico impostato ogni minuto."))
        m.aggiungi("Ogni 3 minuti", Sub() SalvaConfigurazioneGenerica("intervallo_salvataggio", "180000", "Salvataggio automatico impostato ogni 3 minuti."))
        m.aggiungi("Ogni 5 minuti", Sub() SalvaConfigurazioneGenerica("intervallo_salvataggio", "300000", "Salvataggio automatico impostato ogni 5 minuti."))
        m.aggiungi("Ogni 10 minuti", Sub() SalvaConfigurazioneGenerica("intervallo_salvataggio", "600000", "Salvataggio automatico impostato ogni 10 minuti."))
        Dim valSalva As String = LeggiConfigValore("intervallo_salvataggio", "0")
        Dim idxSalva As Integer = 0
        Select Case valSalva
            Case "60000"
                idxSalva = 1
            Case "180000"
                idxSalva = 2
            Case "300000"
                idxSalva = 3
            Case "600000"
                idxSalva = 4
        End Select
        m.posiziona(idxSalva)
        m.avvia("Salvataggio automatico", True)
    End Sub


    Private Sub MenuModalitaLetturaNumeri()
        Try
            Dim m As New WGMenu()
            m.aggiungi("Numero intero", Sub() SalvaConfigurazioneGenerica("modalita_lettura_numeri", "intero", "I numeri verranno letti per intero, ad esempio quattro miliardi."))
            m.aggiungi("Cifra singola", Sub() SalvaConfigurazioneGenerica("modalita_lettura_numeri", "cifra", "I numeri verranno letti una cifra alla volta, ad esempio quattro zero zero zero."))
            m.aggiungi("A coppie", Sub() SalvaConfigurazioneGenerica("modalita_lettura_numeri", "coppie", "I numeri verranno letti a coppie di cifre."))
            m.aggiungi("A tre a tre", Sub() SalvaConfigurazioneGenerica("modalita_lettura_numeri", "triplette", "I numeri verranno letti a gruppi di tre cifre."))
            Dim impostazioni As New WGImpostazioniComuni()
            Dim indiceCorrente As Integer = 0
            Select Case impostazioni.ModalitaLetturaNumeri
                Case "cifra" : indiceCorrente = 1
                Case "coppie" : indiceCorrente = 2
                Case "triplette" : indiceCorrente = 3
                Case Else : indiceCorrente = 0
            End Select
            m.posiziona(indiceCorrente)
            m.avvia("Lettura dei numeri", True)
        Catch ex As Exception
            logger.ScriviLog("MenuModalitaLetturaNumeri eccezione: " & ex.Message)
        End Try
    End Sub

    Private Sub MostraMenuWordZoom()
        Try
            Dim m As New WGMenu()
            m.aggiungi("Livello di zoom iniziale", AddressOf MenuZoomInizialeWord)
            m.aggiungi("Incremento zoom", AddressOf MenuPassoZoomWord)
            m.avvia("Zoom")
        Catch ex As Exception
            logger.ScriviLog("MostraMenuWordZoom eccezione: " & ex.Message)
        End Try
    End Sub

    Private Function IndiceBinario(chiave As String, valorePrimaVoce As String, defaultVal As String) As Integer
        Try
            If String.Equals(LeggiConfigValore(chiave, defaultVal), valorePrimaVoce, StringComparison.OrdinalIgnoreCase) Then Return 0
            Return 1
        Catch ex As Exception
            logger.ScriviLog("IndiceBinario eccezione: " & ex.Message)
            Return 0
        End Try
    End Function

    Private Sub MenuFruscioPaginaWord()
        Try
            Dim m As New WGMenu()
            m.aggiungi("Attiva effetto sonoro al cambio pagina", Sub() SalvaConfigurazioneGenerica("fruscio_pagina_attivo", "1", "Effetto sonoro al cambio pagina attivato."))
            m.aggiungi("Disattiva effetto sonoro al cambio pagina", Sub() SalvaConfigurazioneGenerica("fruscio_pagina_attivo", "0", "Effetto sonoro al cambio pagina disattivato."))
            m.posiziona(IndiceBinario("fruscio_pagina_attivo", "1", "1"))
            m.avvia("Effetto sonoro al cambio pagina", True)
        Catch ex As Exception
            logger.ScriviLog("MenuFruscioPaginaWord eccezione: " & ex.Message)
        End Try
    End Sub

    Private Sub MenuLetturaPunteggiaturaWord()
        Try
            Dim m As New WGMenu()
            m.aggiungi("Nessuna", Sub() SalvaConfigurazioneGenerica("livello_punteggiatura_lettura", "0", "La punteggiatura non verrà letta."))
            m.aggiungi("Poca", Sub() SalvaConfigurazioneGenerica("livello_punteggiatura_lettura", "1", "Verranno letti solo i simboli tecnici, come chiocciola, cancelletto e percentuale."))
            m.aggiungi("Molta", Sub() SalvaConfigurazioneGenerica("livello_punteggiatura_lettura", "2", "Verranno letti simboli tecnici, parentesi, virgolette, trattini, punto e virgola e due punti."))
            m.aggiungi("Tutta", Sub() SalvaConfigurazioneGenerica("livello_punteggiatura_lettura", "3", "Verrà letta tutta la punteggiatura, compresi punti, virgole e punti interrogativi."))
            m.posiziona(IndiceLivelloPunteggiatura())
            m.avvia("Lettura punteggiatura", True)
        Catch ex As Exception
            logger.ScriviLog("MenuLetturaPunteggiaturaWord eccezione: " & ex.Message)
        End Try
    End Sub

    Private Sub MenuAnnuncioFormattazioneWord()
        Try
            Dim m As New WGMenu()
            m.aggiungi("Attiva annuncio formattazione", Sub() SalvaConfigurazioneGenerica("annuncia_formattazione", "1", "Annuncio dei cambi di formattazione attivato."))
            m.aggiungi("Disattiva annuncio formattazione", Sub() SalvaConfigurazioneGenerica("annuncia_formattazione", "0", "Annuncio dei cambi di formattazione disattivato."))
            m.posiziona(IndiceBinario("annuncia_formattazione", "1", "0"))
            m.avvia("Annuncio formattazione", True)
        Catch ex As Exception
            logger.ScriviLog("MenuAnnuncioFormattazioneWord eccezione: " & ex.Message)
        End Try
    End Sub

    Private Sub MenuFontPredefinitoBloccoNote()
        Try
            menuFontBloccoNote = New WGMenuLista()
            menuFontBloccoNote.multiselezioneConsentita = False
            menuFontBloccoNote.impostaTitolo("Scegli il carattere predefinito per il blocco note")
            menuFontBloccoNote.aggiungiElemento("Arial", "Arial")
            menuFontBloccoNote.aggiungiElemento("Calibri", "Calibri")
            menuFontBloccoNote.aggiungiElemento("Times New Roman", "Times New Roman")
            menuFontBloccoNote.aggiungiElemento("Verdana", "Verdana")
            menuFontBloccoNote.aggiungiElemento("Segoe UI", "Segoe UI")
            menuFontBloccoNote.aggiungiElemento("Courier New", "Courier New")
            AddHandler menuFontBloccoNote.escPremuto, AddressOf ChiudiMenuFontBloccoNote
            AddHandler menuFontBloccoNote.ElementoSelezionato, AddressOf FontBloccoNoteSelezionato
            menuFontBloccoNote.posiziona(LeggiConfigValore("font_predefinito_campo", "Arial"))
            menuFontBloccoNote.avvia()
        Catch ex As Exception
            logger.ScriviLog("MenuFontPredefinitoBloccoNote eccezione: " & ex.Message)
        End Try
    End Sub

    Private Sub MenuPausaLetturaContinuaBloccoNote()
        Try
            Dim m As New WGMenu()
            m.aggiungi("Breve (1 secondo)", Sub() SalvaConfigurazioneGenerica("intervallo_pausa_lettura_continua", "1000", "Pausa tra le righe impostata su 1 secondo."))
            m.aggiungi("Normale (2 secondi)", Sub() SalvaConfigurazioneGenerica("intervallo_pausa_lettura_continua", "2000", "Pausa tra le righe impostata su 2 secondi."))
            m.aggiungi("Lunga (3 secondi)", Sub() SalvaConfigurazioneGenerica("intervallo_pausa_lettura_continua", "3000", "Pausa tra le righe impostata su 3 secondi."))
            m.posiziona(IndiceMultiplo("intervallo_pausa_lettura_continua", New List(Of String) From {"1000", "2000", "3000"}, "2000"))
            m.avvia("Pausa tra le righe in lettura continua", True)
        Catch ex As Exception
            logger.ScriviLog("MenuPausaLetturaContinuaBloccoNote eccezione: " & ex.Message)
        End Try
    End Sub

    Private Sub MenuLetturaPunteggiaturaScritturaBloccoNote()
        Try
            Dim m As New WGMenu()
            m.aggiungi("Nessuna", Sub() SalvaConfigurazioneGenerica("livello_punteggiatura_scrittura", "0", "Durante la scrittura non verranno letti simboli o punteggiatura."))
            m.aggiungi("Poca", Sub() SalvaConfigurazioneGenerica("livello_punteggiatura_scrittura", "1", "Durante la scrittura verranno letti solo i simboli tecnici, come chiocciola, cancelletto e percentuale."))
            m.aggiungi("Molta", Sub() SalvaConfigurazioneGenerica("livello_punteggiatura_scrittura", "2", "Durante la scrittura verranno letti simboli tecnici, parentesi, virgolette, trattini, punto e virgola e due punti."))
            m.aggiungi("Tutta", Sub() SalvaConfigurazioneGenerica("livello_punteggiatura_scrittura", "3", "Durante la scrittura verrà letta tutta la punteggiatura, compresi punti, virgole e punti interrogativi."))
            m.posiziona(IndiceLivelloPunteggiaturaScrittura())
            m.avvia("Lettura punteggiatura durante la scrittura", True)
        Catch ex As Exception
            logger.ScriviLog("MenuLetturaPunteggiaturaScritturaBloccoNote eccezione: " & ex.Message)
        End Try
    End Sub

    Private Sub MostraMenuWordCarattere()
        Try
            Dim m As New WGMenu()
            m.aggiungi("Tipo di carattere", AddressOf MenuFontPredefinitoWord)
            m.aggiungi("Dimensione carattere", AddressOf MenuDimensionePredefinitaWord)
            m.aggiungi("Dimensione titoli", AddressOf MostraMenuDimensioniTitoloWord)
            m.aggiungi("Interlinea", AddressOf MenuPassoInterlineaWord)
            m.avvia("Carattere e paragrafo")
        Catch ex As Exception
            logger.ScriviLog("MostraMenuWordCarattere eccezione: " & ex.Message)
        End Try
    End Sub

    Private Function LeggiConfigValore(chiave As String, defaultVal As String) As String
        Try
            Dim v As String = configManager.LeggiValore(chiave)
            If String.IsNullOrWhiteSpace(v) Then Return defaultVal
            Return v.Trim()
        Catch ex As Exception
            logger.ScriviLog("LeggiConfigValore eccezione: " & ex.Message)
            Return defaultVal
        End Try
    End Function

    Private Sub MenuLetturaPunteggiaturaBloccoNote()
        Try
            Dim m As New WGMenu()
            m.aggiungi("Nessuna", Sub() SalvaConfigurazioneGenerica("livello_punteggiatura_lettura", "0", "La punteggiatura non verrà letta."))
            m.aggiungi("Poca", Sub() SalvaConfigurazioneGenerica("livello_punteggiatura_lettura", "1", "Verranno letti solo i simboli tecnici, come chiocciola, cancelletto e percentuale."))
            m.aggiungi("Molta", Sub() SalvaConfigurazioneGenerica("livello_punteggiatura_lettura", "2", "Verranno letti simboli tecnici, parentesi, virgolette, trattini, punto e virgola e due punti."))
            m.aggiungi("Tutta", Sub() SalvaConfigurazioneGenerica("livello_punteggiatura_lettura", "3", "Verrà letta tutta la punteggiatura, compresi punti, virgole e punti interrogativi."))
            m.posiziona(IndiceLivelloPunteggiatura())
            m.avvia("Lettura punteggiatura", True)
        Catch ex As Exception
            logger.ScriviLog("MenuLetturaPunteggiaturaBloccoNote eccezione: " & ex.Message)
        End Try
    End Sub

    Private Sub MostraMenuWordDocumento()
        Try
            Dim m As New WGMenu()
            m.aggiungi("Nome autore", AddressOf ImpostaNomeAutoreWord)
            m.aggiungi("Formato pagina", AddressOf MenuFormatoPaginaWord)
            m.aggiungi("Salvataggio automatico", AddressOf MenuSalvataggioAutomaticoWord)
            m.avvia("Documento e salvataggio")
        Catch ex As Exception
            logger.ScriviLog("MostraMenuWordDocumento eccezione: " & ex.Message)
        End Try
    End Sub

    Private Sub SalvaConfigurazioneGenerica(id As String, valore As String, Optional messaggioFeedback As String = "")
        SalvaConfig(id, valore)
        If Not String.IsNullOrEmpty(messaggioFeedback) Then

            Dim msg As New WGMessaggi()
            msg.Messaggio(messaggioFeedback)
            msg.ShowDialog()
        End If
    End Sub

    Private Sub MenuLetturaPunteggiaturaScritturaWord()
        Try
            Dim m As New WGMenu()
            m.aggiungi("Nessuna", Sub() SalvaConfigurazioneGenerica("livello_punteggiatura_scrittura", "0", "Durante la scrittura non verranno letti simboli o punteggiatura."))
            m.aggiungi("Poca", Sub() SalvaConfigurazioneGenerica("livello_punteggiatura_scrittura", "1", "Durante la scrittura verranno letti solo i simboli tecnici, come chiocciola, cancelletto e percentuale."))
            m.aggiungi("Molta", Sub() SalvaConfigurazioneGenerica("livello_punteggiatura_scrittura", "2", "Durante la scrittura verranno letti simboli tecnici, parentesi, virgolette, trattini, punto e virgola e due punti."))
            m.aggiungi("Tutta", Sub() SalvaConfigurazioneGenerica("livello_punteggiatura_scrittura", "3", "Durante la scrittura verrà letta tutta la punteggiatura, compresi punti, virgole e punti interrogativi."))
            m.posiziona(IndiceLivelloPunteggiaturaScrittura())
            m.avvia("Lettura punteggiatura durante la scrittura", True)
        Catch ex As Exception
            logger.ScriviLog("MenuLetturaPunteggiaturaScritturaWord eccezione: " & ex.Message)
        End Try
    End Sub

    Private Sub MenuLeggiIntestazioneCambioPagina()
        Try
            Dim m As New WGMenu()
            m.aggiungi("Leggi intestazione e piè di pagina al cambio pagina", Sub() SalvaConfigurazioneGenerica("leggi_intestazione_cambio_pagina", "1", "Al cambio pagina verranno lette l'intestazione e il piè di pagina."))
            m.aggiungi("Non leggere intestazione e piè di pagina al cambio pagina", Sub() SalvaConfigurazioneGenerica("leggi_intestazione_cambio_pagina", "0", "Al cambio pagina non verranno più lette l'intestazione e il piè di pagina."))
            m.posiziona(IndiceBinario("leggi_intestazione_cambio_pagina", "1", "0"))
            m.avvia("Lettura intestazione al cambio pagina", True)
        Catch ex As Exception
            logger.ScriviLog("MenuLeggiIntestazioneCambioPagina eccezione: " & ex.Message)
        End Try
    End Sub

    Private Function IndiceLivelloPunteggiatura() As Integer
        Try
            Dim impostazioni As New WGImpostazioniComuni()
            Return impostazioni.LivelloLetturaPunteggiatura
        Catch ex As Exception
            logger.ScriviLog("IndiceLivelloPunteggiatura eccezione: " & ex.Message)
            Return 3
        End Try
    End Function

    Private Function IndiceLivelloPunteggiaturaScrittura() As Integer
        Try
            Dim impostazioni As New WGImpostazioniComuni()
            Return impostazioni.LivelloScritturaPunteggiatura
        Catch ex As Exception
            logger.ScriviLog("IndiceLivelloPunteggiaturaScrittura eccezione: " & ex.Message)
            Return 3
        End Try
    End Function

    Private Sub MenuDimensionePredefinitaBloccoNote()
        Try
            menuDimBloccoNote = New WGMenuLista()
            menuDimBloccoNote.multiselezioneConsentita = False
            menuDimBloccoNote.impostaTitolo("Scegli la dimensione predefinita del testo nel blocco note")
            Dim dimensioni() As Integer = {10, 12, 14, 16, 18, 20, 22, 24}
            For Each d In dimensioni
                menuDimBloccoNote.aggiungiElemento(d.ToString() & " punti", d.ToString())
            Next
            AddHandler menuDimBloccoNote.escPremuto, AddressOf ChiudiMenuDimBloccoNote
            AddHandler menuDimBloccoNote.ElementoSelezionato, AddressOf DimBloccoNoteSelezionata
            menuDimBloccoNote.posiziona(LeggiConfigValore("dimensione_predefinita_campo", "18"))
            menuDimBloccoNote.avvia()
        Catch ex As Exception
            logger.ScriviLog("MenuDimensionePredefinitaBloccoNote eccezione: " & ex.Message)
        End Try
    End Sub


    Private Sub FontBloccoNoteSelezionato()
        Try
            Dim ids As List(Of String) = menuFontBloccoNote.ottieniElementi()
            If ids.Count > 0 Then
                Dim fontScelto As String = ids(0).ToString()
                SalvaConfigurazioneGenerica("font_predefinito_campo", fontScelto, "Carattere predefinito del blocco note impostato su " & fontScelto & ".")
                menuFontBloccoNote.abbandona()
            End If
        Catch ex As Exception
            logger.ScriviLog("FontBloccoNoteSelezionato eccezione: " & ex.Message)
        End Try
    End Sub

    Private Sub MenuPassoInterlineaWord()
        Try
            Dim valori As New List(Of String) From {"0.25", "0.5", "1.0"}
            Dim m As New WGMenu()
            For Each v In valori
                Dim vCatturato As String = v
                m.aggiungi(vCatturato, Sub() SalvaConfigurazioneGenerica("passo_interlinea", vCatturato, "Passo dell'interlinea impostato su " & vCatturato & "."))
            Next
            m.posiziona(IndiceMultiplo("passo_interlinea", valori, "0.5"))
            m.avvia("Interlinea", True)
        Catch ex As Exception
            logger.ScriviLog("MenuPassoInterlineaWord eccezione: " & ex.Message)
        End Try
    End Sub

    Private menuDimBloccoNote As WGMenuLista

    Private Sub DimBloccoNoteSelezionata()
        Try
            Dim ids As List(Of String) = menuDimBloccoNote.ottieniElementi()
            If ids.Count > 0 Then
                Dim dimScelta As String = ids(0).ToString()
                SalvaConfigurazioneGenerica("dimensione_predefinita_campo", dimScelta, "Dimensione predefinita del testo nel blocco note impostata su " & dimScelta & " punti.")
                menuDimBloccoNote.abbandona()
            End If
        Catch ex As Exception
            logger.ScriviLog("DimBloccoNoteSelezionata eccezione: " & ex.Message)
        End Try
    End Sub

    Private Sub ChiudiMenuDimBloccoNote()
        Try
            menuDimBloccoNote.abbandona()
        Catch ex As Exception
            logger.ScriviLog("ChiudiMenuDimBloccoNote eccezione: " & ex.Message)
        End Try
    End Sub

    Private Sub ImpostaNomeAutoreWord()
        Try
            Dim nomeAttuale As String = LeggiConfigValore("NomeAutore", Environment.UserName)
            campiAutoreWord = New Campi()
            campiAutoreWord.Aggiungi("Nome autore da usare nei documenti Word e ODT", "nomeautore", False, False, nomeAttuale)
            AddHandler campiAutoreWord.Fine, AddressOf ConfermaNomeAutoreWord
            campiAutoreWord.Avvia()
        Catch ex As Exception
            logger.ScriviLog("ImpostaNomeAutoreWord eccezione: " & ex.Message)
        End Try
    End Sub

    Private Sub ChiudiMenuFontBloccoNote()
        Try
            menuFontBloccoNote.abbandona()
        Catch ex As Exception
            logger.ScriviLog("ChiudiMenuFontBloccoNote eccezione: " & ex.Message)
        End Try
    End Sub

    Private Sub MenuPassoZoomWord()
        Try
            Dim valori As New List(Of String) From {"0.05", "0.1", "0.15", "0.25"}
            Dim m As New WGMenu()
            For Each v In valori
                Dim vCatturato As String = v
                m.aggiungi(vCatturato, Sub() SalvaConfigurazioneGenerica("passo_zoom", vCatturato, "Passo dello zoom impostato su " & vCatturato & "."))
            Next
            m.posiziona(IndiceMultiplo("passo_zoom", valori, "0.1"))
            m.avvia("Incremento zoom", True)
        Catch ex As Exception
            logger.ScriviLog("MenuPassoZoomWord eccezione: " & ex.Message)
        End Try
    End Sub

    Private Sub MenuDimensionePredefinitaWord()
        Try
            menuDimWord = New WGMenuLista()
            menuDimWord.multiselezioneConsentita = False
            menuDimWord.impostaTitolo("Scegli la dimensione predefinita del testo")
            Dim dimensioni() As Integer = {8, 9, 10, 11, 12, 14, 16, 18}
            For Each d In dimensioni
                menuDimWord.aggiungiElemento(d.ToString() & " punti", d.ToString())
            Next
            AddHandler menuDimWord.escPremuto, AddressOf ChiudiMenuDimWord
            AddHandler menuDimWord.ElementoSelezionato, AddressOf DimWordSelezionata
            menuDimWord.posiziona(LeggiConfigValore("dimensione_predefinita", "11"))
            menuDimWord.avvia()
        Catch ex As Exception
            logger.ScriviLog("MenuDimensionePredefinitaWord eccezione: " & ex.Message)
        End Try
    End Sub

    Private menuFontBloccoNote As WGMenuLista

    Private Sub MostraMenuDimensioniTitoloWord()
        Try
            Dim m As New WGMenu()
            m.aggiungi("Titolo 1", Sub() MenuDimensioneTitoloWord(1))
            m.aggiungi("Titolo 2", Sub() MenuDimensioneTitoloWord(2))
            m.aggiungi("Titolo 3", Sub() MenuDimensioneTitoloWord(3))
            m.aggiungi("Titolo 4", Sub() MenuDimensioneTitoloWord(4))
            m.aggiungi("Titolo 5", Sub() MenuDimensioneTitoloWord(5))
            m.aggiungi("Titolo 6", Sub() MenuDimensioneTitoloWord(6))
            m.avvia("Dimensione titoli")
        Catch ex As Exception
            logger.ScriviLog("MostraMenuDimensioniTitoloWord eccezione: " & ex.Message)
        End Try
    End Sub

    Private Sub MenuFontPredefinitoWord()
        Try
            menuFontWord = New WGMenuLista()
            menuFontWord.multiselezioneConsentita = False
            menuFontWord.impostaTitolo("Scegli il carattere predefinito per i documenti Word")
            menuFontWord.aggiungiElemento("Arial", "Arial")
            menuFontWord.aggiungiElemento("Calibri", "Calibri")
            menuFontWord.aggiungiElemento("Times New Roman", "Times New Roman")
            menuFontWord.aggiungiElemento("Verdana", "Verdana")
            menuFontWord.aggiungiElemento("Segoe UI", "Segoe UI")
            menuFontWord.aggiungiElemento("Courier New", "Courier New")
            AddHandler menuFontWord.escPremuto, AddressOf ChiudiMenuFontWord
            AddHandler menuFontWord.ElementoSelezionato, AddressOf FontWordSelezionato
            menuFontWord.posiziona(LeggiConfigValore("font_predefinito", "Arial"))
            menuFontWord.avvia()
        Catch ex As Exception
            logger.ScriviLog("MenuFontPredefinitoWord eccezione: " & ex.Message)
        End Try
    End Sub

    Private Sub MenuZoomInizialeWord()
        Try
            Dim m As New WGMenu()
            m.aggiungi("75%", Sub() SalvaConfigurazioneGenerica("zoom_iniziale", "0.75", "Zoom iniziale dei documenti impostato al 75%."))
            m.aggiungi("100%", Sub() SalvaConfigurazioneGenerica("zoom_iniziale", "1.0", "Zoom iniziale dei documenti impostato al 100%."))
            m.aggiungi("125%", Sub() SalvaConfigurazioneGenerica("zoom_iniziale", "1.25", "Zoom iniziale dei documenti impostato al 125%."))
            m.aggiungi("150%", Sub() SalvaConfigurazioneGenerica("zoom_iniziale", "1.5", "Zoom iniziale dei documenti impostato al 150%."))
            m.posiziona(IndiceMultiplo("zoom_iniziale", New List(Of String) From {"0.75", "1.0", "1.25", "1.5"}, "1.0"))
            m.avvia("Livello di zoom iniziale", True)
        Catch ex As Exception
            logger.ScriviLog("MenuZoomInizialeWord eccezione: " & ex.Message)
        End Try
    End Sub

    Private Sub MenuFormatoPaginaWord()
        Try
            Dim m As New WGMenu()
            m.aggiungi("A4", Sub() SalvaConfigurazioneGenerica("formato_pagina_predefinito", "A4", "Formato pagina predefinito impostato su A4."))
            m.aggiungi("Letter", Sub() SalvaConfigurazioneGenerica("formato_pagina_predefinito", "Letter", "Formato pagina predefinito impostato su Letter."))
            m.posiziona(IndiceBinario("formato_pagina_predefinito", "A4", "A4"))
            m.avvia("Formato pagina predefinito", True)
        Catch ex As Exception
            logger.ScriviLog("MenuFormatoPaginaWord eccezione: " & ex.Message)
        End Try
    End Sub

    Private Function IndiceMultiplo(chiave As String, valori As List(Of String), defaultVal As String) As Integer
        Try
            Dim attuale As String = LeggiConfigValore(chiave, defaultVal)
            Dim idx As Integer = valori.FindIndex(Function(v) String.Equals(v, attuale, StringComparison.OrdinalIgnoreCase))
            If idx < 0 Then Return 0
            Return idx
        Catch ex As Exception
            logger.ScriviLog("IndiceMultiplo eccezione: " & ex.Message)
            Return 0
        End Try
    End Function


    Private Sub MenuDimensioneTitoloWord(livello As Integer)
        Try
            If livello < 1 OrElse livello > 6 Then Return
            Dim chiave As String = "dimensione_titolo_" & livello
            Dim defaults() As String = {"18", "16", "14", "13", "12", "11"}
            Dim defaultVal As String = defaults(livello - 1)
            Dim dimensioni() As Integer = {11, 12, 13, 14, 16, 18, 20, 22, 24, 28, 32}
            Dim valoriTesto As New List(Of String)
            Dim m As New WGMenu()
            For Each d In dimensioni
                Dim dCatturato As Integer = d
                valoriTesto.Add(dCatturato.ToString())
                m.aggiungi(dCatturato.ToString() & " punti", Sub() SalvaConfigurazioneGenerica(chiave, dCatturato.ToString(), "Dimensione del titolo " & livello & " impostata su " & dCatturato & " punti."))
            Next
            m.posiziona(IndiceMultiplo(chiave, valoriTesto, defaultVal))
            m.avvia("Dimensione titolo " & livello, True)
        Catch ex As Exception
            logger.ScriviLog("MenuDimensioneTitoloWord eccezione: " & ex.Message)
        End Try
    End Sub

    Private Sub ChiudiMenuFontWord()
        Try
            menuFontWord.abbandona()
        Catch ex As Exception
            logger.ScriviLog("ChiudiMenuFontWord eccezione: " & ex.Message)
        End Try
    End Sub

    Private Sub ChiudiMenuDimWord()
        Try
            menuDimWord.abbandona()
        Catch ex As Exception
            logger.ScriviLog("ChiudiMenuDimWord eccezione: " & ex.Message)
        End Try
    End Sub

    Private menuFontWord As WGMenuLista

    Private Sub FontWordSelezionato()
        Try
            Dim ids As List(Of String) = menuFontWord.ottieniElementi()
            If ids.Count > 0 Then
                Dim fontScelto As String = ids(0).ToString()
                SalvaConfigurazioneGenerica("font_predefinito", fontScelto, "Carattere predefinito dei documenti impostato su " & fontScelto & ".")
                menuFontWord.abbandona()
            End If
        Catch ex As Exception
            logger.ScriviLog("FontWordSelezionato eccezione: " & ex.Message)
        End Try
    End Sub

    Private menuDimWord As WGMenuLista

    Private Sub DimWordSelezionata()
        Try
            Dim ids As List(Of String) = menuDimWord.ottieniElementi()
            If ids.Count > 0 Then
                Dim dimScelta As String = ids(0).ToString()
                SalvaConfigurazioneGenerica("dimensione_predefinita", dimScelta, "Dimensione predefinita del testo impostata su " & dimScelta & " punti.")
                menuDimWord.abbandona()
            End If
        Catch ex As Exception
            logger.ScriviLog("DimWordSelezionata eccezione: " & ex.Message)
        End Try
    End Sub

    Private Sub ConfermaNomeAutoreWord()
        Try
            Dim nome As String = campiAutoreWord.RecuperaValore("nomeautore")
            campiAutoreWord = Nothing
            If String.IsNullOrWhiteSpace(nome) Then Return
            SalvaConfigurazioneGenerica("NomeAutore", nome.Trim(), "Nome autore dei documenti impostato su " & nome.Trim() & ".")
        Catch ex As Exception
            logger.ScriviLog("ConfermaNomeAutoreWord eccezione: " & ex.Message)
        End Try
    End Sub

    Private campiAutoreWord As Campi

End Class
