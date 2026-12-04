Imports System
Imports System.Collections.Generic
Imports System.Linq
Imports System.Threading
Imports System.Threading.Tasks
Imports System.Windows.Forms
Imports System.Diagnostics
Imports System.IO

''' <summary>
''' Le impostazioni della voce: sistema di lettura, voce, velocità, volume e musica abbassata mentre parla. Le usa anche WinGabriel Scuola.
''' </summary>
Public NotInheritable Class ImpostazioniVoce

    Private configManager As New WGConfig()
    Private logger As New wgcontrols.Logger()
    Private menutipo As WGMenuLista
    Private menuvoce As WGMenuLista
    Private menuvelocita As WGMenuLista
    Private menuvolume As WGMenuLista
    Private _configuraSintesiMp3 As Boolean = False
    Private processoincorso As WGProcessoInCorso
    Private impostazioniComuni As New WGImpostazioniComuni()
    Private _conversioneMp3Anteprima As WGConversioneMp3 = Nothing

    Private Sub RicaricaAffinata(lista As WGMenuLista, valoreAttuale As Integer)
        Try
            lista.pulisci()
            For i As Integer = 0 To 100
                lista.aggiungiElemento(i.ToString() & "%", i.ToString())
            Next
            If valoreAttuale >= 0 AndAlso valoreAttuale <= 100 Then
                lista.posiziona(valoreAttuale.ToString())
            End If
        Catch ex As Exception
            logger.ScriviLog("RicaricaAffinata eccezione: " & ex.Message & Environment.NewLine & ex.StackTrace)
        End Try
    End Sub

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
            _configuraSintesiMp3 = False
            Dim menuSintesi As New WGMenu()
            menuSintesi.aggiungi("Scegli sistema di lettura", AddressOf GestisciTipoSintesi)
            menuSintesi.aggiungi("Scegli voce", AddressOf GestisciSelezioneVoce)
            menuSintesi.aggiungi("Velocità voce", AddressOf GestisciVelocitaVoce)
            menuSintesi.aggiungi("Volume voce", AddressOf GestisciVolumeVoce)
            menuSintesi.aggiungi("Abbassa la musica mentre parla la voce", AddressOf ScegliAbbassaDuranteSintesi)
            menuSintesi.avvia("Voce")
        Catch ex As Exception
            logger.ScriviLog("ImpostazioniVoce.Mostra eccezione: " & ex.Message)
        End Try
    End Sub

    ''' <summary>Lo stesso menu, per le procedure guidate: ha la voce per continuare e alla fine, o con Esc, chiama l'azione data.</summary>
    Public Sub MostraPerProcedura(alTermine As Action)
        Try
            _configuraSintesiMp3 = False
            Dim menuSintesi As New WGMenu()
            menuSintesi.aggiungi("Scegli sistema di lettura", AddressOf GestisciTipoSintesi)
            menuSintesi.aggiungi("Scegli voce", AddressOf GestisciSelezioneVoce)
            menuSintesi.aggiungi("Velocità voce", AddressOf GestisciVelocitaVoce)
            menuSintesi.aggiungi("Volume voce", AddressOf GestisciVolumeVoce)
            menuSintesi.aggiungi("Ho finito, continua", Sub() menuSintesi.abbandona())
            AddHandler menuSintesi.abbandonato, Sub(s As Object, e As EventArgs)
                                                    If alTermine IsNot Nothing Then alTermine()
                                                End Sub
            menuSintesi.avvia("Voce")
        Catch ex As Exception
            logger.ScriviLog("ImpostazioniVoce.MostraPerProcedura eccezione: " & ex.Message)
            If alTermine IsNot Nothing Then alTermine()
        End Try
    End Sub

    Private Function LeggiModalitaLetturaNormalizzata() As String
        Try
            Dim modalita As String = configManager.LeggiValore("ModalitaLettura")
            If modalita = "ScreenReader" Then Return "Nessun lettore"
            Return modalita
        Catch ex As Exception
            logger.ScriviLog("LeggiModalitaLetturaNormalizzata eccezione: " & ex.Message)
            Return "Nessun lettore"
        End Try
    End Function

    Private Sub GestisciTipoSintesi()
        Try
            menutipo = New WGMenuLista()
            menutipo.multiselezioneConsentita = False
            menutipo.impostaTitolo("Scegli sistema di lettura")

            menutipo.aggiungiElemento("Usa eSpeak, la voce di WinGabriel" & If(WGEspeak.DaUsare(), ", attivo", ""), "espeak")
            menutipo.aggiungiElemento("Usa le voci di Windows, SAPI5" & If(WGEspeak.Motore() = "espeak", "", ", attivo"), "SAPI")
            menutipo.aggiungiElemento("Nessun sistema di sintesi vocale", "Nessun lettore")
            AddHandler menutipo.escPremuto, AddressOf ChiudiMenuTipo

            AddHandler menutipo.ElementoSelezionato, AddressOf TipoSelezionato
            menutipo.avvia()
        Catch ex As Exception
            logger.ScriviLog("GestisciTipoSintesi eccezione: " & ex.Message)
        End Try
    End Sub

    Private Sub ChiudiMenuTipo()
        Try
            If menutipo IsNot Nothing Then menutipo.abbandona()
        Catch ex As Exception
            logger.ScriviLog("ChiudiMenuTipo eccezione: " & ex.Message & Environment.NewLine & ex.StackTrace)
        End Try
    End Sub

    ' eSpeak: se i file non ci sono li scarica, poi diventa la voce di WinGabriel.
    Private Async Sub ScegliEspeak()
        Try
            If Not WGEspeak.Installato() Then
                If Not Await WGEspeak.InstallaConAvvisiAsync() Then Return
            End If
            WGEspeak.RendiPredefinito(False)
            Dim msg As New WGMessaggi()
            msg.Messaggio("eSpeak attivato.")
            msg.ShowDialog()
        Catch ex As Exception
            logger.ScriviLog("ScegliEspeak eccezione: " & ex.Message & Environment.NewLine & ex.StackTrace)
        End Try
    End Sub

    Private Sub TipoSelezionato(scelta As String)
        Try
            If scelta = "espeak" Then
                menutipo.abbandona()
                ScegliEspeak()
                Return
            End If
            If Not String.IsNullOrEmpty(scelta) Then

                If scelta = "SAPI" Then
                    ' Le voci di Windows, per scelta: eSpeak non si scarica più da solo.
                    WGEspeak.UsaLeVociDiWindows()
                Else
                    SalvaConfig("ModalitaLettura", scelta)
                    sintesivocale.GetInstance().RicaricaConfigurazione()
                End If

                If scelta = "ScreenReader" Then
                    menutipo.abbandona()
                    AttivaNvdaConAttesa()
                Else
                    Dim msg As New WGMessaggi()
                    If scelta = "SAPI" Then
                        msg.Messaggio("Sintesi vocali SAPI5 attivate.")
                    Else
                        msg.Messaggio("Nessun sistema di sintesi vocale attivato.")
                    End If
                    msg.ShowDialog()
                    menutipo.abbandona()
                End If
            End If
        Catch ex As Exception
            logger.ScriviLog("TipoSelezionato eccezione: " & ex.Message & Environment.NewLine & ex.StackTrace)

            menutipo.abbandona()
        End Try
    End Sub

    Private Sub AttivaNvdaConAttesa()
        Try
            processoincorso = New WGProcessoInCorso()
            Dim syncContext As SynchronizationContext = SynchronizationContext.Current

            Task.Run(Sub()
                         Dim attivo As Boolean = False
                         Try
                             Dim tentativi As Integer = 0
                             While tentativi < 60
                                 If sintesivocale.GetInstance().NvdaInEsecuzione() Then
                                     attivo = True
                                     Exit While
                                 End If
                                 Thread.Sleep(500)
                                 tentativi += 1
                             End While
                         Catch ex As Exception
                             logger.ScriviLog("AttivaNvdaConAttesa (Attesa) eccezione: " & ex.Message & Environment.NewLine & ex.StackTrace)
                         End Try

                         Try
                             If syncContext IsNot Nothing Then
                                 syncContext.Post(Sub(state)
                                                      Try
                                                          If processoincorso IsNot Nothing Then processoincorso.Fine()

                                                          Dim msg As New WGMessaggi()
                                                          If attivo Then
                                                              msg.Messaggio("Modalità screen reader NVDA attivata.")
                                                          Else
                                                              msg.Messaggio("Impossibile attivare NVDA.")
                                                          End If
                                                          msg.ShowDialog()
                                                      Catch ex As Exception
                                                          logger.ScriviLog("AttivaNvdaConAttesa (Post) eccezione: " & ex.Message & Environment.NewLine & ex.StackTrace)
                                                      End Try
                                                  End Sub, Nothing)
                             End If
                         Catch ex As Exception
                             logger.ScriviLog("AttivaNvdaConAttesa (SyncContext) eccezione: " & ex.Message & Environment.NewLine & ex.StackTrace)
                         End Try
                     End Sub)

            processoincorso.Avvia("Attivazione nvda in corso, attendere")
        Catch ex As Exception
            logger.ScriviLog("AttivaNvdaConAttesa eccezione: " & ex.Message & Environment.NewLine & ex.StackTrace)
            Try
                If processoincorso IsNot Nothing Then processoincorso.Fine()
            Catch exFine As Exception
                logger.ScriviLog("AttivaNvdaConAttesa (Fine) eccezione: " & exFine.Message & Environment.NewLine & exFine.StackTrace)
            End Try
        End Try
    End Sub
    Private Sub GestisciSelezioneVoce()
        Try
            Dim modalita As String = LeggiModalitaLetturaNormalizzata()
            If Not _configuraSintesiMp3 AndAlso modalita = "Nessun lettore" Then
                Dim msgControllo As New WGMessaggi()
                msgControllo.Messaggio("Nessun sistema di sintesi vocale attivo.")
                msgControllo.ShowDialog()
                Return
            End If

            If _configuraSintesiMp3 AndAlso sintesivocale.GetInstance().UsaEspeak Then
                Dim msgEspeak As New WGMessaggi()
                msgEspeak.Messaggio("La conversione in mp3 usa le voci di Windows. Scegli prima le voci di Windows nel sistema di lettura.")
                msgEspeak.ShowDialog()
                Return
            End If

            Dim sintesiDisponibili As List(Of Sintesi)
            If _configuraSintesiMp3 Then
                sintesiDisponibili = sintesivocale.GetInstance().OttieniSintesiSapi()
            Else
                sintesiDisponibili = sintesivocale.GetInstance().OttieniSintesiAttive()
            End If
            If sintesiDisponibili Is Nothing OrElse sintesiDisponibili.Count = 0 Then
                Dim msg As New WGMessaggi()
                If Not _configuraSintesiMp3 AndAlso modalita = "ScreenReader" Then
                    msg.Messaggio("Nessuna sintesi vocale NVDA rilevata." & Environment.NewLine & "Assicurati che NVDA sia in esecuzione.")
                Else
                    msg.Messaggio("Nessuna sintesi vocale disponibile.")
                End If
                msg.ShowDialog()
                Return
            End If

            menuvoce = New WGMenuLista()
            menuvoce.multiselezioneConsentita = False
            If _configuraSintesiMp3 Then
                menuvoce.impostaTitolo("Voce per la conversione in mp3")
            ElseIf modalita = "ScreenReader" Then
                menuvoce.impostaTitolo("Sintesi vocali disponibili in nvda")
            Else
                menuvoce.impostaTitolo("Sintesi vocali disponibili")
            End If

            Dim idVoceAttiva As String = ""
            If _configuraSintesiMp3 Then
                idVoceAttiva = impostazioniComuni.Mp3Voce
            End If
            For Each voceItem As Sintesi In sintesiDisponibili
                Dim testoVoce As String = voceItem.Nome
                If _configuraSintesiMp3 Then
                    If Not String.IsNullOrEmpty(idVoceAttiva) AndAlso voceItem.Id = idVoceAttiva Then
                        testoVoce &= " attivo"
                    End If
                ElseIf voceItem.Attiva Then
                    testoVoce &= " attivo"
                    idVoceAttiva = voceItem.Id
                End If
                menuvoce.aggiungiElemento(testoVoce, voceItem.Id)
            Next

            If Not String.IsNullOrEmpty(idVoceAttiva) Then
                Try
                    menuvoce.posiziona(idVoceAttiva)
                Catch ex As Exception
                    logger.ScriviLog("GestisciSelezioneVoce posiziona eccezione: " & ex.Message)
                End Try
            End If

            AddHandler menuvoce.escPremuto, AddressOf ChiudiMenuVoce
            AddHandler menuvoce.ElementoSelezionato, AddressOf VoceSelezionata
            menuvoce.avvia()
        Catch ex As Exception
            logger.ScriviLog("Errore durante il recupero delle voci: " & ex.Message)
        End Try
    End Sub

    Private Sub ChiudiMenuVoce()
        Try
            If menuvoce IsNot Nothing Then menuvoce.abbandona()
        Catch ex As Exception
            logger.ScriviLog("ChiudiMenuVoce eccezione: " & ex.Message & Environment.NewLine & ex.StackTrace)
        End Try
    End Sub

    Private _menuPercentualeAffinataCorrente As WGMenuLista
    Private _valorePercentualeAffinataCorrente As Integer

    Private Sub OpzioneAffinataPercentualeGenerica(sender As Object, e As EventArgs)
        Try
            RicaricaAffinata(_menuPercentualeAffinataCorrente, _valorePercentualeAffinataCorrente)
        Catch ex As Exception
            logger.ScriviLog("OpzioneAffinataPercentualeGenerica eccezione: " & ex.Message & Environment.NewLine & ex.StackTrace)
        End Try
    End Sub

    Private Sub PopolaMenuPercentuali(menu As WGMenuLista, valoreAttuale As Integer)
        Try
            For i As Integer = 0 To 100 Step 10
                menu.aggiungiElemento(i.ToString() & " %", i.ToString())
            Next

            _menuPercentualeAffinataCorrente = menu
            _valorePercentualeAffinataCorrente = valoreAttuale
            menu.aggiungiOpzione("Regolazione affinata", AddressOf OpzioneAffinataPercentualeGenerica)

            If valoreAttuale >= 0 AndAlso valoreAttuale <= 100 Then
                Try
                    Dim percentualeArrotondata As Integer = CInt(Math.Round(valoreAttuale / 10.0)) * 10
                    percentualeArrotondata = Math.Max(0, Math.Min(100, percentualeArrotondata))
                    menu.posiziona(percentualeArrotondata.ToString())
                Catch ex As Exception
                    logger.ScriviLog("PopolaMenuPercentuali posiziona eccezione: " & ex.Message)
                End Try
            End If
        Catch ex As Exception
            logger.ScriviLog("PopolaMenuPercentuali eccezione: " & ex.Message & Environment.NewLine & ex.StackTrace)
        End Try
    End Sub
    Private Sub VoceSelezionata(idVoce As String)
        Try
            If String.IsNullOrEmpty(idVoce) Then Return

            Dim modalita As String = LeggiModalitaLetturaNormalizzata()

            If _configuraSintesiMp3 Then
                SalvaConfig("mp3_voce", idVoce)
            ElseIf modalita = "SAPI" Then
                SalvaConfig("SapiVoice", idVoce)
                sintesivocale.GetInstance().ApplicaImpostazioniSapi()
            End If

            Dim msgSapi As New WGMessaggi()
            msgSapi.Messaggio("La voce è stata impostata.")
            msgSapi.ShowDialog()
            menuvoce.abbandona()
        Catch ex As Exception
            logger.ScriviLog("VoceSelezionata eccezione: " & ex.Message & Environment.NewLine & ex.StackTrace)
            menuvoce.abbandona()
        End Try
    End Sub
    Private Sub GestisciVelocitaVoce()
        Dim modalitaControllo As String = LeggiModalitaLetturaNormalizzata()
        If Not _configuraSintesiMp3 AndAlso modalitaControllo = "Nessun lettore" Then
            Dim msgControllo As New WGMessaggi()
            msgControllo.Messaggio("Nessun sistema di sintesi vocale attivo.")
            msgControllo.ShowDialog()
            Return
        End If

        menuvelocita = New WGMenuLista()
        menuvelocita.multiselezioneConsentita = False
        If _configuraSintesiMp3 Then
            menuvelocita.impostaTitolo("Velocità voce per la conversione in mp3")
        Else
            menuvelocita.impostaTitolo("Scegli la velocità della voce")
        End If

        Dim valoreCorrenteRate As Integer = -1
        If _configuraSintesiMp3 Then
            Integer.TryParse(impostazioniComuni.Mp3Velocita, valoreCorrenteRate)
        ElseIf modalitaControllo = "ScreenReader" Then
            valoreCorrenteRate = sintesivocale.GetInstance().OttieniUltimaVelocitaNvda()
        ElseIf modalitaControllo = "SAPI" Then
            Integer.TryParse(configManager.LeggiValore("SapiRate"), valoreCorrenteRate)
        End If

        PopolaMenuPercentuali(menuvelocita, valoreCorrenteRate)

        If _configuraSintesiMp3 Then
            Try
                _conversioneMp3Anteprima = New WGConversioneMp3()
            Catch ex As Exception
                logger.ScriviLog("GestisciVelocitaVoce anteprima mp3 eccezione: " & ex.Message)
            End Try
        Else
            Try
                sintesivocale.GetInstance().AvviaAnteprimaImpostazioni()
            Catch ex As Exception
                logger.ScriviLog("GestisciVelocitaVoce anteprima eccezione: " & ex.Message)
            End Try
        End If

        AddHandler menuvelocita.escPremuto, AddressOf ChiudiMenuVelocita
        AddHandler menuvelocita.ElementoSelezionato, AddressOf VelocitaSelezionata
        AddHandler menuvelocita.VoceCambiata, AddressOf AnteprimaVelocitaVoce
        menuvelocita.avvia()
    End Sub

    Private Sub ChiudiMenuVelocita()
        If _configuraSintesiMp3 Then
            Try
                If _conversioneMp3Anteprima IsNot Nothing Then _conversioneMp3Anteprima.FermaAnteprimaVoceMp3()
            Catch ex As Exception
                logger.ScriviLog("ChiudiMenuVelocita anteprima mp3 eccezione: " & ex.Message)
            End Try
        Else
            Try
                sintesivocale.GetInstance().AnnullaAnteprimaImpostazioni()
            Catch ex As Exception
                logger.ScriviLog("ChiudiMenuVelocita eccezione: " & ex.Message)
            End Try
        End If
        menuvelocita.abbandona()
    End Sub

    Private Sub AnteprimaVelocitaVoce(sender As Object, e As VoceCambiataEventArgs)
        Try
            If e Is Nothing Then Return
            Dim valore As Integer = -1
            If Not Integer.TryParse(e.IdVoce, valore) Then Return
            If valore < 0 Then valore = 0
            If valore > 100 Then valore = 100

            If _configuraSintesiMp3 Then
                If _conversioneMp3Anteprima IsNot Nothing Then
                    Dim volumeCorrente As Integer = 80
                    Integer.TryParse(impostazioniComuni.Mp3Volume, volumeCorrente)
                    Dim indiceVoceFallback As Integer = 0
                    Integer.TryParse(impostazioniComuni.Mp3Voce, indiceVoceFallback)
                    _conversioneMp3Anteprima.AnteprimaVoceMp3(impostazioniComuni.Mp3Voce, indiceVoceFallback, valore, volumeCorrente)
                End If
            Else
                sintesivocale.GetInstance().AnteprimaVelocita(valore)
            End If
        Catch ex As Exception
            logger.ScriviLog("AnteprimaVelocitaVoce eccezione: " & ex.Message)
        End Try
    End Sub

    Private Sub VelocitaSelezionata()
        Try
            Dim ids As List(Of String) = menuvelocita.ottieniElementi()
            If ids.Count = 0 Then Return

            Dim velocita As Integer = 0
            If Not Integer.TryParse(ids(0), velocita) Then Return
            If velocita < 0 Then velocita = 0
            If velocita > 100 Then velocita = 100

            If _configuraSintesiMp3 Then
                Try
                    If _conversioneMp3Anteprima IsNot Nothing Then _conversioneMp3Anteprima.FermaAnteprimaVoceMp3()
                Catch exAnteprima As Exception
                    logger.ScriviLog("VelocitaSelezionata anteprima mp3 eccezione: " & exAnteprima.Message)
                End Try
            Else
                Try
                    sintesivocale.GetInstance().ConfermaAnteprimaImpostazioni()
                Catch exAnteprima As Exception
                    logger.ScriviLog("VelocitaSelezionata conferma anteprima eccezione: " & exAnteprima.Message)
                End Try
            End If

            Dim modalita As String = LeggiModalitaLetturaNormalizzata()
            If _configuraSintesiMp3 Then
                SalvaConfig("mp3_velocita", velocita.ToString())
            ElseIf modalita = "SAPI" Then
                SalvaConfig("SapiRate", velocita.ToString())
                sintesivocale.GetInstance().ApplicaImpostazioniSapi()
            End If

            Dim msgSapi As New WGMessaggi()
            msgSapi.Messaggio("Velocità voce aggiornata.")
            msgSapi.ShowDialog()
            menuvelocita.abbandona()
        Catch ex As Exception
            logger.ScriviLog("VelocitaSelezionata eccezione: " & ex.Message & Environment.NewLine & ex.StackTrace)
            menuvelocita.abbandona()
        End Try
    End Sub

    Private Sub GestisciVolumeVoce()
        Dim modalitaControllo As String = LeggiModalitaLetturaNormalizzata()
        If Not _configuraSintesiMp3 AndAlso modalitaControllo = "Nessun lettore" Then
            Dim msgControllo As New WGMessaggi()
            msgControllo.Messaggio("Nessun sistema di sintesi vocale attivo.")
            msgControllo.ShowDialog()
            Return
        End If

        menuvolume = New WGMenuLista()
        menuvolume.multiselezioneConsentita = False
        If _configuraSintesiMp3 Then
            menuvolume.impostaTitolo("Volume voce per la conversione in mp3")
        Else
            menuvolume.impostaTitolo("Scegli il volume della voce")
        End If

        Dim valoreCorrenteVolume As Integer = -1
        If _configuraSintesiMp3 Then
            Integer.TryParse(impostazioniComuni.Mp3Volume, valoreCorrenteVolume)
        ElseIf modalitaControllo = "ScreenReader" Then
            valoreCorrenteVolume = sintesivocale.GetInstance().OttieniUltimoVolumeNvda()
        ElseIf modalitaControllo = "SAPI" Then
            Integer.TryParse(configManager.LeggiValore("SapiVolume"), valoreCorrenteVolume)
        End If

        PopolaMenuPercentuali(menuvolume, valoreCorrenteVolume)

        If _configuraSintesiMp3 Then
            Try
                _conversioneMp3Anteprima = New WGConversioneMp3()
            Catch ex As Exception
                logger.ScriviLog("GestisciVolumeVoce anteprima mp3 eccezione: " & ex.Message)
            End Try
        Else
            Try
                sintesivocale.GetInstance().AvviaAnteprimaImpostazioni()
            Catch ex As Exception
                logger.ScriviLog("GestisciVolumeVoce anteprima eccezione: " & ex.Message)
            End Try
        End If

        AddHandler menuvolume.escPremuto, AddressOf ChiudiMenuVolume
        AddHandler menuvolume.ElementoSelezionato, AddressOf VolumeSelezionata
        AddHandler menuvolume.VoceCambiata, AddressOf AnteprimaVolumeVoce
        menuvolume.avvia()
    End Sub

    Private Sub ChiudiMenuVolume()
        If _configuraSintesiMp3 Then
            Try
                If _conversioneMp3Anteprima IsNot Nothing Then _conversioneMp3Anteprima.FermaAnteprimaVoceMp3()
            Catch ex As Exception
                logger.ScriviLog("ChiudiMenuVolume anteprima mp3 eccezione: " & ex.Message)
            End Try
        Else
            Try
                sintesivocale.GetInstance().AnnullaAnteprimaImpostazioni()
            Catch ex As Exception
                logger.ScriviLog("ChiudiMenuVolume eccezione: " & ex.Message)
            End Try
        End If
        menuvolume.abbandona()
    End Sub

    Private Sub AnteprimaVolumeVoce(sender As Object, e As VoceCambiataEventArgs)
        Try
            If e Is Nothing Then Return
            Dim valore As Integer = -1
            If Not Integer.TryParse(e.IdVoce, valore) Then Return
            If valore < 0 Then valore = 0
            If valore > 100 Then valore = 100

            If _configuraSintesiMp3 Then
                If _conversioneMp3Anteprima IsNot Nothing Then
                    Dim rateCorrente As Integer = 50
                    Integer.TryParse(impostazioniComuni.Mp3Velocita, rateCorrente)
                    Dim indiceVoceFallback As Integer = 0
                    Integer.TryParse(impostazioniComuni.Mp3Voce, indiceVoceFallback)
                    _conversioneMp3Anteprima.AnteprimaVoceMp3(impostazioniComuni.Mp3Voce, indiceVoceFallback, rateCorrente, valore)
                End If
            Else
                sintesivocale.GetInstance().AnteprimaVolume(valore, True)
            End If
        Catch ex As Exception
            logger.ScriviLog("AnteprimaVolumeVoce eccezione: " & ex.Message)
        End Try
    End Sub

    Private Sub VolumeSelezionata()
        Try
            Dim ids As List(Of String) = menuvolume.ottieniElementi()
            If ids.Count = 0 Then Return

            Dim vol As Integer = 0
            If Not Integer.TryParse(ids(0), vol) Then Return
            If vol < 0 Then vol = 0
            If vol > 100 Then vol = 100

            If _configuraSintesiMp3 Then
                Try
                    If _conversioneMp3Anteprima IsNot Nothing Then _conversioneMp3Anteprima.FermaAnteprimaVoceMp3()
                Catch exAnteprima As Exception
                    logger.ScriviLog("VolumeSelezionata anteprima mp3 eccezione: " & exAnteprima.Message)
                End Try
            Else
                Try
                    sintesivocale.GetInstance().ConfermaAnteprimaImpostazioni()
                Catch exAnteprima As Exception
                    logger.ScriviLog("VolumeSelezionata conferma anteprima eccezione: " & exAnteprima.Message)
                End Try
            End If

            Dim modalita As String = LeggiModalitaLetturaNormalizzata()
            If _configuraSintesiMp3 Then
                SalvaConfig("mp3_volume", vol.ToString())
            ElseIf modalita = "SAPI" Then
                SalvaConfig("SapiVolume", vol.ToString())
                sintesivocale.GetInstance().ApplicaImpostazioniSapi()
            End If

            Dim msgSapi As New WGMessaggi()
            msgSapi.Messaggio("Volume voce aggiornato.")
            msgSapi.ShowDialog()

            menuvolume.abbandona()
        Catch ex As Exception
            logger.ScriviLog("VolumeSelezionata eccezione: " & ex.Message & Environment.NewLine & ex.StackTrace)
            menuvolume.abbandona()
        End Try
    End Sub

    Private Sub ScegliAbbassaDuranteSintesi()
        Try
            Dim menu As New WGMenu()
            menu.aggiungi("Attivato", Sub(s, e)
                                          WGRiproduzione.AbbassaDuranteSintesi = True
                                          Dim conferma As New WGMessaggi()
                                          conferma.Messaggio("Attivato: la musica e i video si abbassano mentre parla la voce.")
                                          conferma.ShowDialog()
                                      End Sub)
            menu.aggiungi("Disattivato", Sub(s, e)
                                             WGRiproduzione.AbbassaDuranteSintesi = False
                                             Dim conferma As New WGMessaggi()
                                             conferma.Messaggio("Disattivato: la musica e i video non cambiano di volume quando parla la voce.")
                                             conferma.ShowDialog()
                                         End Sub)
            menu.posiziona(If(WGRiproduzione.AbbassaDuranteSintesi, 0, 1))
            menu.avvia("Abbassa la musica mentre parla la voce", True)
        Catch ex As Exception
            logger.ScriviLog("ScegliAbbassaDuranteSintesi eccezione: " & ex.Message)
        End Try
    End Sub
End Class
