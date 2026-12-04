Imports WGOcr
Imports System.Drawing
Imports System.Drawing.Imaging
Imports System.IO
Imports System.Reflection
Imports System.Threading
Imports NTwain
Imports NTwain.Data

''' <summary>
''' Gli scanner TWAIN con la libreria NTwain (licenza MIT). La scansione parte senza la finestra del driver (che con la sintesi vocale non si
''' userebbe), impostando risoluzione, colore e alimentatore. Un programma a 64 bit vede solo i driver TWAIN a 64 bit.
''' </summary>
Friend NotInheritable Class ScannerTwain

    Private Shared ReadOnly log As New wgcontrols.Logger()
    ' Una sessione TWAIN per volta in tutto il programma.
    Private Shared ReadOnly _uno As New SemaphoreSlim(1, 1)

    Private Sub New()
    End Sub

    Private Shared Function NuovaSessione() As TwainSession
        Dim identita As TWIdentity = TWIdentity.CreateFromAssembly(DataGroups.Image, Assembly.GetExecutingAssembly())
        Return New TwainSession(identita)
    End Function

    Public Shared Async Function Elenca() As Task(Of List(Of DispositivoScanner))
        Dim elenco As New List(Of DispositivoScanner)()
        Try
            If Not PlatformInfo.Current.IsSupported Then Return elenco
            Await _uno.WaitAsync()
            Try
                Await Task.Run(Sub()
                                   Dim sessione As TwainSession = NuovaSessione()
                                   Try
                                       If sessione.Open() <> ReturnCode.Success Then Return
                                       For Each sorgente As DataSource In sessione.GetSources()
                                           elenco.Add(New DispositivoScanner With {.Nome = sorgente.Name, .Indirizzo = sorgente.Name, .Protocollo = ProtocolloScanner.Twain})
                                       Next
                                   Finally
                                       Try
                                           If sessione.IsDsmOpen Then sessione.Close()
                                       Catch exChiusura As Exception
                                           log.ScriviLog("ScannerTwain.Elenca (chiusura): " & exChiusura.Message)
                                       End Try
                                   End Try
                               End Sub)
            Finally
                _uno.Release()
            End Try
        Catch ex As Exception
            log.ScriviLog("ScannerTwain.Elenca: " & ex.Message)
        End Try
        Return elenco
    End Function

    ''' <summary>Risoluzioni, colori e alimentatore che il driver TWAIN accetta; Nothing se lo scanner non si apre.</summary>
    Public Shared Async Function Capacita(scanner As DispositivoScanner) As Task(Of CapacitaScanner)
        Try
            If Not PlatformInfo.Current.IsSupported Then Return Nothing
            Await _uno.WaitAsync()
            Try
                Return Await Task.Run(Function() CapacitaSincrono(scanner))
            Finally
                _uno.Release()
            End Try
        Catch ex As Exception
            log.ScriviLog("ScannerTwain.Capacita: " & ex.ToString())
            Return Nothing
        End Try
    End Function

    Private Shared Function CapacitaSincrono(scanner As DispositivoScanner) As CapacitaScanner
        Dim sessione As TwainSession = NuovaSessione()
        Dim sorgente As DataSource = Nothing
        Try
            If sessione.Open() <> ReturnCode.Success Then Return Nothing
            sorgente = sessione.GetSources().FirstOrDefault(Function(s) String.Equals(s.Name, scanner.Indirizzo, StringComparison.OrdinalIgnoreCase))
            If sorgente Is Nothing OrElse sorgente.Open() <> ReturnCode.Success Then Return Nothing
            Dim risultato As New CapacitaScanner()
            Dim dichiarate As New List(Of Integer)()
            Try
                For Each valore In sorgente.Capabilities.ICapXResolution.GetValues()
                    dichiarate.Add(CInt(Math.Round(CSng(valore))))
                Next
            Catch exRisoluzioni As Exception
                log.ScriviLog("ScannerTwain.Capacita (risoluzioni): " & exRisoluzioni.Message)
            End Try
            risultato.Risoluzioni = CapacitaScanner.FiltraRisoluzioni(dichiarate)
            Try
                Dim tipi As List(Of PixelType) = sorgente.Capabilities.ICapPixelType.GetValues().ToList()
                If tipi.Contains(PixelType.RGB) Then risultato.Colori.Add("colori")
                If tipi.Contains(PixelType.Gray) Then risultato.Colori.Add("grigi")
                If tipi.Contains(PixelType.BlackWhite) Then risultato.Colori.Add("biancoenero")
            Catch exColori As Exception
                log.ScriviLog("ScannerTwain.Capacita (colori): " & exColori.Message)
            End Try
            risultato.Alimentatore = sorgente.Capabilities.CapFeederEnabled.IsSupported
            Return risultato
        Catch ex As Exception
            log.ScriviLog("ScannerTwain.CapacitaSincrono: " & ex.ToString())
            Return Nothing
        Finally
            Try
                If sorgente IsNot Nothing AndAlso sorgente.IsOpen Then sorgente.Close()
                If sessione.IsDsmOpen Then sessione.Close()
            Catch exChiusura As Exception
                log.ScriviLog("ScannerTwain.Capacita (chiusura): " & exChiusura.Message)
            End Try
        End Try
    End Function

    Public Shared Async Function Scansiona(scanner As DispositivoScanner, cartella As String, fase As Action(Of String)) As Task(Of List(Of String))
        Dim pagine As New List(Of String)()
        Try
            If Not PlatformInfo.Current.IsSupported Then Throw New ErroreScansione(TestiOcr.ErrMancaTwain)
            Await _uno.WaitAsync()
            Try
                Await Task.Run(Sub() ScansionaSincrono(scanner, cartella, fase, pagine))
            Finally
                _uno.Release()
            End Try
        Catch exScansione As ErroreScansione
            Throw
        Catch ex As Exception
            log.ScriviLog("ScannerTwain.Scansiona: " & ex.ToString())
            Throw New ErroreScansione(TestiOcr.Componi(TestiOcr.MsgScansioneNonRiuscita, "errore", ex.Message))
        End Try
        Return pagine
    End Function

    Private Shared Sub ScansionaSincrono(scanner As DispositivoScanner, cartella As String, fase As Action(Of String), pagine As List(Of String))
        Dim sessione As TwainSession = NuovaSessione()
        Dim sorgente As DataSource = Nothing
        Dim fine As New ManualResetEventSlim(False)
        Dim errore As String = ""
        Dim alimentatore As Boolean = ImpostazioniScanner.DaAlimentatore
        Try
            fase(TestiOcr.Componi(TestiOcr.FaseMiCollego, "nome", scanner.Nome))
            If sessione.Open() <> ReturnCode.Success Then Throw New ErroreScansione(TestiOcr.ErrAproTwain)
            sorgente = sessione.GetSources().FirstOrDefault(Function(s) String.Equals(s.Name, scanner.Indirizzo, StringComparison.OrdinalIgnoreCase))
            If sorgente Is Nothing Then Throw New ErroreScansione(TestiOcr.Componi(TestiOcr.ErrNonTrovoScanner, "nome", scanner.Nome))
            ' Uno scanner appena acceso o ancora occupato con il lavoro di prima non si apre subito: si riprova per una ventina di secondi.
            Dim aperto As Boolean = False
            For tentativo As Integer = 1 To 10
                If sorgente.Open() = ReturnCode.Success Then
                    aperto = True
                    Exit For
                End If
                fase(TestiOcr.FaseAttesaPronto)
                Thread.Sleep(2000)
            Next
            If Not aperto Then Throw New ErroreScansione(TestiOcr.Componi(TestiOcr.ErrNonRispondeTwain, "nome", scanner.Nome))

            fase(TestiOcr.FasePreparoScanner)
            ' Niente finestra di avanzamento del driver: non si legge con la sintesi e l'avanzamento lo dice già l'attesa.
            If sorgente.Capabilities.CapIndicators.IsSupported Then Imposta(Sub() sorgente.Capabilities.CapIndicators.SetValue(BoolType.False))
            ' La lampada si accende subito, così il riscaldamento comincia prima della scansione.
            If sorgente.Capabilities.ICapLampState.IsSupported Then Imposta(Sub() sorgente.Capabilities.ICapLampState.SetValue(BoolType.True))
            AttendiInLinea(sorgente, fase)
            Imposta(Sub() sorgente.Capabilities.ICapXferMech.SetValue(XferMech.Native))
            Dim risoluzione As Single = ImpostazioniScanner.Risoluzione
            Imposta(Sub() sorgente.Capabilities.ICapXResolution.SetValue(risoluzione))
            Imposta(Sub() sorgente.Capabilities.ICapYResolution.SetValue(risoluzione))
            Select Case ImpostazioniScanner.Colore
                Case "grigi" : Imposta(Sub() sorgente.Capabilities.ICapPixelType.SetValue(PixelType.Gray))
                Case "biancoenero" : Imposta(Sub() sorgente.Capabilities.ICapPixelType.SetValue(PixelType.BlackWhite))
                Case Else : Imposta(Sub() sorgente.Capabilities.ICapPixelType.SetValue(PixelType.RGB))
            End Select
            If sorgente.Capabilities.CapFeederEnabled.IsSupported Then
                Imposta(Sub() sorgente.Capabilities.CapFeederEnabled.SetValue(If(alimentatore, BoolType.True, BoolType.False)))
            ElseIf alimentatore Then
                fase(TestiOcr.FaseSenzaAlimentatore)
                alimentatore = False
            End If
            Imposta(Sub() sorgente.Capabilities.CapXferCount.SetValue(If(alimentatore, -1, 1)))
            ' Un foglio A4 intero, come fanno i programmi di scansione; raddrizzamento e rotazione automatici se lo scanner li sa fare.
            If sorgente.Capabilities.ICapSupportedSizes.IsSupported Then Imposta(Sub() sorgente.Capabilities.ICapSupportedSizes.SetValue(SupportedSize.A4))
            If sorgente.Capabilities.ICapAutomaticDeskew.IsSupported Then Imposta(Sub() sorgente.Capabilities.ICapAutomaticDeskew.SetValue(BoolType.True))
            If sorgente.Capabilities.ICapAutomaticRotate.IsSupported Then Imposta(Sub() sorgente.Capabilities.ICapAutomaticRotate.SetValue(BoolType.True))
            If alimentatore Then
                If sorgente.Capabilities.CapAutoScan.IsSupported Then Imposta(Sub() sorgente.Capabilities.CapAutoScan.SetValue(BoolType.True))
                ' Alimentatore senza fogli: lo si dice subito, invece di far partire lo scanner a vuoto.
                If AlimentatoreVuoto(sorgente) Then Throw New ErroreScansione(TestiOcr.ErrAlimentatoreVuoto)
            End If

            AddHandler sessione.DataTransferred,
                Sub(mittente As Object, e As DataTransferredEventArgs)
                    Try
                        Dim numero As Integer = pagine.Count + 1
                        fase(If(alimentatore, TestiOcr.Componi(TestiOcr.FaseFoglioAcquisito, "numero", numero.ToString()), TestiOcr.FaseRicevoImmagine))
                        Dim percorso As String = Path.Combine(cartella, "pagina-" & numero.ToString() & ".png")
                        If e.NativeData <> IntPtr.Zero Then
                            Using flusso As Stream = e.GetNativeImageStream()
                                If flusso Is Nothing Then Return
                                Using immagine As Image = Image.FromStream(flusso)
                                    immagine.Save(percorso, ImageFormat.Png)
                                End Using
                            End Using
                        ElseIf Not String.IsNullOrEmpty(e.FileDataPath) AndAlso File.Exists(e.FileDataPath) Then
                            Using immagine As Image = Image.FromFile(e.FileDataPath)
                                immagine.Save(percorso, ImageFormat.Png)
                            End Using
                        Else
                            Return
                        End If
                        pagine.Add(percorso)
                        If alimentatore Then fase(TestiOcr.Componi(TestiOcr.FaseScansioneFoglio, "numero", (numero + 1).ToString()))
                    Catch exDati As Exception
                        log.ScriviLog("ScannerTwain (immagine): " & exDati.ToString())
                        errore = TestiOcr.ErrLetturaImmagine
                    End Try
                End Sub
            AddHandler sessione.TransferError,
                Sub(mittente As Object, e As TransferErrorEventArgs)
                    Try
                        log.ScriviLog("ScannerTwain (errore di trasferimento): " & e.ReturnCode.ToString() & If(e.Exception IsNot Nothing, " " & e.Exception.Message, ""))
                        If pagine.Count = 0 Then errore = TestiOcr.ErrErroreDurante
                    Catch exErrore As Exception
                        log.ScriviLog("ScannerTwain (gestione errore): " & exErrore.Message)
                    End Try
                End Sub
            AddHandler sessione.SourceDisabled, Sub(mittente As Object, e As EventArgs) fine.Set()

            fase(If(alimentatore, TestiOcr.Componi(TestiOcr.FaseScansioneFoglio, "numero", "1"), TestiOcr.FaseScansione))
            Dim avviato As Boolean = False
            For tentativo As Integer = 1 To 5
                If sorgente.Enable(SourceEnableMode.NoUI, False, IntPtr.Zero) = ReturnCode.Success Then
                    avviato = True
                    Exit For
                End If
                fase(TestiOcr.FaseAttesaPronto)
                Thread.Sleep(2000)
            Next
            If Not avviato Then Throw New ErroreScansione(TestiOcr.ErrNonParte)
            ' Al massimo dieci minuti per tutti i fogli.
            If Not fine.Wait(TimeSpan.FromMinutes(10)) Then
                Try
                    sessione.ForceStepDown(4)
                Catch exFerma As Exception
                    log.ScriviLog("ScannerTwain (fermata forzata): " & exFerma.Message)
                End Try
                If pagine.Count = 0 Then Throw New ErroreScansione(TestiOcr.ErrTempoScaduto)
            End If
            If pagine.Count = 0 Then
                If errore <> "" Then Throw New ErroreScansione(errore)
                Throw New ErroreScansione(If(alimentatore, TestiOcr.ErrAlimentatoreVuoto, TestiOcr.MsgNessunaImmagine))
            End If
        Finally
            Try
                If sorgente IsNot Nothing AndAlso sorgente.IsOpen Then sorgente.Close()
                If sessione.IsDsmOpen Then sessione.Close()
            Catch exChiusura As Exception
                log.ScriviLog("ScannerTwain (chiusura): " & exChiusura.Message)
            End Try
            fine.Dispose()
        End Try
    End Sub

    ''' <summary>
    ''' Lo scanner che dice di non essere ancora in linea (appena acceso, lampada in riscaldamento) si aspetta fino a un minuto e mezzo; se non
    ''' lo dice, si prosegue.
    ''' </summary>
    Private Shared Sub AttendiInLinea(sorgente As DataSource, fase As Action(Of String))
        Try
            If Not sorgente.Capabilities.CapDeviceOnline.IsSupported Then Return
            Dim limite As DateTime = DateTime.Now.AddSeconds(90)
            While sorgente.Capabilities.CapDeviceOnline.GetCurrent() = BoolType.False
                If DateTime.Now > limite Then Throw New ErroreScansione(TestiOcr.ErrSpento)
                fase(TestiOcr.FaseRiscaldamento)
                Thread.Sleep(2000)
            End While
        Catch exScansione As ErroreScansione
            Throw
        Catch ex As Exception
            log.ScriviLog("ScannerTwain.AttendiInLinea: " & ex.Message)
        End Try
    End Sub

    ''' <summary>Vero solo se lo scanner sa riconoscere i fogli nell'alimentatore e dice che non ce ne sono.</summary>
    Private Shared Function AlimentatoreVuoto(sorgente As DataSource) As Boolean
        Try
            If Not sorgente.Capabilities.CapFeederLoaded.IsSupported Then Return False
            If sorgente.Capabilities.CapPaperDetectable.IsSupported AndAlso sorgente.Capabilities.CapPaperDetectable.GetCurrent() = BoolType.False Then Return False
            Return sorgente.Capabilities.CapFeederLoaded.GetCurrent() = BoolType.False
        Catch ex As Exception
            log.ScriviLog("ScannerTwain.AlimentatoreVuoto: " & ex.Message)
            Return False
        End Try
    End Function

    ''' <summary>Imposta una capacità dello scanner; se lo scanner non la accetta resta quella che ha.</summary>
    Private Shared Sub Imposta(azione As Action)
        Try
            azione()
        Catch ex As Exception
            log.ScriviLog("ScannerTwain.Imposta: " & ex.Message)
        End Try
    End Sub

End Class
