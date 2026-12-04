' ============================================================================================
' WGRegistratoreLezione - il registratore semplice delle lezioni (WinGabriel Scuola)
' ============================================================================================
'
' Non è il registratore vocale con le tracce, il sottofondo e gli effetti: fa una cosa sola. Invio avvia la registrazione, e Invio
' o Esc la fermano e la salvano subito come file audio nella cartella delle lezioni, senza domande e senza progetti. Mentre si
' registra, ogni tasto premuto mette un segnalibro nel punto della lezione (si salvano nel file .segnalibri accanto all'audio).
' La voce va direttamente sul disco, a blocchi: se il programma si chiude all'improvviso la lezione fino a quel punto c'è.
' ============================================================================================
Imports System
Imports System.Collections.Generic
Imports System.Globalization
Imports System.IO
Imports System.Linq
Imports System.Threading
Imports NAudio.Wave

Public NotInheritable Class RegistratoreLezione
    Implements IGestoreTastiMusicali

    Private Const IdRiga As String = "lezione"

    Private ReadOnly _log As New Logger()
    Private ReadOnly _nome As String
    Private ReadOnly _cartella As String
    Private _lista As WGMidiRiproduzione
    Private _timerFuoco As System.Threading.Timer
    Private _chiusa As Boolean
    Private _dispositivo As Integer

    Private _ingresso As WaveInEvent
    Private _scrittore As WaveFileWriter
    Private _percorso As String = ""
    Private _inRegistrazione As Boolean
    Private _byteScritti As Long
    Private _byteAlSecondo As Integer = 1
    Private ReadOnly _bloccoDati As New Object()
    Private ReadOnly _segnalibri As New List(Of Double)()
    Private ReadOnly _tastiGiu As New HashSet(Of Integer)()

    Private Sub New(nome As String, cartella As String)
        _nome = nome
        _cartella = cartella
    End Sub

    ''' <summary>Apre il registratore per una lezione nuova: il file si chiama come il nome dato e va nella cartella data.</summary>
    Public Shared Sub Avvia(nome As String, cartella As String)
        Try
            Dim r As New RegistratoreLezione(nome, cartella)
            r.Apri()
        Catch ex As Exception
            Dim log As New Logger()
            log.ScriviLog("RegistratoreLezione.Avvia: " & ex.Message & Environment.NewLine & ex.StackTrace)
            AiutoMusica.Messaggio("Non è stato possibile aprire il registratore della lezione.")
        End Try
    End Sub

    Private Sub Apri()
        If WaveInEvent.DeviceCount = 0 Then
            AiutoMusica.Messaggio("Non c'è nessun microfono collegato al computer.")
            Return
        End If
        _dispositivo = TrovaDispositivo(ImpostazioniMusica.Leggi("voce_microfono", ""))
        _lista = New WGMidiRiproduzione()
        _lista.multiselezioneConsentita = False
        _lista.impostaTitolo("Registrazione della lezione")
        AggiornaRiga()
        AddHandler _lista.escPremuto, AddressOf OnEsc
        AddHandler _lista.ElementoSelezionato, AddressOf OnInvio
        _lista.AggiornaOpzioni = AddressOf DefinisciOpzioni
        _lista.avvia()
        WGTastiera.GetInstance().ImpostaGestoreTastiMusicali(Me)
        _timerFuoco = New System.Threading.Timer(AddressOf ControllaFuoco, Nothing, 300, 300)
    End Sub

    Private Function TrovaDispositivo(nome As String) As Integer
        Try
            If nome <> "" Then
                For i As Integer = 0 To WaveInEvent.DeviceCount - 1
                    If String.Equals(WaveInEvent.GetCapabilities(i).ProductName, nome, StringComparison.OrdinalIgnoreCase) Then Return i
                Next
            End If
        Catch
        End Try
        Return 0
    End Function

    Private Function NomeMicrofono() As String
        Try
            Return WaveInEvent.GetCapabilities(_dispositivo).ProductName
        Catch
            Return "predefinito"
        End Try
    End Function

    ' ---- la riga e le opzioni ------------------------------------------------------------------------

    Private Function TestoRiga() As String
        If _inRegistrazione Then
            Return _nome & ", registrazione in corso, " & TestoDurata(Durata()) & ". Invio o Esc per fermare e salvare"
        End If
        Return _nome & ", pronta a registrare. Invio per cominciare"
    End Function

    Private Sub AggiornaRiga()
        Dim lista As WGMidiRiproduzione = _lista
        If lista IsNot Nothing Then
            lista.pulisci()
            lista.aggiungiElemento(TestoRiga(), IdRiga)
            lista.posiziona(IdRiga)
        End If
    End Sub

    Private Sub DefinisciOpzioni()
        _lista.pulisciOpzioni()
        _lista.aggiungiOpzione(If(_inRegistrazione, "Ferma e salva", "Registra"), AddressOf OpzioneRegistrazione)
        _lista.aggiungiOpzione("Durata", AddressOf OpzioneDurata)
        If Not _inRegistrazione Then _lista.aggiungiOpzione("Microfono", AddressOf OpzioneMicrofono)
    End Sub

    Private Sub OpzioneRegistrazione(sender As Object, e As EventArgs)
        AvviaOFerma()
    End Sub

    Private Sub OpzioneDurata(sender As Object, e As EventArgs)
        If _inRegistrazione Then
            AiutoMusica.Annuncia("Registrati " & TestoDurata(Durata()) & ", " & _segnalibri.Count.ToString() & If(_segnalibri.Count = 1, " segnalibro", " segnalibri"))
        Else
            AiutoMusica.Annuncia("Registrazione ferma")
        End If
    End Sub

    Private Sub OpzioneMicrofono(sender As Object, e As EventArgs)
        Try
            If _inRegistrazione Then Return
            Dim menu As New WGMenu()
            For i As Integer = 0 To WaveInEvent.DeviceCount - 1
                Dim indice As Integer = i
                Dim nome As String = WaveInEvent.GetCapabilities(i).ProductName
                menu.aggiungi(nome, Sub(s As Object, ev As EventArgs)
                                        _dispositivo = indice
                                        ImpostazioniMusica.Scrivi("voce_microfono", nome)
                                        AiutoMusica.Annuncia("Microfono scelto: " & nome)
                                    End Sub)
            Next
            menu.posiziona(Math.Max(0, _dispositivo))
            menu.avvia("Scegli il microfono")
        Catch ex As Exception
            _log.ScriviLog("RegistratoreLezione.OpzioneMicrofono: " & ex.Message)
        End Try
    End Sub

    ' ---- i tasti ------------------------------------------------------------------------------------------

    Private Sub OnInvio(id As String)
        AvviaOFerma()
    End Sub

    Private Sub OnEsc(sender As Object, e As EventArgs)
        Try
            If _inRegistrazione Then
                FermaESalva()
            Else
                Chiudi()
            End If
        Catch ex As Exception
            _log.ScriviLog("RegistratoreLezione.OnEsc: " & ex.Message & Environment.NewLine & ex.StackTrace)
            Chiudi()
        End Try
    End Sub

    Private Sub AvviaOFerma()
        Try
            If _chiusa Then Return
            If _inRegistrazione Then
                FermaESalva()
            Else
                Inizia()
            End If
        Catch ex As Exception
            _log.ScriviLog("RegistratoreLezione.AvviaOFerma: " & ex.Message & Environment.NewLine & ex.StackTrace)
            AiutoMusica.Messaggio("Non è stato possibile registrare la lezione.")
        End Try
    End Sub

    ''' <summary>Ogni tasto premuto mentre si registra mette un segnalibro (Invio ed Esc fermano la registrazione, i tasti di controllo da soli non contano).</summary>
    Public Function GestisciTasto(vkCode As Integer, scanCode As Integer, premuto As Boolean, shift As Boolean, modificatori As Boolean) As Boolean Implements IGestoreTastiMusicali.GestisciTasto
        Try
            If _chiusa Then Return False
            SyncLock _bloccoDati
                If Not _inRegistrazione Then
                    _tastiGiu.Clear()
                    Return False
                End If
                If Not premuto Then
                    _tastiGiu.Remove(vkCode)
                    Return False
                End If
                Select Case vkCode
                    Case &HD, &H1B, &H10, &H11, &H12, &H5B, &H5C, &HA0 To &HA5
                        Return False
                End Select
                If Not _tastiGiu.Add(vkCode) Then Return False
                _segnalibri.Add(Durata())
            End SyncLock
        Catch ex As Exception
            _log.ScriviLog("RegistratoreLezione.GestisciTasto: " & ex.Message)
        End Try
        Return False
    End Function

    ' ---- la registrazione ---------------------------------------------------------------------------

    Private Function Durata() As Double
        SyncLock _bloccoDati
            Return _byteScritti / CDbl(Math.Max(1, _byteAlSecondo))
        End SyncLock
    End Function

    Private Sub Inizia()
        Directory.CreateDirectory(_cartella)
        Dim nome As String = AiutoMusica.NomeFileSicuro(If(_nome <> "", _nome, "Lezione " & DateTime.Now.ToString("yyyy-MM-dd HH.mm", CultureInfo.InvariantCulture))).Trim()
        Dim destinazione As String = Path.Combine(_cartella, nome & ".wav")
        Dim n As Integer = 2
        While File.Exists(destinazione)
            destinazione = Path.Combine(_cartella, nome & " " & n.ToString(CultureInfo.InvariantCulture) & ".wav")
            n += 1
        End While
        ' un beep, senza parole: si sente prima che il microfono si apra, quindi non finisce nella lezione
        AiutoMusica.SegnaleInizio()
        SyncLock _bloccoDati
            _segnalibri.Clear()
            _tastiGiu.Clear()
            _byteScritti = 0
        End SyncLock
        Dim ultimoErrore As Exception = Nothing
        For Each frequenza As Integer In New Integer() {22050, 44100, 48000}
            Dim ingresso As New WaveInEvent()
            ingresso.DeviceNumber = _dispositivo
            ingresso.BufferMilliseconds = 100
            ingresso.NumberOfBuffers = 4
            ingresso.WaveFormat = New WaveFormat(frequenza, 16, 1)
            Dim scrittore As WaveFileWriter = Nothing
            Try
                scrittore = New WaveFileWriter(destinazione, ingresso.WaveFormat)
                _scrittore = scrittore
                _byteAlSecondo = ingresso.WaveFormat.AverageBytesPerSecond
                _percorso = destinazione
                AddHandler ingresso.DataAvailable, AddressOf OnDati
                _inRegistrazione = True
                ingresso.StartRecording()
                _ingresso = ingresso
                AggiornaRiga()
                Return
            Catch ex As Exception
                ultimoErrore = ex
                _inRegistrazione = False
                Try
                    RemoveHandler ingresso.DataAvailable, AddressOf OnDati
                    ingresso.Dispose()
                Catch
                End Try
                Try
                    If scrittore IsNot Nothing Then scrittore.Dispose()
                    If File.Exists(destinazione) Then File.Delete(destinazione)
                Catch
                End Try
                _scrittore = Nothing
            End Try
        Next
        _log.ScriviLog("RegistratoreLezione.Inizia: " & If(ultimoErrore IsNot Nothing, ultimoErrore.Message, ""))
        AiutoMusica.Messaggio("Non è stato possibile usare il microfono.")
    End Sub

    Private Sub OnDati(sender As Object, e As WaveInEventArgs)
        Try
            If e.BytesRecorded <= 0 Then Return
            SyncLock _bloccoDati
                If _scrittore Is Nothing Then Return
                _scrittore.Write(e.Buffer, 0, e.BytesRecorded)
                _scrittore.Flush()
                _byteScritti += e.BytesRecorded
            End SyncLock
        Catch ex As Exception
            _log.ScriviLog("RegistratoreLezione.OnDati: " & ex.Message)
        End Try
    End Sub

    ''' <summary>Ferma la registrazione, chiude il file e scrive i segnalibri accanto. Senza domande: la lezione è già salvata.</summary>
    Private Sub FermaESalva()
        If Not _inRegistrazione Then Return
        _inRegistrazione = False
        Try
            If _ingresso IsNot Nothing Then
                RemoveHandler _ingresso.DataAvailable, AddressOf OnDati
                Try
                    _ingresso.StopRecording()
                Catch
                End Try
                _ingresso.Dispose()
                _ingresso = Nothing
            End If
        Catch ex As Exception
            _log.ScriviLog("RegistratoreLezione.FermaESalva (microfono): " & ex.Message)
        End Try
        Dim durata As Double
        Dim segnalibri As List(Of Double)
        SyncLock _bloccoDati
            durata = _byteScritti / CDbl(Math.Max(1, _byteAlSecondo))
            segnalibri = New List(Of Double)(_segnalibri)
            Try
                If _scrittore IsNot Nothing Then _scrittore.Dispose()
            Catch ex As Exception
                _log.ScriviLog("RegistratoreLezione.FermaESalva (file): " & ex.Message)
            End Try
            _scrittore = Nothing
        End SyncLock
        Dim salvata As Boolean = False
        Try
            If durata < 1.0 Then
                If File.Exists(_percorso) Then File.Delete(_percorso)
            Else
                Dim righe As New List(Of String)()
                For Each x As Double In segnalibri.OrderBy(Function(v) v)
                    righe.Add(x.ToString("0.###", CultureInfo.InvariantCulture))
                Next
                File.WriteAllLines(Path.ChangeExtension(_percorso, ".segnalibri"), righe)
                salvata = True
            End If
        Catch ex As Exception
            _log.ScriviLog("RegistratoreLezione.FermaESalva (segnalibri): " & ex.Message)
        End Try
        Dim testo As String
        If durata < 1.0 Then
            testo = "La registrazione era troppo breve, non è stata salvata."
        ElseIf salvata Then
            testo = "Lezione salvata."
        Else
            testo = "Non è stato possibile salvare i segnalibri della lezione."
        End If
        Chiudi()
        AiutoMusica.Messaggio(testo)
    End Sub

    Private Shared Function TestoDurata(secondi As Double) As String
        Dim t As Integer = CInt(Math.Floor(secondi))
        Dim ore As Integer = t \ 3600
        Dim minuti As Integer = (t Mod 3600) \ 60
        Dim sec As Integer = t Mod 60
        Dim parti As New List(Of String)()
        If ore > 0 Then parti.Add(ore.ToString() & If(ore = 1, " ora", " ore"))
        If minuti > 0 Then parti.Add(minuti.ToString() & If(minuti = 1, " minuto", " minuti"))
        If sec > 0 OrElse parti.Count = 0 Then parti.Add(sec.ToString() & If(sec = 1, " secondo", " secondi"))
        Return String.Join(" e ", parti)
    End Function

    ''' <summary>Se l'elenco viene chiuso da qualcos'altro, anche il registratore si chiude (la lezione in corso si salva).</summary>
    Private Sub ControllaFuoco(stato As Object)
        Try
            If _chiusa Then Return
            Dim lista As WGMidiRiproduzione = _lista
            If lista Is Nothing Then Return
            If lista.Chiusa Then AiutoMusica.SuInterfaccia(Sub() ChiudiSalvando())
        Catch ex As Exception
            _log.ScriviLog("RegistratoreLezione.ControllaFuoco: " & ex.Message)
        End Try
    End Sub

    Private Sub ChiudiSalvando()
        If _chiusa Then Return
        If _inRegistrazione Then FermaESalva() Else Chiudi()
    End Sub

    Private Sub Chiudi()
        If _chiusa Then Return
        _chiusa = True
        Try
            Try
                WGTastiera.GetInstance().ImpostaGestoreTastiMusicali(Nothing)
            Catch
            End Try
            If _timerFuoco IsNot Nothing Then _timerFuoco.Dispose()
            _timerFuoco = Nothing
            If _lista IsNot Nothing Then
                Try
                    RemoveHandler _lista.escPremuto, AddressOf OnEsc
                    RemoveHandler _lista.ElementoSelezionato, AddressOf OnInvio
                    _lista.abbandona()
                Catch ex As Exception
                    _log.ScriviLog("RegistratoreLezione.Chiudi (lista): " & ex.Message)
                End Try
                _lista = Nothing
            End If
        Catch ex As Exception
            _log.ScriviLog("RegistratoreLezione.Chiudi: " & ex.Message & Environment.NewLine & ex.StackTrace)
        End Try
    End Sub

End Class
