Imports System.Diagnostics
Imports System.IO
Imports System.Text
Imports System.Threading
Imports NAudio.Wave
Imports NAudio.Wave.SampleProviders
Imports wgcontrols
Imports WGRadioTv

' ============================================================================================
' SuoneriaSveglia - con che cosa suona una sveglia: il tono, un brano, una radio preferita o le notizie di un giornale
' ============================================================================================
'
' Il brano e la radio passano da ffmpeg (che apre qualunque formato e qualunque flusso) e vanno a NAudio, con il volume che
' parte basso e arriva al massimo in un minuto. Il brano ricomincia da capo finché la sveglia suona. Le notizie: un giro di
' tono, poi la voce di WinGabriel legge i titoli più recenti del giornale scelto.
' Se il brano o la radio non partono entro quindici secondi (file sparito, rete assente) o i titoli non arrivano, suona il
' tono: una sveglia deve suonare sempre.
' ============================================================================================

Friend NotInheritable Class SuonoSveglia
    Public Const Tono As String = "tono"
    Public Const Brano As String = "brano"
    Public Const Radio As String = "radio"
    Public Const Notizie As String = "notizie"

    Public Tipo As String = Tono
    ''' <summary>Il percorso del brano, l'indirizzo della radio o l'indirizzo del giornale.</summary>
    Public Valore As String = ""
    ''' <summary>Il nome del brano, della radio o del giornale, per le descrizioni.</summary>
    Public Nome As String = ""

    Public Function Codifica() As String
        If Tipo = Tono Then Return ""
        Return Convert.ToBase64String(Encoding.UTF8.GetBytes(Tipo & vbLf & Valore & vbLf & Nome))
    End Function

    Public Shared Function Decodifica(testo As String) As SuonoSveglia
        Dim s As New SuonoSveglia()
        Try
            If String.IsNullOrWhiteSpace(testo) Then Return s
            Dim p As String() = Encoding.UTF8.GetString(Convert.FromBase64String(testo.Trim())).Split(ChrW(10))
            If p.Length < 3 Then Return s
            s.Tipo = p(0)
            s.Valore = p(1)
            s.Nome = p(2)
            If s.Tipo <> Brano AndAlso s.Tipo <> Radio AndAlso s.Tipo <> Notizie Then Return New SuonoSveglia()
        Catch ex As Exception
            Dim log As New Logger()
            log.ScriviLog("SuonoSveglia.Decodifica: " & ex.Message)
            Return New SuonoSveglia()
        End Try
        Return s
    End Function

    Public Function Descrizione() As String
        Select Case Tipo
            Case Brano : Return "con il brano musicale " & Nome
            Case Radio : Return "con la radio " & Nome
            Case Notizie : Return "con la lettura del giornale " & Nome
            Case Else : Return "con il tono predefinito"
        End Select
    End Function
End Class

''' <summary>Suona un brano o una radio con ffmpeg e NAudio, con il volume che sale piano.</summary>
Friend NotInheritable Class RiproduttoreSveglia
    Implements IDisposable

    Private Const Campionamento As Integer = 44100
    Private Const SecondiSalita As Double = 60
    Private Const VolumeIniziale As Single = 0.12F

    Private ReadOnly _log As New Logger()
    Private _ffmpeg As Process
    Private _uscita As WaveOutEvent
    Private _buffer As BufferedWaveProvider
    Private _volume As VolumeSampleProvider
    Private _thread As Thread
    Private _salita As System.Threading.Timer
    Private _fermato As Boolean
    Private ReadOnly _partito As New ManualResetEvent(False)
    Private ReadOnly _orologio As New Stopwatch()

    ''' <summary>Avvia il suono. Restituisce False se entro quindici secondi non arriva niente da suonare.</summary>
    Public Function Avvia(sorgente As String, ripeti As Boolean) As Boolean
        Try
            Dim eseguibile As String = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "ffmpeg.exe")
            If Not File.Exists(eseguibile) OrElse String.IsNullOrWhiteSpace(sorgente) Then Return False
            Dim inRete As Boolean = sorgente.StartsWith("http", StringComparison.OrdinalIgnoreCase)
            If Not inRete AndAlso Not File.Exists(sorgente) Then Return False

            Dim argomenti As New StringBuilder("-hide_banner -loglevel error -nostdin ")
            If inRete Then
                argomenti.Append("-reconnect 1 -reconnect_streamed 1 -reconnect_delay_max 5 ")
            ElseIf ripeti Then
                argomenti.Append("-stream_loop -1 ")
            End If
            argomenti.Append("-i """ & sorgente & """ -vn -f s16le -ac 2 -ar " & Campionamento & " pipe:1")

            Dim info As New ProcessStartInfo(eseguibile, argomenti.ToString())
            info.UseShellExecute = False
            info.CreateNoWindow = True
            info.RedirectStandardOutput = True
            info.RedirectStandardError = True
            _ffmpeg = Process.Start(info)
            AddHandler _ffmpeg.ErrorDataReceived, Sub(o, e) If Not String.IsNullOrWhiteSpace(e.Data) Then _log.ScriviLog("RiproduttoreSveglia ffmpeg: " & e.Data)
            _ffmpeg.BeginErrorReadLine()

            _buffer = New BufferedWaveProvider(New WaveFormat(Campionamento, 16, 2))
            _buffer.DiscardOnBufferOverflow = True     ' il buffer tiene cinque secondi: Leggi non lo riempie oltre i tre
            _volume = New VolumeSampleProvider(_buffer.ToSampleProvider())
            _volume.Volume = VolumeIniziale

            _thread = New Thread(AddressOf Leggi)
            _thread.IsBackground = True
            _thread.Name = "Sveglia ffmpeg"
            _thread.Start()

            If Not _partito.WaitOne(15000) Then
                _log.ScriviLog("RiproduttoreSveglia.Avvia: niente da suonare da " & If(inRete, "un flusso in rete", "un file"))
                Ferma()
                Return False
            End If

            _uscita = New WaveOutEvent()
            _uscita.Init(_volume)
            _uscita.Play()
            _orologio.Restart()
            _salita = New System.Threading.Timer(AddressOf AlzaVolume, Nothing, 1000, 1000)
            Return True
        Catch ex As Exception
            _log.ScriviLog("RiproduttoreSveglia.Avvia: " & ex.Message)
            Ferma()
            Return False
        End Try
    End Function

    Private Sub Leggi()
        Try
            Dim pezzo(16383) As Byte
            Dim uscita As Stream = _ffmpeg.StandardOutput.BaseStream
            While Not _fermato
                ' Un file si decodifica più in fretta del tempo reale: si aspetta finché nel buffer restano più di tre secondi.
                While Not _fermato AndAlso _buffer.BufferedDuration.TotalSeconds > 3
                    Thread.Sleep(100)
                End While
                Dim letti As Integer = uscita.Read(pezzo, 0, pezzo.Length)
                If letti <= 0 Then Exit While
                _buffer.AddSamples(pezzo, 0, letti)
                If _buffer.BufferedDuration.TotalSeconds >= 1 Then _partito.Set()
            End While
            If Not _fermato AndAlso _buffer.BufferedBytes > 0 Then _partito.Set()
        Catch ex As Exception
            If Not _fermato Then _log.ScriviLog("RiproduttoreSveglia.Leggi: " & ex.Message)
        End Try
    End Sub

    Private Sub AlzaVolume(stato As Object)
        Try
            If _fermato OrElse _volume Is Nothing Then Return
            Dim frazione As Double = Math.Min(1.0, _orologio.Elapsed.TotalSeconds / SecondiSalita)
            _volume.Volume = CSng(VolumeIniziale + (1.0 - VolumeIniziale) * frazione)
            If frazione >= 1.0 AndAlso _salita IsNot Nothing Then
                _salita.Dispose()
                _salita = Nothing
            End If
        Catch ex As Exception
            _log.ScriviLog("RiproduttoreSveglia.AlzaVolume: " & ex.Message)
        End Try
    End Sub

    Public Sub Ferma()
        _fermato = True
        Try
            If _salita IsNot Nothing Then
                _salita.Dispose()
                _salita = Nothing
            End If
        Catch ex As Exception
            _log.ScriviLog("RiproduttoreSveglia.Ferma timer: " & ex.Message)
        End Try
        Try
            If _uscita IsNot Nothing Then
                _uscita.Stop()
                _uscita.Dispose()
                _uscita = Nothing
            End If
        Catch ex As Exception
            _log.ScriviLog("RiproduttoreSveglia.Ferma uscita: " & ex.Message)
        End Try
        Try
            If _ffmpeg IsNot Nothing Then
                If Not _ffmpeg.HasExited Then _ffmpeg.Kill()
                _ffmpeg.Dispose()
                _ffmpeg = Nothing
            End If
        Catch ex As Exception
            _log.ScriviLog("RiproduttoreSveglia.Ferma ffmpeg: " & ex.Message)
        End Try
    End Sub

    Public Sub Dispose() Implements IDisposable.Dispose
        Ferma()
    End Sub
End Class

''' <summary>Le scelte del suono, per una sveglia nuova o già impostata.</summary>
Friend NotInheritable Class SceltaSuonoSveglia

    Private Shared ReadOnly _log As New Logger()
    Private Shared _dialogo As WGFileDialog

    Private Sub New()
    End Sub

    Private Shared Sub Messaggio(testo As String)
        Try
            Dim m As New WGMessaggi()
            m.Messaggio(testo)
            m.ShowDialog()
        Catch ex As Exception
            _log.ScriviLog("SceltaSuonoSveglia.Messaggio: " & ex.Message)
        End Try
    End Sub

    ''' <summary>Mostra le scelte e chiama fatto con il suono scelto; con Esc non chiama niente.</summary>
    Public Shared Sub Mostra(fatto As Action(Of SuonoSveglia))
        Try
            Dim lista As New WGMenuLista()
            lista.invioNonConsentito = False
            lista.multiselezioneConsentita = False
            lista.impostaTitolo("Modalità di risveglio")
            lista.aggiungiElemento("Tono normale", SuonoSveglia.Tono)
            lista.aggiungiElemento("Brano musicale", SuonoSveglia.Brano)
            lista.aggiungiElemento("Stazione radio", SuonoSveglia.Radio)
            lista.aggiungiElemento("Ultime notizie", SuonoSveglia.Notizie)
            AddHandler lista.escPremuto, Sub() lista.abbandona()
            AddHandler lista.ElementoSelezionato,
                Sub(id As String)
                    Try
                        lista.abbandona()
                        Select Case id
                            Case SuonoSveglia.Brano : ScegliBrano(fatto)
                            Case SuonoSveglia.Radio : ScegliRadio(fatto)
                            Case SuonoSveglia.Notizie : ScegliGiornale(fatto)
                            Case Else : fatto(New SuonoSveglia())
                        End Select
                    Catch ex As Exception
                        _log.ScriviLog("SceltaSuonoSveglia.Mostra selezione: " & ex.Message)
                    End Try
                End Sub
            lista.avvia()
        Catch ex As Exception
            _log.ScriviLog("SceltaSuonoSveglia.Mostra: " & ex.Message & Environment.NewLine & ex.StackTrace)
        End Try
    End Sub

    Private Shared Sub ScegliBrano(fatto As Action(Of SuonoSveglia))
        Try
            _dialogo = New WGFileDialog()
            _dialogo.MultiselezioneConsentita = False
            For Each estensione As String In New String() {".mp3", ".wav", ".wma", ".m4a", ".aac", ".flac", ".ogg", ".opus", ".aif", ".aiff", ".mp2"}
                _dialogo.AggiungiEstensione(estensione)
            Next
            AddHandler _dialogo.selezioneterminata,
                Sub(elementi As List(Of String))
                    Try
                        If elementi Is Nothing OrElse elementi.Count = 0 OrElse Not File.Exists(elementi(0)) Then Return
                        Dim s As New SuonoSveglia()
                        s.Tipo = SuonoSveglia.Brano
                        s.Valore = elementi(0)
                        s.Nome = Path.GetFileNameWithoutExtension(elementi(0))
                        fatto(s)
                    Catch ex As Exception
                        _log.ScriviLog("SceltaSuonoSveglia.ScegliBrano scelto: " & ex.Message)
                    End Try
                End Sub
            _dialogo.Avvia()
        Catch ex As Exception
            _log.ScriviLog("SceltaSuonoSveglia.ScegliBrano: " & ex.Message & Environment.NewLine & ex.StackTrace)
        End Try
    End Sub

    Private Shared Sub ScegliRadio(fatto As Action(Of SuonoSveglia))
        Try
            Dim preferite As List(Of RadioTvDatabase.VoceRaccolta) = RadioTvDatabase.GetInstance().OttieniPreferiti(RadioTvDatabase.TipoElemento.Radio)
            Dim db As RadioDb = RadioDb.GetInstance()
            Dim stazioni As New List(Of RadioDb.StazioneRadio)()
            If preferite IsNot Nothing Then
                For Each v As RadioTvDatabase.VoceRaccolta In preferite
                    Try
                        Dim st As RadioDb.StazioneRadio = db.TrovaPerId(v.Id)
                        If st IsNot Nothing AndAlso Not String.IsNullOrWhiteSpace(st.UrlRiproduzione) Then stazioni.Add(st)
                    Catch exStazione As Exception
                        _log.ScriviLog("SceltaSuonoSveglia.ScegliRadio stazione: " & exStazione.Message)
                    End Try
                Next
            End If
            If stazioni.Count = 0 Then
                Messaggio("Nessuna radio salvata tra i preferiti.")
                Return
            End If
            Dim lista As New WGMenuLista()
            lista.invioNonConsentito = False
            lista.multiselezioneConsentita = False
            lista.impostaTitolo("Radio preferite")
            For i As Integer = 0 To stazioni.Count - 1
                lista.aggiungiElemento(stazioni(i).Nome, i.ToString())
            Next
            AddHandler lista.escPremuto, Sub() lista.abbandona()
            AddHandler lista.ElementoSelezionato,
                Sub(id As String)
                    Try
                        lista.abbandona()
                        Dim st As RadioDb.StazioneRadio = stazioni(CInt(id))
                        Dim s As New SuonoSveglia()
                        s.Tipo = SuonoSveglia.Radio
                        s.Valore = st.UrlRiproduzione
                        s.Nome = st.Nome
                        fatto(s)
                    Catch ex As Exception
                        _log.ScriviLog("SceltaSuonoSveglia.ScegliRadio scelta: " & ex.Message)
                    End Try
                End Sub
            lista.avvia()
        Catch ex As Exception
            _log.ScriviLog("SceltaSuonoSveglia.ScegliRadio: " & ex.Message & Environment.NewLine & ex.StackTrace)
        End Try
    End Sub

    Private Shared Sub ScegliGiornale(fatto As Action(Of SuonoSveglia))
        Try
            Dim giornali As List(Of Quotidiano) = New ElencoQuotidiani().OttieniTuttiIQuotidiani()
            If giornali Is Nothing OrElse giornali.Count = 0 Then
                Messaggio("Nessun giornale disponibile nella memoria.")
                Return
            End If
            Dim lista As New WGMenuLista()
            lista.invioNonConsentito = False
            lista.multiselezioneConsentita = False
            lista.impostaTitolo("Giornali salvati")
            For i As Integer = 0 To giornali.Count - 1
                lista.aggiungiElemento(giornali(i).Titolo, i.ToString())
            Next
            AddHandler lista.escPremuto, Sub() lista.abbandona()
            AddHandler lista.ElementoSelezionato,
                Sub(id As String)
                    Try
                        lista.abbandona()
                        Dim g As Quotidiano = giornali(CInt(id))
                        Dim s As New SuonoSveglia()
                        s.Tipo = SuonoSveglia.Notizie
                        s.Valore = g.Url
                        s.Nome = g.Titolo
                        fatto(s)
                    Catch ex As Exception
                        _log.ScriviLog("SceltaSuonoSveglia.ScegliGiornale scelta: " & ex.Message)
                    End Try
                End Sub
            lista.avvia()
        Catch ex As Exception
            _log.ScriviLog("SceltaSuonoSveglia.ScegliGiornale: " & ex.Message & Environment.NewLine & ex.StackTrace)
        End Try
    End Sub

    ''' <summary>I titoli più recenti del giornale salvato con questo indirizzo, pronti da leggere; vuoto se non arrivano.</summary>
    Public Shared Function TestoNotizie(urlGiornale As String, nome As String) As String
        Try
            Dim giornale As Quotidiano = Nothing
            For Each g As Quotidiano In New ElencoQuotidiani().OttieniTuttiIQuotidiani()
                If String.Equals(g.Url, urlGiornale, StringComparison.OrdinalIgnoreCase) Then
                    giornale = g
                    Exit For
                End If
            Next
            If giornale Is Nothing Then Return ""
            Dim articoli As List(Of Articolo) = FabbricaGestoreArticoli.Crea(giornale).OttieniUltimiArticoli(8)
            If articoli Is Nothing OrElse articoli.Count = 0 Then Return ""
            Dim sb As New StringBuilder("Ecco i titoli principali tratti da " & nome & ". ")
            For Each a As Articolo In articoli
                Dim titolo As String = If(a.Titolo, "").Trim()
                If titolo = "" Then Continue For
                sb.Append(titolo.TrimEnd("."c))
                sb.Append(". ")
            Next
            Return sb.ToString().Trim()
        Catch ex As Exception
            _log.ScriviLog("SceltaSuonoSveglia.TestoNotizie: " & ex.Message)
            Return ""
        End Try
    End Function
End Class
