Imports System.Drawing
Imports System.Drawing.Imaging
Imports System.IO
Imports System.Runtime.InteropServices
Imports wgcontrols

''' <summary>
''' Lo scatto della foto per la descrizione, con le API di Windows: la videocamera scelta nella fotocamera di WinGabriel (o la prima
''' collegata), dopo un momento perché l'esposizione si sistemi. Riconosce anche la videocamera coperta o spenta: un'immagine
''' quasi tutta di un colore solo.
''' </summary>
Friend NotInheritable Class FotoAmbiente

    Private Shared ReadOnly log As New Logger()

    ''' <summary>Il risultato dello scatto: il file della foto, oppure il motivo per cui non c'è.</summary>
    Public Class Scatto
        Public Percorso As String = ""
        Public Errore As String = ""
    End Class

    Private Sub New()
    End Sub

    Public Shared Function Scatta() As Scatto
        Dim risultato As New Scatto()
        Try
            Dim scelta As String = ""
            Try
                scelta = ConfigurazioneFotocamera.NomeCamera()
            Catch exScelta As Exception
                log.ScriviLog("FotoAmbiente.Scatta (videocamera scelta): " & exScelta.Message)
            End Try
            Dim cartella As String = Path.Combine(Path.GetTempPath(), "WinGabriel-descrizioni")
            Directory.CreateDirectory(cartella)
            For Each vecchia As String In Directory.GetFiles(cartella, "*.jpg")
                Try
                    File.Delete(vecchia)
                Catch exPulizia As Exception
                    log.ScriviLog("FotoAmbiente.Scatta (pulizia): " & exPulizia.Message)
                End Try
            Next
            Dim percorso As String = Path.Combine(cartella, "foto-" & DateTime.Now.ToString("yyyyMMdd-HHmmss") & ".jpg")
            ' La foto si scatta con le API di Windows (MediaCapture), come la fotocamera di WinGabriel.
            Dim esito As String = Task.Run(Function() FotocameraWindows.ScattaAsync(scelta, percorso)).GetAwaiter().GetResult()
            If esito = "nessuna" Then
                risultato.Errore = TestiVisione.ErrNessunaFotocamera
                Return risultato
            End If
            If esito = "negato" Then
                risultato.Errore = TestiVisione.ErrFotocameraNegata
                Return risultato
            End If
            If esito <> "" OrElse Not File.Exists(percorso) OrElse New FileInfo(percorso).Length = 0 Then
                log.ScriviLog("FotoAmbiente.Scatta: " & esito)
                risultato.Errore = TestiVisione.ErrScattoNonRiuscito
                Return risultato
            End If
            If Coperta(percorso) Then
                risultato.Errore = TestiVisione.ErrFotocameraCoperta
                Return risultato
            End If
            risultato.Percorso = percorso
        Catch ex As Exception
            log.ScriviLog("FotoAmbiente.Scatta: " & ex.ToString())
            risultato.Errore = TestiVisione.ErrScattoNonRiuscito
        End Try
        Return risultato
    End Function

    ''' <summary>Vero se quasi tutta l'immagine ha la stessa luminosità: videocamera coperta, al buio o spenta dal suo interruttore.</summary>
    Private Shared Function Coperta(percorso As String) As Boolean
        Try
            Using flusso As New MemoryStream(File.ReadAllBytes(percorso))
                Using originale As Image = Image.FromStream(flusso)
                    Using piccola As New Bitmap(160, 90, PixelFormat.Format24bppRgb)
                        Using g As Graphics = Graphics.FromImage(piccola)
                            g.DrawImage(originale, 0, 0, 160, 90)
                        End Using
                        Dim dati As BitmapData = piccola.LockBits(New Rectangle(0, 0, 160, 90), ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb)
                        Dim byteImmagine(dati.Stride * 90 - 1) As Byte
                        Marshal.Copy(dati.Scan0, byteImmagine, 0, byteImmagine.Length)
                        piccola.UnlockBits(dati)
                        Dim luci As New List(Of Integer)()
                        For y As Integer = 0 To 89
                            For x As Integer = 0 To 159
                                Dim i As Integer = y * dati.Stride + x * 3
                                luci.Add((CInt(byteImmagine(i)) + byteImmagine(i + 1) + byteImmagine(i + 2)) \ 3)
                            Next
                        Next
                        Dim mediana As Integer = luci.OrderBy(Function(v) v).ElementAt(luci.Count \ 2)
                        Dim vicine As Integer = luci.Where(Function(v) Math.Abs(v - mediana) <= 12).Count()
                        Return mediana < 12 OrElse vicine >= luci.Count * 0.9
                    End Using
                End Using
            End Using
        Catch ex As Exception
            log.ScriviLog("FotoAmbiente.Coperta: " & ex.Message)
            Return False
        End Try
    End Function

End Class
