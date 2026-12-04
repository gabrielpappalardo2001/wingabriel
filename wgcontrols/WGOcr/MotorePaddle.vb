Imports System.Drawing
Imports System.IO
Imports System.Net
Imports System.Runtime.InteropServices
Imports System.Text
Imports System.Threading
Imports System.Windows.Forms
Imports Microsoft.ML.OnnxRuntime
Imports Microsoft.ML.OnnxRuntime.Tensors

''' <summary>
''' Il riconoscimento dei caratteri con i modelli di PaddleOCR eseguiti da ONNX Runtime, tutto sul computer: raddrizza la pagina, trova le
''' righe di testo (rilevamento DB), le legge (riconoscimento CTC), riconosce l'impaginazione (titoli, paragrafi, tabelle) e ricostruisce le
''' tabelle con righe, colonne e celle unite (SLANet). I modelli restano caricati per qualche minuto dopo l'uso e poi si liberano.
''' </summary>
Friend NotInheritable Class MotorePaddle

    Private Shared ReadOnly log As New wgcontrols.Logger()
    Private Shared ReadOnly _blocco As New Object()

    Private Shared _rilevamento As InferenceSession
    Private Shared _riconoscimento As InferenceSession
    Private Shared _orientamento As InferenceSession
    Private Shared _impaginazione As InferenceSession
    Private Shared _tabelle As InferenceSession
    Private Shared _dizionario As List(Of String)
    Private Shared _conSpazio As Boolean
    Private Shared _classiRiconoscimento As Integer
    Private Shared _altezzaRiga As Integer = 48
    Private Shared _etichette As List(Of String)
    Private Shared _simboliTabelle As List(Of String)
    Private Shared _timerRilascio As System.Threading.Timer
    Private Shared _runtimeCaricato As Boolean

    ' Rilevamento (valori di PP-OCRv6_small_det).
    Private Const SogliaPunto As Single = 0.2F
    Private Const SogliaRiquadro As Double = 0.45
    Private Const RapportoAllargamento As Double = 1.4
    Private Const MassimoRiquadri As Integer = 3000
    Private Const LatoMinimoRiquadro As Double = 3
    Private Const LatoMassimoRilevamento As Integer = 2400
    Private Const LatoMinimoRilevamento As Integer = 960
    ' Riconoscimento.
    Private Const FiduciaMinima As Double = 0.5
    Private Const RigheInsieme As Integer = 8
    Private Const LarghezzaMassimaRiga As Integer = 3200
    ' Impaginazione e tabelle.
    Private Const LatoImpaginazione As Integer = 800
    Private Const SogliaImpaginazione As Double = 0.5
    Private Const LatoTabella As Integer = 488
    ' Dopo quanto tempo senza riconoscimenti si liberano i modelli (la memoria serve al resto del programma).
    Private Const MillisecondiPrimaDelRilascio As Integer = 180000

    Private Shared ReadOnly EtichettePredefinite As String() = {"paragraph_title", "image", "text", "number", "abstract", "content", "figure_title",
        "formula", "table", "reference", "doc_title", "footnote", "header", "algorithm", "footer", "seal", "chart", "formula_number", "aside_text",
        "reference_content"}

    <DllImport("kernel32.dll", CharSet:=CharSet.Unicode, SetLastError:=True)>
    Private Shared Function LoadLibraryEx(nomeFile As String, hFile As IntPtr, flags As UInteger) As IntPtr
    End Function

    Private Sub New()
    End Sub

#Region "Modelli"

    ''' <summary>La libreria nativa di ONNX Runtime del programma (non quella di Windows, più vecchia).</summary>
    Private Shared Sub CaricaRuntime()
        Try
            If _runtimeCaricato Then Return
            Dim arch As String = If(Environment.Is64BitProcess, "win-x64", "win-x86")
            Dim candidati As New List(Of String)()
            For Each base As String In {Application.StartupPath, AppDomain.CurrentDomain.BaseDirectory.TrimEnd("\"c)}
                candidati.Add(base)
                candidati.Add(Path.Combine(base, "runtimes", arch, "native"))
            Next
            For Each c As String In candidati
                Dim p As String = Path.Combine(c, "onnxruntime.dll")
                If File.Exists(p) Then
                    LoadLibraryEx(p, IntPtr.Zero, &H8UI)
                    Exit For
                End If
            Next
            _runtimeCaricato = True
        Catch ex As Exception
            log.ScriviLog("MotorePaddle.CaricaRuntime: " & ex.Message)
        End Try
    End Sub

    Private Shared Function NuovaSessione(nomeFile As String) As InferenceSession
        Try
            CaricaRuntime()
            Dim opzioni As New SessionOptions()
            opzioni.GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_ALL
            opzioni.IntraOpNumThreads = Math.Max(1, Math.Min(6, Environment.ProcessorCount - 1))
            opzioni.LogSeverityLevel = OrtLoggingLevel.ORT_LOGGING_LEVEL_ERROR
            Return New InferenceSession(ModelliPaddle.Percorso(nomeFile), opzioni)
        Catch ex As Exception
            log.ScriviLog("MotorePaddle.NuovaSessione " & nomeFile & ": " & ex.ToString())
            Throw
        End Try
    End Function

    Private Shared Sub AssicuraModelli()
        SyncLock _blocco
            Try
                If _timerRilascio IsNot Nothing Then _timerRilascio.Change(Timeout.Infinite, Timeout.Infinite)
                If _rilevamento Is Nothing Then _rilevamento = NuovaSessione(ModelliPaddle.FileRilevamento)
                If _riconoscimento Is Nothing Then
                    _riconoscimento = NuovaSessione(ModelliPaddle.FileRiconoscimento)
                    Dim nomeUscita As String = _riconoscimento.OutputMetadata.Keys.First()
                    Dim dimensioniUscita As Integer() = _riconoscimento.OutputMetadata(nomeUscita).Dimensions
                    _classiRiconoscimento = dimensioniUscita(dimensioniUscita.Length - 1)
                    Dim nomeIngresso As String = _riconoscimento.InputMetadata.Keys.First()
                    Dim dimensioniIngresso As Integer() = _riconoscimento.InputMetadata(nomeIngresso).Dimensions
                    _altezzaRiga = If(dimensioniIngresso.Length = 4 AndAlso dimensioniIngresso(2) > 0, dimensioniIngresso(2), 48)
                    _dizionario = ModelliPaddle.LeggiElencoYaml(ModelliPaddle.Percorso(ModelliPaddle.FileDizionario), "character_dict")
                    _conSpazio = (_classiRiconoscimento = _dizionario.Count + 2)
                    If Not _conSpazio AndAlso _classiRiconoscimento <> _dizionario.Count + 1 Then
                        log.ScriviLog("MotorePaddle.AssicuraModelli: il dizionario ha " & _dizionario.Count.ToString() & " caratteri e il modello " & _classiRiconoscimento.ToString() & " classi")
                    End If
                End If
                If _orientamento Is Nothing Then _orientamento = NuovaSessione(ModelliPaddle.FileOrientamento)
                If _impaginazione Is Nothing Then
                    _impaginazione = NuovaSessione(ModelliPaddle.FileImpaginazione)
                    _etichette = ModelliPaddle.LeggiElencoYaml(ModelliPaddle.Percorso(ModelliPaddle.FileEtichetteImpaginazione), "label_list")
                    If _etichette.Count = 0 Then _etichette = EtichettePredefinite.ToList()
                End If
                If _tabelle Is Nothing Then
                    _tabelle = NuovaSessione(ModelliPaddle.FileTabelle)
                    Dim simboli As List(Of String) = ModelliPaddle.LeggiElencoYaml(ModelliPaddle.Percorso(ModelliPaddle.FileDizionarioTabelle), "character_dict")
                    ' merge_no_span_structure: la cella semplice è un simbolo solo, "<td></td>"
                    If Not simboli.Contains("<td></td>") Then simboli.Add("<td></td>")
                    simboli.Remove("<td>")
                    simboli.Insert(0, "sos")
                    simboli.Add("eos")
                    _simboliTabelle = simboli
                End If
            Catch ex As Exception
                log.ScriviLog("MotorePaddle.AssicuraModelli: " & ex.ToString())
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
            log.ScriviLog("MotorePaddle.ProgrammaRilascio: " & ex.Message)
        End Try
    End Sub

    ''' <summary>Libera i modelli caricati (dopo qualche minuto senza uso, o quando sono stati scaricati di nuovo).</summary>
    Public Shared Sub Azzera()
        Try
            SyncLock _blocco
                For Each s As InferenceSession In {_rilevamento, _riconoscimento, _orientamento, _impaginazione, _tabelle}
                    Try
                        If s IsNot Nothing Then s.Dispose()
                    Catch exChiusura As Exception
                        log.ScriviLog("MotorePaddle.Azzera (chiusura): " & exChiusura.Message)
                    End Try
                Next
                _rilevamento = Nothing
                _riconoscimento = Nothing
                _orientamento = Nothing
                _impaginazione = Nothing
                _tabelle = Nothing
            End SyncLock
        Catch ex As Exception
            log.ScriviLog("MotorePaddle.Azzera: " & ex.Message)
        End Try
    End Sub

#End Region

#Region "Pagina"

    ''' <summary>
    ''' Riconosce una pagina e restituisce i suoi elementi nell'ordine di lettura. fase riceve le cose che stanno succedendo, da leggere
    ''' all'utente; prefisso è aggiunto davanti (per esempio "Pagina 2 di 3: ").
    ''' </summary>
    Public Shared Function RiconosciPagina(pagina As ImmagineOcr, fase As Action(Of String), prefisso As String) As List(Of ElementoOcr)
        Try
            AssicuraModelli()
            Try
                Dim riporta As Action(Of String) = Sub(testo As String)
                                                       If fase IsNot Nothing Then fase(CLSOcr.ConPrefisso(prefisso, testo))
                                                   End Sub

                riporta(TestiOcr.FaseRaddrizzo)
                Dim angolo As Integer = Orientamento(pagina)
                If angolo <> 0 Then pagina = pagina.RuotaAntiorario(angolo)

                riporta(TestiOcr.FaseCercoRighe)
                Dim quadrilateri As List(Of PointF()) = Rileva(pagina)
                If quadrilateri.Count = 0 Then Return New List(Of ElementoOcr)()

                riporta(If(quadrilateri.Count = 1, TestiOcr.FaseLeggoRiga, TestiOcr.Componi(TestiOcr.FaseLeggoRighe, "numero", quadrilateri.Count.ToString())))
                Dim righe As List(Of RigaOcr) = Leggi(pagina, quadrilateri)
                If righe.Count = 0 Then Return New List(Of ElementoOcr)()

                riporta(TestiOcr.FaseTitoliTabelle)
                Dim blocchi As List(Of BloccoOcr) = Impaginazione(pagina)

                Dim tabelle As List(Of BloccoOcr) = blocchi.Where(Function(b) b.ETabella).ToList()
                For i As Integer = 0 To tabelle.Count - 1
                    riporta(If(tabelle.Count = 1, TestiOcr.FaseTabella, TestiOcr.Componi(TestiOcr.FaseTabellaDi, "numero", (i + 1).ToString(), "totale", tabelle.Count.ToString())))
                    RicostruisciTabella(pagina, tabelle(i), righe)
                Next

                Return OrdineLettura.Componi(righe, blocchi, pagina.Larghezza, pagina.Altezza)
            Finally
                ProgrammaRilascio()
            End Try
        Catch ex As Exception
            log.ScriviLog("MotorePaddle.RiconosciPagina: " & ex.ToString())
            Throw
        End Try
    End Function

#End Region

#Region "Orientamento"

    ''' <summary>Di quanti gradi va girata la pagina in senso antiorario per raddrizzarla (0, 90, 180 o 270).</summary>
    Private Shared Function Orientamento(pagina As ImmagineOcr) As Integer
        Try
            Dim corto As Integer = Math.Min(pagina.Larghezza, pagina.Altezza)
            Dim scala As Double = 256.0 / corto
            Dim w As Integer = Math.Max(224, CInt(Math.Round(pagina.Larghezza * scala)))
            Dim h As Integer = Math.Max(224, CInt(Math.Round(pagina.Altezza * scala)))
            Dim ridotta As ImmagineOcr = pagina.Ridimensiona(w, h)
            Dim ritagliata As ImmagineOcr = ridotta.Ritaglia((w - 224) \ 2, (h - 224) \ 2, 224, 224)
            Dim piano As Integer = 224 * 224
            Dim dati(3 * piano - 1) As Single
            For i As Integer = 0 To piano - 1
                Dim b As Single = ritagliata.Dati(i * 3)
                Dim g As Single = ritagliata.Dati(i * 3 + 1)
                Dim r As Single = ritagliata.Dati(i * 3 + 2)
                dati(i) = (r / 255.0F - 0.485F) / 0.229F
                dati(piano + i) = (g / 255.0F - 0.456F) / 0.224F
                dati(2 * piano + i) = (b / 255.0F - 0.406F) / 0.225F
            Next
            Dim nome As String = _orientamento.InputMetadata.Keys.First()
            Dim uscita As Single()
            Using r = _orientamento.Run(New List(Of NamedOnnxValue) From {NamedOnnxValue.CreateFromTensor(nome, New DenseTensor(Of Single)(dati, New Integer() {1, 3, 224, 224}))})
                uscita = r.First().AsTensor(Of Single)().ToArray()
            End Using
            If uscita.Length < 4 Then Return 0
            Dim migliore As Integer = 0
            For i As Integer = 1 To 3
                If uscita(i) > uscita(migliore) Then migliore = i
            Next
            Dim probabilita As Double = Probabilita4(uscita, migliore)
            If migliore = 0 OrElse probabilita < 0.6 Then Return 0
            Return migliore * 90
        Catch ex As Exception
            log.ScriviLog("MotorePaddle.Orientamento: " & ex.ToString())
            Return 0
        End Try
    End Function

    ' L'uscita può essere già una probabilità o no: se la somma non è circa 1 si applica la softmax.
    Private Shared Function Probabilita4(valori As Single(), indice As Integer) As Double
        Dim somma As Double = 0
        For i As Integer = 0 To 3
            somma += valori(i)
        Next
        If Math.Abs(somma - 1) < 0.01 AndAlso valori.Take(4).All(Function(v) v >= 0) Then Return valori(indice)
        Dim massimo As Double = valori.Take(4).Max()
        Dim esponenti As Double() = valori.Take(4).Select(Function(v) Math.Exp(v - massimo)).ToArray()
        Return esponenti(indice) / esponenti.Sum()
    End Function

#End Region

#Region "Rilevamento"

    Private Shared Function Rileva(pagina As ImmagineOcr) As List(Of PointF())
        Dim risultato As New List(Of PointF())()
        Try
            Dim lato As Integer = Math.Max(pagina.Larghezza, pagina.Altezza)
            Dim scala As Double = 1
            If lato > LatoMassimoRilevamento Then
                scala = LatoMassimoRilevamento / lato
            ElseIf lato < LatoMinimoRilevamento Then
                scala = Math.Min(3.0, LatoMinimoRilevamento / lato)
            End If
            Dim w As Integer = Math.Max(32, CInt(Math.Round(pagina.Larghezza * scala / 32.0)) * 32)
            Dim h As Integer = Math.Max(32, CInt(Math.Round(pagina.Altezza * scala / 32.0)) * 32)
            Dim ridotta As ImmagineOcr = pagina.Ridimensiona(w, h)
            Dim piano As Integer = w * h
            Dim dati(3 * piano - 1) As Single
            For i As Integer = 0 To piano - 1
                dati(i) = (ridotta.Dati(i * 3) / 255.0F - 0.485F) / 0.229F
                dati(piano + i) = (ridotta.Dati(i * 3 + 1) / 255.0F - 0.456F) / 0.224F
                dati(2 * piano + i) = (ridotta.Dati(i * 3 + 2) / 255.0F - 0.406F) / 0.225F
            Next
            Dim nome As String = _rilevamento.InputMetadata.Keys.First()
            Dim mappa As Single()
            Using r = _rilevamento.Run(New List(Of NamedOnnxValue) From {NamedOnnxValue.CreateFromTensor(nome, New DenseTensor(Of Single)(dati, New Integer() {1, 3, h, w}))})
                mappa = r.First().AsTensor(Of Single)().ToArray()
            End Using
            If mappa.Length < piano Then Return risultato
            Dim fx As Single = CSng(pagina.Larghezza / w)
            Dim fy As Single = CSng(pagina.Altezza / h)
            For Each vertici As PointF() In RiquadriDallaMappa(mappa, w, h)
                Dim scalati(3) As PointF
                For i As Integer = 0 To 3
                    scalati(i) = New PointF(Math.Max(0, Math.Min(pagina.Larghezza - 1, vertici(i).X * fx)), Math.Max(0, Math.Min(pagina.Altezza - 1, vertici(i).Y * fy)))
                Next
                risultato.Add(GeometriaOcr.OrdinaVertici(scalati))
            Next
            OrdinaRighe(risultato)
        Catch ex As Exception
            log.ScriviLog("MotorePaddle.Rileva: " & ex.ToString())
            Throw
        End Try
        Return risultato
    End Function

    ''' <summary>
    ''' Le zone di testo della mappa (DBPostProcess): componenti connesse sopra la soglia, rettangolo minimo del loro contorno, punteggio medio,
    ''' allargamento.
    ''' </summary>
    Private Shared Function RiquadriDallaMappa(mappa As Single(), w As Integer, h As Integer) As List(Of PointF())
        Dim risultato As New List(Of PointF())()
        Try
            Dim etichette(w * h - 1) As Integer
            Dim pila As New Stack(Of Integer)()
            Dim prossima As Integer = 0
            For inizio As Integer = 0 To w * h - 1
                If etichette(inizio) <> 0 OrElse mappa(inizio) <= SogliaPunto Then Continue For
                prossima += 1
                Dim pixel As New List(Of Integer)()
                Dim somma As Double = 0
                etichette(inizio) = prossima
                pila.Push(inizio)
                While pila.Count > 0
                    Dim p As Integer = pila.Pop()
                    pixel.Add(p)
                    somma += mappa(p)
                    Dim px As Integer = p Mod w
                    Dim py As Integer = p \ w
                    For dy As Integer = -1 To 1
                        Dim ny As Integer = py + dy
                        If ny < 0 OrElse ny >= h Then Continue For
                        For dx As Integer = -1 To 1
                            If dx = 0 AndAlso dy = 0 Then Continue For
                            Dim nx As Integer = px + dx
                            If nx < 0 OrElse nx >= w Then Continue For
                            Dim q As Integer = ny * w + nx
                            If etichette(q) = 0 AndAlso mappa(q) > SogliaPunto Then
                                etichette(q) = prossima
                                pila.Push(q)
                            End If
                        Next
                    Next
                End While
                If pixel.Count < 4 Then Continue For
                Dim punteggio As Double = somma / pixel.Count
                If punteggio < SogliaRiquadro Then Continue For
                ' il contorno: i punti con almeno un vicino fuori dalla componente
                Dim contorno As New List(Of Point)()
                For Each p As Integer In pixel
                    Dim px As Integer = p Mod w
                    Dim py As Integer = p \ w
                    If px = 0 OrElse py = 0 OrElse px = w - 1 OrElse py = h - 1 OrElse
                       etichette(p - 1) <> prossima OrElse etichette(p + 1) <> prossima OrElse etichette(p - w) <> prossima OrElse etichette(p + w) <> prossima Then
                        contorno.Add(New Point(px, py))
                    End If
                Next
                Dim rettangolo As GeometriaOcr.RettangoloRuotato = GeometriaOcr.RettangoloMinimo(GeometriaOcr.Inviluppo(contorno))
                If rettangolo.LatoCorto < LatoMinimoRiquadro Then Continue For
                Dim allargato As GeometriaOcr.RettangoloRuotato = GeometriaOcr.Allarga(rettangolo, RapportoAllargamento)
                If allargato.LatoCorto < LatoMinimoRiquadro + 2 Then Continue For
                risultato.Add(allargato.Vertici())
                If risultato.Count >= MassimoRiquadri Then Exit For
            Next
        Catch ex As Exception
            log.ScriviLog("MotorePaddle.RiquadriDallaMappa: " & ex.ToString())
            Throw
        End Try
        Return risultato
    End Function

    ''' <summary>Dall'alto in basso e da sinistra a destra, con la tolleranza di PaddleOCR per le righe quasi alla stessa altezza.</summary>
    Private Shared Sub OrdinaRighe(quadrilateri As List(Of PointF()))
        Try
            quadrilateri.Sort(Function(a, b)
                                  Dim c As Integer = a(0).Y.CompareTo(b(0).Y)
                                  If c <> 0 Then Return c
                                  Return a(0).X.CompareTo(b(0).X)
                              End Function)
            For i As Integer = 0 To quadrilateri.Count - 2
                For j As Integer = i To 0 Step -1
                    If Math.Abs(quadrilateri(j + 1)(0).Y - quadrilateri(j)(0).Y) < 10 AndAlso quadrilateri(j + 1)(0).X < quadrilateri(j)(0).X Then
                        Dim scambio As PointF() = quadrilateri(j)
                        quadrilateri(j) = quadrilateri(j + 1)
                        quadrilateri(j + 1) = scambio
                    Else
                        Exit For
                    End If
                Next
            Next
        Catch ex As Exception
            log.ScriviLog("MotorePaddle.OrdinaRighe: " & ex.Message)
        End Try
    End Sub

#End Region

#Region "Riconoscimento"

    Private Shared Function Leggi(pagina As ImmagineOcr, quadrilateri As List(Of PointF())) As List(Of RigaOcr)
        Dim risultato As New List(Of RigaOcr)()
        Try
            Dim ritagli As New List(Of ImmagineOcr)()
            For Each q As PointF() In quadrilateri
                ritagli.Add(pagina.RitagliaRiga(q))
            Next
            Dim testi(quadrilateri.Count - 1) As String
            Dim fiducie(quadrilateri.Count - 1) As Double
            Dim ordine As List(Of Integer) = Enumerable.Range(0, ritagli.Count).OrderBy(Function(i) ritagli(i).Larghezza / CDbl(ritagli(i).Altezza)).ToList()
            Dim nome As String = _riconoscimento.InputMetadata.Keys.First()
            Dim hRiga As Integer = _altezzaRiga
            For inizio As Integer = 0 To ordine.Count - 1 Step RigheInsieme
                Dim gruppo As List(Of Integer) = ordine.Skip(inizio).Take(RigheInsieme).ToList()
                Dim rapportoMassimo As Double = 320.0 / 48.0
                For Each i As Integer In gruppo
                    rapportoMassimo = Math.Max(rapportoMassimo, ritagli(i).Larghezza / CDbl(ritagli(i).Altezza))
                Next
                Dim larghezzaIngresso As Integer = Math.Min(LarghezzaMassimaRiga, CInt(Math.Ceiling(hRiga * rapportoMassimo)))
                Dim piano As Integer = hRiga * larghezzaIngresso
                Dim dati(gruppo.Count * 3 * piano - 1) As Single
                For n As Integer = 0 To gruppo.Count - 1
                    Dim ritaglio As ImmagineOcr = ritagli(gruppo(n))
                    Dim larghezzaRiga As Integer = Math.Max(1, Math.Min(larghezzaIngresso, CInt(Math.Ceiling(hRiga * ritaglio.Larghezza / CDbl(ritaglio.Altezza)))))
                    Dim ridotta As ImmagineOcr = ritaglio.Ridimensiona(larghezzaRiga, hRiga)
                    Dim baseImmagine As Integer = n * 3 * piano
                    For y As Integer = 0 To hRiga - 1
                        For x As Integer = 0 To larghezzaRiga - 1
                            Dim s As Integer = (y * larghezzaRiga + x) * 3
                            Dim d As Integer = y * larghezzaIngresso + x
                            dati(baseImmagine + d) = (ridotta.Dati(s) / 255.0F - 0.5F) / 0.5F
                            dati(baseImmagine + piano + d) = (ridotta.Dati(s + 1) / 255.0F - 0.5F) / 0.5F
                            dati(baseImmagine + 2 * piano + d) = (ridotta.Dati(s + 2) / 255.0F - 0.5F) / 0.5F
                        Next
                    Next
                Next
                Dim uscita As Single()
                Using r = _riconoscimento.Run(New List(Of NamedOnnxValue) From {NamedOnnxValue.CreateFromTensor(nome, New DenseTensor(Of Single)(dati, New Integer() {gruppo.Count, 3, hRiga, larghezzaIngresso}))})
                    uscita = r.First().AsTensor(Of Single)().ToArray()
                End Using
                Dim classi As Integer = _classiRiconoscimento
                If classi <= 0 Then Continue For
                Dim passi As Integer = uscita.Length \ (gruppo.Count * classi)
                For n As Integer = 0 To gruppo.Count - 1
                    Dim fiducia As Double = 0
                    testi(gruppo(n)) = DecodificaCtc(uscita, n * passi * classi, passi, classi, fiducia)
                    fiducie(gruppo(n)) = fiducia
                Next
            Next
            For i As Integer = 0 To quadrilateri.Count - 1
                Dim testo As String = If(testi(i), "").Trim()
                If testo = "" OrElse fiducie(i) < FiduciaMinima Then Continue For
                risultato.Add(New RigaOcr With {.Punti = quadrilateri(i), .Riquadro = GeometriaOcr.Contenitore(quadrilateri(i)), .Testo = testo, .Fiducia = fiducie(i)})
            Next
        Catch ex As Exception
            log.ScriviLog("MotorePaddle.Leggi: " & ex.ToString())
            Throw
        End Try
        Return risultato
    End Function

    ''' <summary>Decodifica CTC "greedy": il carattere più probabile a ogni passo, senza ripetizioni consecutive e senza il simbolo vuoto (0).</summary>
    Private Shared Function DecodificaCtc(uscita As Single(), inizio As Integer, passi As Integer, classi As Integer, ByRef fiducia As Double) As String
        Dim sb As New StringBuilder()
        Dim precedente As Integer = -1
        Dim somma As Double = 0
        Dim conteggio As Integer = 0
        For t As Integer = 0 To passi - 1
            Dim baseRiga As Integer = inizio + t * classi
            Dim migliore As Integer = 0
            Dim valore As Single = uscita(baseRiga)
            For c As Integer = 1 To classi - 1
                If uscita(baseRiga + c) > valore Then
                    valore = uscita(baseRiga + c)
                    migliore = c
                End If
            Next
            If migliore <> 0 AndAlso migliore <> precedente Then
                Dim indice As Integer = migliore - 1
                If indice < _dizionario.Count Then
                    sb.Append(_dizionario(indice))
                ElseIf _conSpazio Then
                    sb.Append(" "c)
                End If
                somma += valore
                conteggio += 1
            End If
            precedente = migliore
        Next
        fiducia = If(conteggio > 0, somma / conteggio, 0)
        Return sb.ToString()
    End Function

#End Region

#Region "Impaginazione"

    Private Shared Function Impaginazione(pagina As ImmagineOcr) As List(Of BloccoOcr)
        Dim risultato As New List(Of BloccoOcr)()
        Try
            Dim ridotta As ImmagineOcr = pagina.Ridimensiona(LatoImpaginazione, LatoImpaginazione)
            Dim piano As Integer = LatoImpaginazione * LatoImpaginazione
            Dim dati(3 * piano - 1) As Single
            For i As Integer = 0 To piano - 1
                dati(i) = ridotta.Dati(i * 3 + 2) / 255.0F
                dati(piano + i) = ridotta.Dati(i * 3 + 1) / 255.0F
                dati(2 * piano + i) = ridotta.Dati(i * 3) / 255.0F
            Next
            Dim ingressi As New List(Of NamedOnnxValue)()
            For Each nome As String In _impaginazione.InputMetadata.Keys
                If nome.IndexOf("im_shape", StringComparison.OrdinalIgnoreCase) >= 0 Then
                    ingressi.Add(NamedOnnxValue.CreateFromTensor(nome, New DenseTensor(Of Single)(New Single() {LatoImpaginazione, LatoImpaginazione}, New Integer() {1, 2})))
                ElseIf nome.IndexOf("scale", StringComparison.OrdinalIgnoreCase) >= 0 Then
                    ingressi.Add(NamedOnnxValue.CreateFromTensor(nome, New DenseTensor(Of Single)(New Single() {CSng(LatoImpaginazione / pagina.Altezza), CSng(LatoImpaginazione / pagina.Larghezza)}, New Integer() {1, 2})))
                Else
                    ingressi.Add(NamedOnnxValue.CreateFromTensor(nome, New DenseTensor(Of Single)(dati, New Integer() {1, 3, LatoImpaginazione, LatoImpaginazione})))
                End If
            Next
            Dim riquadri As Single()
            Using r = _impaginazione.Run(ingressi)
                riquadri = r.First().AsTensor(Of Single)().ToArray()
            End Using
            Dim candidati As New List(Of BloccoOcr)()
            For i As Integer = 0 To riquadri.Length \ 6 - 1
                Dim classe As Integer = CInt(riquadri(i * 6))
                Dim punteggio As Double = riquadri(i * 6 + 1)
                If classe < 0 OrElse classe >= _etichette.Count OrElse punteggio < SogliaImpaginazione Then Continue For
                Dim x0 As Single = Math.Max(0, riquadri(i * 6 + 2))
                Dim y0 As Single = Math.Max(0, riquadri(i * 6 + 3))
                Dim x1 As Single = Math.Min(pagina.Larghezza, riquadri(i * 6 + 4))
                Dim y1 As Single = Math.Min(pagina.Altezza, riquadri(i * 6 + 5))
                If x1 - x0 < 4 OrElse y1 - y0 < 4 Then Continue For
                candidati.Add(New BloccoOcr With {.Tipo = _etichette(classe), .Punteggio = punteggio, .Riquadro = RectangleF.FromLTRB(x0, y0, x1, y1)})
            Next
            ' Zone doppie: resta quella più sicura.
            For Each c As BloccoOcr In candidati.OrderByDescending(Function(b) b.Punteggio)
                Dim doppia As Boolean = False
                For Each tenuta As BloccoOcr In risultato
                    If GeometriaOcr.SovrapposizioneSuUnione(c.Riquadro, tenuta.Riquadro) > 0.8 Then
                        doppia = True
                        Exit For
                    End If
                Next
                If Not doppia Then risultato.Add(c)
            Next
        Catch ex As Exception
            ' Senza impaginazione il testo si legge lo stesso, in un solo blocco.
            log.ScriviLog("MotorePaddle.Impaginazione: " & ex.ToString())
            risultato.Clear()
        End Try
        Return risultato
    End Function

#End Region

#Region "Tabelle"

    ''' <summary>
    ''' Ricostruisce la tabella del blocco con SLANet: la struttura HTML (righe, celle, celle unite) e il riquadro di ogni cella, poi mette in
    ''' ogni cella le righe di testo che le cadono sopra. Se non ci riesce il blocco resta senza tabella e il suo testo si legge come paragrafi.
    ''' </summary>
    Private Shared Sub RicostruisciTabella(pagina As ImmagineOcr, blocco As BloccoOcr, righe As List(Of RigaOcr))
        Try
            Dim margine As Integer = CInt(Math.Max(4, Math.Min(blocco.Riquadro.Width, blocco.Riquadro.Height) * 0.02))
            Dim rx As Integer = CInt(Math.Floor(blocco.Riquadro.Left)) - margine
            Dim ry As Integer = CInt(Math.Floor(blocco.Riquadro.Top)) - margine
            Dim ritaglio As ImmagineOcr = pagina.Ritaglia(rx, ry, CInt(Math.Ceiling(blocco.Riquadro.Width)) + 2 * margine, CInt(Math.Ceiling(blocco.Riquadro.Height)) + 2 * margine)
            rx = Math.Max(0, rx)
            ry = Math.Max(0, ry)
            Dim rapporto As Double = LatoTabella / CDbl(Math.Max(ritaglio.Larghezza, ritaglio.Altezza))
            Dim w As Integer = Math.Max(1, CInt(ritaglio.Larghezza * rapporto))
            Dim h As Integer = Math.Max(1, CInt(ritaglio.Altezza * rapporto))
            Dim ridotta As ImmagineOcr = ritaglio.Ridimensiona(w, h)
            Dim piano As Integer = LatoTabella * LatoTabella
            Dim dati(3 * piano - 1) As Single
            For y As Integer = 0 To h - 1
                For x As Integer = 0 To w - 1
                    Dim s As Integer = (y * w + x) * 3
                    Dim d As Integer = y * LatoTabella + x
                    dati(d) = (ridotta.Dati(s) / 255.0F - 0.485F) / 0.229F
                    dati(piano + d) = (ridotta.Dati(s + 1) / 255.0F - 0.456F) / 0.224F
                    dati(2 * piano + d) = (ridotta.Dati(s + 2) / 255.0F - 0.406F) / 0.225F
                Next
            Next
            Dim nome As String = _tabelle.InputMetadata.Keys.First()
            Dim posizioni As Single() = Nothing
            Dim struttura As Single() = Nothing
            Dim classi As Integer = 0
            Using r = _tabelle.Run(New List(Of NamedOnnxValue) From {NamedOnnxValue.CreateFromTensor(nome, New DenseTensor(Of Single)(dati, New Integer() {1, 3, LatoTabella, LatoTabella}))})
                For Each valore In r
                    Dim dimensioni As Integer() = _tabelle.OutputMetadata(valore.Name).Dimensions
                    Dim ultima As Integer = dimensioni(dimensioni.Length - 1)
                    If ultima = 8 Then
                        posizioni = valore.AsTensor(Of Single)().ToArray()
                    Else
                        struttura = valore.AsTensor(Of Single)().ToArray()
                        classi = ultima
                    End If
                Next
            End Using
            If posizioni Is Nothing OrElse struttura Is Nothing OrElse classi <= 0 Then Return
            If classi <> _simboliTabelle.Count Then
                log.ScriviLog("MotorePaddle.RicostruisciTabella: il modello ha " & classi.ToString() & " simboli e il dizionario " & _simboliTabelle.Count.ToString())
                Return
            End If
            Dim passi As Integer = struttura.Length \ classi
            Dim fine As Integer = _simboliTabelle.Count - 1
            Dim simboli As New List(Of String)()
            Dim celle As New List(Of RectangleF)()
            For t As Integer = 0 To passi - 1
                Dim migliore As Integer = 0
                Dim valoreMigliore As Single = struttura(t * classi)
                For c As Integer = 1 To classi - 1
                    If struttura(t * classi + c) > valoreMigliore Then
                        valoreMigliore = struttura(t * classi + c)
                        migliore = c
                    End If
                Next
                If t > 0 AndAlso migliore = fine Then Exit For
                If migliore = 0 OrElse migliore = fine Then Continue For
                Dim simbolo As String = _simboliTabelle(migliore)
                If simbolo = "<td></td>" OrElse simbolo = "<td" OrElse simbolo = "<td>" Then
                    ' I riquadri delle celle sono in proporzione al quadrato con il riempimento: il lato vale il lato più lungo del ritaglio.
                    Dim latoQuadrato As Single = Math.Max(ritaglio.Larghezza, ritaglio.Altezza)
                    Dim xs As New List(Of Single)()
                    Dim ys As New List(Of Single)()
                    For k As Integer = 0 To 3
                        xs.Add(rx + posizioni(t * 8 + k * 2) * latoQuadrato)
                        ys.Add(ry + posizioni(t * 8 + k * 2 + 1) * latoQuadrato)
                    Next
                    celle.Add(RectangleF.FromLTRB(xs.Min(), ys.Min(), xs.Max(), ys.Max()))
                End If
                simboli.Add(simbolo)
            Next
            If celle.Count = 0 Then Return
            ' Le righe di testo della tabella vanno nella cella più sovrapposta (a parità, la più vicina).
            Dim zona As RectangleF = RectangleF.Inflate(blocco.Riquadro, margine, margine)
            Dim testiCelle(celle.Count - 1) As List(Of RigaOcr)
            For Each riga As RigaOcr In righe
                If Not zona.Contains(riga.CentroX, riga.CentroY) Then Continue For
                Dim migliore As Integer = -1
                Dim miglioreSovrapposizione As Double = -1
                Dim miglioreDistanza As Double = Double.MaxValue
                For c As Integer = 0 To celle.Count - 1
                    Dim sovrapposizione As Double = GeometriaOcr.SovrapposizioneSuUnione(riga.Riquadro, celle(c))
                    Dim distanza As Double = Math.Abs(riga.Riquadro.Left - celle(c).Left) + Math.Abs(riga.Riquadro.Top - celle(c).Top) +
                                             Math.Abs(riga.Riquadro.Right - celle(c).Right) + Math.Abs(riga.Riquadro.Bottom - celle(c).Bottom)
                    If sovrapposizione > miglioreSovrapposizione + 0.000001 OrElse (Math.Abs(sovrapposizione - miglioreSovrapposizione) <= 0.000001 AndAlso distanza < miglioreDistanza) Then
                        migliore = c
                        miglioreSovrapposizione = sovrapposizione
                        miglioreDistanza = distanza
                    End If
                Next
                If migliore < 0 Then Continue For
                If testiCelle(migliore) Is Nothing Then testiCelle(migliore) = New List(Of RigaOcr)()
                testiCelle(migliore).Add(riga)
            Next
            Dim testoCella As Func(Of Integer, String) =
                Function(indice As Integer) As String
                    If indice < 0 OrElse indice >= testiCelle.Length OrElse testiCelle(indice) Is Nothing Then Return ""
                    Return String.Join(" ", OrdineLettura.RigheVisive(testiCelle(indice)).Select(Function(v) v.Testo))
                End Function
            Dim html As New StringBuilder("<table border=""1"">")
            Dim testo As New StringBuilder()
            Dim rigaTabella As New List(Of String)()
            Dim cella As Integer = 0
            Dim i As Integer = 0
            While i < simboli.Count
                Dim simbolo As String = simboli(i)
                If simbolo = "<td></td>" Then
                    Dim t As String = testoCella(cella)
                    html.Append("<td>").Append(WebUtility.HtmlEncode(t)).Append("</td>")
                    rigaTabella.Add(t)
                    cella += 1
                ElseIf simbolo = "<td" Then
                    html.Append("<td")
                    i += 1
                    While i < simboli.Count AndAlso simboli(i) <> ">"
                        If simboli(i).StartsWith(" ", StringComparison.Ordinal) Then html.Append(simboli(i))
                        i += 1
                    End While
                    Dim t As String = testoCella(cella)
                    html.Append(">").Append(WebUtility.HtmlEncode(t))
                    rigaTabella.Add(t)
                    cella += 1
                    If i + 1 >= simboli.Count OrElse simboli(i + 1) <> "</td>" Then html.Append("</td>")
                ElseIf simbolo = "<tr>" Then
                    rigaTabella.Clear()
                    html.Append(simbolo)
                ElseIf simbolo = "</tr>" Then
                    If rigaTabella.Count > 0 Then testo.AppendLine(String.Join(vbTab, rigaTabella))
                    rigaTabella.Clear()
                    html.Append(simbolo)
                Else
                    html.Append(simbolo)
                End If
                i += 1
            End While
            If rigaTabella.Count > 0 Then testo.AppendLine(String.Join(vbTab, rigaTabella))
            html.Append("</table>")
            blocco.HtmlTabella = html.ToString()
            blocco.TestoTabella = testo.ToString().TrimEnd()
        Catch ex As Exception
            log.ScriviLog("MotorePaddle.RicostruisciTabella: " & ex.ToString())
            blocco.HtmlTabella = ""
            blocco.TestoTabella = ""
        End Try
    End Sub

#End Region

End Class
