Imports System.Drawing

''' <summary>
''' La geometria che serve a trasformare la mappa delle probabilità del rilevamento in rettangoli di testo: inviluppo convesso, rettangolo
''' ruotato di area minima (come cv2.minAreaRect), allargamento del rettangolo e ordine dei vertici come in PaddleOCR.
''' </summary>
Friend NotInheritable Class GeometriaOcr

    Private Shared ReadOnly log As New wgcontrols.Logger()

    Private Sub New()
    End Sub

    ''' <summary>Un rettangolo ruotato: centro, lati e angolo (in radianti) del lato della larghezza.</summary>
    Public Structure RettangoloRuotato
        Public CentroX As Double
        Public CentroY As Double
        Public Larghezza As Double
        Public Altezza As Double
        Public Angolo As Double

        Public ReadOnly Property LatoCorto As Double
            Get
                Return Math.Min(Larghezza, Altezza)
            End Get
        End Property

        Public Function Vertici() As PointF()
            Dim c As Double = Math.Cos(Angolo)
            Dim s As Double = Math.Sin(Angolo)
            Dim mw As Double = Larghezza / 2
            Dim mh As Double = Altezza / 2
            Dim risultato(3) As PointF
            Dim segni As Integer(,) = {{-1, -1}, {1, -1}, {1, 1}, {-1, 1}}
            For i As Integer = 0 To 3
                Dim dx As Double = segni(i, 0) * mw
                Dim dy As Double = segni(i, 1) * mh
                risultato(i) = New PointF(CSng(CentroX + dx * c - dy * s), CSng(CentroY + dx * s + dy * c))
            Next
            Return risultato
        End Function
    End Structure

    ''' <summary>Inviluppo convesso (catena monotona di Andrew) di punti a coordinate intere.</summary>
    Public Shared Function Inviluppo(punti As List(Of Point)) As List(Of Point)
        Try
            Dim ordinati As List(Of Point) = punti.Distinct().OrderBy(Function(p) p.X).ThenBy(Function(p) p.Y).ToList()
            If ordinati.Count < 3 Then Return ordinati
            Dim sotto As New List(Of Point)()
            For Each p As Point In ordinati
                While sotto.Count >= 2 AndAlso Prodotto(sotto(sotto.Count - 2), sotto(sotto.Count - 1), p) <= 0
                    sotto.RemoveAt(sotto.Count - 1)
                End While
                sotto.Add(p)
            Next
            Dim sopra As New List(Of Point)()
            For i As Integer = ordinati.Count - 1 To 0 Step -1
                Dim p As Point = ordinati(i)
                While sopra.Count >= 2 AndAlso Prodotto(sopra(sopra.Count - 2), sopra(sopra.Count - 1), p) <= 0
                    sopra.RemoveAt(sopra.Count - 1)
                End While
                sopra.Add(p)
            Next
            sotto.RemoveAt(sotto.Count - 1)
            sopra.RemoveAt(sopra.Count - 1)
            sotto.AddRange(sopra)
            Return sotto
        Catch ex As Exception
            log.ScriviLog("GeometriaOcr.Inviluppo: " & ex.ToString())
            Throw
        End Try
    End Function

    Private Shared Function Prodotto(o As Point, a As Point, b As Point) As Long
        Return CLng(a.X - o.X) * (b.Y - o.Y) - CLng(a.Y - o.Y) * (b.X - o.X)
    End Function

    ''' <summary>Il rettangolo di area minima che contiene l'inviluppo (calibri rotanti sui lati dell'inviluppo).</summary>
    Public Shared Function RettangoloMinimo(inviluppo As List(Of Point)) As RettangoloRuotato
        Try
            Dim migliore As New RettangoloRuotato()
            If inviluppo Is Nothing OrElse inviluppo.Count = 0 Then Return migliore
            If inviluppo.Count = 1 Then
                migliore.CentroX = inviluppo(0).X
                migliore.CentroY = inviluppo(0).Y
                Return migliore
            End If
            Dim areaMinima As Double = Double.MaxValue
            For i As Integer = 0 To inviluppo.Count - 1
                Dim a As Point = inviluppo(i)
                Dim b As Point = inviluppo((i + 1) Mod inviluppo.Count)
                Dim lunghezza As Double = Math.Sqrt(CDbl(b.X - a.X) ^ 2 + CDbl(b.Y - a.Y) ^ 2)
                If lunghezza < 0.000001 Then Continue For
                Dim ux As Double = (b.X - a.X) / lunghezza
                Dim uy As Double = (b.Y - a.Y) / lunghezza
                Dim minU As Double = Double.MaxValue, maxU As Double = Double.MinValue
                Dim minV As Double = Double.MaxValue, maxV As Double = Double.MinValue
                For Each p As Point In inviluppo
                    Dim pu As Double = p.X * ux + p.Y * uy
                    Dim pv As Double = -p.X * uy + p.Y * ux
                    If pu < minU Then minU = pu
                    If pu > maxU Then maxU = pu
                    If pv < minV Then minV = pv
                    If pv > maxV Then maxV = pv
                Next
                Dim area As Double = (maxU - minU) * (maxV - minV)
                If area < areaMinima Then
                    areaMinima = area
                    Dim cu As Double = (minU + maxU) / 2
                    Dim cv As Double = (minV + maxV) / 2
                    migliore.CentroX = cu * ux - cv * uy
                    migliore.CentroY = cu * uy + cv * ux
                    migliore.Larghezza = maxU - minU
                    migliore.Altezza = maxV - minV
                    migliore.Angolo = Math.Atan2(uy, ux)
                End If
            Next
            ' Il lato della larghezza è quello più vicino all'orizzontale: così una riga di testo resta larga e bassa.
            If Math.Abs(Math.Cos(migliore.Angolo)) < Math.Abs(Math.Sin(migliore.Angolo)) Then
                Dim scambio As Double = migliore.Larghezza
                migliore.Larghezza = migliore.Altezza
                migliore.Altezza = scambio
                migliore.Angolo += Math.PI / 2
            End If
            If Math.Cos(migliore.Angolo) < 0 Then migliore.Angolo += Math.PI
            Return migliore
        Catch ex As Exception
            log.ScriviLog("GeometriaOcr.RettangoloMinimo: " & ex.ToString())
            Throw
        End Try
    End Function

    ''' <summary>
    ''' Allarga il rettangolo come l'"unclip" di PaddleOCR: ogni lato si sposta in fuori della distanza area * rapporto / perimetro.
    ''' </summary>
    Public Shared Function Allarga(r As RettangoloRuotato, rapporto As Double) As RettangoloRuotato
        Dim perimetro As Double = 2 * (r.Larghezza + r.Altezza)
        If perimetro <= 0 Then Return r
        Dim distanzaAllargamento As Double = r.Larghezza * r.Altezza * rapporto / perimetro
        r.Larghezza += 2 * distanzaAllargamento
        r.Altezza += 2 * distanzaAllargamento
        Return r
    End Function

    ''' <summary>I quattro vertici nell'ordine alto a sinistra, alto a destra, basso a destra, basso a sinistra (get_mini_boxes di PaddleOCR).</summary>
    Public Shared Function OrdinaVertici(vertici As PointF()) As PointF()
        Dim p As List(Of PointF) = vertici.OrderBy(Function(v) v.X).ToList()
        Dim i1, i2, i3, i4 As Integer
        If p(1).Y > p(0).Y Then
            i1 = 0 : i4 = 1
        Else
            i1 = 1 : i4 = 0
        End If
        If p(3).Y > p(2).Y Then
            i2 = 2 : i3 = 3
        Else
            i2 = 3 : i3 = 2
        End If
        Return New PointF() {p(i1), p(i2), p(i3), p(i4)}
    End Function

    Public Shared Function Contenitore(vertici As PointF()) As RectangleF
        Dim x0 As Single = vertici.Min(Function(v) v.X)
        Dim y0 As Single = vertici.Min(Function(v) v.Y)
        Dim x1 As Single = vertici.Max(Function(v) v.X)
        Dim y1 As Single = vertici.Max(Function(v) v.Y)
        Return RectangleF.FromLTRB(x0, y0, x1, y1)
    End Function

    Public Shared Function Intersezione(a As RectangleF, b As RectangleF) As Double
        Dim x0 As Double = Math.Max(a.Left, b.Left)
        Dim y0 As Double = Math.Max(a.Top, b.Top)
        Dim x1 As Double = Math.Min(a.Right, b.Right)
        Dim y1 As Double = Math.Min(a.Bottom, b.Bottom)
        If x1 <= x0 OrElse y1 <= y0 Then Return 0
        Return (x1 - x0) * (y1 - y0)
    End Function

    Public Shared Function SovrapposizioneSuUnione(a As RectangleF, b As RectangleF) As Double
        Dim inter As Double = Intersezione(a, b)
        If inter <= 0 Then Return 0
        Dim unione As Double = a.Width * a.Height + b.Width * b.Height - inter
        If unione <= 0 Then Return 0
        Return inter / unione
    End Function

End Class
