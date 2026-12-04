Imports System.Drawing
Imports System.Drawing.Drawing2D
Imports System.Drawing.Imaging
Imports System.IO
Imports System.Runtime.InteropServices

''' <summary>
''' Un'immagine in memoria come serie di byte BGR (tre per punto, riga dopo riga, senza riempimento), il formato che vogliono i modelli di
''' PaddleOCR. Contiene le operazioni che servono al riconoscimento: caricamento, ridimensionamento, rotazione e ritaglio delle righe.
''' </summary>
Friend NotInheritable Class ImmagineOcr

    Private Shared ReadOnly log As New wgcontrols.Logger()

    ' Oltre questa misura il lato più lungo si riduce: le scansioni a 600 punti per pollice non aggiungono niente al riconoscimento
    ' e occuperebbero troppa memoria.
    Private Const LatoMassimoCaricamento As Integer = 5000

    Public ReadOnly Larghezza As Integer
    Public ReadOnly Altezza As Integer
    Public ReadOnly Dati As Byte()

    Public Sub New(larghezza As Integer, altezza As Integer)
        Me.Larghezza = Math.Max(1, larghezza)
        Me.Altezza = Math.Max(1, altezza)
        Dati = New Byte(Me.Larghezza * Me.Altezza * 3 - 1) {}
    End Sub

    Private Sub New(larghezza As Integer, altezza As Integer, dati As Byte())
        Me.Larghezza = larghezza
        Me.Altezza = altezza
        Me.Dati = dati
    End Sub

    ''' <summary>Carica un file immagine, raddrizzato secondo l'orientamento scritto dalla fotocamera e con lo sfondo bianco al posto della trasparenza.</summary>
    Public Shared Function DaFile(percorso As String) As ImmagineOcr
        Try
            Dim byteFile As Byte() = File.ReadAllBytes(percorso)
            Using flusso As New MemoryStream(byteFile)
                Using originale As Image = Image.FromStream(flusso, True, True)
                    Using raddrizzata As New Bitmap(originale)
                        ApplicaOrientamentoExif(originale, raddrizzata)
                        Return DaBitmap(raddrizzata, LatoMassimoCaricamento)
                    End Using
                End Using
            End Using
        Catch ex As Exception
            log.ScriviLog("ImmagineOcr.DaFile: " & ex.ToString())
            Return Nothing
        End Try
    End Function

    Private Shared Sub ApplicaOrientamentoExif(originale As Image, immagine As Bitmap)
        Try
            If Not originale.PropertyIdList.Contains(&H112) Then Return
            Dim valore As Integer = BitConverter.ToUInt16(originale.GetPropertyItem(&H112).Value, 0)
            Select Case valore
                Case 2 : immagine.RotateFlip(RotateFlipType.RotateNoneFlipX)
                Case 3 : immagine.RotateFlip(RotateFlipType.Rotate180FlipNone)
                Case 4 : immagine.RotateFlip(RotateFlipType.Rotate180FlipX)
                Case 5 : immagine.RotateFlip(RotateFlipType.Rotate90FlipX)
                Case 6 : immagine.RotateFlip(RotateFlipType.Rotate90FlipNone)
                Case 7 : immagine.RotateFlip(RotateFlipType.Rotate270FlipX)
                Case 8 : immagine.RotateFlip(RotateFlipType.Rotate270FlipNone)
            End Select
        Catch ex As Exception
            log.ScriviLog("ImmagineOcr.ApplicaOrientamentoExif: " & ex.Message)
        End Try
    End Sub

    ''' <summary>Copia una bitmap qualsiasi in un'immagine BGR, riducendola se il lato più lungo supera il massimo indicato (0 = nessun limite).</summary>
    Public Shared Function DaBitmap(sorgente As Bitmap, Optional latoMassimo As Integer = 0) As ImmagineOcr
        Try
            Dim w As Integer = sorgente.Width
            Dim h As Integer = sorgente.Height
            If latoMassimo > 0 AndAlso Math.Max(w, h) > latoMassimo Then
                Dim scala As Double = latoMassimo / Math.Max(w, h)
                w = Math.Max(1, CInt(Math.Round(w * scala)))
                h = Math.Max(1, CInt(Math.Round(h * scala)))
            End If
            Using copia As New Bitmap(w, h, PixelFormat.Format24bppRgb)
                Using g As Graphics = Graphics.FromImage(copia)
                    g.Clear(Color.White)
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality
                    g.SmoothingMode = SmoothingMode.HighQuality
                    g.DrawImage(sorgente, New Rectangle(0, 0, w, h))
                End Using
                Return LeggiBitmap24(copia)
            End Using
        Catch ex As Exception
            log.ScriviLog("ImmagineOcr.DaBitmap: " & ex.ToString())
            Return Nothing
        End Try
    End Function

    Private Shared Function LeggiBitmap24(bmp As Bitmap) As ImmagineOcr
        Dim w As Integer = bmp.Width
        Dim h As Integer = bmp.Height
        Dim risultato As New ImmagineOcr(w, h)
        Dim dati As BitmapData = bmp.LockBits(New Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb)
        Try
            Dim riga As Integer = w * 3
            For y As Integer = 0 To h - 1
                Marshal.Copy(IntPtr.Add(dati.Scan0, y * dati.Stride), risultato.Dati, y * riga, riga)
            Next
        Finally
            bmp.UnlockBits(dati)
        End Try
        Return risultato
    End Function

    ''' <summary>Una bitmap a 24 bit con lo stesso contenuto; chi la riceve la deve chiudere.</summary>
    Public Function ComeBitmap() As Bitmap
        Dim bmp As New Bitmap(Larghezza, Altezza, PixelFormat.Format24bppRgb)
        Dim bloccoBitmap As BitmapData = bmp.LockBits(New Rectangle(0, 0, Larghezza, Altezza), ImageLockMode.WriteOnly, PixelFormat.Format24bppRgb)
        Try
            Dim riga As Integer = Larghezza * 3
            For y As Integer = 0 To Altezza - 1
                Marshal.Copy(Me.Dati, y * riga, IntPtr.Add(bloccoBitmap.Scan0, y * bloccoBitmap.Stride), riga)
            Next
        Finally
            bmp.UnlockBits(bloccoBitmap)
        End Try
        Return bmp
    End Function

    Public Function Ridimensiona(nuovaLarghezza As Integer, nuovaAltezza As Integer) As ImmagineOcr
        Try
            nuovaLarghezza = Math.Max(1, nuovaLarghezza)
            nuovaAltezza = Math.Max(1, nuovaAltezza)
            If nuovaLarghezza = Larghezza AndAlso nuovaAltezza = Altezza Then Return Me
            Using sorgente As Bitmap = ComeBitmap()
                Using destinazione As New Bitmap(nuovaLarghezza, nuovaAltezza, PixelFormat.Format24bppRgb)
                    Using g As Graphics = Graphics.FromImage(destinazione)
                        g.InterpolationMode = If(nuovaLarghezza < Larghezza, InterpolationMode.HighQualityBilinear, InterpolationMode.Bilinear)
                        g.PixelOffsetMode = PixelOffsetMode.HighQuality
                        Using attributi As New ImageAttributes()
                            attributi.SetWrapMode(WrapMode.TileFlipXY)
                            g.DrawImage(sorgente, New Rectangle(0, 0, nuovaLarghezza, nuovaAltezza), 0, 0, Larghezza, Altezza, GraphicsUnit.Pixel, attributi)
                        End Using
                    End Using
                    Return LeggiBitmap24(destinazione)
                End Using
            End Using
        Catch ex As Exception
            log.ScriviLog("ImmagineOcr.Ridimensiona: " & ex.ToString())
            Throw
        End Try
    End Function

    ''' <summary>Gira l'immagine in senso antiorario dei gradi indicati (90, 180 o 270).</summary>
    Public Function RuotaAntiorario(gradi As Integer) As ImmagineOcr
        Try
            Dim tipo As RotateFlipType
            Select Case ((gradi Mod 360) + 360) Mod 360
                Case 90 : tipo = RotateFlipType.Rotate270FlipNone
                Case 180 : tipo = RotateFlipType.Rotate180FlipNone
                Case 270 : tipo = RotateFlipType.Rotate90FlipNone
                Case Else : Return Me
            End Select
            Using bmp As Bitmap = ComeBitmap()
                bmp.RotateFlip(tipo)
                Return LeggiBitmap24(bmp)
            End Using
        Catch ex As Exception
            log.ScriviLog("ImmagineOcr.RuotaAntiorario: " & ex.ToString())
            Throw
        End Try
    End Function

    ''' <summary>Il rettangolo indicato, limitato ai bordi dell'immagine.</summary>
    Public Function Ritaglia(x As Integer, y As Integer, w As Integer, h As Integer) As ImmagineOcr
        Try
            Dim x0 As Integer = Math.Max(0, Math.Min(Larghezza - 1, x))
            Dim y0 As Integer = Math.Max(0, Math.Min(Altezza - 1, y))
            Dim x1 As Integer = Math.Max(x0 + 1, Math.Min(Larghezza, x + w))
            Dim y1 As Integer = Math.Max(y0 + 1, Math.Min(Altezza, y + h))
            Dim risultato As New ImmagineOcr(x1 - x0, y1 - y0)
            Dim rigaSorgente As Integer = Larghezza * 3
            Dim rigaDestinazione As Integer = risultato.Larghezza * 3
            For riga As Integer = 0 To risultato.Altezza - 1
                Buffer.BlockCopy(Dati, (y0 + riga) * rigaSorgente + x0 * 3, risultato.Dati, riga * rigaDestinazione, rigaDestinazione)
            Next
            Return risultato
        Catch ex As Exception
            log.ScriviLog("ImmagineOcr.Ritaglia: " & ex.ToString())
            Throw
        End Try
    End Function

    ''' <summary>
    ''' Raddrizza la riga racchiusa nel quadrilatero (alto a sinistra, alto a destra, basso a destra, basso a sinistra) in un'immagine
    ''' rettangolare, con l'interpolazione bilineare. Una riga molto più alta che larga (testo verticale) si gira di 90 gradi in senso antiorario,
    ''' come fa PaddleOCR.
    ''' </summary>
    Public Function RitagliaRiga(punti As PointF()) As ImmagineOcr
        Try
            Dim larghezzaRiga As Integer = CInt(Math.Max(Distanza(punti(0), punti(1)), Distanza(punti(3), punti(2))))
            Dim altezzaRiga As Integer = CInt(Math.Max(Distanza(punti(0), punti(3)), Distanza(punti(1), punti(2))))
            larghezzaRiga = Math.Max(1, larghezzaRiga)
            altezzaRiga = Math.Max(1, altezzaRiga)
            Dim risultato As New ImmagineOcr(larghezzaRiga, altezzaRiga)
            Dim ux As Double = (punti(1).X - punti(0).X) / larghezzaRiga
            Dim uy As Double = (punti(1).Y - punti(0).Y) / larghezzaRiga
            Dim vx As Double = (punti(3).X - punti(0).X) / altezzaRiga
            Dim vy As Double = (punti(3).Y - punti(0).Y) / altezzaRiga
            Dim indice As Integer = 0
            For v As Integer = 0 To altezzaRiga - 1
                For u As Integer = 0 To larghezzaRiga - 1
                    Dim sx As Double = punti(0).X + (u + 0.5) * ux + (v + 0.5) * vx - 0.5
                    Dim sy As Double = punti(0).Y + (u + 0.5) * uy + (v + 0.5) * vy - 0.5
                    Campiona(sx, sy, risultato.Dati, indice)
                    indice += 3
                Next
            Next
            If altezzaRiga >= larghezzaRiga * 1.5 Then Return risultato.RuotaAntiorario(90)
            Return risultato
        Catch ex As Exception
            log.ScriviLog("ImmagineOcr.RitagliaRiga: " & ex.ToString())
            Throw
        End Try
    End Function

    Private Sub Campiona(x As Double, y As Double, destinazione As Byte(), posizione As Integer)
        If x < 0 Then x = 0
        If y < 0 Then y = 0
        If x > Larghezza - 1 Then x = Larghezza - 1
        If y > Altezza - 1 Then y = Altezza - 1
        Dim x0 As Integer = CInt(Math.Floor(x))
        Dim y0 As Integer = CInt(Math.Floor(y))
        Dim x1 As Integer = Math.Min(Larghezza - 1, x0 + 1)
        Dim y1 As Integer = Math.Min(Altezza - 1, y0 + 1)
        Dim fx As Double = x - x0
        Dim fy As Double = y - y0
        Dim i00 As Integer = (y0 * Larghezza + x0) * 3
        Dim i01 As Integer = (y0 * Larghezza + x1) * 3
        Dim i10 As Integer = (y1 * Larghezza + x0) * 3
        Dim i11 As Integer = (y1 * Larghezza + x1) * 3
        For c As Integer = 0 To 2
            Dim alto As Double = Dati(i00 + c) * (1 - fx) + Dati(i01 + c) * fx
            Dim basso As Double = Dati(i10 + c) * (1 - fx) + Dati(i11 + c) * fx
            Dim valore As Double = alto * (1 - fy) + basso * fy
            destinazione(posizione + c) = CByte(Math.Max(0, Math.Min(255, Math.Round(valore))))
        Next
    End Sub

    Public Shared Function Distanza(a As PointF, b As PointF) As Double
        Dim dx As Double = a.X - b.X
        Dim dy As Double = a.Y - b.Y
        Return Math.Sqrt(dx * dx + dy * dy)
    End Function

    ''' <summary>Salva l'immagine in PNG (per mandarla all'intelligenza artificiale o a Tesseract dopo averla raddrizzata).</summary>
    Public Sub SalvaPng(percorso As String)
        Try
            Using bmp As Bitmap = ComeBitmap()
                bmp.Save(percorso, ImageFormat.Png)
            End Using
        Catch ex As Exception
            log.ScriviLog("ImmagineOcr.SalvaPng: " & ex.ToString())
            Throw
        End Try
    End Sub

End Class
