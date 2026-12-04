Imports System.Drawing
Imports System.Drawing.Drawing2D
Imports System.Drawing.Imaging
Imports System.IO
Imports System.Runtime.InteropServices
Imports System.Threading
Imports System.Windows.Forms
Imports Microsoft.ML.OnnxRuntime
Imports Microsoft.ML.OnnxRuntime.Tensors
Imports wgcontrols

''' <summary>
''' La descrizione delle immagini sul computer con SmolVLM e ONNX Runtime, alternativa a Qwen3-VL. L'immagine si divide in riquadri di 512 punti più l'immagine
''' intera ridotta (come fa il processore Idefics3), il codificatore ne ricava 64 vettori per riquadro, che prendono il posto dei simboli
''' &lt;image&gt; nella richiesta; poi il decodificatore scrive la risposta una parola alla volta, con la memoria dei passi precedenti.
''' La risposta è in inglese. I modelli restano caricati per qualche minuto dopo l'uso.
''' </summary>
Friend NotInheritable Class DescrittoreLocale

    Private Shared ReadOnly log As New Logger()
    Private Shared ReadOnly _blocco As New Object()

    Private Shared _visione As InferenceSession
    Private Shared _parole As InferenceSession
    Private Shared _decodificatore As InferenceSession
    Private Shared _tokenizzatore As TokenizzatoreVisione
    Private Shared _timerRilascio As System.Threading.Timer
    Private Shared _runtimeCaricato As Boolean

    Private Const Lato As Integer = 512
    Private Const VettoriPerImmagine As Integer = 64
    Private Const Dimensione As Integer = 960
    Private Const Strati As Integer = 32
    Private Const TesteChiave As Integer = 5
    Private Const DimensioneTesta As Integer = 64
    ' Il lato lungo dell'immagine prima della divisione in riquadri: 1024 punti danno al massimo quattro riquadri.
    Private Const LatoLungoRiquadri As Integer = 1024
    Private Const PenalitaRipetizione As Single = 1.15F
    Private Const MillisecondiPrimaDelRilascio As Integer = 180000

    <DllImport("kernel32.dll", CharSet:=CharSet.Unicode, SetLastError:=True)>
    Private Shared Function LoadLibraryEx(nomeFile As String, hFile As IntPtr, flags As UInteger) As IntPtr
    End Function

    Private Sub New()
    End Sub

#Region "Modelli"

    Private Shared Sub CaricaRuntime()
        Try
            If _runtimeCaricato Then Return
            Dim arch As String = If(Environment.Is64BitProcess, "win-x64", "win-x86")
            For Each base As String In {Application.StartupPath, AppDomain.CurrentDomain.BaseDirectory.TrimEnd("\"c)}
                For Each c As String In {base, Path.Combine(base, "runtimes", arch, "native")}
                    Dim p As String = Path.Combine(c, "onnxruntime.dll")
                    If File.Exists(p) Then
                        LoadLibraryEx(p, IntPtr.Zero, &H8UI)
                        _runtimeCaricato = True
                        Return
                    End If
                Next
            Next
        Catch ex As Exception
            log.ScriviLog("DescrittoreLocale.CaricaRuntime: " & ex.Message)
        End Try
    End Sub

    Private Shared Function NuovaSessione(nome As String) As InferenceSession
        Try
            CaricaRuntime()
            Dim opzioni As New SessionOptions()
            opzioni.GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_ALL
            opzioni.IntraOpNumThreads = Math.Max(1, Math.Min(8, Environment.ProcessorCount - 1))
            opzioni.LogSeverityLevel = OrtLoggingLevel.ORT_LOGGING_LEVEL_ERROR
            Return New InferenceSession(ModelliVisione.Percorso(nome), opzioni)
        Catch ex As Exception
            log.ScriviLog("DescrittoreLocale.NuovaSessione " & nome & ": " & ex.ToString())
            Throw
        End Try
    End Function

    Private Shared Sub AssicuraModelli()
        SyncLock _blocco
            Try
                If _timerRilascio IsNot Nothing Then _timerRilascio.Change(Timeout.Infinite, Timeout.Infinite)
                If _visione Is Nothing Then _visione = NuovaSessione(ModelliVisione.FileVisione)
                If _parole Is Nothing Then _parole = NuovaSessione(ModelliVisione.FileParole)
                If _decodificatore Is Nothing Then _decodificatore = NuovaSessione(ModelliVisione.FileDecodificatore)
                If _tokenizzatore Is Nothing Then _tokenizzatore = New TokenizzatoreVisione(ModelliVisione.Percorso(ModelliVisione.FileTokenizzatore))
            Catch ex As Exception
                log.ScriviLog("DescrittoreLocale.AssicuraModelli: " & ex.ToString())
                Throw
            End Try
        End SyncLock
    End Sub

    Private Shared Sub ProgrammaRilascio()
        Try
            SyncLock _blocco
                If _timerRilascio Is Nothing Then _timerRilascio = New System.Threading.Timer(Sub(stato As Object) Azzera(), Nothing, Timeout.Infinite, Timeout.Infinite)
                _timerRilascio.Change(MillisecondiPrimaDelRilascio, Timeout.Infinite)
            End SyncLock
        Catch ex As Exception
            log.ScriviLog("DescrittoreLocale.ProgrammaRilascio: " & ex.Message)
        End Try
    End Sub

    Public Shared Sub Azzera()
        Try
            SyncLock _blocco
                For Each s As InferenceSession In {_visione, _parole, _decodificatore}
                    Try
                        If s IsNot Nothing Then s.Dispose()
                    Catch exChiusura As Exception
                        log.ScriviLog("DescrittoreLocale.Azzera (chiusura): " & exChiusura.Message)
                    End Try
                Next
                _visione = Nothing
                _parole = Nothing
                _decodificatore = Nothing
                _tokenizzatore = Nothing
            End SyncLock
        Catch ex As Exception
            log.ScriviLog("DescrittoreLocale.Azzera: " & ex.Message)
        End Try
    End Sub

#End Region

#Region "Immagine"

    ''' <summary>I valori di un riquadro di 512 punti: RGB da -1 a 1, canale per canale; i punti oltre larghezza e altezza restano a zero.</summary>
    Private Shared Sub ScriviRiquadro(bmp As Bitmap, destinazione As Single(), inizio As Integer, maschera As Boolean(), inizioMaschera As Integer)
        Dim w As Integer = bmp.Width
        Dim h As Integer = bmp.Height
        Dim dati As BitmapData = bmp.LockBits(New Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb)
        Try
            Dim riga(dati.Stride - 1) As Byte
            Dim piano As Integer = Lato * Lato
            For y As Integer = 0 To h - 1
                Marshal.Copy(IntPtr.Add(dati.Scan0, y * dati.Stride), riga, 0, dati.Stride)
                For x As Integer = 0 To w - 1
                    Dim indice As Integer = y * Lato + x
                    destinazione(inizio + indice) = riga(x * 3 + 2) / 127.5F - 1.0F
                    destinazione(inizio + piano + indice) = riga(x * 3 + 1) / 127.5F - 1.0F
                    destinazione(inizio + 2 * piano + indice) = riga(x * 3) / 127.5F - 1.0F
                    maschera(inizioMaschera + indice) = True
                Next
            Next
        Finally
            bmp.UnlockBits(dati)
        End Try
    End Sub

    Private Shared Function Ridimensiona(sorgente As Image, w As Integer, h As Integer, Optional zona As Rectangle = Nothing) As Bitmap
        Dim risultato As New Bitmap(Math.Max(1, w), Math.Max(1, h), PixelFormat.Format24bppRgb)
        Using g As Graphics = Graphics.FromImage(risultato)
            g.InterpolationMode = InterpolationMode.HighQualityBicubic
            g.PixelOffsetMode = PixelOffsetMode.HighQuality
            g.Clear(Color.White)
            Using attributi As New ImageAttributes()
                attributi.SetWrapMode(WrapMode.TileFlipXY)
                Dim origine As Rectangle = If(zona.Width > 0, zona, New Rectangle(0, 0, sorgente.Width, sorgente.Height))
                g.DrawImage(sorgente, New Rectangle(0, 0, risultato.Width, risultato.Height), origine.X, origine.Y, origine.Width, origine.Height, GraphicsUnit.Pixel, attributi)
            End Using
        End Using
        Return risultato
    End Function

    ''' <summary>
    ''' Prepara l'immagine (o la sua parte centrale) per il codificatore: i riquadri e l'immagine intera, e il testo della richiesta con i
    ''' segnaposto dell'immagine nell'ordine giusto.
    ''' </summary>
    Private Shared Function PreparaImmagine(percorso As String, soloCentro As Boolean, ByRef valori As Single(), ByRef maschera As Boolean(), ByRef quante As Integer) As String
        Using flusso As New MemoryStream(File.ReadAllBytes(percorso))
            Using originale As Image = Image.FromStream(flusso)
                Dim zona As New Rectangle(0, 0, originale.Width, originale.Height)
                If soloCentro Then
                    ' L'oggetto mostrato alla fotocamera sta di solito al centro: si guarda il 60 per cento centrale.
                    zona = New Rectangle(CInt(originale.Width * 0.2), CInt(originale.Height * 0.2), CInt(originale.Width * 0.6), CInt(originale.Height * 0.6))
                End If
                Dim scala As Double = LatoLungoRiquadri / Math.Max(zona.Width, zona.Height)
                Dim colonne As Integer = Math.Max(1, CInt(Math.Ceiling(zona.Width * scala / Lato)))
                Dim righe As Integer = Math.Max(1, CInt(Math.Ceiling(zona.Height * scala / Lato)))
                quante = colonne * righe + 1
                Dim piano As Integer = Lato * Lato
                valori = New Single(quante * 3 * piano - 1) {}
                maschera = New Boolean(quante * piano - 1) {}
                Dim testo As New System.Text.StringBuilder()
                Using grande As Bitmap = Ridimensiona(originale, colonne * Lato, righe * Lato, zona)
                    Dim n As Integer = 0
                    For r As Integer = 0 To righe - 1
                        For c As Integer = 0 To colonne - 1
                            Using riquadro As Bitmap = grande.Clone(New Rectangle(c * Lato, r * Lato, Lato, Lato), PixelFormat.Format24bppRgb)
                                ScriviRiquadro(riquadro, valori, n * 3 * piano, maschera, n * piano)
                            End Using
                            testo.Append("<fake_token_around_image>").Append("<row_").Append(r + 1).Append("_col_").Append(c + 1).Append(">")
                            testo.Append(String.Concat(Enumerable.Repeat("<image>", VettoriPerImmagine)))
                            n += 1
                        Next
                        testo.Append(vbLf)
                    Next
                    Dim scalaIntera As Double = Lato / Math.Max(zona.Width, zona.Height)
                    Using intera As Bitmap = Ridimensiona(originale, CInt(Math.Round(zona.Width * scalaIntera)), CInt(Math.Round(zona.Height * scalaIntera)), zona)
                        ScriviRiquadro(intera, valori, n * 3 * piano, maschera, n * piano)
                    End Using
                End Using
                testo.Append(vbLf).Append("<fake_token_around_image><global-img>").Append(String.Concat(Enumerable.Repeat("<image>", VettoriPerImmagine))).Append("<fake_token_around_image>")
                Return testo.ToString()
            End Using
        End Using
    End Function

#End Region

#Region "Risposta"

    ''' <summary>
    ''' Fa la domanda (in inglese) sull'immagine e restituisce la risposta in inglese, fermandosi all'ultima frase intera se arriva al massimo
    ''' di parole.
    ''' </summary>
    Public Shared Function Chiedi(percorsoImmagine As String, domanda As String, soloCentro As Boolean, massimoParole As Integer) As String
        Try
            AssicuraModelli()
            Try
                Dim valori As Single() = Nothing
                Dim maschera As Boolean() = Nothing
                Dim quante As Integer = 0
                Dim testoImmagine As String = PreparaImmagine(percorsoImmagine, soloCentro, valori, maschera, quante)
                Dim richiesta As String = "<|im_start|>User:" & testoImmagine & domanda & "<end_of_utterance>" & vbLf & "Assistant:"
                Dim numeri As List(Of Integer) = _tokenizzatore.Codifica(richiesta)
                Dim idImmagine As Integer = _tokenizzatore.Speciale("<image>")
                Dim fineTurno As Integer = _tokenizzatore.Speciale("<end_of_utterance>")
                Dim fineTesto As Integer = _tokenizzatore.Speciale("<|im_end|>")

                ' Le caratteristiche dell'immagine: 64 vettori per riquadro.
                Dim caratteristiche As Single()
                Dim ingressiVisione As New List(Of NamedOnnxValue) From {
                    NamedOnnxValue.CreateFromTensor("pixel_values", New DenseTensor(Of Single)(valori, New Integer() {1, quante, 3, Lato, Lato})),
                    NamedOnnxValue.CreateFromTensor("pixel_attention_mask", New DenseTensor(Of Boolean)(maschera, New Integer() {1, quante, Lato, Lato}))}
                Using r = _visione.Run(ingressiVisione)
                    caratteristiche = r.First().AsTensor(Of Single)().ToArray()
                End Using

                ' Le parole della richiesta, con le caratteristiche dell'immagine al posto dei segnaposto.
                Dim incorporati As Single() = Incorpora(numeri)
                Dim usate As Integer = 0
                For i As Integer = 0 To numeri.Count - 1
                    If numeri(i) <> idImmagine Then Continue For
                    If (usate + 1) * Dimensione > caratteristiche.Length Then Exit For
                    Array.Copy(caratteristiche, usate * Dimensione, incorporati, i * Dimensione, Dimensione)
                    usate += 1
                Next

                Dim risposta As New List(Of Integer)()
                Dim totale As Integer = numeri.Count
                Dim memoria As New Dictionary(Of String, DenseTensor(Of Single))()
                For s As Integer = 0 To Strati - 1
                    For Each k As String In {"key", "value"}
                        memoria("past_key_values." & s.ToString() & "." & k) = New DenseTensor(Of Single)(New Single() {}, New Integer() {1, TesteChiave, 0, DimensioneTesta})
                    Next
                Next
                Dim precedenti As IDisposableReadOnlyCollection(Of DisposableNamedOnnxValue) = Nothing
                Dim ingresso As Single() = incorporati
                Dim lunghezza As Integer = numeri.Count
                Dim posizioni As Long() = Enumerable.Range(0, lunghezza).Select(Function(p) CLng(p)).ToArray()
                Try
                    For passo As Integer = 1 To massimoParole
                        Dim ingressi As New List(Of NamedOnnxValue) From {
                            NamedOnnxValue.CreateFromTensor("inputs_embeds", New DenseTensor(Of Single)(ingresso, New Integer() {1, lunghezza, Dimensione})),
                            NamedOnnxValue.CreateFromTensor("attention_mask", New DenseTensor(Of Long)(Enumerable.Repeat(1L, totale).ToArray(), New Integer() {1, totale})),
                            NamedOnnxValue.CreateFromTensor("position_ids", New DenseTensor(Of Long)(posizioni, New Integer() {1, lunghezza}))}
                        For Each voce As KeyValuePair(Of String, DenseTensor(Of Single)) In memoria
                            ingressi.Add(NamedOnnxValue.CreateFromTensor(voce.Key, voce.Value))
                        Next
                        Dim risultati As IDisposableReadOnlyCollection(Of DisposableNamedOnnxValue) = _decodificatore.Run(ingressi)
                        If precedenti IsNot Nothing Then precedenti.Dispose()
                        precedenti = risultati
                        Dim prossimo As Integer = -1
                        Dim nuovaMemoria As New Dictionary(Of String, DenseTensor(Of Single))()
                        For Each valore As DisposableNamedOnnxValue In risultati
                            If valore.Name = "logits" Then
                                prossimo = ScegliParola(valore.AsTensor(Of Single)().ToArray(), lunghezza, risposta)
                            ElseIf valore.Name.StartsWith("present.", StringComparison.Ordinal) Then
                                Dim tensore As Tensor(Of Single) = valore.AsTensor(Of Single)()
                                Dim denso As DenseTensor(Of Single) = TryCast(tensore, DenseTensor(Of Single))
                                If denso Is Nothing Then denso = tensore.ToDenseTensor()
                                nuovaMemoria("past_key_values." & valore.Name.Substring(8)) = denso
                            End If
                        Next
                        memoria = nuovaMemoria
                        If prossimo < 0 OrElse prossimo = fineTurno OrElse prossimo = fineTesto Then Exit For
                        risposta.Add(prossimo)
                        ingresso = Incorpora(New List(Of Integer) From {prossimo})
                        lunghezza = 1
                        posizioni = New Long() {totale}
                        totale += 1
                        If passo = massimoParole Then Return TagliaAllUltimaFrase(_tokenizzatore.Decodifica(risposta))
                    Next
                Finally
                    If precedenti IsNot Nothing Then precedenti.Dispose()
                End Try
                Return _tokenizzatore.Decodifica(risposta).Trim()
            Finally
                ProgrammaRilascio()
            End Try
        Catch ex As Exception
            log.ScriviLog("DescrittoreLocale.Chiedi: " & ex.ToString())
            Throw
        End Try
    End Function

    Private Shared Function Incorpora(numeri As List(Of Integer)) As Single()
        Dim ids As Long() = numeri.Select(Function(n) CLng(n)).ToArray()
        Using r = _parole.Run(New List(Of NamedOnnxValue) From {NamedOnnxValue.CreateFromTensor("input_ids", New DenseTensor(Of Long)(ids, New Integer() {1, ids.Length}))})
            Return r.First().AsTensor(Of Single)().ToArray()
        End Using
    End Function

    ''' <summary>La parola più probabile all'ultima posizione, con una piccola penalità per quelle appena usate (evita le ripetizioni).</summary>
    Private Shared Function ScegliParola(logit As Single(), lunghezza As Integer, risposta As List(Of Integer)) As Integer
        Dim vocabolario As Integer = logit.Length \ Math.Max(1, lunghezza)
        Dim inizio As Integer = (lunghezza - 1) * vocabolario
        Dim recenti As New HashSet(Of Integer)(risposta.Skip(Math.Max(0, risposta.Count - 30)))
        Dim migliore As Integer = -1
        Dim valoreMigliore As Single = Single.MinValue
        For i As Integer = 0 To vocabolario - 1
            Dim v As Single = logit(inizio + i)
            If recenti.Contains(i) Then v = If(v > 0, v / PenalitaRipetizione, v * PenalitaRipetizione)
            If v > valoreMigliore Then
                valoreMigliore = v
                migliore = i
            End If
        Next
        Return migliore
    End Function

    Private Shared Function TagliaAllUltimaFrase(testo As String) As String
        Dim t As String = If(testo, "").Trim()
        Dim ultima As Integer = t.LastIndexOfAny(New Char() {"."c, "!"c, "?"c})
        If ultima > 20 Then Return t.Substring(0, ultima + 1)
        Return t
    End Function

#End Region

End Class
