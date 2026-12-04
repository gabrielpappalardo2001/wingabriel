' ============================================================================================
' WGFotocameraWindows - la videocamera con le API di Windows (Windows.Media.Capture), senza ffmpeg
' ============================================================================================
'
' L'elenco delle videocamere, lo scatto di una foto e l'apertura della videocamera per l'anteprima e la registrazione passano da
' MediaCapture, il sistema della fotocamera di Windows. Le videocamere si riconoscono per nome (quello che si salva nelle impostazioni) e
' per identificativo del dispositivo.
' ============================================================================================
Imports System.Drawing
Imports System.Drawing.Imaging
Imports System.IO
Imports System.Runtime.InteropServices
Imports System.Runtime.InteropServices.WindowsRuntime
Imports System.Threading
Imports System.Threading.Tasks
Imports Windows.Devices.Enumeration
Imports Windows.Graphics.Imaging
Imports Windows.Media.Capture
Imports Windows.Media.Capture.Frames
Imports Windows.Media.MediaProperties
Imports Windows.Storage
Imports Windows.Storage.Streams

Public NotInheritable Class FotocameraWindows

    Private Shared ReadOnly _log As New Logger()

    Private Sub New()
    End Sub

    ''' <summary>Una videocamera collegata: il nome da leggere e l'identificativo del dispositivo.</summary>
    Public Class Videocamera
        Public Nome As String = ""
        Public Id As String = ""
    End Class

    ''' <summary>Le videocamere collegate, con i nomi ripetuti resi distinti.</summary>
    Public Shared Async Function ElencoAsync() As Task(Of List(Of Videocamera))
        Dim elenco As New List(Of Videocamera)()
        Try
            Dim dispositivi As DeviceInformationCollection = Await DeviceInformation.FindAllAsync(DeviceClass.VideoCapture)
            For Each d As DeviceInformation In dispositivi
                If Not d.IsEnabled Then Continue For
                Dim nome As String = If(d.Name, "").Trim()
                If nome = "" Then Continue For
                Dim base As String = nome
                Dim n As Integer = 2
                While elenco.Any(Function(v) String.Equals(v.Nome, nome, StringComparison.OrdinalIgnoreCase))
                    nome = base & " " & n.ToString()
                    n += 1
                End While
                elenco.Add(New Videocamera With {.Nome = nome, .Id = d.Id})
            Next
        Catch ex As Exception
            _log.ScriviLog("FotocameraWindows.ElencoAsync: " & ex.ToString())
        End Try
        Return elenco
    End Function

    ''' <summary>I soli nomi delle videocamere collegate (per i menu).</summary>
    Public Shared Function Nomi() As List(Of String)
        Try
            Return Task.Run(Function() ElencoAsync()).GetAwaiter().GetResult().Select(Function(v) v.Nome).ToList()
        Catch ex As Exception
            _log.ScriviLog("FotocameraWindows.Nomi: " & ex.Message)
            Return New List(Of String)()
        End Try
    End Function

    ''' <summary>La videocamera con il nome indicato, o la prima collegata se il nome è vuoto o non c'è più.</summary>
    Public Shared Async Function TrovaAsync(nome As String) As Task(Of Videocamera)
        Dim elenco As List(Of Videocamera) = Await ElencoAsync()
        Dim scelta As Videocamera = elenco.FirstOrDefault(Function(v) String.Equals(v.Nome, nome, StringComparison.OrdinalIgnoreCase))
        Return If(scelta, elenco.FirstOrDefault())
    End Function

    ''' <summary>Apre la videocamera per la sola immagine, con l'accesso esclusivo e i fotogrammi in memoria del processore.</summary>
    Public Shared Async Function ApriAsync(camera As Videocamera) As Task(Of MediaCapture)
        Dim cattura As New MediaCapture()
        Dim impostazioni As New MediaCaptureInitializationSettings With {
            .VideoDeviceId = camera.Id,
            .StreamingCaptureMode = StreamingCaptureMode.Video,
            .MemoryPreference = MediaCaptureMemoryPreference.Cpu,
            .SharingMode = MediaCaptureSharingMode.ExclusiveControl}
        Await cattura.InitializeAsync(impostazioni)
        Return cattura
    End Function

    ''' <summary>
    ''' Scatta una foto JPEG con la videocamera indicata (vuoto: quella scelta o la prima) e la salva nel percorso. Aspetta un momento prima
    ''' dello scatto perché l'esposizione si sistemi. Restituisce "" se è riuscito, altrimenti il motivo.
    ''' </summary>
    Public Shared Async Function ScattaAsync(nomeCamera As String, percorsoJpg As String) As Task(Of String)
        Dim cattura As MediaCapture = Nothing
        Try
            Dim camera As Videocamera = Await TrovaAsync(nomeCamera)
            If camera Is Nothing Then Return "nessuna"
            Try
                cattura = Await ApriAsync(camera)
            Catch exAccesso As UnauthorizedAccessException
                _log.ScriviLog("FotocameraWindows.ScattaAsync (accesso negato): " & exAccesso.Message)
                Return "negato"
            End Try
            Await Task.Delay(1200)
            Using flusso As New InMemoryRandomAccessStream()
                Await cattura.CapturePhotoToStreamAsync(ImageEncodingProperties.CreateJpeg(), flusso)
                flusso.Seek(0)
                Using lettura As Stream = flusso.AsStreamForRead()
                    Using fileFoto As New FileStream(percorsoJpg, FileMode.Create, FileAccess.Write)
                        Await lettura.CopyToAsync(fileFoto)
                    End Using
                End Using
            End Using
            Return ""
        Catch ex As Exception
            _log.ScriviLog("FotocameraWindows.ScattaAsync: " & ex.ToString())
            Return ex.Message
        Finally
            Try
                If cattura IsNot Nothing Then cattura.Dispose()
            Catch exChiusura As Exception
                _log.ScriviLog("FotocameraWindows.ScattaAsync (chiusura): " & exChiusura.Message)
            End Try
        End Try
    End Function

    ''' <summary>Le risoluzioni che la videocamera offre, con i fotogrammi al secondo massimi, dalla più grande.</summary>
    Public Shared Function Formati(nomeCamera As String) As List(Of FormatoCamera)
        Try
            Return Task.Run(Function() FormatiAsync(nomeCamera)).GetAwaiter().GetResult()
        Catch ex As Exception
            _log.ScriviLog("FotocameraWindows.Formati: " & ex.Message)
            Return New List(Of FormatoCamera)()
        End Try
    End Function

    Public Shared Async Function FormatiAsync(nomeCamera As String) As Task(Of List(Of FormatoCamera))
        Dim risultato As New List(Of FormatoCamera)()
        Dim cattura As MediaCapture = Nothing
        Try
            Dim camera As Videocamera = Await TrovaAsync(nomeCamera)
            If camera Is Nothing Then Return risultato
            cattura = New MediaCapture()
            Dim impostazioni As New MediaCaptureInitializationSettings With {
                .VideoDeviceId = camera.Id,
                .StreamingCaptureMode = StreamingCaptureMode.Video,
                .MemoryPreference = MediaCaptureMemoryPreference.Cpu,
                .SharingMode = MediaCaptureSharingMode.SharedReadOnly}
            Await cattura.InitializeAsync(impostazioni)
            For Each streamType As MediaStreamType In {MediaStreamType.VideoRecord, MediaStreamType.VideoPreview}
                Try
                    Dim props = cattura.VideoDeviceController.GetAvailableMediaStreamProperties(streamType)
                    If props IsNot Nothing Then
                        For Each p As IMediaEncodingProperties In props
                            Dim v As VideoEncodingProperties = TryCast(p, VideoEncodingProperties)
                            If v Is Nothing OrElse v.Width < 160 OrElse v.Height < 120 Then Continue For
                            Dim fps As Double = If(v.FrameRate.Denominator = 0, 30.0, v.FrameRate.Numerator / CDbl(v.FrameRate.Denominator))
                            Dim esistente As FormatoCamera = risultato.FirstOrDefault(Function(f) f.Larghezza = CInt(v.Width) AndAlso f.Altezza = CInt(v.Height))
                            If esistente Is Nothing Then
                                risultato.Add(New FormatoCamera() With {.Larghezza = CInt(v.Width), .Altezza = CInt(v.Height), .FpsMassimi = fps, .FormatoPixel = If(v.Subtype, "")})
                            ElseIf fps > esistente.FpsMassimi Then
                                esistente.FpsMassimi = fps
                                esistente.FormatoPixel = If(v.Subtype, "")
                            End If
                        Next
                    End If
                Catch
                End Try
            Next
        Catch ex As Exception
            _log.ScriviLog("FotocameraWindows.FormatiAsync: " & ex.ToString())
        Finally
            Try
                If cattura IsNot Nothing Then cattura.Dispose()
            Catch
            End Try
        End Try
        Return risultato.OrderByDescending(Function(f) f.Larghezza * f.Altezza).ToList()
    End Function

    ''' <summary>L'identificativo del microfono con quel nome, o del predefinito se il nome è vuoto o non c'è.</summary>
    Public Shared Async Function IdMicrofonoAsync(nome As String) As Task(Of String)
        Try
            Dim dispositivi As DeviceInformationCollection = Await DeviceInformation.FindAllAsync(DeviceClass.AudioCapture)
            If dispositivi.Count = 0 Then Return ""
            If nome <> "" Then
                For Each d As DeviceInformation In dispositivi
                    If String.Equals(d.Name, nome, StringComparison.OrdinalIgnoreCase) Then Return d.Id
                    If d.Name IsNot Nothing AndAlso (d.Name.StartsWith(nome, StringComparison.OrdinalIgnoreCase) OrElse nome.StartsWith(d.Name, StringComparison.OrdinalIgnoreCase)) Then Return d.Id
                Next
            End If
            Return dispositivi(0).Id
        Catch ex As Exception
            _log.ScriviLog("FotocameraWindows.IdMicrofonoAsync: " & ex.Message)
            Return ""
        End Try
    End Function

    Private Shared Function BitmapDaFotogramma(sb As SoftwareBitmap) As Bitmap
        Dim conv As SoftwareBitmap = sb
        Dim convertito As Boolean = False
        If sb.BitmapPixelFormat <> BitmapPixelFormat.Bgra8 OrElse sb.BitmapAlphaMode = BitmapAlphaMode.Straight Then
            conv = SoftwareBitmap.Convert(sb, BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied)
            convertito = True
        End If
        Try
            Dim w As Integer = conv.PixelWidth
            Dim h As Integer = conv.PixelHeight
            Dim buffer As New Windows.Storage.Streams.Buffer(CUInt(w * h * 4))
            conv.CopyToBuffer(buffer)
            Dim bytes As Byte() = buffer.ToArray()
            Dim bmp As New Bitmap(w, h, PixelFormat.Format32bppPArgb)
            Dim dati As BitmapData = bmp.LockBits(New Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb)
            Try
                Marshal.Copy(bytes, 0, dati.Scan0, bytes.Length)
            Finally
                bmp.UnlockBits(dati)
            End Try
            Return bmp
        Finally
            If convertito Then conv.Dispose()
        End Try
    End Function

    Private Shared Function Pari(valore As Double) As Integer
        Return Math.Max(2, CInt(Math.Floor(valore / 2.0)) * 2)
    End Function

    ''' <summary>
    ''' Sessione della videocamera con le API di Windows: anteprima a fotogrammi e, se si chiede, registrazione del video con l'audio
    ''' del microfono nello stesso file, già in sincrono.
    ''' </summary>
    Public NotInheritable Class SessioneCattura
        Implements IDisposable

        Private ReadOnly _log As New Logger()
        Private _cattura As MediaCapture
        Private _lettore As MediaFrameReader
        Private _ripresa As RipresaFotocamera
        Private _conAudio As Boolean
        Private _inRegistrazione As Boolean
        Private _fermato As Boolean
        Private _occupatoFrame As Integer
        Private _istantePrimoFotogramma As Long
        Private ReadOnly _primo As New ManualResetEvent(False)
        Private _ultimoJpeg As Long
        Private _larghezzaAnteprima As Integer
        Private _altezzaAnteprima As Integer

        Public Event Fotogramma(immagine As Bitmap)
        Public Event Interrotta()

        Public ReadOnly Property ConAudio As Boolean
            Get
                Return _conAudio
            End Get
        End Property

        Public Function MillisecondiPrimaDi(istante As Long) As Integer
            Return CInt(Math.Max(0L, (istante - _istantePrimoFotogramma) * 1000L \ Stopwatch.Frequency))
        End Function

        Private Sub CalcolaAnteprima(r As RipresaFotocamera)
            Dim w As Integer = r.Larghezza
            Dim h As Integer = r.Altezza
            If r.Verticale Then w = Pari(h * 9.0 / 16.0)
            Dim rapporto As Double = Math.Min(1.0, Math.Min(1280.0 / w, 720.0 / h))
            _larghezzaAnteprima = Pari(w * rapporto)
            _altezzaAnteprima = Pari(h * rapporto)
        End Sub

        ''' <summary>Apre la videocamera e aspetta il primo fotogramma. Restituisce "" se è andata bene.</summary>
        Public Function Avvia(r As RipresaFotocamera, Optional conAudio As Boolean = False) As String
            Try
                _ripresa = r
                _fermato = False
                _primo.Reset()
                CalcolaAnteprima(r)
                Dim esito As String = Task.Run(Function() AvviaAsync(r, conAudio)).GetAwaiter().GetResult()
                If esito <> "" Then Return esito
                Dim attesa As Integer = 0
                While attesa < 20000
                    If _primo.WaitOne(100) Then Return ""
                    attesa += 100
                End While
                Ferma()
                Return "Non è stato possibile aprire la videocamera: nessun fotogramma."
            Catch ex As Exception
                _log.ScriviLog("SessioneCattura.Avvia: " & ex.ToString())
                Ferma()
                Return "Non è stato possibile aprire la videocamera: " & ex.Message
            End Try
        End Function

        Private Async Function AvviaAsync(r As RipresaFotocamera, conAudio As Boolean) As Task(Of String)
            Dim camera As Videocamera = Await TrovaAsync(r.Camera)
            If camera Is Nothing Then Return "Non ho trovato nessuna videocamera."
            Dim idMicrofono As String = ""
            If conAudio Then
                Try
                    idMicrofono = Await IdMicrofonoAsync(ImpostazioniMusica.Leggi("voce_microfono", ""))
                Catch
                End Try
            End If
            Dim tentativi As Boolean() = If(conAudio AndAlso idMicrofono <> "", New Boolean() {True, False}, New Boolean() {False})
            Dim ultimoErrore As String = ""
            For Each audio As Boolean In tentativi
                Try
                    Dim cattura As New MediaCapture()
                    Dim impostazioni As New MediaCaptureInitializationSettings With {
                        .VideoDeviceId = camera.Id,
                        .StreamingCaptureMode = If(audio, StreamingCaptureMode.AudioAndVideo, StreamingCaptureMode.Video),
                        .MemoryPreference = MediaCaptureMemoryPreference.Cpu,
                        .SharingMode = MediaCaptureSharingMode.ExclusiveControl}
                    If audio Then impostazioni.AudioDeviceId = idMicrofono
                    Await cattura.InitializeAsync(impostazioni)
                    Dim sorgente As MediaFrameSource = cattura.FrameSources.Values.FirstOrDefault(Function(s) s.Info.SourceKind = MediaFrameSourceKind.Color)
                    If sorgente Is Nothing Then
                        cattura.Dispose()
                        ultimoErrore = "La videocamera non fornisce fotogrammi."
                        Continue For
                    End If
                    Dim formato As MediaFrameFormat = ScegliFormato(sorgente, r)
                    If formato IsNot Nothing Then Await sorgente.SetFormatAsync(formato)
                    Dim lettore As MediaFrameReader = Await cattura.CreateFrameReaderAsync(sorgente, MediaEncodingSubtypes.Bgra8)
                    AddHandler lettore.FrameArrived, AddressOf OnFotogramma
                    Dim stato As MediaFrameReaderStartStatus = Await lettore.StartAsync()
                    If stato <> MediaFrameReaderStartStatus.Success Then
                        RemoveHandler lettore.FrameArrived, AddressOf OnFotogramma
                        lettore.Dispose()
                        cattura.Dispose()
                        ultimoErrore = "Anteprima della videocamera non avviata."
                        Continue For
                    End If
                    _cattura = cattura
                    _lettore = lettore
                    _conAudio = audio
                    Return ""
                Catch exAccesso As UnauthorizedAccessException
                    Return "negato"
                Catch ex As Exception
                    ultimoErrore = ex.Message
                    _log.ScriviLog("SessioneCattura.AvviaAsync (audio=" & audio.ToString() & "): " & ex.ToString())
                End Try
            Next
            Return If(ultimoErrore <> "", "Non è stato possibile aprire la videocamera: " & ultimoErrore, "Non è stato possibile aprire la videocamera.")
        End Function

        Private Shared Function ScegliFormato(sorgente As MediaFrameSource, r As RipresaFotocamera) As MediaFrameFormat
            Dim candidati As IEnumerable(Of MediaFrameFormat) = sorgente.SupportedFormats
            Dim scelto As MediaFrameFormat = candidati.FirstOrDefault(Function(f) f.VideoFormat IsNot Nothing AndAlso f.VideoFormat.Width = CUInt(r.Larghezza) AndAlso f.VideoFormat.Height = CUInt(r.Altezza))
            If scelto Is Nothing Then scelto = candidati.OrderBy(Function(f) Math.Abs(CInt(If(f.VideoFormat Is Nothing, 0, f.VideoFormat.Width)) - r.Larghezza)).FirstOrDefault()
            Return scelto
        End Function

        Private Sub OnFotogramma(sender As MediaFrameReader, args As MediaFrameArrivedEventArgs)
            If _fermato Then Return
            If Interlocked.CompareExchange(_occupatoFrame, 1, 0) <> 0 Then Return
            Try
                Using frame As MediaFrameReference = sender.TryAcquireLatestFrame()
                    If frame Is Nothing OrElse frame.VideoMediaFrame Is Nothing OrElse frame.VideoMediaFrame.SoftwareBitmap Is Nothing Then Return
                    Dim bmp As Bitmap = BitmapDaFotogramma(frame.VideoMediaFrame.SoftwareBitmap)
                    If Not _primo.WaitOne(0) Then
                        _istantePrimoFotogramma = Stopwatch.GetTimestamp()
                        _primo.Set()
                    End If
                    Dim r As RipresaFotocamera = _ripresa
                    If r IsNot Nothing AndAlso r.FileFotogramma <> "" Then
                        Dim ora As Long = Stopwatch.GetTimestamp()
                        If (ora - _ultimoJpeg) * 1000L \ Stopwatch.Frequency >= 250 Then
                            _ultimoJpeg = ora
                            Try
                                Dim daSalvare As Bitmap = If(r.Verticale, RitagliaVerticale(bmp), bmp)
                                daSalvare.Save(r.FileFotogramma, ImageFormat.Jpeg)
                                If daSalvare IsNot bmp Then daSalvare.Dispose()
                            Catch
                            End Try
                        End If
                    End If
                    Dim daMostrare As Bitmap = PreparaAnteprima(bmp)
                    bmp.Dispose()
                    RaiseEvent Fotogramma(daMostrare)
                End Using
            Catch ex As Exception
                If Not _fermato Then _log.ScriviLog("SessioneCattura.OnFotogramma: " & ex.Message)
            Finally
                Interlocked.Exchange(_occupatoFrame, 0)
            End Try
        End Sub

        Private Function PreparaAnteprima(bmp As Bitmap) As Bitmap
            Dim r As RipresaFotocamera = _ripresa
            Dim sorgente As Bitmap = bmp
            Dim ritagliata As Bitmap = Nothing
            If r IsNot Nothing AndAlso r.Verticale Then
                ritagliata = RitagliaVerticale(bmp)
                sorgente = ritagliata
            End If
            If sorgente.Width = _larghezzaAnteprima AndAlso sorgente.Height = _altezzaAnteprima Then
                If ritagliata IsNot Nothing AndAlso ritagliata IsNot bmp Then Return ritagliata
                Return New Bitmap(bmp)
            End If
            Dim ridotta As New Bitmap(_larghezzaAnteprima, _altezzaAnteprima, PixelFormat.Format24bppRgb)
            Using g As Graphics = Graphics.FromImage(ridotta)
                g.InterpolationMode = Drawing2D.InterpolationMode.Low
                g.DrawImage(sorgente, 0, 0, _larghezzaAnteprima, _altezzaAnteprima)
            End Using
            If ritagliata IsNot Nothing Then ritagliata.Dispose()
            Return ridotta
        End Function

        Private Function RitagliaVerticale(bmp As Bitmap) As Bitmap
            Dim w As Integer = Pari(bmp.Height * 9.0 / 16.0)
            If w >= bmp.Width Then Return New Bitmap(bmp)
            Dim x As Integer = (bmp.Width - w) \ 2
            Return bmp.Clone(New Rectangle(x, 0, w, bmp.Height), bmp.PixelFormat)
        End Function

        ''' <summary>Avvia la registrazione nel file indicato, con l'audio se la sessione è stata aperta con il microfono.</summary>
        Public Function AvviaRegistrazione(percorso As String) As String
            Try
                Return Task.Run(Function() AvviaRegistrazioneAsync(percorso)).GetAwaiter().GetResult()
            Catch ex As Exception
                _log.ScriviLog("SessioneCattura.AvviaRegistrazione: " & ex.ToString())
                Return ex.Message
            End Try
        End Function

        Private Async Function AvviaRegistrazioneAsync(percorso As String) As Task(Of String)
            If _cattura Is Nothing Then Return "La videocamera non è aperta."
            If _inRegistrazione Then Return ""
            Directory.CreateDirectory(Path.GetDirectoryName(percorso))
            If IO.File.Exists(percorso) Then IO.File.Delete(percorso)
            Dim cartella As StorageFolder = Await StorageFolder.GetFolderFromPathAsync(Path.GetDirectoryName(percorso))
            Dim fileVideo As StorageFile = Await cartella.CreateFileAsync(Path.GetFileName(percorso), CreationCollisionOption.ReplaceExisting)
            Dim r As RipresaFotocamera = _ripresa
            Dim qualita As VideoEncodingQuality = VideoEncodingQuality.HD720p
            If r IsNot Nothing Then
                If r.Qualita = 0 Then
                    qualita = VideoEncodingQuality.HD1080p
                ElseIf r.Qualita = 2 Then
                    qualita = VideoEncodingQuality.Vga
                End If
            End If
            Dim profilo As MediaEncodingProfile = MediaEncodingProfile.CreateMp4(qualita)
            If _conAudio Then
                If profilo.Audio Is Nothing Then
                    profilo.Audio = AudioEncodingProperties.CreateAac(48000, 2, 192000UI)
                Else
                    profilo.Audio.Bitrate = 192000UI
                End If
            Else
                profilo.Audio = Nothing
            End If
            If r IsNot Nothing AndAlso r.Larghezza > 0 AndAlso r.Altezza > 0 AndAlso profilo.Video IsNot Nothing Then
                profilo.Video.Width = CUInt(r.Larghezza)
                profilo.Video.Height = CUInt(r.Altezza)
            End If
            Await _cattura.StartRecordToStorageFileAsync(profilo, fileVideo)
            _inRegistrazione = True
            If r IsNot Nothing Then r.FileVideo = percorso
            Return ""
        End Function

        ''' <summary>Ferma la registrazione e chiude il file. L'anteprima resta accesa. Vero se il file c'è.</summary>
        Public Function FermaRegistrazione() As Boolean
            Try
                If Not _inRegistrazione OrElse _cattura Is Nothing Then Return False
                Task.Run(Async Function()
                             Await _cattura.StopRecordAsync()
                             Return 0
                         End Function).GetAwaiter().GetResult()
                _inRegistrazione = False
                Dim r As RipresaFotocamera = _ripresa
                Return r IsNot Nothing AndAlso r.FileVideo <> "" AndAlso File.Exists(r.FileVideo) AndAlso New FileInfo(r.FileVideo).Length > 1000
            Catch ex As Exception
                _log.ScriviLog("SessioneCattura.FermaRegistrazione: " & ex.ToString())
                _inRegistrazione = False
                Return False
            End Try
        End Function

        Public Function Ferma() As Boolean
            _fermato = True
            Dim ok As Boolean = False
            Try
                If _inRegistrazione Then ok = FermaRegistrazione()
            Catch
            End Try
            Try
                If _lettore IsNot Nothing Then
                    RemoveHandler _lettore.FrameArrived, AddressOf OnFotogramma
                    Task.Run(Async Function()
                                 Await _lettore.StopAsync()
                                 Return 0
                             End Function).GetAwaiter().GetResult()
                    _lettore.Dispose()
                End If
            Catch ex As Exception
                _log.ScriviLog("SessioneCattura.Ferma (lettore): " & ex.Message)
            End Try
            _lettore = Nothing
            Try
                If _cattura IsNot Nothing Then _cattura.Dispose()
            Catch ex As Exception
                _log.ScriviLog("SessioneCattura.Ferma (cattura): " & ex.Message)
            End Try
            _cattura = Nothing
            If Not ok Then
                Dim r As RipresaFotocamera = _ripresa
                If r IsNot Nothing AndAlso r.FileVideo <> "" Then ok = File.Exists(r.FileVideo) AndAlso New FileInfo(r.FileVideo).Length > 1000
            End If
            Return ok
        End Function

        Public Function ElencoControlli() As List(Of ProprietaCamera)
            If _cattura IsNot Nothing AndAlso _cattura.VideoDeviceController IsNot Nothing Then
                Return LeggiControlliDaController(_cattura.VideoDeviceController)
            End If
            Return New List(Of ProprietaCamera)()
        End Function

        Public Function ImpostaControllo(p As ProprietaCamera, valore As Integer, automatico As Boolean) As Boolean
            If _cattura IsNot Nothing AndAlso _cattura.VideoDeviceController IsNot Nothing Then
                Return ImpostaControlloSuController(_cattura.VideoDeviceController, p, valore, automatico)
            End If
            Return False
        End Function

        Public Sub ApplicaSalvati()
            If _cattura IsNot Nothing AndAlso _cattura.VideoDeviceController IsNot Nothing Then
                ApplicaSalvatiSuController(_cattura.VideoDeviceController)
            End If
        End Sub

        Public Sub Dispose() Implements IDisposable.Dispose
            Ferma()
        End Sub
    End Class

#Region "Controlli della videocamera con API di Windows"

    Private Shared Function ProprietaDaControllo(ctrl As Windows.Media.Devices.MediaDeviceControl, id As String, nome As String, gruppo As Integer, codice As Integer) As ProprietaCamera
        If ctrl Is Nothing OrElse Not ctrl.Capabilities.Supported Then Return Nothing
        Dim caps = ctrl.Capabilities
        Dim p As New ProprietaCamera With {
            .Id = id,
            .Nome = nome,
            .Gruppo = gruppo,
            .Codice = codice,
            .Minimo = CInt(caps.Min),
            .Massimo = CInt(caps.Max),
            .Passo = Math.Max(1, CInt(caps.Step)),
            .Predefinito = CInt(caps.Default),
            .AutomaticoPossibile = caps.AutoModeSupported,
            .ManualePossibile = True
        }
        Dim corrente As Double = 0
        If ctrl.TryGetValue(corrente) Then
            p.Corrente = CInt(corrente)
        Else
            p.Corrente = p.Predefinito
        End If
        Dim isAuto As Boolean = False
        If ctrl.TryGetAuto(isAuto) Then
            p.InAutomatico = isAuto
        End If
        Return p
    End Function

    Public Shared Function LeggiControlliDaController(ctrl As Windows.Media.Devices.VideoDeviceController) As List(Of ProprietaCamera)
        Dim lista As New List(Of ProprietaCamera)()
        If ctrl Is Nothing Then Return lista
        Try
            Dim c As ProprietaCamera
            c = ProprietaDaControllo(ctrl.Pan, "C0", "Panoramica", 0, 0) : If c IsNot Nothing Then lista.Add(c)
            c = ProprietaDaControllo(ctrl.Tilt, "C1", "Inclinazione", 0, 1) : If c IsNot Nothing Then lista.Add(c)
            c = ProprietaDaControllo(ctrl.Roll, "C2", "Rotazione", 0, 2) : If c IsNot Nothing Then lista.Add(c)
            c = ProprietaDaControllo(ctrl.Zoom, "C3", "Zoom", 0, 3) : If c IsNot Nothing Then lista.Add(c)
            c = ProprietaDaControllo(ctrl.Exposure, "C4", "Esposizione", 0, 4) : If c IsNot Nothing Then lista.Add(c)
            c = ProprietaDaControllo(ctrl.Focus, "C6", "Messa a fuoco", 0, 6) : If c IsNot Nothing Then lista.Add(c)
            c = ProprietaDaControllo(ctrl.Brightness, "V0", "Luminosità", 1, 0) : If c IsNot Nothing Then lista.Add(c)
            c = ProprietaDaControllo(ctrl.Contrast, "V1", "Contrasto", 1, 1) : If c IsNot Nothing Then lista.Add(c)
            c = ProprietaDaControllo(ctrl.Hue, "V2", "Tonalità", 1, 2) : If c IsNot Nothing Then lista.Add(c)
            c = ProprietaDaControllo(ctrl.WhiteBalance, "V7", "Bilanciamento del bianco", 1, 7) : If c IsNot Nothing Then lista.Add(c)
            c = ProprietaDaControllo(ctrl.BacklightCompensation, "V8", "Compensazione del controluce", 1, 8) : If c IsNot Nothing Then lista.Add(c)
        Catch ex As Exception
            _log.ScriviLog("FotocameraWindows.LeggiControlliDaController: " & ex.Message)
        End Try
        Return lista
    End Function

    Public Shared Function ImpostaControlloSuController(ctrl As Windows.Media.Devices.VideoDeviceController, p As ProprietaCamera, valore As Integer, automatico As Boolean) As Boolean
        If ctrl Is Nothing OrElse p Is Nothing Then Return False
        Try
            Dim devCtrl As Windows.Media.Devices.MediaDeviceControl = Nothing
            Select Case p.Id
                Case "C0" : devCtrl = ctrl.Pan
                Case "C1" : devCtrl = ctrl.Tilt
                Case "C2" : devCtrl = ctrl.Roll
                Case "C3" : devCtrl = ctrl.Zoom
                Case "C4" : devCtrl = ctrl.Exposure
                Case "C6" : devCtrl = ctrl.Focus
                Case "V0" : devCtrl = ctrl.Brightness
                Case "V1" : devCtrl = ctrl.Contrast
                Case "V2" : devCtrl = ctrl.Hue
                Case "V7" : devCtrl = ctrl.WhiteBalance
                Case "V8" : devCtrl = ctrl.BacklightCompensation
            End Select
            If devCtrl Is Nothing OrElse Not devCtrl.Capabilities.Supported Then Return False
            If automatico AndAlso devCtrl.Capabilities.AutoModeSupported Then
                Return devCtrl.TrySetAuto(True)
            Else
                If devCtrl.Capabilities.AutoModeSupported Then devCtrl.TrySetAuto(False)
                Return devCtrl.TrySetValue(CDbl(valore))
            End If
        Catch ex As Exception
            _log.ScriviLog("FotocameraWindows.ImpostaControlloSuController: " & ex.Message)
            Return False
        End Try
    End Function

    Public Shared Sub ApplicaSalvatiSuController(ctrl As Windows.Media.Devices.VideoDeviceController)
        Try
            For Each p As ProprietaCamera In LeggiControlliDaController(ctrl)
                Dim salvato As String = ImpostazioniMusica.Leggi("cam_p_" & p.Id, "")
                Dim auto As String = ImpostazioniMusica.Leggi("cam_a_" & p.Id, "")
                If salvato = "" AndAlso auto = "" Then Continue For
                Dim valore As Integer
                If Not Integer.TryParse(salvato, Globalization.NumberStyles.Integer, Globalization.CultureInfo.InvariantCulture, valore) Then valore = p.Corrente
                ImpostaControlloSuController(ctrl, p, valore, auto = "true")
            Next
        Catch ex As Exception
            _log.ScriviLog("FotocameraWindows.ApplicaSalvatiSuController: " & ex.Message)
        End Try
    End Sub

    Public Shared Function ElencoControlli(nomeCamera As String) As List(Of ProprietaCamera)
        Try
            Return Task.Run(Function() ElencoControlliAsync(nomeCamera)).GetAwaiter().GetResult()
        Catch ex As Exception
            _log.ScriviLog("FotocameraWindows.ElencoControlli: " & ex.Message)
            Return New List(Of ProprietaCamera)()
        End Try
    End Function

    Public Shared Async Function ElencoControlliAsync(nomeCamera As String) As Task(Of List(Of ProprietaCamera))
        Dim risultato As New List(Of ProprietaCamera)()
        Dim cattura As MediaCapture = Nothing
        Try
            Dim camera As Videocamera = Await TrovaAsync(nomeCamera)
            If camera Is Nothing Then Return risultato
            cattura = New MediaCapture()
            Dim impostazioni As New MediaCaptureInitializationSettings With {
                .VideoDeviceId = camera.Id,
                .StreamingCaptureMode = StreamingCaptureMode.Video,
                .MemoryPreference = MediaCaptureMemoryPreference.Cpu,
                .SharingMode = MediaCaptureSharingMode.SharedReadOnly}
            Await cattura.InitializeAsync(impostazioni)
            risultato = LeggiControlliDaController(cattura.VideoDeviceController)
        Catch ex As Exception
            _log.ScriviLog("FotocameraWindows.ElencoControlliAsync: " & ex.Message)
        Finally
            If cattura IsNot Nothing Then
                Try : cattura.Dispose() : Catch : End Try
            End If
        End Try
        Return risultato
    End Function

    Public Shared Function ImpostaControllo(nomeCamera As String, p As ProprietaCamera, valore As Integer, automatico As Boolean) As Boolean
        Try
            Return Task.Run(Function() ImpostaControlloAsync(nomeCamera, p, valore, automatico)).GetAwaiter().GetResult()
        Catch ex As Exception
            _log.ScriviLog("FotocameraWindows.ImpostaControllo: " & ex.Message)
            Return False
        End Try
    End Function

    Public Shared Async Function ImpostaControlloAsync(nomeCamera As String, p As ProprietaCamera, valore As Integer, automatico As Boolean) As Task(Of Boolean)
        Dim cattura As MediaCapture = Nothing
        Try
            Dim camera As Videocamera = Await TrovaAsync(nomeCamera)
            If camera Is Nothing Then Return False
            cattura = New MediaCapture()
            Dim impostazioni As New MediaCaptureInitializationSettings With {
                .VideoDeviceId = camera.Id,
                .StreamingCaptureMode = StreamingCaptureMode.Video,
                .MemoryPreference = MediaCaptureMemoryPreference.Cpu,
                .SharingMode = MediaCaptureSharingMode.SharedReadOnly}
            Await cattura.InitializeAsync(impostazioni)
            Return ImpostaControlloSuController(cattura.VideoDeviceController, p, valore, automatico)
        Catch ex As Exception
            _log.ScriviLog("FotocameraWindows.ImpostaControlloAsync: " & ex.Message)
            Return False
        Finally
            If cattura IsNot Nothing Then
                Try : cattura.Dispose() : Catch : End Try
            End If
        End Try
    End Function

#End Region

End Class
