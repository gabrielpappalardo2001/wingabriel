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
''' La descrizione delle immagini sul computer con Qwen3-VL-2B-Instruct e ONNX Runtime. L'immagine si ridimensiona a multipli di 32 punti,
''' si spezza in riquadri, il codificatore ne ricava i vettori che prendono il posto dei simboli di immagine, poi il decodificatore scrive
''' la risposta una parola alla volta. La risposta è in italiano. I modelli restano caricati per qualche minuto dopo l'uso.
''' </summary>
Friend NotInheritable Class DescrittoreQwen

    Private Shared ReadOnly log As New Logger()
    Private Shared ReadOnly _blocco As New Object()

    Private Shared _visione As InferenceSession
    Private Shared _parole As InferenceSession
    Private Shared _decodificatore As InferenceSession
    Private Shared _tokenizzatore As TokenizzatoreVisione
    Private Shared _timerRilascio As System.Threading.Timer
    Private Shared _runtimeCaricato As Boolean

    Private Const Patch As Integer = 16
    Private Const Unione As Integer = 2
    Private Const Temporale As Integer = 2
    Private Const Fattore As Integer = Patch * Unione
    Private Const PixelMinimi As Integer = 65536
    Private Const PixelMassimi As Integer = 131072
    Private Const Dimensione As Integer = 2048
    Private Const Strati As Integer = 28
    Private Const TesteChiave As Integer = 8
    Private Const DimensioneTesta As Integer = 128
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
            log.ScriviLog("DescrittoreQwen.CaricaRuntime: " & ex.Message)
        End Try
    End Sub

    Private Shared Function NuovaSessione(percorso As String) As InferenceSession
        Try
            CaricaRuntime()
            Dim opzioni As New SessionOptions()
            opzioni.GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_ALL
            opzioni.IntraOpNumThreads = Math.Max(1, Math.Min(8, Environment.ProcessorCount - 1))
            opzioni.LogSeverityLevel = OrtLoggingLevel.ORT_LOGGING_LEVEL_ERROR
            Return New InferenceSession(percorso, opzioni)
        Catch ex As Exception
            log.ScriviLog("DescrittoreQwen.NuovaSessione " & Path.GetFileName(percorso) & ": " & ex.ToString())
            Throw
        End Try
    End Function

    Private Shared Sub AssicuraModelli()
        SyncLock _blocco
            Try
                If _timerRilascio IsNot Nothing Then _timerRilascio.Change(Timeout.Infinite, Timeout.Infinite)
                If _visione Is Nothing Then _visione = NuovaSessione(ModelliVisione.PercorsoQwen(ModelliVisione.FileQwenVisione))
                If _parole Is Nothing Then _parole = NuovaSessione(ModelliVisione.PercorsoQwen(ModelliVisione.FileQwenParole))
                If _decodificatore Is Nothing Then _decodificatore = NuovaSessione(ModelliVisione.PercorsoQwen(ModelliVisione.FileQwenDecodificatore))
                If _tokenizzatore Is Nothing Then _tokenizzatore = New TokenizzatoreVisione(ModelliVisione.PercorsoQwen(ModelliVisione.FileQwenTokenizzatore))
            Catch ex As Exception
                log.ScriviLog("DescrittoreQwen.AssicuraModelli: " & ex.ToString())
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
            log.ScriviLog("DescrittoreQwen.ProgrammaRilascio: " & ex.Message)
        End Try
    End Sub

    Public Shared Sub Azzera()
        Try
            SyncLock _blocco
                For Each s As InferenceSession In {_visione, _parole, _decodificatore}
                    Try
                        If s IsNot Nothing Then s.Dispose()
                    Catch exChiusura As Exception
                        log.ScriviLog("DescrittoreQwen.Azzera (chiusura): " & exChiusura.Message)
                    End Try
                Next
                _visione = Nothing
                _parole = Nothing
                _decodificatore = Nothing
                _tokenizzatore = Nothing
            End SyncLock
        Catch ex As Exception
            log.ScriviLog("DescrittoreQwen.Azzera: " & ex.Message)
        End Try
    End Sub

#End Region

#Region "Immagine"

    Private Shared Function Multiplo(valore As Double, fattore As Integer, perEccesso As Boolean) As Integer
        If perEccesso Then Return Math.Max(fattore, CInt(Math.Ceiling(valore / fattore)) * fattore)
        Return Math.Max(fattore, CInt(Math.Floor(valore / fattore)) * fattore)
    End Function

    Private Shared Sub MisureRidimensionate(larghezza As Integer, altezza As Integer, ByRef w As Integer, ByRef h As Integer)
        w = Math.Max(Fattore, CInt(Math.Round(larghezza / CDbl(Fattore))) * Fattore)
        h = Math.Max(Fattore, CInt(Math.Round(altezza / CDbl(Fattore))) * Fattore)
        If CLng(w) * h > PixelMassimi Then
            Dim beta As Double = Math.Sqrt((CDbl(larghezza) * altezza) / PixelMassimi)
            h = Multiplo(altezza / beta, Fattore, False)
            w = Multiplo(larghezza / beta, Fattore, False)
        ElseIf CLng(w) * h < PixelMinimi Then
            Dim beta As Double = Math.Sqrt(PixelMinimi / (CDbl(larghezza) * altezza))
            h = Multiplo(altezza * beta, Fattore, True)
            w = Multiplo(larghezza * beta, Fattore, True)
        End If
    End Sub

    Private Shared Function Ridimensiona(sorgente As Image, w As Integer, h As Integer, zona As Rectangle) As Bitmap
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
    ''' Prepara i riquadri dell'immagine (RGB normalizzato da -1 a 1, due copie temporali) e la griglia in riquadri. L'ordine dei riquadri è
    ''' quello di Qwen: raggruppati a blocchi di 2 per 2, poi canale, tempo, riga e colonna del riquadro.
    ''' </summary>
    Private Shared Function PreparaImmagine(percorso As String, soloCentro As Boolean, ByRef valori As Single(), ByRef grigliaH As Integer, ByRef grigliaW As Integer) As Integer
        Using flusso As New MemoryStream(File.ReadAllBytes(percorso))
            Using originale As Image = Image.FromStream(flusso)
                Dim zona As New Rectangle(0, 0, originale.Width, originale.Height)
                If soloCentro Then
                    zona = New Rectangle(CInt(originale.Width * 0.2), CInt(originale.Height * 0.2), CInt(originale.Width * 0.6), CInt(originale.Height * 0.6))
                End If
                Dim w As Integer = 0
                Dim h As Integer = 0
                MisureRidimensionate(zona.Width, zona.Height, w, h)
                Using bmp As Bitmap = Ridimensiona(originale, w, h, zona)
                    grigliaH = h \ Patch
                    grigliaW = w \ Patch
                    Dim nRiquadri As Integer = grigliaH * grigliaW
                    Dim piano As Integer = Temporale * Patch * Patch
                    Dim rigaPatch As Integer = 3 * piano
                    valori = New Single(nRiquadri * rigaPatch - 1) {}
                    Dim dati As BitmapData = bmp.LockBits(New Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb)
                    Try
                        Dim riga(dati.Stride - 1) As Byte
                        Dim indice As Integer = 0
                        For bloccoY As Integer = 0 To grigliaH \ Unione - 1
                            For bloccoX As Integer = 0 To grigliaW \ Unione - 1
                                For unioneY As Integer = 0 To Unione - 1
                                    For unioneX As Integer = 0 To Unione - 1
                                        Dim y0 As Integer = (bloccoY * Unione + unioneY) * Patch
                                        Dim x0 As Integer = (bloccoX * Unione + unioneX) * Patch
                                        For c As Integer = 0 To 2
                                            For t As Integer = 0 To Temporale - 1
                                                For ph As Integer = 0 To Patch - 1
                                                    Marshal.Copy(IntPtr.Add(dati.Scan0, (y0 + ph) * dati.Stride), riga, 0, dati.Stride)
                                                    For pw As Integer = 0 To Patch - 1
                                                        Dim bgr As Integer = riga((x0 + pw) * 3 + (2 - c))
                                                        Dim pos As Integer = indice * rigaPatch + ((c * Temporale + t) * Patch + ph) * Patch + pw
                                                        valori(pos) = bgr / 127.5F - 1.0F
                                                    Next
                                                Next
                                            Next
                                        Next
                                        indice += 1
                                    Next
                                Next
                            Next
                        Next
                    Finally
                        bmp.UnlockBits(dati)
                    End Try
                    Return nRiquadri
                End Using
            End Using
        End Using
    End Function

#End Region

#Region "Risposta"

    Private Shared Function NomeIngresso(sessione As InferenceSession, ParamArray pezzi As String()) As String
        For Each nome As String In sessione.InputMetadata.Keys
            Dim basso As String = nome.ToLowerInvariant()
            For Each pezzo As String In pezzi
                If basso.Contains(pezzo) Then Return nome
            Next
        Next
        Return sessione.InputMetadata.Keys.FirstOrDefault()
    End Function

    ''' <summary>Fa la domanda sull'immagine e restituisce la risposta in italiano, fermandosi all'ultima frase intera se arriva al massimo di parole.</summary>
    Public Shared Function Chiedi(percorsoImmagine As String, domanda As String, soloCentro As Boolean, massimoParole As Integer) As String
        Try
            AssicuraModelli()
            Try
                Dim valori As Single() = Nothing
                Dim grigliaH As Integer = 0
                Dim grigliaW As Integer = 0
                Dim nRiquadri As Integer = PreparaImmagine(percorsoImmagine, soloCentro, valori, grigliaH, grigliaW)
                Dim nTokenVisione As Integer = nRiquadri \ (Unione * Unione)
                Dim pad As String = String.Concat(Enumerable.Repeat("<|image_pad|>", nTokenVisione))
                Dim richiesta As String = "<|im_start|>user" & vbLf & "<|vision_start|>" & pad & "<|vision_end|>" & domanda & "<|im_end|>" & vbLf & "<|im_start|>assistant" & vbLf
                Dim numeri As List(Of Integer) = _tokenizzatore.Codifica(richiesta)
                Dim idImmagine As Integer = _tokenizzatore.Speciale("<|image_pad|>")
                If idImmagine < 0 Then idImmagine = 151655
                Dim fineTurno As Integer = _tokenizzatore.Speciale("<|im_end|>")
                If fineTurno < 0 Then fineTurno = 151645
                Dim fineTesto As Integer = _tokenizzatore.Speciale("<|endoftext|>")
                If fineTesto < 0 Then fineTesto = 151643

                Dim caratteristiche As Single() = CodificaVisione(valori, nRiquadri, grigliaH, grigliaW)
                Dim incorporati As Single() = Incorpora(numeri)
                Dim usate As Integer = 0
                Dim dimCaratteristica As Integer = If(nTokenVisione > 0, caratteristiche.Length \ nTokenVisione, Dimensione)
                For i As Integer = 0 To numeri.Count - 1
                    If numeri(i) <> idImmagine Then Continue For
                    If (usate + 1) * dimCaratteristica > caratteristiche.Length Then Exit For
                    Array.Copy(caratteristiche, usate * dimCaratteristica, incorporati, i * dimCaratteristica, dimCaratteristica)
                    usate += 1
                Next

                Dim posizioni As Long() = PosizioniMrope(numeri, idImmagine, grigliaH, grigliaW)
                Dim risposta As New List(Of Integer)()
                Dim totale As Integer = numeri.Count
                Dim memoria As Dictionary(Of String, DenseTensor(Of Single)) = MemoriaVuota()
                Dim precedenti As IDisposableReadOnlyCollection(Of DisposableNamedOnnxValue) = Nothing
                Dim ingresso As Single() = incorporati
                Dim lunghezza As Integer = numeri.Count
                Dim posPasso As Long() = posizioni
                Try
                    For passo As Integer = 1 To massimoParole
                        Dim ingressi As List(Of NamedOnnxValue) = IngressiDecodificatore(ingresso, lunghezza, totale, posPasso, memoria)
                        Dim risultati As IDisposableReadOnlyCollection(Of DisposableNamedOnnxValue) = _decodificatore.Run(ingressi)
                        If precedenti IsNot Nothing Then precedenti.Dispose()
                        precedenti = risultati
                        Dim prossimo As Integer = -1
                        Dim nuovaMemoria As New Dictionary(Of String, DenseTensor(Of Single))()
                        For Each valore As DisposableNamedOnnxValue In risultati
                            Dim nome As String = valore.Name
                            If nome.IndexOf("logits", StringComparison.OrdinalIgnoreCase) >= 0 Then
                                prossimo = ScegliParola(valore.AsTensor(Of Single)().ToArray(), lunghezza, risposta)
                            ElseIf nome.StartsWith("present.", StringComparison.OrdinalIgnoreCase) Then
                                Dim tensore As Tensor(Of Single) = valore.AsTensor(Of Single)()
                                Dim denso As DenseTensor(Of Single) = TryCast(tensore, DenseTensor(Of Single))
                                If denso Is Nothing Then denso = tensore.ToDenseTensor()
                                nuovaMemoria("past_key_values." & nome.Substring(8)) = denso
                            ElseIf nome.StartsWith("past_key_values.", StringComparison.OrdinalIgnoreCase) Then
                                Dim tensore As Tensor(Of Single) = valore.AsTensor(Of Single)()
                                Dim denso As DenseTensor(Of Single) = TryCast(tensore, DenseTensor(Of Single))
                                If denso Is Nothing Then denso = tensore.ToDenseTensor()
                                nuovaMemoria(nome) = denso
                            End If
                        Next
                        If nuovaMemoria.Count > 0 Then memoria = nuovaMemoria
                        If prossimo < 0 OrElse prossimo = fineTurno OrElse prossimo = fineTesto Then Exit For
                        risposta.Add(prossimo)
                        ingresso = Incorpora(New List(Of Integer) From {prossimo})
                        lunghezza = 1
                        Dim nextPos As Long = totale
                        posPasso = New Long() {nextPos, nextPos, nextPos}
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
            log.ScriviLog("DescrittoreQwen.Chiedi: " & ex.ToString())
            Throw
        End Try
    End Function

    Private Shared Function CodificaVisione(valori As Single(), nRiquadri As Integer, grigliaH As Integer, grigliaW As Integer) As Single()
        Dim rigaPatch As Integer = 3 * Temporale * Patch * Patch
        Dim ingressi As New List(Of NamedOnnxValue)()
        Dim nomePixel As String = NomeIngresso(_visione, "pixel")
        Dim nomeGriglia As String = NomeIngresso(_visione, "grid", "thw", "spatial")
        ingressi.Add(NamedOnnxValue.CreateFromTensor(nomePixel, New DenseTensor(Of Single)(valori, New Integer() {nRiquadri, rigaPatch})))
        If nomeGriglia <> "" AndAlso Not String.Equals(nomeGriglia, nomePixel, StringComparison.OrdinalIgnoreCase) Then
            Dim g As Long() = {1, grigliaH, grigliaW}
            ingressi.Add(NamedOnnxValue.CreateFromTensor(nomeGriglia, New DenseTensor(Of Long)(g, New Integer() {1, 3})))
        End If
        Using r = _visione.Run(ingressi)
            Dim migliore As Single() = Nothing
            For Each o As DisposableNamedOnnxValue In r
                Dim t As Tensor(Of Single) = o.AsTensor(Of Single)()
                If t Is Nothing Then Continue For
                Dim arr As Single() = t.ToArray()
                If migliore Is Nothing OrElse arr.Length >= migliore.Length Then migliore = arr
            Next
            If migliore Is Nothing Then Throw New InvalidOperationException("Il codificatore delle immagini non ha restituito vettori.")
            Return migliore
        End Using
    End Function

    Private Shared Function Incorpora(numeri As List(Of Integer)) As Single()
        Dim ids As Long() = numeri.Select(Function(n) CLng(n)).ToArray()
        Dim nome As String = NomeIngresso(_parole, "input_ids", "ids")
        Using r = _parole.Run(New List(Of NamedOnnxValue) From {NamedOnnxValue.CreateFromTensor(nome, New DenseTensor(Of Long)(ids, New Integer() {1, ids.Length}))})
            Return r.First().AsTensor(Of Single)().ToArray()
        End Using
    End Function

    Private Shared Function MemoriaVuota() As Dictionary(Of String, DenseTensor(Of Single))
        Dim memoria As New Dictionary(Of String, DenseTensor(Of Single))()
        For Each nome As String In _decodificatore.InputMetadata.Keys
            If nome.IndexOf("past", StringComparison.OrdinalIgnoreCase) < 0 Then Continue For
            memoria(nome) = New DenseTensor(Of Single)(New Single() {}, New Integer() {1, TesteChiave, 0, DimensioneTesta})
        Next
        If memoria.Count = 0 Then
            For s As Integer = 0 To Strati - 1
                For Each k As String In {"key", "value"}
                    memoria("past_key_values." & s.ToString() & "." & k) = New DenseTensor(Of Single)(New Single() {}, New Integer() {1, TesteChiave, 0, DimensioneTesta})
                Next
            Next
        End If
        Return memoria
    End Function

    Private Shared Function IngressiDecodificatore(ingresso As Single(), lunghezza As Integer, totale As Integer, posizioni As Long(), memoria As Dictionary(Of String, DenseTensor(Of Single))) As List(Of NamedOnnxValue)
        Dim dimEmb As Integer = ingresso.Length \ Math.Max(1, lunghezza)
        Dim elenco As New List(Of NamedOnnxValue)()
        For Each nome As String In _decodificatore.InputMetadata.Keys
            Dim basso As String = nome.ToLowerInvariant()
            If basso.Contains("inputs_embed") OrElse basso.Contains("input_embed") Then
                elenco.Add(NamedOnnxValue.CreateFromTensor(nome, New DenseTensor(Of Single)(ingresso, New Integer() {1, lunghezza, dimEmb})))
            ElseIf basso.Contains("attention_mask") Then
                elenco.Add(NamedOnnxValue.CreateFromTensor(nome, New DenseTensor(Of Long)(Enumerable.Repeat(1L, totale).ToArray(), New Integer() {1, totale})))
            ElseIf basso.Contains("position_ids") Then
                Dim meta = _decodificatore.InputMetadata(nome)
                If meta.Dimensions.Length = 3 AndAlso meta.Dimensions(0) = 3 Then
                    Dim lungPos As Integer = posizioni.Length \ 3
                    If lungPos <> lunghezza Then
                        Dim p(3 * lunghezza - 1) As Long
                        For i As Integer = 0 To lunghezza - 1
                            Dim v As Long = If(i < posizioni.Length, posizioni(Math.Min(i, posizioni.Length - 1)), posizioni(posizioni.Length - 1))
                            p(i) = v : p(lunghezza + i) = v : p(2 * lunghezza + i) = v
                        Next
                        elenco.Add(NamedOnnxValue.CreateFromTensor(nome, New DenseTensor(Of Long)(p, New Integer() {3, 1, lunghezza})))
                    Else
                        elenco.Add(NamedOnnxValue.CreateFromTensor(nome, New DenseTensor(Of Long)(posizioni, New Integer() {3, 1, lungPos})))
                    End If
                Else
                    Dim seq As Long() = If(posizioni.Length = lunghezza, posizioni, Enumerable.Range(0, lunghezza).Select(Function(i) posizioni(Math.Min(i, posizioni.Length - 1))).ToArray())
                    elenco.Add(NamedOnnxValue.CreateFromTensor(nome, New DenseTensor(Of Long)(seq, New Integer() {1, lunghezza})))
                End If
            ElseIf memoria.ContainsKey(nome) Then
                elenco.Add(NamedOnnxValue.CreateFromTensor(nome, memoria(nome)))
            End If
        Next
        Return elenco
    End Function

    ''' <summary>Le tre coordinate di posizione di Qwen (tempo, riga, colonna) per ogni simbolo, con la griglia dell'immagine al posto dei segnaposto.</summary>
    Private Shared Function PosizioniMrope(numeri As List(Of Integer), idImmagine As Integer, grigliaH As Integer, grigliaW As Integer) As Long()
        Dim n As Integer = numeri.Count
        Dim t(n - 1) As Long
        Dim h(n - 1) As Long
        Dim w(n - 1) As Long
        Dim llm As Long = 0
        Dim gh As Integer = Math.Max(1, grigliaH \ Unione)
        Dim gw As Integer = Math.Max(1, grigliaW \ Unione)
        Dim i As Integer = 0
        While i < n
            If numeri(i) = idImmagine Then
                Dim k As Integer = 0
                While i < n AndAlso numeri(i) = idImmagine
                    Dim riga As Integer = k \ gw
                    Dim col As Integer = k Mod gw
                    t(i) = llm
                    h(i) = llm + riga
                    w(i) = llm + col
                    k += 1
                    i += 1
                End While
                llm += Math.Max(gh, gw)
            Else
                t(i) = llm
                h(i) = llm
                w(i) = llm
                llm += 1
                i += 1
            End If
        End While
        Dim tutte(3 * n - 1) As Long
        Array.Copy(t, 0, tutte, 0, n)
        Array.Copy(h, 0, tutte, n, n)
        Array.Copy(w, 0, tutte, 2 * n, n)
        Return tutte
    End Function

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
