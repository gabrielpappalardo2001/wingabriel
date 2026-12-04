Imports System.Collections.Generic
Imports System.IO
Imports System.Linq
Imports System.Runtime.InteropServices
Imports System.Security.Cryptography
Imports System.Text
Imports System.Threading
Imports System.Threading.Tasks
Imports System.Windows.Forms
Imports Microsoft.ML.OnnxRuntime
Imports Microsoft.ML.OnnxRuntime.Tensors
Imports NAudio.Wave
Imports NAudio.Wave.SampleProviders
Imports wgcontrols

' ============================================================================================
' WGCanzoneVoce - la voce intonata sulla canzone, e la canzone senza la voce del cantante
' ============================================================================================
'
' Chi canta sopra una canzone (il sottofondo del registratore e della fotocamera) sente anche il cantante, e lo segue. Finita la
' registrazione:
'
' 1. la canzone si divide in due, la voce del cantante e la base, con il modello Kim_Vocal_2 (MDX-Net, di Ultimate Vocal Remover). Si
'    fa in sottofondo appena si sceglie la canzone, e il risultato si conserva: la seconda volta è subito pronto;
' 2. dalla voce del cantante, da sola, si legge la melodia (il modello RMVPE, quello di RVC): una nota ogni 10 millesimi;
' 3. la tua voce, già messa a tempo con la canzone, si misura con lo stesso modello, e ogni tua nota si porta sulla nota che il cantante
'    canta in quel momento, nella tua ottava, tenendo conto che chi lo segue attacca un po' dopo; dove lui tace, o fai una seconda voce,
'    si usano le note della canzone. La correzione è morbida e lascia il vibrato (WGV_CurvaCorrezione, nel motore nativo);
' 4. la voce vera si sposta sulle note nuove con il TD-PSOLA (pezzetti di due periodi rimessi insieme più vicini o più lontani): il
'    timbro resta quello registrato, e dove non c'è niente da correggere la voce resta identica; riverbero ed eco vengono dopo;
' 5. al mixaggio (AllineatoreVoce.UnisciTracce) la voce del cantante si toglie, o si abbassa sotto la tua mentre canti; senza i modelli,
'    è tutta la canzone ad abbassarsi un poco mentre canti.
'
' I calcoli pesanti sono nel motore C++ (WGVoce32.dll e WGVoce64.dll, progetto WGVoceNativa); i modelli girano con ONNX Runtime e si
' scaricano dal centro di controllo, da Impostazioni, Intelligenza artificiale.
' ============================================================================================

''' <summary>Il motore nativo (WGVoceNativa): le funzioni, a 32 o a 64 bit secondo il processo.</summary>
Friend NotInheritable Class MotoreVoce
    Private Sub New()
    End Sub

    Private Class N64
        <DllImport("WGVoce64.dll", CallingConvention:=CallingConvention.StdCall)> Friend Shared Function WGV_Versione() As Integer
        End Function
        <DllImport("WGVoce64.dll", CallingConvention:=CallingConvention.StdCall)> Friend Shared Function WGV_Ricampiona(x As Single(), n As Integer, da As Integer, a As Integer, y As Single(), ny As Integer) As Integer
        End Function
        <DllImport("WGVoce64.dll", CallingConvention:=CallingConvention.StdCall)> Friend Shared Function WGV_MdxStft(sx As Single(), dx As Single(), uscita As Single()) As Integer
        End Function
        <DllImport("WGVoce64.dll", CallingConvention:=CallingConvention.StdCall)> Friend Shared Function WGV_MdxIstft(ingresso As Single(), sx As Single(), dx As Single()) As Integer
        End Function
        <DllImport("WGVoce64.dll", CallingConvention:=CallingConvention.StdCall)> Friend Shared Function WGV_QuadriRmvpe(n As Integer) As Integer
        End Function
        <DllImport("WGVoce64.dll", CallingConvention:=CallingConvention.StdCall)> Friend Shared Function WGV_MelRmvpe(x As Single(), n As Integer, mel As Single(), colonne As Integer) As Integer
        End Function
        <DllImport("WGVoce64.dll", CallingConvention:=CallingConvention.StdCall)> Friend Shared Function WGV_DecodificaRmvpe(salienza As Single(), quadri As Integer, soglia As Single, f0 As Single()) As Integer
        End Function
        <DllImport("WGVoce64.dll", CallingConvention:=CallingConvention.StdCall)> Friend Shared Function WGV_CurvaCorrezione(f0voce As Single(), f0cantante As Single(), quadri As Integer, note As Integer(), accordatura As Double, forza As Double, vibrato As Double, f0nuovo As Single()) As Integer
        End Function
        <DllImport("WGVoce64.dll", CallingConvention:=CallingConvention.StdCall)> Friend Shared Function WGV_Intona(x As Single(), n As Integer, fs As Integer, f0 As Single(), f0nuovo As Single(), quadri As Integer, y As Single()) As Integer
        End Function
    End Class

    Private Class N32
        <DllImport("WGVoce32.dll", CallingConvention:=CallingConvention.StdCall)> Friend Shared Function WGV_Versione() As Integer
        End Function
        <DllImport("WGVoce32.dll", CallingConvention:=CallingConvention.StdCall)> Friend Shared Function WGV_Ricampiona(x As Single(), n As Integer, da As Integer, a As Integer, y As Single(), ny As Integer) As Integer
        End Function
        <DllImport("WGVoce32.dll", CallingConvention:=CallingConvention.StdCall)> Friend Shared Function WGV_MdxStft(sx As Single(), dx As Single(), uscita As Single()) As Integer
        End Function
        <DllImport("WGVoce32.dll", CallingConvention:=CallingConvention.StdCall)> Friend Shared Function WGV_MdxIstft(ingresso As Single(), sx As Single(), dx As Single()) As Integer
        End Function
        <DllImport("WGVoce32.dll", CallingConvention:=CallingConvention.StdCall)> Friend Shared Function WGV_QuadriRmvpe(n As Integer) As Integer
        End Function
        <DllImport("WGVoce32.dll", CallingConvention:=CallingConvention.StdCall)> Friend Shared Function WGV_MelRmvpe(x As Single(), n As Integer, mel As Single(), colonne As Integer) As Integer
        End Function
        <DllImport("WGVoce32.dll", CallingConvention:=CallingConvention.StdCall)> Friend Shared Function WGV_DecodificaRmvpe(salienza As Single(), quadri As Integer, soglia As Single, f0 As Single()) As Integer
        End Function
        <DllImport("WGVoce32.dll", CallingConvention:=CallingConvention.StdCall)> Friend Shared Function WGV_CurvaCorrezione(f0voce As Single(), f0cantante As Single(), quadri As Integer, note As Integer(), accordatura As Double, forza As Double, vibrato As Double, f0nuovo As Single()) As Integer
        End Function
        <DllImport("WGVoce32.dll", CallingConvention:=CallingConvention.StdCall)> Friend Shared Function WGV_Intona(x As Single(), n As Integer, fs As Integer, f0 As Single(), f0nuovo As Single(), quadri As Integer, y As Single()) As Integer
        End Function
    End Class

    Private Shared ReadOnly _log As New Logger()
    Private Shared ReadOnly Is64 As Boolean = Environment.Is64BitProcess

    ''' <summary>Vero se la libreria nativa si carica e risponde.</summary>
    Public Shared Function Pronto() As Boolean
        Try
            Return If(Is64, N64.WGV_Versione(), N32.WGV_Versione()) >= 1
        Catch ex As Exception
            _log.ScriviLog("MotoreVoce.Pronto: " & ex.Message)
            Return False
        End Try
    End Function

    ''' <summary>Il segnale portato da una frequenza di campionamento a un'altra.</summary>
    Public Shared Function Ricampiona(x As Single(), da As Integer, a As Integer) As Single()
        Try
            If da = a Then Return CType(x.Clone(), Single())
            Dim ny As Integer = CInt(Math.Floor(CLng(x.Length) * CDbl(a) / da))
            Dim y(Math.Max(0, ny - 1)) As Single
            Dim scritti As Integer = If(Is64, N64.WGV_Ricampiona(x, x.Length, da, a, y, y.Length), N32.WGV_Ricampiona(x, x.Length, da, a, y, y.Length))
            If scritti < y.Length Then Array.Resize(y, Math.Max(0, scritti))
            Return y
        Catch ex As Exception
            _log.ScriviLog("MotoreVoce.Ricampiona: " & ex.Message)
            Throw
        End Try
    End Function

    Public Shared Sub MdxStft(sx As Single(), dx As Single(), uscita As Single())
        If If(Is64, N64.WGV_MdxStft(sx, dx, uscita), N32.WGV_MdxStft(sx, dx, uscita)) = 0 Then Throw New InvalidOperationException("WGV_MdxStft")
    End Sub

    Public Shared Sub MdxIstft(ingresso As Single(), sx As Single(), dx As Single())
        If If(Is64, N64.WGV_MdxIstft(ingresso, sx, dx), N32.WGV_MdxIstft(ingresso, sx, dx)) = 0 Then Throw New InvalidOperationException("WGV_MdxIstft")
    End Sub

    Public Shared Function QuadriRmvpe(n As Integer) As Integer
        Return If(Is64, N64.WGV_QuadriRmvpe(n), N32.WGV_QuadriRmvpe(n))
    End Function

    Public Shared Function MelRmvpe(x As Single(), mel As Single(), colonne As Integer) As Integer
        Return If(Is64, N64.WGV_MelRmvpe(x, x.Length, mel, colonne), N32.WGV_MelRmvpe(x, x.Length, mel, colonne))
    End Function

    Public Shared Sub DecodificaRmvpe(salienza As Single(), quadri As Integer, soglia As Single, f0 As Single())
        If Is64 Then N64.WGV_DecodificaRmvpe(salienza, quadri, soglia, f0) Else N32.WGV_DecodificaRmvpe(salienza, quadri, soglia, f0)
    End Sub

    Public Shared Function CurvaCorrezione(f0voce As Single(), f0cantante As Single(), quadri As Integer, note As Integer(), accordatura As Double, forza As Double, vibrato As Double, f0nuovo As Single()) As Integer
        Return If(Is64, N64.WGV_CurvaCorrezione(f0voce, f0cantante, quadri, note, accordatura, forza, vibrato, f0nuovo),
                  N32.WGV_CurvaCorrezione(f0voce, f0cantante, quadri, note, accordatura, forza, vibrato, f0nuovo))
    End Function

    Public Shared Function Intona(x As Single(), fs As Integer, f0 As Single(), f0nuovo As Single(), quadri As Integer, y As Single()) As Integer
        Return If(Is64, N64.WGV_Intona(x, x.Length, fs, f0, f0nuovo, quadri, y), N32.WGV_Intona(x, x.Length, fs, f0, f0nuovo, quadri, y))
    End Function
End Class

''' <summary>I due modelli (separazione e melodia): dove stanno, se ci sono, lo scaricamento dal centro di controllo, le sessioni ONNX.</summary>
Public NotInheritable Class ModelliCanzone
    Private Sub New()
    End Sub

    Private Shared ReadOnly _log As New Logger()
    Private Shared ReadOnly _blocco As New Object()
    Private Shared _separatore As InferenceSession
    Private Shared _melodia As InferenceSession
    Private Const CHIAVE As String = "registratore-canzone"
    Public Const FILE_SEPARAZIONE As String = "Kim_Vocal_2.onnx"
    Public Const FILE_MELODIA As String = "rmvpe.onnx"

    <DllImport("kernel32.dll", CharSet:=CharSet.Unicode, SetLastError:=True)>
    Private Shared Function LoadLibraryEx(nomeFile As String, hFile As IntPtr, flags As UInteger) As IntPtr
    End Function

    Public Shared Function Cartella() As String
        Return Path.Combine(WGDb.WGPercorsiApplicazione.CartellaModelli(), "registratore-canzone")
    End Function

    ''' <summary>Vero se i due modelli sono scaricati e completi.</summary>
    Public Shared Function Presenti() As Boolean
        Try
            Dim s As String = Path.Combine(Cartella(), FILE_SEPARAZIONE)
            Dim m As String = Path.Combine(Cartella(), FILE_MELODIA)
            Return File.Exists(s) AndAlso New FileInfo(s).Length > 60000000L AndAlso File.Exists(m) AndAlso New FileInfo(m).Length > 300000000L
        Catch ex As Exception
            _log.ScriviLog("ModelliCanzone.Presenti: " & ex.Message)
            Return False
        End Try
    End Function

    ''' <summary>Vero se lo scaricamento è già in corso nel centro di controllo.</summary>
    Public Shared Function InScaricamento() As Boolean
        Try
            Return AggiornamentoModelli.InPreparazione(CHIAVE)
        Catch ex As Exception
            _log.ScriviLog("ModelliCanzone.InScaricamento: " & ex.Message)
            Return False
        End Try
    End Function

    ''' <summary>
    ''' I due modelli: la separazione della voce (Kim_Vocal_2) e la melodia (RMVPE), sempre nell'ultima versione pubblicata; si aggiornano
    ''' da soli con AggiornamentoModelli.
    ''' </summary>
    Public Shared Function Gruppo() As GruppoModelli
        Return New GruppoModelli With {
            .Chiave = CHIAVE,
            .Descrizione = "modelli audio",
            .CartellaDestinazione = Cartella(),
            .Elementi = Function() New List(Of ElementoModello) From {
                New ElementoModello With {.Indirizzo = "https://github.com/TRvlvr/model_repo/releases/download/all_public_uvr_models/Kim_Vocal_2.onnx", .NomeFile = FILE_SEPARAZIONE, .DimensioneMinima = 60000000L},
                New ElementoModello With {.Indirizzo = "https://huggingface.co/lj1995/VoiceConversionWebUI/resolve/main/rmvpe.onnx", .NomeFile = FILE_MELODIA, .DimensioneMinima = 300000000L}},
            .Installato = AddressOf Presenti,
            .DopoInstallazione = AddressOf Azzera}
    End Function

    Public Shared Sub RegistraAggiornamento()
        AggiornamentoModelli.Registra(Gruppo())
    End Sub

    ''' <summary>Libera i modelli caricati, perché la prossima volta si carichino quelli appena aggiornati.</summary>
    Public Shared Sub Azzera()
        Try
            SyncLock _blocco
                If _separatore IsNot Nothing Then _separatore.Dispose()
                If _melodia IsNot Nothing Then _melodia.Dispose()
                _separatore = Nothing
                _melodia = Nothing
            End SyncLock
        Catch ex As Exception
            _log.ScriviLog("ModelliCanzone.Azzera: " & ex.Message)
        End Try
    End Sub

    Public Shared Function Scarica() As String
        Try
            If Presenti() Then Return "I modelli per la canzone ci sono già."
            Dim g As GruppoModelli = Gruppo()
            Dim alTermine As Action(Of String) =
                Sub(esito As String)
                    If esito = "" Then WGCentroDiControllo.GetInstance().AvvisaUtente("Modelli audio pronti.")
                End Sub
            If Not AggiornamentoModelli.Scarica(g, g.Elementi.Invoke(), alTermine) Then Return "Modelli audio già in scaricamento nel centro di controllo."
            Return ""
        Catch ex As Exception
            _log.ScriviLog("ModelliCanzone.Scarica: " & ex.Message & Environment.NewLine & ex.StackTrace)
            Return "Non sono riuscito ad avviare lo scaricamento dei modelli."
        End Try
    End Function

    ''' <summary>La libreria nativa di ONNX Runtime del programma (non quella di Windows, più vecchia).</summary>
    Private Shared Sub CaricaOnnxRuntime()
        Try
            Dim base As String = Application.StartupPath
            Dim arch As String = If(Environment.Is64BitProcess, "win-x64", "win-x86")
            For Each c As String In {base, Path.Combine(base, "runtimes", arch, "native")}
                Dim p As String = Path.Combine(c, "onnxruntime.dll")
                If File.Exists(p) Then
                    LoadLibraryEx(p, IntPtr.Zero, &H8UI)
                    Return
                End If
            Next
        Catch ex As Exception
            _log.ScriviLog("ModelliCanzone.CaricaOnnxRuntime: " & ex.Message)
        End Try
    End Sub

    Private Shared Function NuovaSessione(nome As String) As InferenceSession
        CaricaOnnxRuntime()
        Dim opzioni As New SessionOptions()
        opzioni.GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_ALL
        opzioni.IntraOpNumThreads = Math.Max(1, Math.Min(6, Environment.ProcessorCount - 1))
        Return New InferenceSession(Path.Combine(Cartella(), nome), opzioni)
    End Function

    Friend Shared Function Separatore() As InferenceSession
        SyncLock _blocco
            If _separatore Is Nothing Then _separatore = NuovaSessione(FILE_SEPARAZIONE)
            Return _separatore
        End SyncLock
    End Function

    Friend Shared Function Melodia() As InferenceSession
        SyncLock _blocco
            If _melodia Is Nothing Then _melodia = NuovaSessione(FILE_MELODIA)
            Return _melodia
        End SyncLock
    End Function
End Class

''' <summary>La melodia di una voce sola (RMVPE): l'altezza ogni 10 millesimi, in hertz (0 dove non c'è voce intonata).</summary>
Friend NotInheritable Class MelodiaVoce
    Private Sub New()
    End Sub

    Private Shared ReadOnly _log As New Logger()
    Private Shared ReadOnly _bloccoModello As New Object()

    ''' <summary>avanzamento, se c'è, riceve la parte fatta (da 0 a 1), finestra per finestra.</summary>
    Public Shared Function F0(x As Single(), fs As Integer, Optional avanzamento As Action(Of Double) = Nothing) As Single()
        Try
            Dim x16 As Single() = MotoreVoce.Ricampiona(x, fs, 16000)
            Dim quadri As Integer = MotoreVoce.QuadriRmvpe(x16.Length)
            Dim colonne As Integer = 32 * ((quadri - 1) \ 32 + 1)
            Dim mel(128 * colonne - 1) As Single
            MotoreVoce.MelRmvpe(x16, mel, colonne)
            ' il modello si fa girare a finestre di 2048 quadri (20 secondi) che si sovrappongono di 64 per parte
            Const FINESTRA As Integer = 2048, BORDO As Integer = 64
            Dim salienza(CLng(quadri) * 360 - 1) As Single
            Dim sessione As InferenceSession = ModelliCanzone.Melodia()
            Dim inizio As Integer = 0
            While inizio < quadri
                Dim larghezza As Integer = Math.Min(FINESTRA, colonne - inizio)
                larghezza = 32 * ((larghezza - 1) \ 32 + 1)
                Dim pezzo(128 * larghezza - 1) As Single
                For b As Integer = 0 To 127
                    Dim disponibili As Integer = Math.Min(larghezza, colonne - inizio)
                    Array.Copy(mel, b * colonne + inizio, pezzo, b * larghezza, disponibili)
                Next
                Dim uscita As Single()
                SyncLock _bloccoModello
                    Using r = sessione.Run(New List(Of NamedOnnxValue) From {NamedOnnxValue.CreateFromTensor("input", New DenseTensor(Of Single)(pezzo, New Integer() {1, 128, larghezza}))})
                        uscita = r.First().AsTensor(Of Single)().ToArray()
                    End Using
                End SyncLock
                ' si tengono i quadri lontani dai bordi della finestra (tranne all'inizio e alla fine)
                Dim da As Integer = If(inizio = 0, 0, BORDO)
                Dim a As Integer = If(inizio + larghezza >= colonne, larghezza, larghezza - BORDO)
                For q As Integer = da To a - 1
                    Dim quadro As Integer = inizio + q
                    If quadro >= quadri Then Exit For
                    Array.Copy(uscita, q * 360, salienza, CLng(quadro) * 360, 360)
                Next
                If inizio + larghezza >= colonne Then Exit While
                inizio += larghezza - 2 * BORDO
                AvanzamentoLavoro.Riporta(avanzamento, inizio / CDbl(Math.Max(1, quadri)))
            End While
            AvanzamentoLavoro.Riporta(avanzamento, 1.0)
            Dim f(quadri - 1) As Single
            MotoreVoce.DecodificaRmvpe(salienza, quadri, 0.03F, f)
            Return f
        Catch ex As Exception
            _log.ScriviLog("MelodiaVoce.F0: " & ex.Message & Environment.NewLine & ex.StackTrace)
            Throw
        End Try
    End Function
End Class

''' <summary>
''' L'avanzamento di un lavoro in più fasi: ogni fase riporta da 0 a 1 la sua parte, e qui diventa la percentuale del lavoro intero,
''' che va all'attesa a passi di 10 e senza mai tornare indietro.
''' </summary>
Public NotInheritable Class AvanzamentoLavoro
    Private Shared ReadOnly _log As New Logger()
    Private ReadOnly _riporta As Action(Of Integer)
    Private ReadOnly _blocco As New Object()
    Private _ultimo As Integer = -1
    Private Const PASSO As Integer = 10

    Public Sub New(riporta As Action(Of Integer))
        _riporta = riporta
    End Sub

    ''' <summary>La parte fatta del lavoro intero, da 0 a 1.</summary>
    Public Sub Imposta(parte As Double)
        Try
            If _riporta Is Nothing Then Return
            Dim valore As Integer = (CInt(Math.Floor(Math.Max(0.0, Math.Min(1.0, parte)) * 100.0)) \ PASSO) * PASSO
            SyncLock _blocco
                If valore <= _ultimo Then Return
                _ultimo = valore
            End SyncLock
            _riporta(valore)
        Catch ex As Exception
            _log.ScriviLog("AvanzamentoLavoro.Imposta: " & ex.Message)
        End Try
    End Sub

    ''' <summary>Una fase che va dalla parte da alla parte a del lavoro intero.</summary>
    Public Function Fase(da As Double, a As Double) As Action(Of Double)
        Return Sub(parte As Double) Imposta(da + (a - da) * Math.Max(0.0, Math.Min(1.0, parte)))
    End Function

    ''' <summary>Un tratto (da, a) di una fase che può non esserci.</summary>
    Public Shared Function Tratto(fase As Action(Of Double), da As Double, a As Double) As Action(Of Double)
        If fase Is Nothing Then Return Nothing
        Return Sub(parte As Double) Riporta(fase, da + (a - da) * Math.Max(0.0, Math.Min(1.0, parte)))
    End Function

    ''' <summary>Passa la parte a una fase che può non esserci.</summary>
    Public Shared Sub Riporta(fase As Action(Of Double), parte As Double)
        Try
            If fase IsNot Nothing Then fase(parte)
        Catch ex As Exception
            _log.ScriviLog("AvanzamentoLavoro.Riporta: " & ex.Message)
        End Try
    End Sub
End Class

''' <summary>La canzone divisa in voce del cantante e base, con la melodia del cantante; si fa una volta per canzone e si conserva.</summary>
Public NotInheritable Class SeparazioneCanzone
    Private Sub New()
    End Sub

    Private Shared ReadOnly _log As New Logger()
    Private Shared ReadOnly _blocco As New Object()
    Private Shared ReadOnly _lavori As New Dictionary(Of String, Task)(StringComparer.OrdinalIgnoreCase)
    ' quanto è fatto della divisione di ogni canzone in corso, da 0 a 1
    Private Shared ReadOnly _fatto As New Dictionary(Of String, Double)(StringComparer.OrdinalIgnoreCase)

    Private Shared Sub Segna(percorso As String, parte As Double)
        SyncLock _blocco
            _fatto(percorso) = parte
        End SyncLock
    End Sub

    Private Shared Function Fatto(percorso As String) As Double
        SyncLock _blocco
            Dim v As Double = 0
            If _fatto.TryGetValue(percorso, v) Then Return v
            Return 0
        End SyncLock
    End Function
    Private Const FS As Integer = 44100
    Private Const HOP As Integer = 1024, QUADRI As Integer = 256, BORDO As Integer = 3840
    Private Const PEZZO As Integer = HOP * (QUADRI - 1)
    Private Const UTILE As Integer = PEZZO - 2 * BORDO
    Private Const COMPENSAZIONE As Single = 1.009F

    ''' <summary>La cartella dei risultati di una canzone: cambia se il file cambia.</summary>
    Private Shared Function CartellaCanzone(percorso As String) As String
        Dim fi As New FileInfo(percorso)
        Dim chiave As String = fi.FullName.ToLowerInvariant() & "|" & fi.Length.ToString() & "|" & fi.LastWriteTimeUtc.Ticks.ToString()
        Using h As MD5 = MD5.Create()
            Dim impronta As String = BitConverter.ToString(h.ComputeHash(Encoding.UTF8.GetBytes(chiave))).Replace("-", "").ToLowerInvariant()
            Return Path.Combine(ModelliCanzone.Cartella(), "canzoni", impronta)
        End Using
    End Function

    Public Shared Function PercorsoVoce(percorso As String) As String
        Return Path.Combine(CartellaCanzone(percorso), "voce.wav")
    End Function

    Public Shared Function PercorsoBase(percorso As String) As String
        Return Path.Combine(CartellaCanzone(percorso), "base.wav")
    End Function

    Private Shared Function PercorsoMelodia(percorso As String) As String
        Return Path.Combine(CartellaCanzone(percorso), "melodia.f0")
    End Function

    ''' <summary>Vero se la canzone è già divisa e la melodia del cantante è pronta.</summary>
    Public Shared Function Pronta(percorso As String) As Boolean
        Try
            If String.IsNullOrEmpty(percorso) OrElse Not File.Exists(percorso) Then Return False
            Return File.Exists(PercorsoVoce(percorso)) AndAlso File.Exists(PercorsoBase(percorso)) AndAlso File.Exists(PercorsoMelodia(percorso))
        Catch ex As Exception
            _log.ScriviLog("SeparazioneCanzone.Pronta: " & ex.Message)
            Return False
        End Try
    End Function

    ''' <summary>Vero se le impostazioni chiedono la canzone divisa (intonazione sulla canzone, o voce del cantante abbassata o tolta).</summary>
    Public Shared Function Serve() As Boolean
        Try
            Return ImpostazioniMusica.Leggi("voce_fx_intonazione", "nessuna") = "canzone" OrElse ImpostazioniMusica.Leggi("voce_cantante", "abbassa") <> "lascia"
        Catch ex As Exception
            _log.ScriviLog("SeparazioneCanzone.Serve: " & ex.Message)
            Return False
        End Try
    End Function

    ''' <summary>Comincia a dividere la canzone in sottofondo (se servirà, se i modelli ci sono e se non è già fatta).</summary>
    Public Shared Sub AvviaSeServe(percorso As String)
        Try
            If String.IsNullOrEmpty(percorso) OrElse Not File.Exists(percorso) OrElse Not Serve() OrElse Not ModelliCanzone.Presenti() OrElse Pronta(percorso) Then Return
            Avvia(percorso)
        Catch ex As Exception
            _log.ScriviLog("SeparazioneCanzone.AvviaSeServe: " & ex.Message)
        End Try
    End Sub

    Private Shared Function Avvia(percorso As String) As Task
        SyncLock _blocco
            Dim t As Task = Nothing
            If _lavori.TryGetValue(percorso, t) AndAlso Not t.IsCompleted Then Return t
            t = Task.Run(Sub() Separa(percorso))
            _lavori(percorso) = t
            Return t
        End SyncLock
    End Function

    ''' <summary>Aspetta che la canzone sia divisa (la divide adesso, se non c'è). Vero se è pronta. avanzamento, se c'è, riceve la parte fatta.</summary>
    Public Shared Function Attendi(percorso As String, Optional avanzamento As Action(Of Double) = Nothing) As Boolean
        Try
            If String.IsNullOrEmpty(percorso) OrElse Not File.Exists(percorso) OrElse Not ModelliCanzone.Presenti() Then Return False
            If Pronta(percorso) Then
                AvanzamentoLavoro.Riporta(avanzamento, 1.0)
                Return True
            End If
            Dim lavoro As Task = Avvia(percorso)
            While Not lavoro.Wait(500)
                AvanzamentoLavoro.Riporta(avanzamento, Fatto(percorso))
            End While
            AvanzamentoLavoro.Riporta(avanzamento, 1.0)
            Return Pronta(percorso)
        Catch ex As Exception
            _log.ScriviLog("SeparazioneCanzone.Attendi: " & ex.Message)
            Return False
        End Try
    End Function

    ''' <summary>La melodia del cantante (un valore ogni 10 millesimi dall'inizio della canzone), Nothing se non c'è.</summary>
    Public Shared Function MelodiaCantante(percorso As String, Optional avanzamento As Action(Of Double) = Nothing) As Single()
        Try
            If Not Attendi(percorso, avanzamento) Then Return Nothing
            Dim b As Byte() = File.ReadAllBytes(PercorsoMelodia(percorso))
            Dim f(b.Length \ 4 - 1) As Single
            Buffer.BlockCopy(b, 0, f, 0, f.Length * 4)
            Return f
        Catch ex As Exception
            _log.ScriviLog("SeparazioneCanzone.MelodiaCantante: " & ex.Message)
            Return Nothing
        End Try
    End Function

    ''' <summary>Legge tutta la canzone in stereo a 44100 Hz.</summary>
    Private Shared Sub LeggiCanzone(percorso As String, ByRef sx As Single(), ByRef dx As Single())
        Using lettore As New AudioFileReader(percorso)
            Dim s As ISampleProvider = lettore
            If s.WaveFormat.Channels = 1 Then
                s = New MonoToStereoSampleProvider(s)
            ElseIf s.WaveFormat.Channels > 2 Then
                Dim mux As New MultiplexingSampleProvider(New ISampleProvider() {s}, 2)
                mux.ConnectInputToOutput(0, 0)
                mux.ConnectInputToOutput(1, 1)
                s = mux
            End If
            If s.WaveFormat.SampleRate <> FS Then s = New WdlResamplingSampleProvider(s, FS)
            Dim l As New List(Of Single)(), r As New List(Of Single)()
            Dim buf(16383) As Single
            Do
                Dim n As Integer = s.Read(buf, 0, buf.Length)
                If n <= 0 Then Exit Do
                For i As Integer = 0 To n - 2 Step 2
                    l.Add(buf(i))
                    r.Add(buf(i + 1))
                Next
            Loop
            sx = l.ToArray()
            dx = r.ToArray()
        End Using
    End Sub

    Private Shared Sub ScriviStereo(percorso As String, sx As Single(), dx As Single(), frequenza As Integer)
        Dim provvisorio As String = percorso & ".parziale"
        Using w As New WaveFileWriter(provvisorio, WaveFormat.CreateIeeeFloatWaveFormat(frequenza, 2))
            Dim blocco(8191) As Single
            Dim i As Integer = 0
            While i < sx.Length
                Dim n As Integer = Math.Min(4096, sx.Length - i)
                For k As Integer = 0 To n - 1
                    blocco(2 * k) = sx(i + k)
                    blocco(2 * k + 1) = dx(i + k)
                Next
                w.WriteSamples(blocco, 0, n * 2)
                i += n
            End While
        End Using
        If File.Exists(percorso) Then File.Delete(percorso)
        File.Move(provvisorio, percorso)
    End Sub

    ''' <summary>Divide la canzone (a pezzi di 6 secondi, come vuole il modello) e ne legge la melodia del cantante.</summary>
    Private Shared Sub Separa(percorso As String)
        Try
            Dim sx As Single() = Nothing, dx As Single() = Nothing
            LeggiCanzone(percorso, sx, dx)
            Dim n As Integer = sx.Length
            If n < FS Then Return
            ' la canzone con BORDO di silenzio prima e dopo, e il riempimento fino a un numero intero di pezzi utili
            Dim riempimento As Integer = UTILE - n Mod UTILE
            Dim totale As Integer = BORDO + n + riempimento + BORDO
            Dim ps(totale - 1) As Single, pd(totale - 1) As Single
            Array.Copy(sx, 0, ps, BORDO, n)
            Array.Copy(dx, 0, pd, BORDO, n)
            Dim vs(n + riempimento - 1) As Single, vd(n + riempimento - 1) As Single
            Dim spettro(4 * 3072 * 256 - 1) As Single
            Dim cs(PEZZO - 1) As Single, cd(PEZZO - 1) As Single
            Dim os(PEZZO - 1) As Single, od(PEZZO - 1) As Single
            Dim sessione As InferenceSession = ModelliCanzone.Separatore()
            Dim i As Integer = 0
            While i < n + riempimento
                Array.Copy(ps, i, cs, 0, PEZZO)
                Array.Copy(pd, i, cd, 0, PEZZO)
                MotoreVoce.MdxStft(cs, cd, spettro)
                Dim uscita As Single()
                Using r = sessione.Run(New List(Of NamedOnnxValue) From {NamedOnnxValue.CreateFromTensor("input", New DenseTensor(Of Single)(spettro, New Integer() {1, 4, 3072, 256}))})
                    uscita = r.First().AsTensor(Of Single)().ToArray()
                End Using
                MotoreVoce.MdxIstft(uscita, os, od)
                ' del pezzo si tiene la parte centrale (senza i bordi)
                Array.Copy(os, BORDO, vs, i, UTILE)
                Array.Copy(od, BORDO, vd, i, UTILE)
                i += UTILE
                ' la divisione è quasi tutto il lavoro; la melodia del cantante è l'ultimo decimo
                Segna(percorso, 0.9 * i / CDbl(n + riempimento))
            End While
            Dim voceS(n - 1) As Single, voceD(n - 1) As Single, baseS(n - 1) As Single, baseD(n - 1) As Single
            For k As Integer = 0 To n - 1
                voceS(k) = vs(k) * COMPENSAZIONE
                voceD(k) = vd(k) * COMPENSAZIONE
                baseS(k) = sx(k) - voceS(k)
                baseD(k) = dx(k) - voceD(k)
            Next
            ' la melodia del cantante, dalla sua voce da sola
            Dim mono(n - 1) As Single
            For k As Integer = 0 To n - 1
                mono(k) = (voceS(k) + voceD(k)) * 0.5F
            Next
            Dim f0 As Single() = MelodiaVoce.F0(mono, FS, Sub(parte As Double) Segna(percorso, 0.9 + 0.1 * parte))
            Dim cartella As String = CartellaCanzone(percorso)
            Directory.CreateDirectory(cartella)
            ScriviStereo(PercorsoVoce(percorso), voceS, voceD, FS)
            ScriviStereo(PercorsoBase(percorso), baseS, baseD, FS)
            Dim b(f0.Length * 4 - 1) As Byte
            Buffer.BlockCopy(f0, 0, b, 0, b.Length)
            File.WriteAllBytes(PercorsoMelodia(percorso), b)
        Catch ex As Exception
            _log.ScriviLog("SeparazioneCanzone.Separa: " & ex.Message & Environment.NewLine & ex.StackTrace)
        End Try
    End Sub
End Class

''' <summary>La tua voce portata sulla melodia del cantante (o sulle note della canzone dove lui non canta).</summary>
Public NotInheritable Class IntonazioneCanzone
    Private Sub New()
    End Sub

    Private Shared ReadOnly _log As New Logger()

    ''' <summary>Vero se si può fare: i modelli ci sono e il motore nativo si carica.</summary>
    Public Shared Function Disponibile() As Boolean
        Try
            Return ModelliCanzone.Presenti() AndAlso MotoreVoce.Pronto()
        Catch ex As Exception
            _log.ScriviLog("IntonazioneCanzone.Disponibile: " & ex.Message)
            Return False
        End Try
    End Function

    ''' <summary>
    ''' Intona la voce del file (stereo, 48000 Hz, a virgola mobile, già a tempo con la canzone: l'istante zero è l'inizio della canzone)
    ''' e la riscrive nello stesso file. Restituisce "" se è andata bene, altrimenti il motivo (e il file resta com'era).
    ''' </summary>
    Public Shared Function Applica(percorsoVoce As String, percorsoCanzone As String, effetti As ImpostazioniEffettiVoce, Optional avanzamento As Action(Of Double) = Nothing) As String
        Try
            ' la voce, mono
            Dim formato As WaveFormat
            Dim sx As New List(Of Single)()
            Using lettore As New WaveFileReader(percorsoVoce)
                formato = lettore.WaveFormat
                Dim canali As Integer = formato.Channels
                Dim campioni As ISampleProvider = lettore.ToSampleProvider()
                Dim buf(16383) As Single
                Do
                    Dim n As Integer = campioni.Read(buf, 0, buf.Length)
                    If n <= 0 Then Exit Do
                    For i As Integer = 0 To n - canali Step canali
                        sx.Add(buf(i))
                    Next
                Loop
            End Using
            Dim x As Single() = sx.ToArray()
            Dim fs As Integer = formato.SampleRate
            Dim problema As String = ""
            Dim y As Single() = Intonata(x, fs, percorsoCanzone, effetti, problema, AvanzamentoLavoro.Tratto(avanzamento, 0, 0.9))
            ' riverbero ed eco, se ci sono, vanno sulla voce intonata (o su quella com'era, se intonare non si è potuto)
            If effetti.CodaDopo Then y = EffettiVoce.AggiungiCoda(If(y, x), fs, effetti)
            If y Is Nothing Then Return problema
            ' si riscrive il file com'era (stessa frequenza, stessi canali), con la voce nuova su tutti i canali
            Dim provvisorio As String = percorsoVoce & ".intonata"
            Using w As New WaveFileWriter(provvisorio, WaveFormat.CreateIeeeFloatWaveFormat(fs, formato.Channels))
                Dim blocco(8191) As Single
                Dim i As Integer = 0
                Dim c As Integer = formato.Channels
                Dim perBlocco As Integer = blocco.Length \ c
                While i < y.Length
                    Dim n As Integer = Math.Min(perBlocco, y.Length - i)
                    For k As Integer = 0 To n - 1
                        For canale As Integer = 0 To c - 1
                            blocco(k * c + canale) = y(i + k)
                        Next
                    Next
                    w.WriteSamples(blocco, 0, n * c)
                    i += n
                End While
            End Using
            File.Delete(percorsoVoce)
            File.Move(provvisorio, percorsoVoce)
            AvanzamentoLavoro.Riporta(avanzamento, 1.0)
            Return problema
        Catch ex As Exception
            _log.ScriviLog("IntonazioneCanzone.Applica: " & ex.Message & Environment.NewLine & ex.StackTrace)
            Return "errore nell'intonazione: " & ex.Message
        End Try
    End Function

    ''' <summary>La voce intonata, o Nothing (e il motivo in problema) se non si è potuto.</summary>
    Private Shared Function Intonata(x As Single(), fs As Integer, percorsoCanzone As String, effetti As ImpostazioniEffettiVoce, ByRef problema As String, avanzamento As Action(Of Double)) As Single()
        Try
            If Not Disponibile() Then
                problema = "mancano i modelli per la canzone"
                Return Nothing
            End If
            If String.IsNullOrEmpty(percorsoCanzone) OrElse Not File.Exists(percorsoCanzone) Then
                problema = "manca la canzone"
                Return Nothing
            End If
            If x.Length < fs \ 2 Then
                problema = "la registrazione è troppo breve"
                Return Nothing
            End If
            ' se il brano non è ancora diviso, l'attesa della divisione è la parte più lunga
            Dim inizioVoce As Double = If(SeparazioneCanzone.Pronta(percorsoCanzone), 0.0, 0.6)
            Dim f0Cantante As Single() = SeparazioneCanzone.MelodiaCantante(percorsoCanzone, AvanzamentoLavoro.Tratto(avanzamento, 0, inizioVoce))
            If f0Cantante Is Nothing Then
                problema = "non sono riuscito a leggere la melodia della canzone"
                Return Nothing
            End If
            Dim f0Voce As Single() = MelodiaVoce.F0(x, fs, AvanzamentoLavoro.Tratto(avanzamento, inizioVoce, 0.9))
            Dim quadri As Integer = f0Voce.Length
            Dim cantante(quadri - 1) As Single
            Array.Copy(f0Cantante, cantante, Math.Min(quadri, f0Cantante.Length))
            ' le note e l'accordatura della canzone, per dove il cantante non canta
            Dim note(11) As Integer
            Dim accordatura As Double = 0
            Dim croma() As Double = Nothing
            If TonalitaSottofondo.Analizza(percorsoCanzone, croma, accordatura) Then
                Dim ammesse() As Boolean = TonalitaSottofondo.NoteDaCroma(croma)
                For i As Integer = 0 To 11
                    note(i) = If(ammesse IsNot Nothing AndAlso ammesse(i), 1, 0)
                Next
            End If
            Dim f0Nuovo(quadri - 1) As Single
            MotoreVoce.CurvaCorrezione(f0Voce, cantante, quadri, note, accordatura, effetti.ForzaMelodia / 100.0, effetti.VibratoMantenuto / 100.0, f0Nuovo)
            Dim y(x.Length - 1) As Single
            AvanzamentoLavoro.Riporta(avanzamento, 0.9)
            If MotoreVoce.Intona(x, fs, f0Voce, f0Nuovo, quadri, y) < 0 Then
                problema = "il motore non è riuscito a intonare la voce"
                Return Nothing
            End If
            Return y
        Catch ex As Exception
            _log.ScriviLog("IntonazioneCanzone.Intonata: " & ex.Message & Environment.NewLine & ex.StackTrace)
            problema = "errore nell'intonazione: " & ex.Message
            Return Nothing
        End Try
    End Function
End Class
