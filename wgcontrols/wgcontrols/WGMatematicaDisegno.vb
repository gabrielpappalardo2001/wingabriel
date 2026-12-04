Imports System
Imports System.Collections.Generic
Imports System.Drawing
Imports System.Drawing.Drawing2D
Imports System.Drawing.Text
Imports System.Linq
Imports System.Xml.Linq

''' <summary>
''' Le formule disegnate come in un libro: frazioni con il numeratore sopra il denominatore, esponenti e pedici più piccoli, radici con il segno
''' e la linea, sommatorie e integrali con i limiti, parentesi alte quanto il contenuto, matrici.
'''   - Si parte dalla notazione (NotazioneMatematica), che diventa MathML; il MathML diventa un albero di scatole (larghezza, altezza sopra e
'''     sotto la linea di base) e le scatole si disegnano con GDI+.
'''   - Nell'editor Word ogni formula si vede sotto la riga che la contiene (WGWordRender): il testo resta quello che si scrive e si modifica,
'''     il disegno è per chi guarda lo schermo.
''' </summary>
Public NotInheritable Class WGMatematicaDisegno

    Private Shared ReadOnly _blocco As New Object()
    Private Shared ReadOnly _bitmapMisura As New Bitmap(1, 1)
    Private Shared _graficaMisura As Graphics
    Private Shared ReadOnly _caratteri As New Dictionary(Of String, Font)(StringComparer.Ordinal)
    Private Shared ReadOnly _cacheScatole As New Dictionary(Of String, Scatola)(StringComparer.Ordinal)
    Private Shared _famigliaTesto As String
    Private Shared _famigliaSimboli As String
    Private Shared ReadOnly log As New Logger()

    Private Const MargineVerticale As Single = 7.0F
    Private Const MargineOrizzontale As Single = 9.0F

    Private Sub New()
    End Sub

#Region "Scatole"

    Private MustInherit Class Scatola
        Public Larghezza As Single
        ''' <summary>Quanto sta sopra la linea di base.</summary>
        Public Alto As Single
        ''' <summary>Quanto sta sotto la linea di base.</summary>
        Public Basso As Single
        ''' <summary>Vero per i segni grandi (integrale): i limiti stanno più vicini.</summary>
        Public Grande As Boolean
        Public MustOverride Sub Disegna(g As Graphics, x As Single, yBase As Single)
    End Class

    Private NotInheritable Class SVuota
        Inherits Scatola
        Public Sub New(larghezza As Single)
            Me.Larghezza = larghezza
        End Sub
        Public Overrides Sub Disegna(g As Graphics, x As Single, yBase As Single)
        End Sub
    End Class

    Private NotInheritable Class STesto
        Inherits Scatola
        Private ReadOnly _testo As String
        Private ReadOnly _carattere As Font
        Private ReadOnly _ascent As Single

        Public Sub New(testo As String, carattere As Font)
            _testo = testo
            _carattere = carattere
            Dim fam As FontFamily = carattere.FontFamily
            Dim stile As FontStyle = carattere.Style
            Dim em As Single = fam.GetEmHeight(stile)
            _ascent = carattere.Size * fam.GetCellAscent(stile) / em
            Alto = _ascent * 0.78F
            Basso = carattere.Size * fam.GetCellDescent(stile) / em * 0.6F
            SyncLock _blocco
                Larghezza = MisuraGrafica().MeasureString(testo, carattere, 100000, StringFormat.GenericTypographic).Width
            End SyncLock
            If testo.Length > 0 AndAlso Larghezza < 1 Then Larghezza = carattere.Size * 0.3F
        End Sub

        Public Overrides Sub Disegna(g As Graphics, x As Single, yBase As Single)
            Using pennello As New SolidBrush(Color.Black)
                g.DrawString(_testo, _carattere, pennello, x, yBase - _ascent, StringFormat.GenericTypographic)
            End Using
        End Sub
    End Class

    Private NotInheritable Class SRiga
        Inherits Scatola
        Private ReadOnly _figli As List(Of Scatola)
        Public Sub New(figli As List(Of Scatola))
            _figli = figli
            For Each f As Scatola In figli
                Larghezza += f.Larghezza
                Alto = Math.Max(Alto, f.Alto)
                Basso = Math.Max(Basso, f.Basso)
            Next
        End Sub
        Public Overrides Sub Disegna(g As Graphics, x As Single, yBase As Single)
            Dim cx As Single = x
            For Each f As Scatola In _figli
                f.Disegna(g, cx, yBase)
                cx += f.Larghezza
            Next
        End Sub
    End Class

    Private NotInheritable Class SFrazione
        Inherits Scatola
        Private ReadOnly _num As Scatola
        Private ReadOnly _den As Scatola
        Private ReadOnly _asse As Single
        Private ReadOnly _spazio As Single
        Private ReadOnly _spessore As Single
        Private ReadOnly _numRel As Single
        Private ReadOnly _denRel As Single

        Public Sub New(num As Scatola, den As Scatola, dimensione As Single, conLinea As Boolean)
            _num = num
            _den = den
            _asse = 0.27F * dimensione
            _spazio = 0.16F * dimensione
            _spessore = If(conLinea, Math.Max(1.0F, dimensione / 14.0F), 0.0F)
            Dim barra As Single = -_asse
            _numRel = barra - _spazio - num.Basso
            _denRel = barra + _spazio + den.Alto
            Larghezza = Math.Max(num.Larghezza, den.Larghezza) + 0.3F * dimensione
            Alto = -_numRel + num.Alto
            Basso = _denRel + den.Basso
        End Sub

        Public Overrides Sub Disegna(g As Graphics, x As Single, yBase As Single)
            _num.Disegna(g, x + (Larghezza - _num.Larghezza) / 2.0F, yBase + _numRel)
            _den.Disegna(g, x + (Larghezza - _den.Larghezza) / 2.0F, yBase + _denRel)
            If _spessore > 0 Then
                Using penna As New Pen(Color.Black, _spessore)
                    g.DrawLine(penna, x + 0.05F * Larghezza, yBase - _asse, x + 0.95F * Larghezza, yBase - _asse)
                End Using
            End If
        End Sub
    End Class

    Private NotInheritable Class SScript
        Inherits Scatola
        Private ReadOnly _base As Scatola
        Private ReadOnly _pedice As Scatola
        Private ReadOnly _apice As Scatola
        Private ReadOnly _apiceRel As Single
        Private ReadOnly _pediceRel As Single

        Public Sub New(basePrima As Scatola, pedice As Scatola, apice As Scatola, dimensione As Single, Optional apiceBasso As Boolean = False)
            _base = basePrima
            _pedice = pedice
            _apice = apice
            Dim larghezzaScript As Single = 0
            Alto = basePrima.Alto
            Basso = basePrima.Basso
            If apice IsNot Nothing Then
                _apiceRel = -Math.Max(0.4F * dimensione, basePrima.Alto - 0.3F * dimensione)
                If basePrima.Grande Then _apiceRel = -(basePrima.Alto * 0.75F)
                ' Il segno di derivata sta appena sopra la lettera: il suo carattere ha già lo spazio sopra.
                If apiceBasso Then _apiceRel = -(0.12F * dimensione)
                larghezzaScript = Math.Max(larghezzaScript, apice.Larghezza)
                Alto = Math.Max(Alto, -_apiceRel + apice.Alto)
            End If
            If pedice IsNot Nothing Then
                _pediceRel = Math.Max(0.22F * dimensione, basePrima.Basso + 0.15F * dimensione)
                If basePrima.Grande Then _pediceRel = Math.Max(0.3F * dimensione, basePrima.Basso * 0.4F)
                If apice IsNot Nothing AndAlso Not basePrima.Grande Then _pediceRel = Math.Max(_pediceRel, -_apiceRel + apice.Basso + pedice.Alto + 0.1F * dimensione)
                larghezzaScript = Math.Max(larghezzaScript, pedice.Larghezza)
                Basso = Math.Max(Basso, _pediceRel + pedice.Basso)
            End If
            Larghezza = basePrima.Larghezza + larghezzaScript + 0.08F * dimensione
        End Sub

        Public Overrides Sub Disegna(g As Graphics, x As Single, yBase As Single)
            _base.Disegna(g, x, yBase)
            Dim sx As Single = x + _base.Larghezza + 0.02F * (Larghezza - _base.Larghezza)
            If _apice IsNot Nothing Then _apice.Disegna(g, sx, yBase + _apiceRel)
            If _pedice IsNot Nothing Then _pedice.Disegna(g, sx, yBase + _pediceRel)
        End Sub
    End Class

    Private NotInheritable Class SImpilata
        Inherits Scatola
        Private ReadOnly _base As Scatola
        Private ReadOnly _sotto As Scatola
        Private ReadOnly _sopra As Scatola
        Private ReadOnly _sottoRel As Single
        Private ReadOnly _sopraRel As Single

        Public Sub New(basePrima As Scatola, sotto As Scatola, sopra As Scatola, dimensione As Single)
            _base = basePrima
            _sotto = sotto
            _sopra = sopra
            Larghezza = basePrima.Larghezza
            Alto = basePrima.Alto
            Basso = basePrima.Basso
            Dim spazio As Single = 0.12F * dimensione
            If sopra IsNot Nothing Then
                _sopraRel = -(basePrima.Alto + spazio + sopra.Basso)
                Larghezza = Math.Max(Larghezza, sopra.Larghezza)
                Alto = -_sopraRel + sopra.Alto
            End If
            If sotto IsNot Nothing Then
                _sottoRel = basePrima.Basso + spazio + sotto.Alto
                Larghezza = Math.Max(Larghezza, sotto.Larghezza)
                Basso = _sottoRel + sotto.Basso
            End If
        End Sub

        Public Overrides Sub Disegna(g As Graphics, x As Single, yBase As Single)
            _base.Disegna(g, x + (Larghezza - _base.Larghezza) / 2.0F, yBase)
            If _sopra IsNot Nothing Then _sopra.Disegna(g, x + (Larghezza - _sopra.Larghezza) / 2.0F, yBase + _sopraRel)
            If _sotto IsNot Nothing Then _sotto.Disegna(g, x + (Larghezza - _sotto.Larghezza) / 2.0F, yBase + _sottoRel)
        End Sub
    End Class

    ' Un segno sopra una lettera o un gruppo: linea, freccia del vettore, cappuccio, tilde, puntino. Si disegna, non è una lettera.
    Private NotInheritable Class SAccento
        Inherits Scatola
        Private ReadOnly _base As Scatola
        Private ReadOnly _tipo As String
        Private ReadOnly _dimensione As Single

        Public Sub New(basePrima As Scatola, tipo As String, dimensione As Single)
            _base = basePrima
            _tipo = tipo
            _dimensione = dimensione
            Larghezza = basePrima.Larghezza
            Alto = basePrima.Alto + 0.28F * dimensione
            Basso = basePrima.Basso
        End Sub

        Public Overrides Sub Disegna(g As Graphics, x As Single, yBase As Single)
            _base.Disegna(g, x, yBase)
            Dim y As Single = yBase - _base.Alto - 0.14F * _dimensione
            Dim sinistra As Single = x + 0.08F * Larghezza
            Dim destra As Single = x + 0.92F * Larghezza
            Dim centro As Single = x + Larghezza / 2.0F
            Using penna As New Pen(Color.Black, Math.Max(1.0F, _dimensione / 14.0F))
                Select Case _tipo
                    Case "bar"
                        g.DrawLine(penna, sinistra, y, destra, y)
                    Case "vec"
                        g.DrawLine(penna, sinistra, y, destra, y)
                        g.DrawLine(penna, destra - 0.16F * _dimensione, y - 0.1F * _dimensione, destra, y)
                        g.DrawLine(penna, destra - 0.16F * _dimensione, y + 0.1F * _dimensione, destra, y)
                    Case "hat"
                        g.DrawLines(penna, New PointF() {New PointF(centro - 0.16F * _dimensione, y + 0.06F * _dimensione), New PointF(centro, y - 0.08F * _dimensione), New PointF(centro + 0.16F * _dimensione, y + 0.06F * _dimensione)})
                    Case "tilde"
                        g.DrawBezier(penna, centro - 0.2F * _dimensione, y + 0.04F * _dimensione, centro - 0.1F * _dimensione, y - 0.1F * _dimensione, centro + 0.1F * _dimensione, y + 0.1F * _dimensione, centro + 0.2F * _dimensione, y - 0.04F * _dimensione)
                    Case Else
                        Using pieno As New SolidBrush(Color.Black)
                            g.FillEllipse(pieno, centro - 0.05F * _dimensione, y - 0.05F * _dimensione, 0.1F * _dimensione, 0.1F * _dimensione)
                        End Using
                End Select
            End Using
        End Sub
    End Class

    Private NotInheritable Class SRadice
        Inherits Scatola
        Private ReadOnly _radicando As Scatola
        Private ReadOnly _indice As Scatola
        Private ReadOnly _dimensione As Single
        Private ReadOnly _segno As Single
        Private ReadOnly _scarto As Single

        Public Sub New(radicando As Scatola, indice As Scatola, dimensione As Single)
            _radicando = radicando
            _indice = indice
            _dimensione = dimensione
            _segno = 0.62F * dimensione
            _scarto = If(indice IsNot Nothing, Math.Max(0.0F, indice.Larghezza - 0.35F * _segno), 0.0F)
            Larghezza = _scarto + _segno + radicando.Larghezza + 0.12F * dimensione
            Alto = radicando.Alto + 0.18F * dimensione
            Basso = radicando.Basso + 0.05F * dimensione
            If indice IsNot Nothing Then Alto = Math.Max(Alto, 0.55F * (Alto + Basso) + indice.Alto)
        End Sub

        Public Overrides Sub Disegna(g As Graphics, x As Single, yBase As Single)
            Dim sx As Single = x + _scarto
            Dim yAlto As Single = yBase - Alto + _dimensione * 0.04F
            Dim yBasso As Single = yBase + Basso
            Dim h As Single = yBasso - yAlto
            Using penna As New Pen(Color.Black, Math.Max(1.0F, _dimensione / 14.0F))
                penna.LineJoin = LineJoin.Miter
                Dim punti() As PointF = {
                    New PointF(sx, yAlto + 0.6F * h),
                    New PointF(sx + 0.2F * _segno, yAlto + 0.54F * h),
                    New PointF(sx + 0.45F * _segno, yBasso),
                    New PointF(sx + _segno, yAlto),
                    New PointF(sx + Larghezza - _scarto, yAlto)
                }
                g.DrawLines(penna, punti)
            End Using
            _radicando.Disegna(g, sx + _segno + 0.04F * _dimensione, yBase)
            If _indice IsNot Nothing Then _indice.Disegna(g, x, yAlto + 0.5F * h - _indice.Basso)
        End Sub
    End Class

    Private NotInheritable Class SParentesi
        Inherits Scatola
        Private ReadOnly _apre As String
        Private ReadOnly _chiude As String
        Private ReadOnly _contenuto As Scatola
        Private ReadOnly _dimensione As Single
        Private ReadOnly _larghezzaSegno As Single
        Private ReadOnly _altezzaSegno As Single
        Private ReadOnly _larghezzaChiusura As Single

        Public Sub New(apre As String, chiude As String, contenuto As Scatola, dimensione As Single)
            _apre = apre
            _chiude = chiude
            _contenuto = contenuto
            _dimensione = dimensione
            _larghezzaSegno = 0.38F * dimensione
            _larghezzaChiusura = If(chiude = "", 0.0F, _larghezzaSegno)
            Dim h As Single = Math.Max(contenuto.Alto + contenuto.Basso + 0.2F * dimensione, 1.05F * dimensione)
            _altezzaSegno = h
            Larghezza = contenuto.Larghezza + _larghezzaSegno + _larghezzaChiusura
            Dim sopra As Single = Math.Max(contenuto.Alto + 0.1F * dimensione, h - (contenuto.Basso + 0.1F * dimensione))
            Alto = Math.Max(sopra, contenuto.Alto + 0.1F * dimensione)
            Basso = Math.Max(h - Alto, contenuto.Basso + 0.1F * dimensione)
        End Sub

        Public Overrides Sub Disegna(g As Graphics, x As Single, yBase As Single)
            Dim yAlto As Single = yBase - Alto
            Dim yBasso As Single = yBase + Basso
            Segno(g, _apre, x, yAlto, yBasso, True)
            _contenuto.Disegna(g, x + _larghezzaSegno, yBase)
            If _chiude <> "" Then Segno(g, _chiude, x + _larghezzaSegno + _contenuto.Larghezza, yAlto, yBasso, False)
        End Sub

        Private Sub Segno(g As Graphics, segno As String, x As Single, yAlto As Single, yBasso As Single, sinistra As Boolean)
            Dim w As Single = _larghezzaSegno
            Dim h As Single = yBasso - yAlto
            Using penna As New Pen(Color.Black, Math.Max(1.0F, _dimensione / 14.0F))
                Select Case segno
                    Case "("
                        g.DrawBezier(penna, x + 0.8F * w, yAlto, x + 0.05F * w, yAlto + 0.25F * h, x + 0.05F * w, yBasso - 0.25F * h, x + 0.8F * w, yBasso)
                    Case ")"
                        g.DrawBezier(penna, x + 0.2F * w, yAlto, x + 0.95F * w, yAlto + 0.25F * h, x + 0.95F * w, yBasso - 0.25F * h, x + 0.2F * w, yBasso)
                    Case "["
                        g.DrawLines(penna, New PointF() {New PointF(x + 0.75F * w, yAlto), New PointF(x + 0.3F * w, yAlto), New PointF(x + 0.3F * w, yBasso), New PointF(x + 0.75F * w, yBasso)})
                    Case "]"
                        g.DrawLines(penna, New PointF() {New PointF(x + 0.25F * w, yAlto), New PointF(x + 0.7F * w, yAlto), New PointF(x + 0.7F * w, yBasso), New PointF(x + 0.25F * w, yBasso)})
                    Case "|"
                        g.DrawLine(penna, x + 0.5F * w, yAlto, x + 0.5F * w, yBasso)
                    Case "{"
                        Dim m As Single = (yAlto + yBasso) / 2.0F
                        Dim p As New GraphicsPath()
                        p.AddBezier(x + 0.8F * w, yAlto, x + 0.5F * w, yAlto, x + 0.5F * w, m - 0.1F * h, x + 0.5F * w, m - 0.02F * h)
                        p.AddBezier(x + 0.5F * w, m - 0.02F * h, x + 0.3F * w, m, x + 0.3F * w, m, x + 0.15F * w, m)
                        p.StartFigure()
                        p.AddBezier(x + 0.15F * w, m, x + 0.3F * w, m, x + 0.3F * w, m, x + 0.5F * w, m + 0.02F * h)
                        p.AddBezier(x + 0.5F * w, m + 0.02F * h, x + 0.5F * w, m + 0.1F * h, x + 0.5F * w, yBasso, x + 0.8F * w, yBasso)
                        g.DrawPath(penna, p)
                        p.Dispose()
                    Case "}"
                        Dim m As Single = (yAlto + yBasso) / 2.0F
                        Dim p As New GraphicsPath()
                        p.AddBezier(x + 0.2F * w, yAlto, x + 0.5F * w, yAlto, x + 0.5F * w, m - 0.1F * h, x + 0.5F * w, m - 0.02F * h)
                        p.AddBezier(x + 0.5F * w, m - 0.02F * h, x + 0.7F * w, m, x + 0.7F * w, m, x + 0.85F * w, m)
                        p.StartFigure()
                        p.AddBezier(x + 0.85F * w, m, x + 0.7F * w, m, x + 0.7F * w, m, x + 0.5F * w, m + 0.02F * h)
                        p.AddBezier(x + 0.5F * w, m + 0.02F * h, x + 0.5F * w, m + 0.1F * h, x + 0.5F * w, yBasso, x + 0.2F * w, yBasso)
                        g.DrawPath(penna, p)
                        p.Dispose()
                    Case Else
                        ' Nessun segno (per esempio dopo "cases"): niente da disegnare.
                End Select
            End Using
        End Sub
    End Class

    Private NotInheritable Class STabella
        Inherits Scatola
        Private ReadOnly _righe As List(Of List(Of Scatola))
        Private ReadOnly _larghezzeColonna As New List(Of Single)()
        Private ReadOnly _altoRiga As New List(Of Single)()
        Private ReadOnly _bassoRiga As New List(Of Single)()
        Private ReadOnly _spazioX As Single
        Private ReadOnly _spazioY As Single
        Private ReadOnly _totale As Single
        Private ReadOnly _asse As Single

        Private ReadOnly _allineaEquazioni As Boolean

        Public Sub New(righe As List(Of List(Of Scatola)), dimensione As Single, Optional allineaEquazioni As Boolean = False)
            _righe = righe
            _allineaEquazioni = allineaEquazioni
            _spazioX = 0.9F * dimensione
            _spazioY = 0.35F * dimensione
            _asse = 0.27F * dimensione
            Dim colonne As Integer = 0
            For Each r As List(Of Scatola) In righe
                colonne = Math.Max(colonne, r.Count)
            Next
            For c As Integer = 0 To colonne - 1
                Dim w As Single = 0
                For Each r As List(Of Scatola) In righe
                    If c < r.Count Then w = Math.Max(w, r(c).Larghezza)
                Next
                _larghezzeColonna.Add(w)
            Next
            Dim altezzaTotale As Single = 0
            For Each r As List(Of Scatola) In righe
                Dim a As Single = 0.6F * dimensione
                Dim b As Single = 0.2F * dimensione
                For Each cella As Scatola In r
                    a = Math.Max(a, cella.Alto)
                    b = Math.Max(b, cella.Basso)
                Next
                _altoRiga.Add(a)
                _bassoRiga.Add(b)
                altezzaTotale += a + b
            Next
            altezzaTotale += _spazioY * Math.Max(0, righe.Count - 1)
            _totale = altezzaTotale
            Dim larghezzaTotale As Single = _spazioX * Math.Max(0, colonne - 1)
            For Each w As Single In _larghezzeColonna
                larghezzaTotale += w
            Next
            Larghezza = larghezzaTotale
            Alto = altezzaTotale / 2.0F + _asse
            Basso = altezzaTotale / 2.0F - _asse
        End Sub

        Public Overrides Sub Disegna(g As Graphics, x As Single, yBase As Single)
            Dim y As Single = yBase - Alto
            For i As Integer = 0 To _righe.Count - 1
                Dim yRiga As Single = y + _altoRiga(i)
                Dim cx As Single = x
                For c As Integer = 0 To _righe(i).Count - 1
                    Dim cella As Scatola = _righe(i)(c)
                    Dim scarto As Single = (_larghezzeColonna(c) - cella.Larghezza) / 2.0F
                    ' Equazioni allineate: la prima colonna a destra, le altre a sinistra, così i segni uguali stanno uno sotto l'altro.
                    If _allineaEquazioni Then scarto = If(c = 0, _larghezzeColonna(c) - cella.Larghezza, 0.0F)
                    cella.Disegna(g, cx + scarto, yRiga)
                    cx += _larghezzeColonna(c) + _spazioX
                Next
                y += _altoRiga(i) + _bassoRiga(i) + _spazioY
            Next
        End Sub
    End Class

#End Region

#Region "Caratteri e misure"

    Private Shared Function MisuraGrafica() As Graphics
        If _graficaMisura Is Nothing Then
            _graficaMisura = Graphics.FromImage(_bitmapMisura)
            _graficaMisura.TextRenderingHint = TextRenderingHint.AntiAlias
            _graficaMisura.PageUnit = GraphicsUnit.Pixel
        End If
        Return _graficaMisura
    End Function

    Private Shared Function Famiglia(preferite As String()) As String
        Try
            For Each nome As String In preferite
                For Each f As FontFamily In FontFamily.Families
                    If String.Equals(f.Name, nome, StringComparison.OrdinalIgnoreCase) Then Return f.Name
                Next
            Next
        Catch ex As Exception
            log.ScriviLog("WGMatematicaDisegno.Famiglia: " & ex.Message)
        End Try
        Return "Times New Roman"
    End Function

    Private Shared Function Carattere(dimensione As Single, corsivo As Boolean, simboli As Boolean) As Font
        SyncLock _blocco
            If _famigliaTesto Is Nothing Then
                _famigliaTesto = Famiglia(New String() {"Cambria", "Times New Roman"})
                _famigliaSimboli = Famiglia(New String() {"Cambria Math", "Segoe UI Symbol", "Times New Roman"})
            End If
            Dim d As Single = Math.Max(5.0F, dimensione)
            Dim chiave As String = If(simboli, "s", "t") & If(corsivo, "i", "n") & Math.Round(d, 1).ToString(System.Globalization.CultureInfo.InvariantCulture)
            Dim f As Font = Nothing
            If _caratteri.TryGetValue(chiave, f) Then Return f
            f = New Font(If(simboli, _famigliaSimboli, _famigliaTesto), d, If(corsivo, FontStyle.Italic, FontStyle.Regular), GraphicsUnit.Pixel)
            _caratteri(chiave) = f
            Return f
        End SyncLock
    End Function

#End Region

#Region "Dal MathML alle scatole"

    Private Shared ReadOnly Relazioni As New HashSet(Of String)() From {"=", "<", ">", ChrW(&H2264), ChrW(&H2265), ChrW(&H2260), ChrW(&H2248), ChrW(&H2192), ChrW(&H21D2), ChrW(&H2208), ChrW(&H2282), ChrW(&H2286)}
    Private Shared ReadOnly Binari As New HashSet(Of String)() From {"+", ChrW(&H2212), "-", ChrW(&HB1), ChrW(&H2213), ChrW(&HD7), ChrW(&H22C5), ChrW(&HF7), ChrW(&H222A), ChrW(&H2229)}

    Private Shared Function Costruisci(el As XElement, dimensione As Single) As Scatola
        Try
            Dim figli As List(Of XElement) = el.Elements().ToList()
            Select Case el.Name.LocalName
                Case "math", "mrow", "mstyle", "mpadded", "semantics"
                    Return Riga(figli, dimensione)
                Case "mn"
                    Return New STesto(el.Value, Carattere(dimensione, False, False))
                Case "mi"
                    Dim t As String = el.Value
                    Dim normale As Boolean = el.Attribute("mathvariant") IsNot Nothing AndAlso el.Attribute("mathvariant").Value = "normal"
                    Dim corsivo As Boolean = t.Length = 1 AndAlso Char.IsLetter(t(0)) AndAlso Not normale
                    Return New STesto(t, Carattere(dimensione, corsivo, Not Char.IsLetter(If(t.Length > 0, t(0), "a"c))))
                Case "mo"
                    Return Operatore(el.Value, dimensione)
                Case "mtext", "ms"
                    Return New STesto(el.Value, Carattere(dimensione, False, False))
                Case "mfrac"
                    If figli.Count < 2 Then Return Riga(figli, dimensione)
                    Dim ridotta As Single = dimensione * 0.92F
                    Dim conLinea As Boolean = el.Attribute("linethickness") Is Nothing OrElse el.Attribute("linethickness").Value <> "0"
                    Dim frazione As New SFrazione(Costruisci(figli(0), ridotta), Costruisci(figli(1), ridotta), dimensione, conLinea)
                    If Not conLinea Then Return New SParentesi("(", ")", frazione, dimensione)
                    Return frazione
                Case "msup"
                    If figli.Count < 2 Then Return Riga(figli, dimensione)
                    ' Gli apici della derivata (f') si disegnano più grandi degli esponenti.
                    Dim apiceDerivata As Boolean = figli(1).Name.LocalName = "mo" AndAlso figli(1).Value.Length > 0 AndAlso figli(1).Value(0) = ChrW(&H2032)
                    Return New SScript(Costruisci(figli(0), dimensione), Nothing, Costruisci(figli(1), dimensione * If(apiceDerivata, 1.1F, 0.7F)), dimensione, apiceDerivata)
                Case "msub"
                    If figli.Count < 2 Then Return Riga(figli, dimensione)
                    Return New SScript(Costruisci(figli(0), dimensione), Costruisci(figli(1), dimensione * 0.7F), Nothing, dimensione)
                Case "msubsup"
                    If figli.Count < 3 Then Return Riga(figli, dimensione)
                    Return New SScript(Costruisci(figli(0), dimensione), Costruisci(figli(1), dimensione * 0.7F), Costruisci(figli(2), dimensione * 0.7F), dimensione)
                Case "munder"
                    If figli.Count < 2 Then Return Riga(figli, dimensione)
                    Return New SImpilata(BaseGrande(figli(0), dimensione), Costruisci(figli(1), dimensione * 0.7F), Nothing, dimensione)
                Case "mover"
                    If figli.Count < 2 Then Return Riga(figli, dimensione)
                    If figli(1).Name.LocalName = "mo" Then
                        Dim segno As String = figli(1).Value
                        Dim tipo As String = Nothing
                        Select Case segno
                            Case ChrW(&H2192) : tipo = "vec"
                            Case ChrW(&HAF), ChrW(&H203E), "_" : tipo = "bar"
                            Case "^", ChrW(&H2C6) : tipo = "hat"
                            Case "~", ChrW(&H2DC) : tipo = "tilde"
                            Case ChrW(&H2D9) : tipo = "dot"
                        End Select
                        If tipo IsNot Nothing Then Return New SAccento(Costruisci(figli(0), dimensione), tipo, dimensione)
                    End If
                    Return New SImpilata(BaseGrande(figli(0), dimensione), Nothing, Costruisci(figli(1), dimensione * 0.7F), dimensione)
                Case "munderover"
                    If figli.Count < 3 Then Return Riga(figli, dimensione)
                    Return New SImpilata(BaseGrande(figli(0), dimensione), Costruisci(figli(1), dimensione * 0.7F), Costruisci(figli(2), dimensione * 0.7F), dimensione)
                Case "msqrt"
                    Return New SRadice(Riga(figli, dimensione), Nothing, dimensione)
                Case "mroot"
                    If figli.Count < 2 Then Return Riga(figli, dimensione)
                    Return New SRadice(Costruisci(figli(0), dimensione), Costruisci(figli(1), dimensione * 0.55F), dimensione)
                Case "mtable"
                    Dim righe As New List(Of List(Of Scatola))()
                    For Each mtr As XElement In figli
                        Dim celle As New List(Of Scatola)()
                        For Each mtd As XElement In mtr.Elements()
                            celle.Add(Riga(mtd.Elements().ToList(), dimensione))
                        Next
                        righe.Add(celle)
                    Next
                    Return New STabella(righe, dimensione, el.Attribute("data-env") IsNot Nothing)
                Case Else
                    Return Riga(figli, dimensione)
            End Select
        Catch ex As Exception
            log.ScriviLog("WGMatematicaDisegno.Costruisci: " & ex.Message)
            Return New SVuota(0)
        End Try
    End Function

    ' La base di un operatore con limiti: somma e produttoria più grandi.
    Private Shared Function BaseGrande(el As XElement, dimensione As Single) As Scatola
        If el.Name.LocalName = "mo" Then
            Dim t As String = el.Value
            If t = ChrW(&H2211) OrElse t = ChrW(&H220F) Then
                Dim grande As New STesto(t, Carattere(dimensione * 1.5F, False, True))
                grande.Alto = grande.Alto * 1.2F
                Return grande
            End If
        End If
        Return Costruisci(el, dimensione)
    End Function

    Private Shared Function Operatore(t As String, dimensione As Single) As Scatola
        If t = ChrW(&H222B) OrElse t = ChrW(&H222E) Then
            Dim integrale As New STesto(t, Carattere(dimensione * 1.5F, False, True))
            integrale.Grande = True
            Return integrale
        End If
        If t = ChrW(&H2211) OrElse t = ChrW(&H220F) Then Return New STesto(t, Carattere(dimensione * 1.5F, False, True))
        Dim simboli As Boolean = t.Length = 1 AndAlso Not Char.IsLetterOrDigit(t(0))
        Return New STesto(t, Carattere(dimensione, False, simboli))
    End Function

    ' Una sequenza di elementi: i segni di operazione e di relazione prendono un po' di spazio, un gruppo fra parentesi ha parentesi alte quanto il contenuto.
    Private Shared Function Riga(figli As List(Of XElement), dimensione As Single) As Scatola
        Dim n As Integer = figli.Count
        If n = 0 Then Return New SVuota(0)
        If n = 1 Then Return Costruisci(figli(0), dimensione)
        If n >= 2 AndAlso figli(0).Name.LocalName = "mo" AndAlso figli(n - 1).Name.LocalName = "mo" Then
            Dim apre As String = figli(0).Value
            Dim chiude As String = figli(n - 1).Value
            If (apre = "(" AndAlso chiude = ")") OrElse (apre = "[" AndAlso chiude = "]") OrElse (apre = "|" AndAlso chiude = "|") Then
                Return New SParentesi(apre, chiude, Riga(figli.GetRange(1, n - 2), dimensione), dimensione)
            End If
        End If
        If n = 2 AndAlso figli(0).Name.LocalName = "mo" AndAlso figli(0).Value = "{" AndAlso figli(1).Name.LocalName = "mtable" Then
            Return New SParentesi("{", "", Costruisci(figli(1), dimensione), dimensione)
        End If
        If n >= 3 AndAlso figli(0).Name.LocalName = "mo" AndAlso figli(n - 1).Name.LocalName = "mo" AndAlso figli(0).Value = "{" AndAlso figli(n - 1).Value = "}" Then
            Return New SParentesi("{", "}", Riga(figli.GetRange(1, n - 2), dimensione), dimensione)
        End If
        Dim scatole As New List(Of Scatola)()
        For i As Integer = 0 To n - 1
            Dim f As XElement = figli(i)
            If f.Name.LocalName = "mo" AndAlso i > 0 AndAlso i < n - 1 Then
                Dim t As String = f.Value
                If Relazioni.Contains(t) Then
                    scatole.Add(New SVuota(0.28F * dimensione))
                    scatole.Add(Costruisci(f, dimensione))
                    scatole.Add(New SVuota(0.28F * dimensione))
                    Continue For
                ElseIf Binari.Contains(t) Then
                    scatole.Add(New SVuota(0.2F * dimensione))
                    scatole.Add(Costruisci(f, dimensione))
                    scatole.Add(New SVuota(0.2F * dimensione))
                    Continue For
                End If
            End If
            scatole.Add(Costruisci(f, dimensione))
        Next
        Return New SRiga(scatole)
    End Function

    Private Shared Function ScatolaDi(notazione As String, dimensionePx As Single) As Scatola
        Dim chiave As String = Math.Round(dimensionePx, 1).ToString(System.Globalization.CultureInfo.InvariantCulture) & "|" & notazione
        SyncLock _blocco
            Dim s As Scatola = Nothing
            If _cacheScatole.TryGetValue(chiave, s) Then Return s
        End SyncLock
        Dim errore As String = ""
        Dim mathml As String = NotazioneMatematica.AMathML(notazione, errore)
        Dim risultato As Scatola = Nothing
        If mathml <> "" Then
            SyncLock _blocco
                risultato = Costruisci(XElement.Parse(mathml), dimensionePx)
            End SyncLock
        End If
        SyncLock _blocco
            If _cacheScatole.Count > 400 Then _cacheScatole.Clear()
            _cacheScatole(chiave) = risultato
        End SyncLock
        Return risultato
    End Function

#End Region

#Region "Anteprima nell'editor"

    Private Shared Function DimensionePixel(run As DocRun, zoom As Single, fattoreFont As Single) As Single
        Dim punti As Single = Math.Max(8.0F, If(run IsNot Nothing, run.FontSize, 11.0F)) * 1.2F * fattoreFont * zoom
        Dim dpi As Single = 96.0F
        SyncLock _blocco
            dpi = MisuraGrafica().DpiY
        End SyncLock
        Return Math.Max(8.0F, punti * dpi / 72.0F)
    End Function

    ''' <summary>L'altezza che servono le formule del paragrafo disegnate sotto le sue righe (0 se non ce ne sono).</summary>
    Public Shared Function AltezzaAnteprima(para As DocParagraph, zoom As Single, fattoreFont As Single) As Integer
        Try
            If para Is Nothing OrElse Not para.HaMatematica Then Return 0
            Dim totale As Single = 0
            For Each r As DocRun In para.Runs
                If r Is Nothing OrElse Not r.IsMath OrElse String.IsNullOrWhiteSpace(r.Text) Then Continue For
                Dim s As Scatola = ScatolaDi(r.Text, DimensionePixel(r, zoom, fattoreFont))
                If s Is Nothing Then Continue For
                totale += s.Alto + s.Basso + 2 * MargineVerticale
            Next
            Return CInt(Math.Ceiling(totale))
        Catch ex As Exception
            log.ScriviLog("WGMatematicaDisegno.AltezzaAnteprima: " & ex.Message)
            Return 0
        End Try
    End Function

    ''' <summary>Disegna le formule del paragrafo una sotto l'altra a partire da y; restituisce l'altezza usata.</summary>
    Public Shared Function DisegnaAnteprima(hdc As IntPtr, para As DocParagraph, x As Integer, y As Integer, larghezza As Integer, zoom As Single, fattoreFont As Single) As Integer
        Try
            If hdc = IntPtr.Zero OrElse para Is Nothing OrElse Not para.HaMatematica Then Return 0
            Dim usata As Single = 0
            Using g As Graphics = Graphics.FromHdc(hdc)
                g.SmoothingMode = SmoothingMode.AntiAlias
                g.TextRenderingHint = TextRenderingHint.AntiAlias
                g.PageUnit = GraphicsUnit.Pixel
                For Each r As DocRun In para.Runs
                    If r Is Nothing OrElse Not r.IsMath OrElse String.IsNullOrWhiteSpace(r.Text) Then Continue For
                    Dim s As Scatola = ScatolaDi(r.Text, DimensionePixel(r, zoom, fattoreFont))
                    If s Is Nothing Then Continue For
                    Dim altezza As Single = s.Alto + s.Basso + 2 * MargineVerticale
                    Dim larghezzaRiquadro As Single = Math.Min(larghezza - 4, s.Larghezza + 2 * MargineOrizzontale)
                    Using sfondo As New SolidBrush(Color.FromArgb(244, 247, 252))
                        g.FillRectangle(sfondo, x + 2, y + usata, larghezzaRiquadro, altezza)
                    End Using
                    Using bordo As New Pen(Color.FromArgb(205, 215, 232), 1.0F)
                        g.DrawRectangle(bordo, x + 2, y + usata, larghezzaRiquadro, altezza)
                    End Using
                    Dim stato As GraphicsState = g.Save()
                    Dim disponibile As Single = larghezzaRiquadro - 2 * MargineOrizzontale
                    If s.Larghezza > disponibile AndAlso disponibile > 20 Then
                        ' Una formula più larga della pagina si rimpicciolisce per starci.
                        Dim scala As Single = disponibile / s.Larghezza
                        g.TranslateTransform(x + 2 + MargineOrizzontale, y + usata + MargineVerticale + s.Alto * scala)
                        g.ScaleTransform(scala, scala)
                        s.Disegna(g, 0, 0)
                    Else
                        s.Disegna(g, x + 2 + MargineOrizzontale, y + usata + MargineVerticale + s.Alto)
                    End If
                    g.Restore(stato)
                    usata += altezza
                Next
            End Using
            Return CInt(Math.Ceiling(usata))
        Catch ex As Exception
            log.ScriviLog("WGMatematicaDisegno.DisegnaAnteprima: " & ex.Message)
            Return 0
        End Try
    End Function

#End Region

End Class
