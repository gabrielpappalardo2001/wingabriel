Imports System.Collections.Generic
Imports System.Runtime.InteropServices
Imports System.Windows.Forms
Imports wgcontrols

''' <summary>Cosa sta facendo la registrazione in questo momento (si vede nella riga di stato e nel colore).</summary>
Friend Enum FaseRegistrazioneVoce
    Attesa
    Annuncio
    Ascolto
    Elaborazione
    Fine
End Enum

''' <summary>Una riga dell'elenco dei risultati: quello che si è sentito in una prova.</summary>
Friend NotInheritable Class RigaRegistrazioneVoce
    Public Testo As String = ""
    Public Riuscita As Boolean
End Class

''' <summary>
''' Lo schermo della registrazione guidata della voce (AmbienteRegistrazioneVoce). Come per i giochi è un controllo disegnato a mano con
''' le funzioni di Windows (GDI) e collegato al contenitore di WinGabriel: titolo, i passi della registrazione, il testo dell'annuncio che la
''' sintesi vocale sta leggendo, lo stato (annuncio, ascolto, elaborazione) con il livello del microfono, i risultati delle prove già fatte e
''' in basso cosa fare adesso. I tasti arrivano dalla tastiera di WinGabriel: Invio (continua), R (ripeti), Esc (esci).
''' </summary>
Friend Class SchermoRegistrazioneVoce
    Inherits UserControl

    ''' <summary>Un tasto premuto sullo schermo (Invio, R, Esc): si mette Gestito a vero se è stato usato.</summary>
    Public Event Tasto(codice As Keys)

    Private Shared ReadOnly log As New Logger()
    Private WithEvents _tastiera As WGTastiera

    ' ---- stato da disegnare
    Private _titolo As String = "Registra la tua voce"
    Private _annuncio As String = ""
    Private _stato As String = ""
    Private _istruzione As String = ""
    Private _aiuto As String = ""
    Private _fase As FaseRegistrazioneVoce = FaseRegistrazioneVoce.Attesa
    Private _livello As Single
    Private _passoCorrente As Integer
    Private _passiTotali As Integer
    Private ReadOnly _esiti As New List(Of Boolean)()
    Private ReadOnly _risultati As New List(Of RigaRegistrazioneVoce)()

    ' ---- aspetto
    Private _coloreSfondo As Integer
    Private _coloreTesto As Integer
    Private _coloreSfondoTitolo As Integer
    Private _coloreTestoTitolo As Integer
    Private _coloreSelezione As Integer = &HCC6600    ' blu (BGR)
    Private _coloreFuoco As Integer = &HFFFF00        ' giallo-azzurro di contorno
    Private _coloreCasella As Integer
    Private _coloreBuono As Integer = &H3C9632
    Private _coloreCattivo As Integer = &H2828C8
    Private _coloreAscolto As Integer = &H1E1EDC
    Private _hFont As IntPtr
    Private _hFontTitolo As IntPtr
    Private _hFontAnnuncio As IntPtr
    Private _altezzaTitolo As Integer
    Private _altezzaLinea As Integer
    Private _margine As Integer
    Private _hMemDC As IntPtr
    Private _hMemBitmap As IntPtr
    Private _hOldBitmap As IntPtr
    Private _memLarghezza As Integer
    Private _memAltezza As Integer

    ' ---- GDI
    <StructLayout(LayoutKind.Sequential)>
    Private Structure RECT
        Public Left As Integer
        Public Top As Integer
        Public Right As Integer
        Public Bottom As Integer
    End Structure

    <StructLayout(LayoutKind.Sequential)>
    Private Structure PAINTSTRUCT
        Public hdc As IntPtr
        Public fErase As Integer
        Public rcPaint As RECT
        Public fRestore As Integer
        Public fIncUpdate As Integer
        <MarshalAs(UnmanagedType.ByValArray, SizeConst:=32)>
        Public rgbReserved As Byte()
    End Structure

    <DllImport("user32.dll")> Private Shared Function BeginPaint(hWnd As IntPtr, ByRef ps As PAINTSTRUCT) As IntPtr
    End Function
    <DllImport("user32.dll")> Private Shared Function EndPaint(hWnd As IntPtr, ByRef ps As PAINTSTRUCT) As Boolean
    End Function
    <DllImport("user32.dll")> Private Shared Function GetDC(hWnd As IntPtr) As IntPtr
    End Function
    <DllImport("user32.dll")> Private Shared Function ReleaseDC(hWnd As IntPtr, hdc As IntPtr) As Integer
    End Function
    <DllImport("user32.dll")> Private Shared Function GetSystemMetrics(indice As Integer) As Integer
    End Function
    <DllImport("gdi32.dll")> Private Shared Function GetDeviceCaps(hdc As IntPtr, indice As Integer) As Integer
    End Function
    <DllImport("gdi32.dll")> Private Shared Function CreateCompatibleDC(hdc As IntPtr) As IntPtr
    End Function
    <DllImport("gdi32.dll")> Private Shared Function CreateCompatibleBitmap(hdc As IntPtr, w As Integer, h As Integer) As IntPtr
    End Function
    <DllImport("gdi32.dll")> Private Shared Function SelectObject(hdc As IntPtr, h As IntPtr) As IntPtr
    End Function
    <DllImport("gdi32.dll")> Private Shared Function DeleteObject(h As IntPtr) As Boolean
    End Function
    <DllImport("gdi32.dll")> Private Shared Function DeleteDC(hdc As IntPtr) As Boolean
    End Function
    <DllImport("gdi32.dll")> Private Shared Function BitBlt(dest As IntPtr, x As Integer, y As Integer, w As Integer, h As Integer, src As IntPtr, sx As Integer, sy As Integer, rop As Integer) As Boolean
    End Function
    <DllImport("gdi32.dll")> Private Shared Function CreateSolidBrush(colore As Integer) As IntPtr
    End Function
    <DllImport("user32.dll")> Private Shared Function FillRect(hdc As IntPtr, ByRef r As RECT, pennello As IntPtr) As Integer
    End Function
    <DllImport("user32.dll")> Private Shared Function FrameRect(hdc As IntPtr, ByRef r As RECT, pennello As IntPtr) As Integer
    End Function
    <DllImport("gdi32.dll")> Private Shared Function CreatePen(stile As Integer, larghezza As Integer, colore As Integer) As IntPtr
    End Function
    <DllImport("gdi32.dll")> Private Shared Function GetStockObject(oggetto As Integer) As IntPtr
    End Function
    <DllImport("gdi32.dll")> Private Shared Function Ellipse(hdc As IntPtr, l As Integer, t As Integer, r As Integer, b As Integer) As Boolean
    End Function
    <DllImport("gdi32.dll")> Private Shared Function SetBkMode(hdc As IntPtr, modo As Integer) As Integer
    End Function
    <DllImport("gdi32.dll")> Private Shared Function SetTextColor(hdc As IntPtr, colore As Integer) As Integer
    End Function
    <DllImport("user32.dll", CharSet:=CharSet.Unicode)> Private Shared Function DrawText(hdc As IntPtr, testo As String, n As Integer, ByRef r As RECT, formato As UInteger) As Integer
    End Function
    <DllImport("gdi32.dll", CharSet:=CharSet.Unicode)> Private Shared Function CreateFontW(h As Integer, w As Integer, esc As Integer, ori As Integer, peso As Integer, corsivo As UInteger, sottolineato As UInteger, barrato As UInteger, charset As UInteger, outPrec As UInteger, clipPrec As UInteger, qualita As UInteger, famiglia As UInteger, nome As String) As IntPtr
    End Function

    Private Const WM_PAINT As Integer = &HF
    Private Const WM_ERASEBKGND As Integer = &H14
    Private Const SRCCOPY As Integer = &HCC0020
    Private Const LOGPIXELSY As Integer = 90
    Private Const SM_CYSCREEN As Integer = 1
    Private Const TRASPARENTE As Integer = 1
    Private Const CLEARTYPE_QUALITY As UInteger = 5
    Private Const DT_WORDBREAK As UInteger = &H10
    Private Const DT_SINGLELINE As UInteger = &H20
    Private Const DT_VCENTER As UInteger = &H4
    Private Const DT_END_ELLIPSIS As UInteger = &H8000
    Private Const DT_CALCRECT As UInteger = &H400
    Private Const NULL_BRUSH As Integer = 5
    Private Const PS_SOLID As Integer = 0

    Public Sub New()
        Try
            Me.SetStyle(ControlStyles.AllPaintingInWmPaint Or ControlStyles.UserPaint Or ControlStyles.Opaque, True)
            Me.SetStyle(ControlStyles.OptimizedDoubleBuffer, False)
            Me.DoubleBuffered = False
            CaricaAspetto()
            Me.AccessibleName = _titolo
            Me.AccessibleRole = AccessibleRole.None
        Catch ex As Exception
            log.ScriviLog("SchermoRegistrazioneVoce.New: " & ex.Message)
        End Try
    End Sub

    ' ------------------------------------------------------------------ cosa mostrare
    Public Property Titolo As String
        Get
            Return _titolo
        End Get
        Set(value As String)
            _titolo = If(value, "")
            Me.AccessibleName = _titolo
            Me.Invalidate()
        End Set
    End Property

    ''' <summary>Il testo dell'annuncio, disegnato in grande: lo stesso che la sintesi vocale sta leggendo.</summary>
    Public Property Annuncio As String
        Get
            Return _annuncio
        End Get
        Set(value As String)
            _annuncio = If(value, "")
            Me.Invalidate()
        End Set
    End Property

    ''' <summary>Cosa succede adesso, in una riga ("Ascolta l'annuncio", "Parla adesso").</summary>
    Public Property Stato As String
        Get
            Return _stato
        End Get
        Set(value As String)
            _stato = If(value, "")
            Me.Invalidate()
        End Set
    End Property

    ''' <summary>Cosa fare dopo, scritto in basso (per esempio "Premi Invio per cominciare").</summary>
    Public Property Istruzione As String
        Get
            Return _istruzione
        End Get
        Set(value As String)
            _istruzione = If(value, "")
            Me.Invalidate()
        End Set
    End Property

    Public Property Aiuto As String
        Get
            Return _aiuto
        End Get
        Set(value As String)
            _aiuto = If(value, "")
            Me.Invalidate()
        End Set
    End Property

    Public Property Fase As FaseRegistrazioneVoce
        Get
            Return _fase
        End Get
        Set(value As FaseRegistrazioneVoce)
            _fase = value
            Me.Invalidate()
        End Set
    End Property

    ''' <summary>Il livello del microfono, da 0 a 1 (si disegna solo durante l'ascolto).</summary>
    Public Property Livello As Single
        Get
            Return _livello
        End Get
        Set(value As Single)
            _livello = Math.Max(0.0F, Math.Min(1.0F, value))
            Me.Invalidate()
        End Set
    End Property

    ''' <summary>Imposta quanti passi ha la registrazione (i cerchi in alto).</summary>
    Public Sub ImpostaPassi(totale As Integer)
        _passiTotali = Math.Max(0, totale)
        _passoCorrente = 0
        _esiti.Clear()
        Me.Invalidate()
    End Sub

    ''' <summary>Il passo in corso (da 1) e gli esiti di quelli fatti.</summary>
    Public Sub ImpostaPasso(corrente As Integer)
        _passoCorrente = corrente
        Me.Invalidate()
    End Sub

    Public Sub SegnaEsitoPasso(riuscito As Boolean)
        _esiti.Add(riuscito)
        Me.Invalidate()
    End Sub

    Public Sub AggiungiRisultato(testo As String, riuscito As Boolean)
        _risultati.Add(New RigaRegistrazioneVoce With {.Testo = If(testo, ""), .Riuscita = riuscito})
        If _risultati.Count > 40 Then _risultati.RemoveAt(0)
        Me.Invalidate()
    End Sub

    Public Sub Avvia()
        Try
            _tastiera = WGTastiera.GetInstance()
            Dim contenitore As WGContenitore = WGContenitore.Istanza
            If contenitore IsNot Nothing Then contenitore.MostraControllo(Me)
            Me.Invalidate()
        Catch ex As Exception
            log.ScriviLog("SchermoRegistrazioneVoce.Avvia: " & ex.Message)
        End Try
    End Sub

    Public Sub Chiudi()
        Try
            _tastiera = Nothing
            Dim contenitore As WGContenitore = WGContenitore.Istanza
            If contenitore IsNot Nothing Then contenitore.RimuoviControllo(Me)
            Me.Dispose()
        Catch ex As Exception
            log.ScriviLog("SchermoRegistrazioneVoce.Chiudi: " & ex.Message)
        End Try
    End Sub

    Private Function PuoRicevere() As Boolean
        Try
            If Me.IsDisposed OrElse Not Me.IsHandleCreated OrElse Not Me.Visible Then Return False
            Dim contenitore As WGContenitore = WGContenitore.Istanza
            Return contenitore IsNot Nothing AndAlso contenitore.PuoRicevereInput(Me)
        Catch ex As Exception
            log.ScriviLog("SchermoRegistrazioneVoce.PuoRicevere: " & ex.Message)
            Return False
        End Try
    End Function

    Private Sub _tastiera_KeyDown(ByRef tasto As Keys) Handles _tastiera.KeyDown
        Try
            If tasto = Keys.None OrElse Not PuoRicevere() Then Return
            Dim codice As Keys = tasto And Keys.KeyCode
            If codice = Keys.Enter OrElse codice = Keys.Escape OrElse codice = Keys.R Then
                RaiseEvent Tasto(codice)
                tasto = Keys.None
            End If
        Catch ex As Exception
            log.ScriviLog("SchermoRegistrazioneVoce.KeyDown: " & ex.Message)
        End Try
    End Sub

    ' ------------------------------------------------------------------ aspetto
    Private Sub CaricaAspetto()
        Try
            Dim dpi As Integer = 96
            Dim hDC As IntPtr = GetDC(IntPtr.Zero)
            If hDC <> IntPtr.Zero Then
                dpi = GetDeviceCaps(hDC, LOGPIXELSY)
                ReleaseDC(IntPtr.Zero, hDC)
            End If
            Dim scala As Single = dpi / 96.0F
            Dim altezzaSchermo As Integer = GetSystemMetrics(SM_CYSCREEN)
            Dim dimensione As Single = 14 * scala
            If altezzaSchermo >= 2160 Then
                dimensione = 40 * scala
            ElseIf altezzaSchermo >= 1440 Then
                dimensione = 26 * scala
            ElseIf altezzaSchermo >= 1080 Then
                dimensione = 18 * scala
            ElseIf altezzaSchermo >= 768 Then
                dimensione = 15 * scala
            End If
            Dim carattere As String = "Segoe UI"
            Dim contrastoAlto As Boolean = False
            Dim config As New WGConfig()
            Dim valore As Single
            If WGTema.Scuro Then
                _coloreSfondo = &H0
                _coloreTesto = &HFFFFFF
                _coloreSfondoTitolo = &H303030
                _coloreTestoTitolo = &HFFFFFF
            Else
                _coloreSfondo = &HFFFFFF
                _coloreTesto = &H0
                _coloreSfondoTitolo = &HD0D0D0
                _coloreTestoTitolo = &H0
            End If
            If config.EsisteId("FontDimensione") AndAlso Single.TryParse(config.LeggiValore("FontDimensione"), valore) Then dimensione = Math.Min(valore, dimensione * 1.4F) * scala
            If config.EsisteId("ContrastoAlto") Then Boolean.TryParse(config.LeggiValore("ContrastoAlto"), contrastoAlto)
            If config.EsisteId("MenuCarattere") AndAlso Not String.IsNullOrEmpty(config.LeggiValore("MenuCarattere")) Then carattere = config.LeggiValore("MenuCarattere")
            If config.EsisteId("ColoreSfondo") Then Integer.TryParse(config.LeggiValore("ColoreSfondo"), _coloreSfondo)
            If config.EsisteId("ColoreTesto") Then Integer.TryParse(config.LeggiValore("ColoreTesto"), _coloreTesto)
            If config.EsisteId("ColoreSelezione") Then Integer.TryParse(config.LeggiValore("ColoreSelezione"), _coloreSelezione)
            If config.EsisteId("ColoreFuoco") Then Integer.TryParse(config.LeggiValore("ColoreFuoco"), _coloreFuoco)
            If contrastoAlto Then
                _coloreSfondo = &H0
                _coloreTesto = &HFFFFFF
                _coloreSelezione = &HFF0000
                _coloreFuoco = &HFFFF00
                _coloreSfondoTitolo = &H0
                _coloreTestoTitolo = &HFFFFFF
                _coloreBuono = &H50FF50
                _coloreCattivo = &H5050FF
                _coloreAscolto = &H4040FF
            End If
            _coloreCasella = Sfuma(_coloreSfondo, If(Luminosita(_coloreSfondo) > 128, -18, 28))

            If _hFont <> IntPtr.Zero Then DeleteObject(_hFont)
            If _hFontTitolo <> IntPtr.Zero Then DeleteObject(_hFontTitolo)
            If _hFontAnnuncio <> IntPtr.Zero Then DeleteObject(_hFontAnnuncio)
            Dim altezzaCarattere As Integer = CInt(-Math.Round(dimensione * dpi / 72.0F))
            _hFont = CreateFontW(altezzaCarattere, 0, 0, 0, 600, 0, 0, 0, 1, 0, 0, CLEARTYPE_QUALITY, 0, carattere)
            _hFontTitolo = CreateFontW(CInt(altezzaCarattere * 1.4), 0, 0, 0, 700, 0, 0, 0, 1, 0, 0, CLEARTYPE_QUALITY, 0, carattere)
            _hFontAnnuncio = CreateFontW(CInt(altezzaCarattere * 1.35), 0, 0, 0, 600, 0, 0, 0, 1, 0, 0, CLEARTYPE_QUALITY, 0, carattere)
            _altezzaTitolo = Math.Max(40, CInt(dimensione * 2.8F))
            _altezzaLinea = Math.Max(20, CInt(dimensione * 1.9F))
            _margine = Math.Max(8, CInt(dimensione / 1.5F))
        Catch ex As Exception
            log.ScriviLog("SchermoRegistrazioneVoce.CaricaAspetto: " & ex.Message)
        End Try
    End Sub

    Private Shared Function Luminosita(colore As Integer) As Integer
        Return ((colore And &HFF) + ((colore >> 8) And &HFF) + ((colore >> 16) And &HFF)) \ 3
    End Function

    Private Shared Function Sfuma(colore As Integer, delta As Integer) As Integer
        Dim r As Integer = Math.Max(0, Math.Min(255, (colore And &HFF) + delta))
        Dim g As Integer = Math.Max(0, Math.Min(255, ((colore >> 8) And &HFF) + delta))
        Dim b As Integer = Math.Max(0, Math.Min(255, ((colore >> 16) And &HFF) + delta))
        Return r Or (g << 8) Or (b << 16)
    End Function

    ' bianco o nero, quello che si legge meglio sopra il colore dato
    Private Shared Function TestoSu(colore As Integer) As Integer
        Return If(Luminosita(colore) > 140, &H0, &HFFFFFF)
    End Function

    Protected Overrides Sub WndProc(ByRef m As Message)
        Try
            Select Case m.Msg
                Case WM_PAINT
                    Disegna()
                    m.Result = IntPtr.Zero
                    Return
                Case WM_ERASEBKGND
                    m.Result = New IntPtr(1)
                    Return
            End Select
            MyBase.WndProc(m)
        Catch ex As Exception
            log.ScriviLog("SchermoRegistrazioneVoce.WndProc: " & ex.Message)
        End Try
    End Sub

    Protected Overrides Sub OnResize(e As EventArgs)
        MyBase.OnResize(e)
        Me.Invalidate()
    End Sub

    Protected Overrides Sub OnVisibleChanged(e As EventArgs)
        MyBase.OnVisibleChanged(e)
        Me.Invalidate()
    End Sub

    Protected Overrides Sub Dispose(disposing As Boolean)
        Try
            RilasciaMemoria()
            If _hFont <> IntPtr.Zero Then DeleteObject(_hFont)
            If _hFontTitolo <> IntPtr.Zero Then DeleteObject(_hFontTitolo)
            If _hFontAnnuncio <> IntPtr.Zero Then DeleteObject(_hFontAnnuncio)
            _hFont = IntPtr.Zero
            _hFontTitolo = IntPtr.Zero
            _hFontAnnuncio = IntPtr.Zero
        Catch ex As Exception
            log.ScriviLog("SchermoRegistrazioneVoce.Dispose: " & ex.Message)
        End Try
        MyBase.Dispose(disposing)
    End Sub

    Private Sub RilasciaMemoria()
        If _hMemDC <> IntPtr.Zero Then
            If _hOldBitmap <> IntPtr.Zero Then SelectObject(_hMemDC, _hOldBitmap)
            DeleteDC(_hMemDC)
        End If
        If _hMemBitmap <> IntPtr.Zero Then DeleteObject(_hMemBitmap)
        _hMemDC = IntPtr.Zero
        _hMemBitmap = IntPtr.Zero
        _hOldBitmap = IntPtr.Zero
        _memLarghezza = 0
        _memAltezza = 0
    End Sub

    ' ------------------------------------------------------------------ disegno
    Private Shared Function Rc(l As Integer, t As Integer, r As Integer, b As Integer) As RECT
        Return New RECT With {.Left = l, .Top = t, .Right = r, .Bottom = b}
    End Function

    Private Shared Sub Riempi(dc As IntPtr, r As RECT, colore As Integer)
        Dim p As IntPtr = CreateSolidBrush(colore)
        FillRect(dc, r, p)
        DeleteObject(p)
    End Sub

    Private Shared Sub Contorno(dc As IntPtr, r As RECT, colore As Integer, spessore As Integer)
        For i As Integer = 0 To spessore - 1
            Dim p As IntPtr = CreateSolidBrush(colore)
            Dim q As RECT = Rc(r.Left + i, r.Top + i, r.Right - i, r.Bottom - i)
            FrameRect(dc, q, p)
            DeleteObject(p)
        Next
    End Sub

    Private Shared Sub Cerchio(dc As IntPtr, cx As Integer, cy As Integer, raggio As Integer, riempimento As Integer, bordo As Integer, spessore As Integer)
        Dim pennello As IntPtr = If(riempimento >= 0, CreateSolidBrush(riempimento), GetStockObject(NULL_BRUSH))
        Dim penna As IntPtr = CreatePen(PS_SOLID, spessore, bordo)
        Dim vecchioPennello As IntPtr = SelectObject(dc, pennello)
        Dim vecchiaPenna As IntPtr = SelectObject(dc, penna)
        Ellipse(dc, cx - raggio, cy - raggio, cx + raggio, cy + raggio)
        SelectObject(dc, vecchioPennello)
        SelectObject(dc, vecchiaPenna)
        If riempimento >= 0 Then DeleteObject(pennello)
        DeleteObject(penna)
    End Sub

    Private Shared Sub Scrivi(dc As IntPtr, testo As String, r As RECT, formato As UInteger)
        If String.IsNullOrEmpty(testo) Then Return
        DrawText(dc, testo, -1, r, formato)
    End Sub

    Private Shared Function AltezzaTesto(dc As IntPtr, testo As String, larghezza As Integer) As Integer
        If String.IsNullOrEmpty(testo) Then Return 0
        Dim r As RECT = Rc(0, 0, Math.Max(10, larghezza), 0)
        DrawText(dc, testo, -1, r, DT_WORDBREAK Or DT_CALCRECT)
        Return r.Bottom - r.Top
    End Function

    Private Sub Disegna()
        Dim ps As New PAINTSTRUCT()
        Dim hDC As IntPtr = BeginPaint(Me.Handle, ps)
        If hDC = IntPtr.Zero Then Return
        Try
            Dim larghezza As Integer = Me.ClientSize.Width
            Dim altezza As Integer = Me.ClientSize.Height
            If larghezza <= 0 OrElse altezza <= 0 Then Return
            If _hFont = IntPtr.Zero Then CaricaAspetto()
            If larghezza <> _memLarghezza OrElse altezza <> _memAltezza OrElse _hMemDC = IntPtr.Zero Then
                RilasciaMemoria()
                _hMemDC = CreateCompatibleDC(hDC)
                If _hMemDC = IntPtr.Zero Then Return
                _hMemBitmap = CreateCompatibleBitmap(hDC, larghezza, altezza)
                If _hMemBitmap = IntPtr.Zero Then
                    DeleteDC(_hMemDC)
                    _hMemDC = IntPtr.Zero
                    Return
                End If
                _hOldBitmap = SelectObject(_hMemDC, _hMemBitmap)
                _memLarghezza = larghezza
                _memAltezza = altezza
            End If

            Dim dc As IntPtr = _hMemDC
            Dim m As Integer = _margine
            Riempi(dc, Rc(0, 0, larghezza, altezza), _coloreSfondo)
            SetBkMode(dc, TRASPARENTE)

            ' le altezze si misurano sui caratteri veri (con schermi ad alta risoluzione i valori calcolati dalla dimensione sono troppo piccoli)
            Dim fontIniziale As IntPtr = SelectObject(dc, _hFontTitolo)
            Dim altTitolo As Integer = Math.Max(_altezzaTitolo, AltezzaTesto(dc, "Ag", 4000) + m)
            SelectObject(dc, _hFont)
            Dim altLinea As Integer = Math.Max(_altezzaLinea, CInt(AltezzaTesto(dc, "Ag", 4000) * 1.15F))

            ' ---- titolo
            Riempi(dc, Rc(0, 0, larghezza, altTitolo), _coloreSfondoTitolo)
            SelectObject(dc, _hFontTitolo)
            SetTextColor(dc, _coloreTestoTitolo)
            Scrivi(dc, _titolo, Rc(20, 0, larghezza - 20, altTitolo), DT_SINGLELINE Or DT_VCENTER Or DT_END_ELLIPSIS)
            SelectObject(dc, _hFont)
            SetTextColor(dc, _coloreTesto)

            ' ---- zona in basso: istruzione e aiuto
            Dim altIstruzione As Integer = If(_istruzione.Length > 0, AltezzaTesto(dc, _istruzione, larghezza - 4 * m) + 2 * m, 0)
            Dim altAiuto As Integer = If(_aiuto.Length > 0, altLinea + m \ 2, 0)
            Dim inizioBasso As Integer = altezza - (altIstruzione + altAiuto)

            Dim y As Integer = altTitolo + m

            ' ---- i passi: un cerchio ciascuno (pieno e verde se riuscito, rosso se no, con il contorno acceso quello in corso)
            If _passiTotali > 0 Then
                Dim raggio As Integer = Math.Max(8, altLinea \ 3)
                Dim passo As Integer = raggio * 3
                Dim totale As Integer = _passiTotali * passo
                Dim x0 As Integer = Math.Max(m + raggio, (larghezza - totale) \ 2 + raggio)
                For i As Integer = 0 To _passiTotali - 1
                    Dim cx As Integer = x0 + i * passo
                    Dim cy As Integer = y + raggio
                    If i < _esiti.Count Then
                        Cerchio(dc, cx, cy, raggio, If(_esiti(i), _coloreBuono, _coloreCattivo), _coloreTesto, 2)
                    ElseIf i + 1 = _passoCorrente Then
                        Cerchio(dc, cx, cy, raggio, _coloreSelezione, _coloreFuoco, 4)
                    Else
                        Cerchio(dc, cx, cy, raggio, -1, _coloreTesto, 2)
                    End If
                Next
                y += raggio * 2 + m
            End If

            ' ---- l'annuncio, in grande, dentro un riquadro
            SelectObject(dc, _hFontAnnuncio)
            Dim larghezzaAnnuncio As Integer = larghezza - 4 * m
            Dim altAnnuncio As Integer = Math.Max(AltezzaTesto(dc, _annuncio, larghezzaAnnuncio - 2 * m) + 2 * m, altLinea * 3)
            Dim fondoAnnuncio As Integer = Math.Min(y + altAnnuncio, inizioBasso - altLinea * 3 - 2 * m)
            fondoAnnuncio = Math.Max(fondoAnnuncio, y + altLinea * 2)
            Dim riquadro As RECT = Rc(2 * m, y, 2 * m + larghezzaAnnuncio, fondoAnnuncio)
            Riempi(dc, riquadro, _coloreCasella)
            Contorno(dc, riquadro, If(_fase = FaseRegistrazioneVoce.Ascolto, _coloreAscolto, _coloreSelezione), 3)
            SetTextColor(dc, _coloreTesto)
            Scrivi(dc, _annuncio, Rc(riquadro.Left + m, riquadro.Top + m, riquadro.Right - m, riquadro.Bottom - m), DT_WORDBREAK)
            SelectObject(dc, _hFont)
            y = fondoAnnuncio + m

            ' ---- stato, con il livello del microfono durante l'ascolto
            If _stato.Length > 0 AndAlso y + altLinea < inizioBasso Then
                Dim coloreStato As Integer = If(_fase = FaseRegistrazioneVoce.Ascolto, _coloreAscolto, If(_fase = FaseRegistrazioneVoce.Elaborazione, _coloreSelezione, _coloreCasella))
                Dim zonaStato As RECT = Rc(2 * m, y, larghezza - 2 * m, y + altLinea + m \ 2)
                Riempi(dc, zonaStato, coloreStato)
                SetTextColor(dc, TestoSu(coloreStato))
                Scrivi(dc, _stato, Rc(zonaStato.Left + m, zonaStato.Top, zonaStato.Right - m, zonaStato.Bottom), DT_SINGLELINE Or DT_VCENTER Or DT_END_ELLIPSIS)
                SetTextColor(dc, _coloreTesto)
                y = zonaStato.Bottom + m \ 2
                If _fase = FaseRegistrazioneVoce.Ascolto Then
                    Dim barra As RECT = Rc(2 * m, y, larghezza - 2 * m, y + Math.Max(10, altLinea \ 2))
                    Riempi(dc, barra, _coloreCasella)
                    Contorno(dc, barra, _coloreTesto, 1)
                    Dim pieno As Integer = CInt((barra.Right - barra.Left - 4) * _livello)
                    If pieno > 0 Then Riempi(dc, Rc(barra.Left + 2, barra.Top + 2, barra.Left + 2 + pieno, barra.Bottom - 2), _coloreAscolto)
                    y = barra.Bottom + m
                End If
            End If

            ' ---- i risultati delle prove fatte: le ultime che entrano
            If _risultati.Count > 0 AndAlso y + altLinea < inizioBasso Then
                y += m \ 2
                Dim h As Integer = CInt(altLinea * 1.1)
                Dim quante As Integer = Math.Max(0, (inizioBasso - m - y) \ h)
                Dim primo As Integer = Math.Max(0, _risultati.Count - quante)
                For i As Integer = primo To _risultati.Count - 1
                    Dim riga As RigaRegistrazioneVoce = _risultati(i)
                    Cerchio(dc, 2 * m + h \ 3, y + h \ 2, h \ 4, If(riga.Riuscita, _coloreBuono, _coloreCattivo), _coloreTesto, 1)
                    SetTextColor(dc, _coloreTesto)
                    Scrivi(dc, riga.Testo, Rc(2 * m + h, y, larghezza - 2 * m, y + h), DT_SINGLELINE Or DT_VCENTER Or DT_END_ELLIPSIS)
                    y += h
                Next
            End If

            ' ---- in basso
            Riempi(dc, Rc(0, inizioBasso, larghezza, altezza), _coloreSfondo)
            Dim yBasso As Integer = inizioBasso
            If altIstruzione > 0 Then
                Dim zona As RECT = Rc(m, yBasso, larghezza - m, yBasso + altIstruzione)
                Riempi(dc, zona, _coloreSelezione)
                Riempi(dc, Rc(zona.Left, zona.Top, zona.Left + m \ 2, zona.Bottom), _coloreFuoco)
                SetTextColor(dc, TestoSu(_coloreSelezione))
                Scrivi(dc, _istruzione, Rc(m * 2, yBasso + m, larghezza - 2 * m, yBasso + altIstruzione), DT_WORDBREAK)
                yBasso += altIstruzione
            End If
            If altAiuto > 0 Then
                SetTextColor(dc, _coloreTesto)
                Scrivi(dc, _aiuto, Rc(m, yBasso + m \ 4, larghezza - m, altezza), DT_SINGLELINE Or DT_VCENTER Or DT_END_ELLIPSIS)
            End If
            SelectObject(dc, fontIniziale)
            BitBlt(hDC, 0, 0, larghezza, altezza, dc, 0, 0, SRCCOPY)
        Catch ex As Exception
            log.ScriviLog("SchermoRegistrazioneVoce.Disegna: " & ex.Message)
        Finally
            EndPaint(Me.Handle, ps)
        End Try
    End Sub

End Class
