Imports System.IO
Imports System.Text
Imports System.Collections.Generic
Imports System.Linq
Imports wgcontrols

' L'impronta della voce dell'utente, per la parola di attivazione e per i comandi. Non è un modello addestrato: si calcola da poche
' registrazioni fatte dall'utente (Impostazioni, Assistente, Registra la tua voce) con gli stessi modelli piccoli di openWakeWord che il
' programma ha già (melspectrogram.onnx ed embedding_model.onnx) e si salva solo sul computer, nella cartella della configurazione.
'  - Frasi: la sequenza delle impronte acustiche di ogni presa della parola di attivazione. Una chiamata sentita dal riconoscimento del
'    testo si confronta con queste sequenze (DTW, senza vincolo su inizio e fine) e si scarta se la voce o il modo di dirla sono troppo lontani.
'  - Timbro: la media dello spettro (32 bande) delle parti di voce di tutte le prese, per le frasi dei comandi: serve a non obbedire alla
'    televisione, al telefono o a un'altra persona.
' Le soglie si ricavano dalle stesse prese (quanto si somigliano tra loro), non da valori fissi.
Friend NotInheritable Class ImprontaVoce

    Private Shared ReadOnly log As New Logger()
    Private Shared ReadOnly _blocco As New Object()
    Private Shared _sessioneMel As Microsoft.ML.OnnxRuntime.InferenceSession
    Private Shared _sessioneEmbedding As Microsoft.ML.OnnxRuntime.InferenceSession
    Private Shared _ingressoMel As String = "input"
    Private Shared _ingressoEmbedding As String = "input_1"
    Private Shared _profilo As Profilo = Nothing
    Private Shared _profiloCaricato As Boolean = False

    Private Const BANDE As Integer = 32
    Private Const FINESTRA As Integer = 76
    Private Const PASSO As Integer = 8
    Private Const DIMENSIONE As Integer = 96
    Private Const MAGIA As Integer = &H49564733   ' "IVG3"
    Private Const MASSIMO_CAMPIONI_USO As Integer = 40
    Private Shared _aggiuntePerSalvare As Integer = 0

    ''' <summary>Il timbro e l'altezza di una presa o di una frase detta durante l'uso.</summary>
    Friend NotInheritable Class Campione
        Public Timbro(BANDE - 1) As Single
        Public Altezza As Single          ' logaritmo naturale della frequenza fondamentale mediana, 0 se non misurabile
        Public Uso As Boolean             ' vero se viene dall'uso e non dalla registrazione guidata
    End Class

    ''' <summary>Quello che si salva: le sequenze delle frasi, i campioni, timbro e altezza medi e le soglie.</summary>
    Friend NotInheritable Class Profilo
        ' la parola di attivazione che l'utente ha registrato ("wingabriel" o "minerva"): le frasi valgono solo per quella
        Public Parola As String = ""
        Public Frasi As New List(Of Single()())
        Public Campioni As New List(Of Campione)
        Public Timbro(BANDE - 1) As Single
        Public DeviazioneTimbro(BANDE - 1) As Single
        Public Altezza As Single
        Public DeviazioneAltezza As Single
        Public SogliaFrase As Double = 0.0
        Public SogliaTimbro As Double = 0.0
        Public SogliaAltezza As Double = 0.0
    End Class

    Private Sub New()
    End Sub

    ' ------------------------------------------------------------------ modelli
    Private Shared Function PercorsoModello(nomeFile As String) As String
        Return Path.Combine(WGDb.WGPercorsiApplicazione.CartellaModelli(), "assistente", nomeFile)
    End Function

    Friend Shared Function ModelliPresenti() As Boolean
        Try
            Return File.Exists(PercorsoModello("melspectrogram.onnx")) AndAlso File.Exists(PercorsoModello("embedding_model.onnx"))
        Catch ex As Exception
            log.ScriviLog("ImprontaVoce.ModelliPresenti: " & ex.Message)
            Return False
        End Try
    End Function

    Private Shared Function CreaSessione(percorso As String) As Microsoft.ML.OnnxRuntime.InferenceSession
        Dim opzioni As New Microsoft.ML.OnnxRuntime.SessionOptions()
        opzioni.IntraOpNumThreads = 1
        opzioni.InterOpNumThreads = 1
        Return New Microsoft.ML.OnnxRuntime.InferenceSession(percorso, opzioni)
    End Function

    Private Shared Function AssicuraSessioni() As Boolean
        Try
            SyncLock _blocco
                If _sessioneMel IsNot Nothing AndAlso _sessioneEmbedding IsNot Nothing Then Return True
                If Not ModelliPresenti() Then Return False
                _sessioneMel = CreaSessione(PercorsoModello("melspectrogram.onnx"))
                _sessioneEmbedding = CreaSessione(PercorsoModello("embedding_model.onnx"))
                For Each nome As String In _sessioneMel.InputMetadata.Keys
                    _ingressoMel = nome
                    Exit For
                Next
                For Each nome As String In _sessioneEmbedding.InputMetadata.Keys
                    _ingressoEmbedding = nome
                    Exit For
                Next
                Return True
            End SyncLock
        Catch ex As Exception
            log.ScriviLog("ImprontaVoce.AssicuraSessioni: " & ex.Message)
            Return False
        End Try
    End Function

    ''' <summary>Libera i modelli: si chiama quando non servono più (fine della registrazione).</summary>
    Friend Shared Sub Rilascia()
        Try
            SyncLock _blocco
                If _sessioneMel IsNot Nothing Then _sessioneMel.Dispose()
                If _sessioneEmbedding IsNot Nothing Then _sessioneEmbedding.Dispose()
                _sessioneMel = Nothing
                _sessioneEmbedding = Nothing
            End SyncLock
        Catch ex As Exception
            log.ScriviLog("ImprontaVoce.Rilascia: " & ex.Message)
        End Try
    End Sub

    ' ------------------------------------------------------------------ calcolo
    Private Shared Function Campioni16(pcm As Byte()) As Single()
        Dim n As Integer = pcm.Length \ 2
        Dim s(n - 1) As Single
        For i As Integer = 0 To n - 1
            s(i) = CSng(BitConverter.ToInt16(pcm, i * 2))
        Next
        Return s
    End Function

    ' Gli spettri a 32 bande, uno ogni 10 millisecondi, come li usa openWakeWord (valore del modello / 10 + 2).
    Private Shared Function Mel(campioni As Single()) As List(Of Single())
        Dim frame As New List(Of Single())
        If campioni Is Nothing OrElse campioni.Length < 400 Then Return frame
        Dim tensore As New Microsoft.ML.OnnxRuntime.Tensors.DenseTensor(Of Single)(campioni, New Integer() {1, campioni.Length})
        Dim ingressi As New List(Of Microsoft.ML.OnnxRuntime.NamedOnnxValue)
        ingressi.Add(Microsoft.ML.OnnxRuntime.NamedOnnxValue.CreateFromTensor(_ingressoMel, tensore))
        Dim valori As New List(Of Single)
        Using risultati As Microsoft.ML.OnnxRuntime.IDisposableReadOnlyCollection(Of Microsoft.ML.OnnxRuntime.DisposableNamedOnnxValue) = _sessioneMel.Run(ingressi)
            For Each risultato As Microsoft.ML.OnnxRuntime.DisposableNamedOnnxValue In risultati
                valori.AddRange(risultato.AsEnumerable(Of Single)())
                Exit For
            Next
        End Using
        For indice As Integer = 0 To valori.Count \ BANDE - 1
            Dim riga(BANDE - 1) As Single
            For banda As Integer = 0 To BANDE - 1
                riga(banda) = valori(indice * BANDE + banda) / 10.0F + 2.0F
            Next
            frame.Add(riga)
        Next
        Return frame
    End Function

    Private Shared Function Embedding(mel As List(Of Single()), inizio As Integer) As Single()
        Dim dati(FINESTRA * BANDE - 1) As Single
        For indice As Integer = 0 To FINESTRA - 1
            Array.Copy(mel(inizio + indice), 0, dati, indice * BANDE, BANDE)
        Next
        Dim tensore As New Microsoft.ML.OnnxRuntime.Tensors.DenseTensor(Of Single)(dati, New Integer() {1, FINESTRA, BANDE, 1})
        Dim ingressi As New List(Of Microsoft.ML.OnnxRuntime.NamedOnnxValue)
        ingressi.Add(Microsoft.ML.OnnxRuntime.NamedOnnxValue.CreateFromTensor(_ingressoEmbedding, tensore))
        Dim valori As New List(Of Single)
        Using risultati As Microsoft.ML.OnnxRuntime.IDisposableReadOnlyCollection(Of Microsoft.ML.OnnxRuntime.DisposableNamedOnnxValue) = _sessioneEmbedding.Run(ingressi)
            For Each risultato As Microsoft.ML.OnnxRuntime.DisposableNamedOnnxValue In risultati
                valori.AddRange(risultato.AsEnumerable(Of Single)())
                Exit For
            Next
        End Using
        If valori.Count <> DIMENSIONE Then Return Nothing
        Dim somma As Double = 0.0
        For Each v As Single In valori
            somma += CDbl(v) * v
        Next
        Dim norma As Single = CSng(Math.Sqrt(somma))
        If norma < 0.000001F Then Return Nothing
        Dim risultatoFinale(DIMENSIONE - 1) As Single
        For i As Integer = 0 To DIMENSIONE - 1
            risultatoFinale(i) = valori(i) / norma
        Next
        Return risultatoFinale
    End Function

    ''' <summary>La sequenza delle impronte acustiche (una ogni 80 millisecondi circa) di un audio a 16 kHz, 16 bit, mono. Nothing se non si può calcolare.</summary>
    Friend Shared Function Sequenza(pcm As Byte()) As Single()()
        Try
            If pcm Is Nothing OrElse pcm.Length < 6400 OrElse Not AssicuraSessioni() Then Return Nothing
            SyncLock _blocco
                Dim mel As List(Of Single()) = Me_Mel(pcm)
                If mel.Count = 0 Then Return Nothing
                ' un audio breve non riempie una finestra: si completa ripetendo l'ultimo spettro
                While mel.Count < FINESTRA + PASSO
                    mel.Add(mel(mel.Count - 1))
                End While
                Dim impronte As New List(Of Single())
                Dim inizio As Integer = 0
                While inizio + FINESTRA <= mel.Count
                    Dim v As Single() = Embedding(mel, inizio)
                    If v IsNot Nothing Then impronte.Add(v)
                    inizio += PASSO
                End While
                If impronte.Count = 0 Then Return Nothing
                Return impronte.ToArray()
            End SyncLock
        Catch ex As Exception
            log.ScriviLog("ImprontaVoce.Sequenza: " & ex.Message)
            Return Nothing
        End Try
    End Function

    Private Shared Function Me_Mel(pcm As Byte()) As List(Of Single())
        Return Mel(Campioni16(pcm))
    End Function

    ''' <summary>Il timbro: la media dello spettro (32 bande) dei momenti in cui si parla. Nothing se non c'è abbastanza voce.</summary>
    Friend Shared Function Timbro(pcm As Byte()) As Single()
        Try
            If pcm Is Nothing OrElse pcm.Length < 6400 OrElse Not AssicuraSessioni() Then Return Nothing
            SyncLock _blocco
                Dim mel As List(Of Single()) = Me_Mel(pcm)
                If mel.Count < 20 Then Return Nothing
                ' i momenti di voce: quelli con energia sopra la mediana
                Dim energie(mel.Count - 1) As Single
                For i As Integer = 0 To mel.Count - 1
                    energie(i) = mel(i).Average()
                Next
                Dim ordinate As Single() = CType(energie.Clone(), Single())
                Array.Sort(ordinate)
                Dim soglia As Single = ordinate(CInt(ordinate.Length * 0.6))
                Dim somma(BANDE - 1) As Double
                Dim quanti As Integer = 0
                For i As Integer = 0 To mel.Count - 1
                    If energie(i) < soglia Then Continue For
                    ' solo la forma dello spettro, senza il livello: il volume e la distanza dal microfono non contano
                    For b As Integer = 0 To BANDE - 1
                        somma(b) += mel(i)(b) - energie(i)
                    Next
                    quanti += 1
                Next
                If quanti < 10 Then Return Nothing
                Dim media(BANDE - 1) As Single
                For b As Integer = 0 To BANDE - 1
                    media(b) = CSng(somma(b) / quanti)
                Next
                Return media
            End SyncLock
        Catch ex As Exception
            log.ScriviLog("ImprontaVoce.Timbro: " & ex.Message)
            Return Nothing
        End Try
    End Function

    ' ------------------------------------------------------------------ confronti
    ''' <summary>
    ''' Distanza (0 = uguali, fino a 2) tra una frase registrata e un audio che la contiene: DTW sul coseno, con inizio e fine liberi nell'audio,
    ''' diviso per la lunghezza della frase.
    ''' </summary>
    Friend Shared Function DistanzaSequenze(modello As Single()(), audio As Single()()) As Double
        Try
            If modello Is Nothing OrElse audio Is Nothing OrElse modello.Length = 0 OrElse audio.Length = 0 Then Return 2.0
            Dim n As Integer = modello.Length
            Dim m As Integer = audio.Length
            Dim precedente(m - 1) As Double
            Dim corrente(m - 1) As Double
            For i As Integer = 0 To n - 1
                For j As Integer = 0 To m - 1
                    Dim prodotto As Double = 0.0
                    For k As Integer = 0 To DIMENSIONE - 1
                        prodotto += CDbl(modello(i)(k)) * audio(j)(k)
                    Next
                    Dim costo As Double = 1.0 - prodotto
                    If i = 0 Then
                        corrente(j) = costo
                    Else
                        Dim migliore As Double = precedente(j)
                        If j > 0 Then migliore = Math.Min(migliore, Math.Min(precedente(j - 1), corrente(j - 1)))
                        corrente(j) = costo + migliore
                    End If
                Next
                Dim scambio As Double() = precedente
                precedente = corrente
                corrente = scambio
            Next
            Dim minimo As Double = Double.MaxValue
            For j As Integer = 0 To m - 1
                minimo = Math.Min(minimo, precedente(j))
            Next
            Return minimo / n
        Catch ex As Exception
            log.ScriviLog("ImprontaVoce.DistanzaSequenze: " & ex.Message)
            Return 2.0
        End Try
    End Function

    ''' <summary>La distanza dalla frase registrata più vicina.</summary>
    Friend Shared Function DistanzaFrase(profilo As Profilo, audio As Single()()) As Double
        Dim migliore As Double = 2.0
        For Each frase As Single()() In profilo.Frasi
            migliore = Math.Min(migliore, DistanzaSequenze(frase, audio))
        Next
        Return migliore
    End Function

    ''' <summary>
    ''' L'altezza della voce: il logaritmo naturale della frequenza fondamentale mediana (autocorrelazione su finestre di 40 millisecondi, tra 70
    ''' e 400 hertz) dei momenti in cui si parla. 0 se non c'è abbastanza voce con un'altezza chiara.
    ''' </summary>
    Friend Shared Function Altezza(pcm As Byte()) As Single
        Try
            If pcm Is Nothing OrElse pcm.Length < 12800 Then Return 0.0F
            Dim s As Single() = Campioni16(pcm)
            Const finestra As Integer = 640
            Const passo As Integer = 160
            Const lagMinimo As Integer = 40
            Const lagMassimo As Integer = 230
            Dim frame As Integer = (s.Length - finestra - lagMassimo) \ passo
            If frame < 10 Then Return 0.0F
            Dim energie(frame - 1) As Double
            For f As Integer = 0 To frame - 1
                Dim somma As Double = 0.0
                Dim inizio As Integer = f * passo
                For i As Integer = 0 To finestra - 1
                    somma += CDbl(s(inizio + i)) * s(inizio + i)
                Next
                energie(f) = somma / finestra
            Next
            Dim ordinate As Double() = CType(energie.Clone(), Double())
            Array.Sort(ordinate)
            Dim sogliaEnergia As Double = Math.Max(ordinate(CInt(ordinate.Length * 0.55)), 2500.0)
            Dim altezze As New List(Of Double)
            For f As Integer = 0 To frame - 1
                If energie(f) < sogliaEnergia Then Continue For
                Dim inizio As Integer = f * passo
                Dim migliore As Double = 0.0
                Dim lagMigliore As Integer = 0
                For lag As Integer = lagMinimo To lagMassimo
                    Dim prodotto As Double = 0.0
                    Dim e1 As Double = 0.0
                    Dim e2 As Double = 0.0
                    For i As Integer = 0 To finestra - 1
                        Dim a As Double = s(inizio + i)
                        Dim b As Double = s(inizio + i + lag)
                        prodotto += a * b
                        e1 += a * a
                        e2 += b * b
                    Next
                    Dim denominatore As Double = Math.Sqrt(e1 * e2)
                    If denominatore <= 0.0 Then Continue For
                    Dim r As Double = prodotto / denominatore
                    If r > migliore Then
                        migliore = r
                        lagMigliore = lag
                    End If
                Next
                If migliore >= 0.5 AndAlso lagMigliore > 0 Then altezze.Add(16000.0 / lagMigliore)
            Next
            If altezze.Count < 12 Then Return 0.0F
            altezze.Sort()
            Return CSng(Math.Log(altezze(altezze.Count \ 2)))
        Catch ex As Exception
            log.ScriviLog("ImprontaVoce.Altezza: " & ex.Message)
            Return 0.0F
        End Try
    End Function

    ''' <summary>Il timbro e l'altezza di un audio. Nothing se non c'è abbastanza voce per il timbro.</summary>
    Friend Shared Function NuovoCampione(pcm As Byte(), daUso As Boolean) As Campione
        Try
            Dim t As Single() = Timbro(pcm)
            If t Is Nothing Then Return Nothing
            Dim c As New Campione()
            c.Timbro = t
            c.Altezza = Altezza(pcm)
            c.Uso = daUso
            Return c
        Catch ex As Exception
            log.ScriviLog("ImprontaVoce.NuovoCampione: " & ex.Message)
            Return Nothing
        End Try
    End Function

    ''' <summary>Quanto il timbro è lontano da quello dell'utente, in deviazioni (media sulle bande).</summary>
    Friend Shared Function DistanzaTimbro(profilo As Profilo, timbro As Single()) As Double
        Try
            If timbro Is Nothing Then Return 99.0
            Dim somma As Double = 0.0
            For b As Integer = 0 To BANDE - 1
                somma += Math.Abs(timbro(b) - profilo.Timbro(b)) / Math.Max(0.05, profilo.DeviazioneTimbro(b))
            Next
            Return somma / BANDE
        Catch ex As Exception
            log.ScriviLog("ImprontaVoce.DistanzaTimbro: " & ex.Message)
            Return 99.0
        End Try
    End Function

    ''' <summary>Quanto l'altezza è lontana da quella dell'utente, in deviazioni. 0 se non si è potuta misurare (non conta).</summary>
    Friend Shared Function DistanzaAltezza(profilo As Profilo, altezza As Single) As Double
        If altezza <= 0.0F OrElse profilo.Altezza <= 0.0F Then Return 0.0
        Return Math.Abs(altezza - profilo.Altezza) / Math.Max(0.06, profilo.DeviazioneAltezza)
    End Function

    ' Timbro e altezza medi, deviazioni e soglie, calcolati da tutti i campioni: ogni campione si confronta con gli altri.
    Private Shared Sub Ricalcola(p As Profilo)
        Dim c As List(Of Campione) = p.Campioni
        For b As Integer = 0 To BANDE - 1
            Dim banda As Integer = b
            Dim media As Double = c.Average(Function(x) CDbl(x.Timbro(banda)))
            Dim varianza As Double = c.Average(Function(x) (x.Timbro(banda) - media) * (x.Timbro(banda) - media))
            p.Timbro(b) = CSng(media)
            p.DeviazioneTimbro(b) = CSng(Math.Max(0.08, Math.Sqrt(varianza)))
        Next
        Dim conAltezza As List(Of Campione) = c.Where(Function(x) x.Altezza > 0.0F).ToList()
        If conAltezza.Count >= 3 Then
            Dim media As Double = conAltezza.Average(Function(x) CDbl(x.Altezza))
            Dim varianza As Double = conAltezza.Average(Function(x) (x.Altezza - media) * (x.Altezza - media))
            p.Altezza = CSng(media)
            p.DeviazioneAltezza = CSng(Math.Max(0.06, Math.Sqrt(varianza)))
        Else
            p.Altezza = 0.0F
            p.DeviazioneAltezza = 0.0F
        End If

        Dim lontananzeTimbro As New List(Of Double)
        Dim lontananzeAltezza As New List(Of Double)
        For i As Integer = 0 To c.Count - 1
            Dim indice As Integer = i
            Dim altri As New Profilo()
            Dim resto As List(Of Campione) = c.Where(Function(x, k) k <> indice).ToList()
            For b As Integer = 0 To BANDE - 1
                Dim banda As Integer = b
                altri.Timbro(b) = CSng(resto.Average(Function(x) CDbl(x.Timbro(banda))))
                altri.DeviazioneTimbro(b) = p.DeviazioneTimbro(b)
            Next
            lontananzeTimbro.Add(DistanzaTimbro(altri, c(i).Timbro))
            Dim restoAltezza As List(Of Campione) = resto.Where(Function(x) x.Altezza > 0.0F).ToList()
            If restoAltezza.Count >= 3 AndAlso c(i).Altezza > 0.0F Then
                altri.Altezza = CSng(restoAltezza.Average(Function(x) CDbl(x.Altezza)))
                altri.DeviazioneAltezza = p.DeviazioneAltezza
                lontananzeAltezza.Add(DistanzaAltezza(altri, c(i).Altezza))
            End If
        Next
        p.SogliaTimbro = Math.Max(lontananzeTimbro.Max() * 1.2, lontananzeTimbro.Average() * 1.5) + 0.2
        If lontananzeAltezza.Count >= 3 Then
            p.SogliaAltezza = Math.Max(Math.Max(lontananzeAltezza.Max() * 1.3, lontananzeAltezza.Average() * 2.0) + 0.5, 3.0)
        Else
            p.SogliaAltezza = 0.0
        End If
    End Sub

    ''' <summary>
    ''' Costruisce il profilo dalle prese della parola di attivazione (le sequenze) e dai campioni di tutte le prese (frasi e comandi). Le soglie
    ''' vengono da quanto le prese si somigliano tra loro. Nothing se le prese sono troppo poche.
    ''' </summary>
    Friend Shared Function Costruisci(frasi As List(Of Single()()), campioni As List(Of Campione)) As Profilo
        Try
            If frasi Is Nothing OrElse frasi.Count < 3 OrElse campioni Is Nothing OrElse campioni.Count < 3 Then Return Nothing
            Dim p As New Profilo()
            p.Frasi.AddRange(frasi)
            p.Campioni.AddRange(campioni)
            Ricalcola(p)
            Dim distanze As New List(Of Double)
            For i As Integer = 0 To frasi.Count - 1
                Dim migliore As Double = 2.0
                For j As Integer = 0 To frasi.Count - 1
                    If i = j Then Continue For
                    migliore = Math.Min(migliore, DistanzaSequenze(frasi(j), frasi(i)))
                Next
                distanze.Add(migliore)
            Next
            p.SogliaFrase = Math.Max(distanze.Max() * 1.25, distanze.Average() * 1.4) + 0.03
            Return p
        Catch ex As Exception
            log.ScriviLog("ImprontaVoce.Costruisci: " & ex.Message)
            Return Nothing
        End Try
    End Function

    ' ------------------------------------------------------------------ salvataggio
    ' L'impronta sta nella cartella dei dati (che si sincronizza e si salva con gli altri dati), cifrata con la libreria nativa (scopo
    ' "voce-utente"); così la voce registrata arriva anche sugli altri computer. Il vecchio file in config\impronta-voce.dat, non cifrato,
    ' si legge ancora e si porta nella cartella dei dati al primo salvataggio.
    Private Const SCOPO_CIFRATURA As String = "voce-utente"

    Private Shared Function PercorsoProfilo() As String
        Return Path.Combine(WGDb.WGBackup.CartellaRadiceDati(), "assistente", "impronta-voce.wgdati")
    End Function

    Private Shared Function PercorsoProfiloVecchio() As String
        Return Path.Combine(WGDb.WGPercorsiApplicazione.CartellaConfig(), "impronta-voce.dat")
    End Function

    Friend Shared Sub Salva(p As Profilo)
        Try
            If p Is Nothing Then Return
            Dim contenuto As Byte()
            Using f As New MemoryStream()
                Using w As New BinaryWriter(f)
                    w.Write(MAGIA)
                    w.Write(If(p.Parola, ""))
                    w.Write(p.SogliaFrase)
                    w.Write(p.SogliaTimbro)
                    w.Write(p.SogliaAltezza)
                    w.Write(p.Altezza)
                    w.Write(p.DeviazioneAltezza)
                    For b As Integer = 0 To BANDE - 1
                        w.Write(p.Timbro(b))
                    Next
                    For b As Integer = 0 To BANDE - 1
                        w.Write(p.DeviazioneTimbro(b))
                    Next
                    w.Write(p.Campioni.Count)
                    For Each c As Campione In p.Campioni
                        w.Write(c.Altezza)
                        w.Write(c.Uso)
                        For b As Integer = 0 To BANDE - 1
                            w.Write(c.Timbro(b))
                        Next
                    Next
                    w.Write(p.Frasi.Count)
                    For Each frase As Single()() In p.Frasi
                        w.Write(frase.Length)
                        For Each v As Single() In frase
                            For k As Integer = 0 To DIMENSIONE - 1
                                w.Write(v(k))
                            Next
                        Next
                    Next
                    w.Flush()
                    contenuto = f.ToArray()
                End Using
            End Using
            Dim cifrato As Byte() = WGDb.WGCifraturaNativa.Proteggi(SCOPO_CIFRATURA, contenuto)
            If cifrato IsNot Nothing Then
                Dim percorso As String = PercorsoProfilo()
                Dim cartella As String = Path.GetDirectoryName(percorso)
                If Not Directory.Exists(cartella) Then Directory.CreateDirectory(cartella)
                Dim temporaneo As String = percorso & ".tmp"
                File.WriteAllBytes(temporaneo, cifrato)
                If File.Exists(percorso) Then File.Delete(percorso)
                File.Move(temporaneo, percorso)
                If File.Exists(PercorsoProfiloVecchio()) Then File.Delete(PercorsoProfiloVecchio())
            Else
                ' la cifratura non funziona: l'impronta non esce mai in chiaro verso la cartella sincronizzata, resta nella configurazione di questo computer
                log.ScriviLog("ImprontaVoce.Salva: cifratura non disponibile (" & WGDb.WGCifraturaNativa.MotivoNonFunzionante & "), impronta salvata solo in questo computer")
                File.WriteAllBytes(PercorsoProfiloVecchio(), contenuto)
            End If
            SyncLock _blocco
                _profilo = p
                _profiloCaricato = True
            End SyncLock
        Catch ex As Exception
            log.ScriviLog("ImprontaVoce.Salva: " & ex.Message)
        End Try
    End Sub

    ' I byte del profilo in chiaro: dal file cifrato nella cartella dei dati, altrimenti dal vecchio file nella configurazione.
    Private Shared Function LeggiByteProfilo() As Byte()
        Try
            Dim percorso As String = PercorsoProfilo()
            If File.Exists(percorso) Then
                Dim esito As Integer = 0
                Dim chiaro As Byte() = WGDb.WGCifraturaNativa.Rivela(SCOPO_CIFRATURA, File.ReadAllBytes(percorso), "", esito)
                If chiaro IsNot Nothing AndAlso esito = 0 Then Return chiaro
                log.ScriviLog("ImprontaVoce.LeggiByteProfilo: impronta cifrata non leggibile (esito " & esito.ToString() & ")")
            End If
            If File.Exists(PercorsoProfiloVecchio()) Then Return File.ReadAllBytes(PercorsoProfiloVecchio())
        Catch ex As Exception
            log.ScriviLog("ImprontaVoce.LeggiByteProfilo: " & ex.Message)
        End Try
        Return Nothing
    End Function

    ''' <summary>Il profilo salvato, o Nothing se l'utente non ha registrato la sua voce.</summary>
    Friend Shared Function Carica() As Profilo
        Try
            SyncLock _blocco
                If _profiloCaricato Then Return _profilo
                _profiloCaricato = True
                _profilo = Nothing
                Dim byteProfilo As Byte() = LeggiByteProfilo()
                If byteProfilo Is Nothing Then Return Nothing
                Using f As New MemoryStream(byteProfilo)
                    Using r As New BinaryReader(f)
                        If r.ReadInt32() <> MAGIA Then Return Nothing
                        Dim p As New Profilo()
                        p.Parola = r.ReadString()
                        p.SogliaFrase = r.ReadDouble()
                        p.SogliaTimbro = r.ReadDouble()
                        p.SogliaAltezza = r.ReadDouble()
                        p.Altezza = r.ReadSingle()
                        p.DeviazioneAltezza = r.ReadSingle()
                        For b As Integer = 0 To BANDE - 1
                            p.Timbro(b) = r.ReadSingle()
                        Next
                        For b As Integer = 0 To BANDE - 1
                            p.DeviazioneTimbro(b) = r.ReadSingle()
                        Next
                        Dim quantiCampioni As Integer = r.ReadInt32()
                        If quantiCampioni < 0 OrElse quantiCampioni > 1000 Then Return Nothing
                        For i As Integer = 0 To quantiCampioni - 1
                            Dim c As New Campione()
                            c.Altezza = r.ReadSingle()
                            c.Uso = r.ReadBoolean()
                            For b As Integer = 0 To BANDE - 1
                                c.Timbro(b) = r.ReadSingle()
                            Next
                            p.Campioni.Add(c)
                        Next
                        Dim quante As Integer = r.ReadInt32()
                        If quante < 0 OrElse quante > 100 Then Return Nothing
                        For i As Integer = 0 To quante - 1
                            Dim lunghezza As Integer = r.ReadInt32()
                            If lunghezza <= 0 OrElse lunghezza > 1000 Then Return Nothing
                            Dim frase(lunghezza - 1)() As Single
                            For j As Integer = 0 To lunghezza - 1
                                Dim v(DIMENSIONE - 1) As Single
                                For k As Integer = 0 To DIMENSIONE - 1
                                    v(k) = r.ReadSingle()
                                Next
                                frase(j) = v
                            Next
                            p.Frasi.Add(frase)
                        Next
                        _profilo = p
                    End Using
                End Using
                Return _profilo
            End SyncLock
        Catch ex As Exception
            log.ScriviLog("ImprontaVoce.Carica: " & ex.Message)
            _profilo = Nothing
            Return Nothing
        End Try
    End Function

    Friend Shared Function Presente() As Boolean
        Return Carica() IsNot Nothing
    End Function

    Friend Shared Sub Elimina()
        Try
            Dim percorso As String = PercorsoProfilo()
            If File.Exists(percorso) Then File.Delete(percorso)
            If File.Exists(PercorsoProfiloVecchio()) Then File.Delete(PercorsoProfiloVecchio())
            SyncLock _blocco
                _profilo = Nothing
                _profiloCaricato = True
            End SyncLock
        Catch ex As Exception
            log.ScriviLog("ImprontaVoce.Elimina: " & ex.Message)
        End Try
    End Sub

    ' ------------------------------------------------------------------ uso nell'assistente
    ''' <summary>Vero se l'audio (con la chiamata dentro) somiglia alle frasi registrate dall'utente. Senza profilo è sempre vero.</summary>
    Friend Shared Function ChiamataDiUtente(pcm As Byte(), ByRef distanza As Double) As Boolean
        Try
            distanza = 0.0
            Dim p As Profilo = Carica()
            If p Is Nothing Then Return True
            Dim impronte As Single()() = Sequenza(pcm)
            If impronte Is Nothing Then Return True
            distanza = DistanzaFrase(p, impronte)
            ' un margine in più: chi parla piano, più basso o stanco si somiglia meno di quando ha registrato
            Return distanza <= p.SogliaFrase * 1.5
        Catch ex As Exception
            log.ScriviLog("ImprontaVoce.ChiamataDiUtente: " & ex.Message)
            Return True
        End Try
    End Function

    ''' <summary>
    ''' Vero se la voce dell'audio (timbro e altezza) è quella dell'utente. Senza profilo, o con troppa poca voce per giudicare, è sempre vero.
    ''' distanza è la più grande tra timbro e altezza, ciascuna rispetto alla propria soglia (1 = al limite).
    ''' </summary>
    Friend Shared Function VoceDiUtente(pcm As Byte(), ByRef distanza As Double, Optional fattoreSoglia As Double = 1.0) As Boolean
        Try
            distanza = 0.0
            Dim p As Profilo = Carica()
            If p Is Nothing Then Return True
            Dim c As Campione = NuovoCampione(pcm, False)
            If c Is Nothing Then Return True
            Dim dt As Double = DistanzaTimbro(p, c.Timbro) / Math.Max(0.1, p.SogliaTimbro * 1.3)
            Dim da As Double = 0.0
            If p.SogliaAltezza > 0.0 Then
                ' abbassare o alzare il tono della voce è normale: l'altezza può scostarsi di almeno il 40 per cento (0,35 in logaritmo) dalla media
                Dim limiteAltezza As Double = Math.Max(p.SogliaAltezza, 0.35 / Math.Max(0.06, p.DeviazioneAltezza))
                da = DistanzaAltezza(p, c.Altezza) / limiteAltezza
            End If
            distanza = Math.Max(dt, da)
            Return distanza <= fattoreSoglia
        Catch ex As Exception
            log.ScriviLog("ImprontaVoce.VoceDiUtente: " & ex.Message)
            Return True
        End Try
    End Function

    ''' <summary>
    ''' L'impronta migliora con l'uso: una frase detta col tasto (certamente dell'utente) o una che ha passato il controllo con ampio margine
    ''' diventa un campione in più e le soglie si ricalcolano. Si tengono al massimo 40 campioni d'uso; il file si salva ogni quattro.
    ''' </summary>
    Friend Shared Sub ImparaDaUso(pcm As Byte(), certa As Boolean)
        Try
            Dim p As Profilo = Carica()
            If p Is Nothing Then Return
            Dim d As Double = 0.0
            If Not VoceDiUtente(pcm, d, If(certa, 2.0, 0.6)) Then Return
            Dim c As Campione = NuovoCampione(pcm, True)
            If c Is Nothing Then Return
            SyncLock _blocco
                Dim uso As List(Of Campione) = p.Campioni.Where(Function(x) x.Uso).ToList()
                If uso.Count >= MASSIMO_CAMPIONI_USO Then p.Campioni.Remove(uso(0))
                p.Campioni.Add(c)
                Ricalcola(p)
                _aggiuntePerSalvare += 1
                If _aggiuntePerSalvare >= 4 Then
                    _aggiuntePerSalvare = 0
                    Salva(p)
                End If
            End SyncLock
        Catch ex As Exception
            log.ScriviLog("ImprontaVoce.ImparaDaUso: " & ex.Message)
        End Try
    End Sub

End Class
