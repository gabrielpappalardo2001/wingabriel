Imports System.Drawing
Imports System.Drawing.Imaging
Imports System.IO
Imports UglyToad.PdfPig.Core
Imports UglyToad.PdfPig.Writer

''' <summary>Mette insieme i tre protocolli: elenco degli scanner, scansione con quello giusto e salvataggio delle pagine.</summary>
Public NotInheritable Class GestoreScanner

    Private Shared ReadOnly log As New wgcontrols.Logger()
    Private Shared ReadOnly CartellaTemporanea As String = Path.Combine(Path.GetTempPath(), "WinGabriel-scansioni")

    Private Sub New()
    End Sub

    ''' <summary>Tutti gli scanner: WIA, TWAIN, quelli in rete trovati da soli e quelli aggiunti con l'indirizzo.</summary>
    Public Shared Async Function ElencaTuttiAsync() As Task(Of List(Of DispositivoScanner))
        Dim elenco As New List(Of DispositivoScanner)()
        Try
            Dim wia As Task(Of List(Of DispositivoScanner)) = ScannerWia.Elenca()
            Dim twain As Task(Of List(Of DispositivoScanner)) = ScannerTwain.Elenca()
            Dim rete As Task(Of List(Of DispositivoScanner)) = ScannerRete.Cerca()
            For Each compito As Task(Of List(Of DispositivoScanner)) In {wia, twain, rete}
                Try
                    elenco.AddRange(Await compito)
                Catch exCompito As Exception
                    log.ScriviLog("GestoreScanner.ElencaTuttiAsync (protocollo): " & exCompito.Message)
                End Try
            Next
            elenco.AddRange(ImpostazioniScanner.ScannerReteAggiunti())
        Catch ex As Exception
            log.ScriviLog("GestoreScanner.ElencaTuttiAsync: " & ex.Message)
        End Try
        Return elenco.GroupBy(Function(d) d.Codice, StringComparer.OrdinalIgnoreCase).Select(Function(g) g.First()).ToList()
    End Function

    ''' <summary>Una cartella nuova per le pagine di una scansione; le cartelle rimaste da più di un giorno si tolgono.</summary>
    Public Shared Function NuovaCartellaLavoro() As String
        Try
            If Directory.Exists(CartellaTemporanea) Then
                For Each vecchia As String In Directory.GetDirectories(CartellaTemporanea)
                    Try
                        If Directory.GetLastWriteTime(vecchia) < DateTime.Now.AddDays(-1) Then Directory.Delete(vecchia, True)
                    Catch exVecchia As Exception
                        log.ScriviLog("GestoreScanner.NuovaCartellaLavoro (pulizia): " & exVecchia.Message)
                    End Try
                Next
            End If
            Dim cartella As String = Path.Combine(CartellaTemporanea, Guid.NewGuid().ToString("N"))
            Directory.CreateDirectory(cartella)
            Return cartella
        Catch ex As Exception
            log.ScriviLog("GestoreScanner.NuovaCartellaLavoro: " & ex.Message)
            Throw
        End Try
    End Function

    Public Shared Sub TogliCartellaLavoro(cartella As String)
        Try
            If Not String.IsNullOrEmpty(cartella) AndAlso Directory.Exists(cartella) Then Directory.Delete(cartella, True)
        Catch ex As Exception
            log.ScriviLog("GestoreScanner.TogliCartellaLavoro: " & ex.Message)
        End Try
    End Sub

    Public Shared Function ScansionaAsync(scanner As DispositivoScanner, cartella As String, fase As Action(Of String)) As Task(Of List(Of String))
        Select Case scanner.Protocollo
            Case ProtocolloScanner.Twain : Return ScannerTwain.Scansiona(scanner, cartella, fase)
            Case ProtocolloScanner.Rete : Return ScannerRete.Scansiona(scanner, cartella, fase)
            Case Else : Return ScannerWia.Scansiona(scanner, cartella, fase)
        End Select
    End Function

    ''' <summary>
    ''' Salva le pagine nel formato scelto: un PDF solo con tutte le pagine, oppure un'immagine per pagina (con il numero in fondo al nome se
    ''' sono più di una). Restituisce i file creati.
    ''' </summary>
    Public Shared Function SalvaPagine(pagine As List(Of String), cartella As String, nome As String) As List(Of String)
        Dim creati As New List(Of String)()
        Try
            Directory.CreateDirectory(cartella)
            Dim formato As String = ImpostazioniScanner.Formato
            If formato = "pdf" Then
                Dim destinazione As String = NomeLibero(cartella, nome, ".pdf")
                File.WriteAllBytes(destinazione, CreaPdf(pagine))
                creati.Add(destinazione)
                Return creati
            End If
            Dim estensione As String = If(formato = "jpg", ".jpg", ".png")
            For i As Integer = 0 To pagine.Count - 1
                Dim destinazione As String = NomeLibero(cartella, If(pagine.Count = 1, nome, nome & " " & (i + 1).ToString()), estensione)
                Using immagine As Image = CaricaSenzaBloccare(pagine(i))
                    If formato = "jpg" Then
                        SalvaJpeg(immagine, destinazione)
                    Else
                        immagine.Save(destinazione, ImageFormat.Png)
                    End If
                End Using
                creati.Add(destinazione)
            Next
        Catch ex As Exception
            log.ScriviLog("GestoreScanner.SalvaPagine: " & ex.ToString())
            Throw
        End Try
        Return creati
    End Function

    Public Shared Function NomeLibero(cartella As String, nome As String, estensione As String) As String
        Dim destinazione As String = Path.Combine(cartella, nome & estensione)
        Dim n As Integer = 2
        While File.Exists(destinazione)
            destinazione = Path.Combine(cartella, nome & " (" & n.ToString() & ")" & estensione)
            n += 1
        End While
        Return destinazione
    End Function

    Private Shared Function CaricaSenzaBloccare(percorso As String) As Image
        Using flusso As New MemoryStream(File.ReadAllBytes(percorso))
            Using originale As Image = Image.FromStream(flusso)
                Dim copia As New Bitmap(originale)
                copia.SetResolution(If(originale.HorizontalResolution > 1, originale.HorizontalResolution, ImpostazioniScanner.Risoluzione),
                                    If(originale.VerticalResolution > 1, originale.VerticalResolution, ImpostazioniScanner.Risoluzione))
                Return copia
            End Using
        End Using
    End Function

    Private Shared Sub SalvaJpeg(immagine As Image, destinazione As String)
        Dim codificatore As ImageCodecInfo = ImageCodecInfo.GetImageEncoders().First(Function(c) c.FormatID = ImageFormat.Jpeg.Guid)
        Using parametri As New EncoderParameters(1)
            parametri.Param(0) = New EncoderParameter(Encoder.Quality, 88L)
            immagine.Save(destinazione, codificatore, parametri)
        End Using
    End Sub

    ''' <summary>Un PDF con una pagina per immagine, grande quanto il foglio scansionato.</summary>
    Private Shared Function CreaPdf(pagine As List(Of String)) As Byte()
        Dim costruttore As New PdfDocumentBuilder()
        For Each percorso As String In pagine
            Using immagine As Image = CaricaSenzaBloccare(percorso)
                Dim dpiX As Double = If(immagine.HorizontalResolution > 1, immagine.HorizontalResolution, ImpostazioniScanner.Risoluzione)
                Dim dpiY As Double = If(immagine.VerticalResolution > 1, immagine.VerticalResolution, ImpostazioniScanner.Risoluzione)
                Dim larghezza As Double = immagine.Width * 72.0 / dpiX
                Dim altezza As Double = immagine.Height * 72.0 / dpiY
                Dim pagina As PdfPageBuilder = costruttore.AddPage(larghezza, altezza)
                Dim zona As New PdfRectangle(0, 0, larghezza, altezza)
                Using flusso As New MemoryStream()
                    If ImpostazioniScanner.Colore = "biancoenero" Then
                        immagine.Save(flusso, ImageFormat.Png)
                        pagina.AddPng(flusso.ToArray(), zona)
                    Else
                        Dim codificatore As ImageCodecInfo = ImageCodecInfo.GetImageEncoders().First(Function(c) c.FormatID = ImageFormat.Jpeg.Guid)
                        Using parametri As New EncoderParameters(1)
                            parametri.Param(0) = New EncoderParameter(Encoder.Quality, 85L)
                            immagine.Save(flusso, codificatore, parametri)
                        End Using
                        pagina.AddJpeg(flusso.ToArray(), zona)
                    End If
                End Using
            End Using
        Next
        Return costruttore.Build()
    End Function

End Class
