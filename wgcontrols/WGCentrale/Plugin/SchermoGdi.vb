Imports System
Imports System.Collections.Generic
Imports System.Diagnostics
Imports System.Windows.Forms
Imports wgcontrols
Imports WGPlugin

' ============================================================================================
' Schermo GDI per i plugin: un controllo disegnato a mano, offerto attraverso
' IWGSchermoGdiPlugin. Il plugin non vede UserControl né System.Drawing: disegna con IWGPennelloGdi,
' riceve i tasti, fa avanzare il mondo con AlPasso e parla con ParlaAnnuncio.
' ============================================================================================

''' <summary>Il pennello GDI di un singolo ridisegno.</summary>
Friend NotInheritable Class PennelloGdiImpl
    Implements IWGPennelloGdi

    Private ReadOnly _dc As IntPtr
    Private ReadOnly _w As Integer
    Private ReadOnly _h As Integer

    Public Sub New(dc As IntPtr, w As Integer, h As Integer)
        _dc = dc
        _w = Math.Max(1, w)
        _h = Math.Max(1, h)
    End Sub

    Public ReadOnly Property Larghezza As Integer Implements IWGPennelloGdi.Larghezza
        Get
            Return _w
        End Get
    End Property

    Public ReadOnly Property Altezza As Integer Implements IWGPennelloGdi.Altezza
        Get
            Return _h
        End Get
    End Property

    Public Sub Sfondo(rosso As Integer, verde As Integer, blu As Integer) Implements IWGPennelloGdi.Sfondo
        Try
            GdiPlugin.Riempi(_dc, New GdiPlugin.RECT(0, 0, _w, _h), GdiPlugin.Rgb(rosso, verde, blu))
        Catch
        End Try
    End Sub

    Public Sub Rettangolo(x As Integer, y As Integer, larghezza As Integer, altezza As Integer, rosso As Integer, verde As Integer, blu As Integer, Optional bordoRosso As Integer = -1, Optional bordoVerde As Integer = -1, Optional bordoBlu As Integer = -1) Implements IWGPennelloGdi.Rettangolo
        Try
            Dim riemp As Integer = GdiPlugin.Rgb(rosso, verde, blu)
            Dim bordo As Integer = If(bordoRosso < 0, riemp, GdiPlugin.Rgb(bordoRosso, bordoVerde, bordoBlu))
            GdiPlugin.Rettangolo(_dc, x, y, x + Math.Max(1, larghezza), y + Math.Max(1, altezza), riemp, bordo)
        Catch
        End Try
    End Sub

    Public Sub Cerchio(cx As Integer, cy As Integer, raggio As Integer, rosso As Integer, verde As Integer, blu As Integer, Optional bordoRosso As Integer = -1, Optional bordoVerde As Integer = -1, Optional bordoBlu As Integer = -1) Implements IWGPennelloGdi.Cerchio
        Try
            Dim riemp As Integer = GdiPlugin.Rgb(rosso, verde, blu)
            Dim bordo As Integer = If(bordoRosso < 0, riemp, GdiPlugin.Rgb(bordoRosso, bordoVerde, bordoBlu))
            GdiPlugin.Cerchio(_dc, cx, cy, Math.Max(1, raggio), riemp, bordo)
        Catch
        End Try
    End Sub

    Public Sub Linea(x1 As Integer, y1 As Integer, x2 As Integer, y2 As Integer, rosso As Integer, verde As Integer, blu As Integer, Optional spessore As Integer = 1) Implements IWGPennelloGdi.Linea
        Try
            GdiPlugin.Linea(_dc, x1, y1, x2, y2, GdiPlugin.Rgb(rosso, verde, blu), spessore)
        Catch
        End Try
    End Sub

    Public Sub Testo(contenuto As String, x As Integer, y As Integer, larghezza As Integer, altezza As Integer, rosso As Integer, verde As Integer, blu As Integer, Optional centra As Boolean = False) Implements IWGPennelloGdi.Testo
        Try
            Dim formato As UInteger = GdiPlugin.DT_WORDBREAK
            If centra Then formato = GdiPlugin.DT_CENTER Or GdiPlugin.DT_VCENTER Or GdiPlugin.DT_SINGLELINE
            GdiPlugin.Scrivi(_dc, If(contenuto, ""), New GdiPlugin.RECT(x, y, x + Math.Max(1, larghezza), y + Math.Max(1, altezza)), GdiPlugin.Rgb(rosso, verde, blu), formato)
        Catch
        End Try
    End Sub

    Public Sub Poligono(x As Integer(), y As Integer(), rosso As Integer, verde As Integer, blu As Integer, Optional bordoRosso As Integer = -1, Optional bordoVerde As Integer = -1, Optional bordoBlu As Integer = -1) Implements IWGPennelloGdi.Poligono
        Try
            If x Is Nothing OrElse y Is Nothing OrElse x.Length < 3 OrElse x.Length <> y.Length Then Return
            Dim punti(x.Length - 1) As GdiPlugin.PUNTO
            For i As Integer = 0 To x.Length - 1
                punti(i).X = x(i)
                punti(i).Y = y(i)
            Next
            Dim riemp As Integer = GdiPlugin.Rgb(rosso, verde, blu)
            Dim bordo As Integer = If(bordoRosso < 0, riemp, GdiPlugin.Rgb(bordoRosso, bordoVerde, bordoBlu))
            GdiPlugin.Poligono(_dc, punti, riemp, bordo)
        Catch
        End Try
    End Sub

End Class

''' <summary>Il controllo visivo: ciclo di gioco, tasti, voce, disegno GDI.</summary>
Friend NotInheritable Class SchermoGdi
    Inherits UserControl
    Implements IWGAnnuncioIngresso
    Implements IWGChiudibile

    Private Shared ReadOnly log As New Logger()

    Private ReadOnly _impl As SchermoGdiPluginImpl
    Private ReadOnly _titolo As String
    Private WithEvents _tastiera As WGTastiera
    Private WithEvents _timer As New Timer() With {.Interval = 33}
    Private ReadOnly _orologio As Stopwatch = Stopwatch.StartNew()
    Private _ultimo As Double
    Private ReadOnly _coda As New Queue(Of String)()
    Private _prossimaLettura As Double
    Private _inizioLettura As Double
    Private _limiteLettura As Double

    Public Sub New(impl As SchermoGdiPluginImpl, titolo As String)
        Try
            _impl = impl
            _titolo = If(titolo, "")
            Me.SetStyle(ControlStyles.AllPaintingInWmPaint Or ControlStyles.UserPaint Or ControlStyles.Opaque, True)
            Me.DoubleBuffered = False
            Me.AccessibleName = _titolo
            Me.AccessibleRole = AccessibleRole.None
        Catch ex As Exception
            log.ScriviLog("SchermoGdi.New: " & ex.Message)
            Throw
        End Try
    End Sub

    Public Sub Avvia()
        Try
            _tastiera = WGTastiera.GetInstance()
            Dim contenitore As WGContenitore = WGContenitore.Istanza
            If contenitore IsNot Nothing Then contenitore.MostraControllo(Me)
            _ultimo = _orologio.Elapsed.TotalSeconds
            _timer.Start()
        Catch ex As Exception
            log.ScriviLog("SchermoGdi.Avvia: " & ex.Message)
        End Try
    End Sub

    Public Sub ChiudiSchermo()
        Try
            _timer.Stop()
            _tastiera = Nothing
            Dim contenitore As WGContenitore = WGContenitore.Istanza
            If contenitore IsNot Nothing Then contenitore.RimuoviControllo(Me)
            Me.Dispose()
        Catch ex As Exception
            log.ScriviLog("SchermoGdi.ChiudiSchermo: " & ex.Message)
        End Try
    End Sub

    Public Sub RichiediChiusura() Implements IWGChiudibile.RichiediChiusura
        Try
            _impl.ChiudiDaContenitore()
        Catch ex As Exception
            log.ScriviLog("SchermoGdi.RichiediChiusura: " & ex.Message)
        End Try
    End Sub

    Private Function PuoRicevere() As Boolean
        Try
            If Me.IsDisposed OrElse Not Me.IsHandleCreated OrElse Not Me.Visible Then Return False
            Dim contenitore As WGContenitore = WGContenitore.Istanza
            Return contenitore IsNot Nothing AndAlso contenitore.PuoRicevereInput(Me)
        Catch ex As Exception
            log.ScriviLog("SchermoGdi.PuoRicevere: " & ex.Message)
            Return False
        End Try
    End Function

    Public Function TastoTenuto(codice As Integer) As Boolean
        Try
            If _tastiera Is Nothing OrElse Not PuoRicevere() OrElse _impl.InPausa Then Return False
            Return _tastiera.TastoTenuto(codice)
        Catch ex As Exception
            log.ScriviLog("SchermoGdi.TastoTenuto: " & ex.Message)
            Return False
        End Try
    End Function

    Public Sub ParlaAnnuncio(testo As String, urgente As Boolean)
        Try
            If String.IsNullOrWhiteSpace(testo) Then Return
            If urgente Then
                SyncLock _coda
                    _coda.Clear()
                End SyncLock
                Leggi(testo, True)
            Else
                SyncLock _coda
                    _coda.Enqueue(testo)
                    While _coda.Count > 8
                        _coda.Dequeue()
                    End While
                End SyncLock
            End If
        Catch ex As Exception
            log.ScriviLog("SchermoGdi.ParlaAnnuncio: " & ex.Message)
        End Try
    End Sub

    Private Sub Leggi(testo As String, Optional interrompi As Boolean = False)
        Try
            If String.IsNullOrWhiteSpace(testo) Then Return
            sintesivocale.GetInstance().LeggiTesto(testo, False, If(interrompi, "Alta", "Normale"))
            _inizioLettura = _orologio.Elapsed.TotalSeconds
            _limiteLettura = Math.Min(40, 5 + testo.Length * 0.09)
            _prossimaLettura = _inizioLettura + 0.5
        Catch ex As Exception
            log.ScriviLog("SchermoGdi.Leggi: " & ex.Message)
        End Try
    End Sub

    Private Sub ProssimoAnnuncio()
        Try
            Dim testo As String = Nothing
            SyncLock _coda
                If _coda.Count = 0 OrElse _orologio.Elapsed.TotalSeconds < _prossimaLettura Then Return
                If sintesivocale.GetInstance().StaParlando Then
                    ' un flag di voce rimasto acceso senza audio non deve tenere ferma la coda per sempre: passato il tempo
                    ' che la frase richiede, la voce si ferma e si va avanti con la prossima
                    If _orologio.Elapsed.TotalSeconds - _inizioLettura < _limiteLettura Then Return
                    Try
                        sintesivocale.GetInstance().FermaVoce()
                    Catch exFerma As Exception
                        log.ScriviLog("SchermoGdi.ProssimoAnnuncio (ferma voce): " & exFerma.Message)
                    End Try
                End If
                testo = _coda.Dequeue()
            End SyncLock
            If testo IsNot Nothing Then Leggi(testo)
        Catch ex As Exception
            log.ScriviLog("SchermoGdi.ProssimoAnnuncio: " & ex.Message)
        End Try
    End Sub

    Public Sub AnnunciaIngresso() Implements IWGAnnuncioIngresso.AnnunciaIngresso
        Try
            Leggi(_titolo)
        Catch ex As Exception
            log.ScriviLog("SchermoGdi.AnnunciaIngresso: " & ex.Message)
        End Try
    End Sub

    Private Sub _timer_Tick(sender As Object, e As EventArgs) Handles _timer.Tick
        Try
            If Me.IsDisposed Then Return
            Dim ora As Double = _orologio.Elapsed.TotalSeconds
            Dim dt As Double = ora - _ultimo
            If dt < 0 Then dt = 0
            If dt > 0.2 Then dt = 0.2
            _ultimo = ora
            If Not _impl.InPausa AndAlso _impl.ServiziAttivi Then
                Dim passo As Action(Of Double) = _impl.AlPasso
                If passo IsNot Nothing Then
                    Try
                        passo.Invoke(dt)
                    Catch exPasso As Exception
                        _impl.Servizi.ScriviErrore("SchermoGdi.AlPasso (plugin)", exPasso)
                    End Try
                End If
                Me.Invalidate()
            End If
            ProssimoAnnuncio()
        Catch ex As Exception
            log.ScriviLog("SchermoGdi._timer_Tick: " & ex.Message)
        End Try
    End Sub

    Private Sub _tastiera_AltPremuto(sender As Object, e As EventArgs) Handles _tastiera.AltPremuto
        Try
            If _impl.InPausa OrElse Not PuoRicevere() OrElse Not _impl.ServiziAttivi Then Return
            Dim opzioni As Action = _impl.AlOpzioni
            If opzioni IsNot Nothing Then
                Try
                    opzioni.Invoke()
                Catch exOpz As Exception
                    _impl.Servizi.ScriviErrore("SchermoGdi.AlOpzioni (plugin)", exOpz)
                    _impl.Servizi.MostraErroreAzione()
                End Try
            Else
                _impl.ApriMenuOpzioni()
            End If
        Catch ex As Exception
            log.ScriviLog("SchermoGdi._tastiera_AltPremuto: " & ex.Message)
        End Try
    End Sub

    Private Sub _tastiera_KeyDown(ByRef tasto As Keys) Handles _tastiera.KeyDown
        Try
            If tasto = Keys.None OrElse _impl.InPausa OrElse Not PuoRicevere() OrElse Not _impl.ServiziAttivi Then Return
            Dim codice As Integer = CInt(tasto And Keys.KeyCode)
            If codice = CInt(Keys.Menu) OrElse codice = CInt(Keys.ShiftKey) OrElse codice = CInt(Keys.ControlKey) Then Return
            Dim alTasto As Func(Of Integer, Boolean, Boolean) = _impl.AlTasto
            Dim gestito As Boolean = False
            If alTasto IsNot Nothing Then
                Try
                    gestito = alTasto.Invoke(codice, True)
                Catch exTasto As Exception
                    _impl.Servizi.ScriviErrore("SchermoGdi.AlTasto (plugin)", exTasto)
                    _impl.Servizi.MostraErroreAzione()
                End Try
            End If
            If gestito Then tasto = Keys.None
        Catch ex As Exception
            log.ScriviLog("SchermoGdi._tastiera_KeyDown: " & ex.Message)
        End Try
    End Sub

    Protected Overrides Sub OnPaint(e As PaintEventArgs)
        Try
            Dim w As Integer = Math.Max(1, Me.ClientSize.Width)
            Dim h As Integer = Math.Max(1, Me.ClientSize.Height)
            Dim hdcSchermo As IntPtr = e.Graphics.GetHdc()
            Dim memoria As IntPtr = GdiPlugin.CreateCompatibleDC(hdcSchermo)
            Dim bitmap As IntPtr = GdiPlugin.CreateCompatibleBitmap(hdcSchermo, w, h)
            Dim vecchia As IntPtr = GdiPlugin.SelectObject(memoria, bitmap)
            Dim font As IntPtr = GdiPlugin.CreateFontW(-Math.Max(14, h \ 40), 0, 0, 0, 600, 0, 0, 0, 1, 0, 0, 5, 0, "Segoe UI")
            Dim vecchioFont As IntPtr = GdiPlugin.SelectObject(memoria, font)
            Try
                Dim pennello As New PennelloGdiImpl(memoria, w, h)
                pennello.Sfondo(20, 20, 20)
                Dim disegno As Action(Of IWGPennelloGdi) = _impl.AlDisegno
                If disegno IsNot Nothing AndAlso _impl.ServiziAttivi Then
                    Try
                        disegno.Invoke(pennello)
                    Catch exDis As Exception
                        _impl.Servizi.ScriviErrore("SchermoGdi.AlDisegno (plugin)", exDis)
                    End Try
                End If
                GdiPlugin.BitBlt(hdcSchermo, 0, 0, w, h, memoria, 0, 0, GdiPlugin.SRCCOPY)
            Finally
                GdiPlugin.SelectObject(memoria, vecchioFont)
                GdiPlugin.DeleteObject(font)
                GdiPlugin.SelectObject(memoria, vecchia)
                GdiPlugin.DeleteObject(bitmap)
                GdiPlugin.DeleteDC(memoria)
                e.Graphics.ReleaseHdc(hdcSchermo)
            End Try
        Catch ex As Exception
            log.ScriviLog("SchermoGdi.OnPaint: " & ex.Message)
        End Try
    End Sub

End Class

''' <summary>L'oggetto che il plugin riceve: tiene i delegati e crea lo schermo visivo al Mostra.</summary>
Friend NotInheritable Class SchermoGdiPluginImpl
    Implements IWGSchermoGdiPlugin

    Private Shared ReadOnly log As New Logger()

    Friend ReadOnly Servizi As ServiziPlugin
    Private ReadOnly _titolo As String
    Private _schermo As SchermoGdi
    Private _inPausa As Boolean
    Private ReadOnly _opzioni As New List(Of Tuple(Of String, Action))()
    Private ReadOnly _blocco As New Object()

    Public Sub New(servizi As ServiziPlugin, titolo As String)
        Me.Servizi = servizi
        _titolo = If(titolo, "")
    End Sub

    Friend ReadOnly Property ServiziAttivi As Boolean
        Get
            Return Servizi IsNot Nothing AndAlso Servizi.Attivo
        End Get
    End Property

    Public Property AlDisegno As Action(Of IWGPennelloGdi) Implements IWGSchermoGdiPlugin.AlDisegno
    Public Property AlTasto As Func(Of Integer, Boolean, Boolean) Implements IWGSchermoGdiPlugin.AlTasto
    Public Property AlPasso As Action(Of Double) Implements IWGSchermoGdiPlugin.AlPasso
    Public Property AlOpzioni As Action Implements IWGSchermoGdiPlugin.AlOpzioni
    Public Property AllaChiusura As Action Implements IWGSchermoGdiPlugin.AllaChiusura

    Public Property InPausa As Boolean Implements IWGSchermoGdiPlugin.InPausa
        Get
            Return _inPausa
        End Get
        Set(value As Boolean)
            _inPausa = value
        End Set
    End Property

    Public Function TastoTenuto(codice As Integer) As Boolean Implements IWGSchermoGdiPlugin.TastoTenuto
        Try
            Dim s As SchermoGdi
            SyncLock _blocco
                s = _schermo
            End SyncLock
            If s Is Nothing Then Return False
            Return s.TastoTenuto(codice)
        Catch ex As Exception
            Servizi.ScriviErrore("SchermoGdiPlugin.TastoTenuto", ex)
            Return False
        End Try
    End Function

    Public Sub Aggiorna() Implements IWGSchermoGdiPlugin.Aggiorna
        Try
            Dim s As SchermoGdi
            SyncLock _blocco
                s = _schermo
            End SyncLock
            If s Is Nothing Then Return
            ServiziPlugin.SuInterfaccia(Sub()
                                            Try
                                                If Not s.IsDisposed Then s.Invalidate()
                                            Catch exInv As Exception
                                                log.ScriviLog("SchermoGdiPlugin.Aggiorna: " & exInv.Message)
                                            End Try
                                        End Sub)
        Catch ex As Exception
            Servizi.ScriviErrore("SchermoGdiPlugin.Aggiorna", ex)
        End Try
    End Sub

    Public Sub ParlaAnnuncio(testo As String, Optional urgente As Boolean = False) Implements IWGSchermoGdiPlugin.ParlaAnnuncio
        Try
            If Not ServiziAttivi OrElse String.IsNullOrWhiteSpace(testo) Then Return
            Dim s As SchermoGdi
            SyncLock _blocco
                s = _schermo
            End SyncLock
            If s Is Nothing Then Return
            s.ParlaAnnuncio(testo, urgente)
        Catch ex As Exception
            Servizi.ScriviErrore("SchermoGdiPlugin.ParlaAnnuncio", ex)
        End Try
    End Sub

    Public Sub AggiungiOpzione(testo As String, azione As Action) Implements IWGSchermoGdiPlugin.AggiungiOpzione
        Try
            If String.IsNullOrWhiteSpace(testo) OrElse azione Is Nothing Then Return
            SyncLock _opzioni
                _opzioni.Add(Tuple.Create(testo, Servizi.Protetta(azione, "SchermoGdiPlugin.opzione (plugin)")))
            End SyncLock
        Catch ex As Exception
            Servizi.ScriviErrore("SchermoGdiPlugin.AggiungiOpzione", ex)
        End Try
    End Sub

    Friend Sub ApriMenuOpzioni()
        Try
            Dim voci As List(Of Tuple(Of String, Action))
            SyncLock _opzioni
                voci = New List(Of Tuple(Of String, Action))(_opzioni)
            End SyncLock
            If voci.Count = 0 Then Return
            _inPausa = True
            Dim menu As IWGMenuPlugin = Servizi.NuovoMenu(_titolo)
            For Each voce As Tuple(Of String, Action) In voci
                Dim azione As Action = voce.Item2
                menu.Aggiungi(voce.Item1, Sub()
                                             _inPausa = False
                                             If azione IsNot Nothing Then azione.Invoke()
                                         End Sub)
            Next
            menu.Mostra()
        Catch ex As Exception
            _inPausa = False
            Servizi.ScriviErrore("SchermoGdiPlugin.ApriMenuOpzioni", ex)
        End Try
    End Sub

    Public Sub Mostra() Implements IWGSchermoGdiPlugin.Mostra
        Try
            If Not ServiziAttivi Then Return
            If Not Servizi.Consenti("controlli", 20) Then Return
            ServiziPlugin.SuInterfaccia(Sub()
                                            Try
                                                If Not ServiziAttivi Then Return
                                                Dim contenitore As WGContenitore = WGContenitore.Istanza
                                                If contenitore Is Nothing Then Return
                                                contenitore.ApriComeNuovaApplicazione(_titolo)
                                                Dim nuovo As New SchermoGdi(Me, _titolo)
                                                SyncLock _blocco
                                                    _schermo = nuovo
                                                End SyncLock
                                                nuovo.Avvia()
                                            Catch ex As Exception
                                                Servizi.ScriviErrore("SchermoGdiPlugin.Mostra", ex)
                                            End Try
                                        End Sub)
        Catch ex As Exception
            Servizi.ScriviErrore("SchermoGdiPlugin.Mostra (esterno)", ex)
        End Try
    End Sub

    Public Sub Chiudi() Implements IWGSchermoGdiPlugin.Chiudi
        ChiudiInterno(True)
    End Sub

    Friend Sub ChiudiDaContenitore()
        ChiudiInterno(True)
    End Sub

    Private Sub ChiudiInterno(chiamaPlugin As Boolean)
        Try
            Dim s As SchermoGdi
            SyncLock _blocco
                s = _schermo
                _schermo = Nothing
            End SyncLock
            If s IsNot Nothing Then
                ServiziPlugin.SuInterfaccia(Sub()
                                                Try
                                                    s.ChiudiSchermo()
                                                Catch exChiudi As Exception
                                                    log.ScriviLog("SchermoGdiPlugin.ChiudiInterno: " & exChiudi.Message)
                                                End Try
                                            End Sub)
            End If
            If chiamaPlugin Then
                Dim chiusura As Action = AllaChiusura
                If chiusura IsNot Nothing AndAlso ServiziAttivi Then
                    Try
                        chiusura.Invoke()
                    Catch exPlugin As Exception
                        Servizi.ScriviErrore("SchermoGdiPlugin.AllaChiusura (plugin)", exPlugin)
                    End Try
                End If
            End If
        Catch ex As Exception
            Servizi.ScriviErrore("SchermoGdiPlugin.ChiudiInterno", ex)
        End Try
    End Sub

End Class
