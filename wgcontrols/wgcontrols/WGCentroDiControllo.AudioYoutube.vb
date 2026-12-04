Imports System.Collections.Generic
Imports System.Windows.Forms

' L'ascolto del centro di controllo (quello che parte dall'assistente) riproduce i video di YouTube con lo stesso lettore di YouTube
' del resto del programma (WGYoutubePlayer, la pagina player.php del sito), non con mpv. mpv resta per file, radio e canali TV.
' Il lettore sta in una finestra nascosta; pausa, volume, spostamenti e fine del video passano da qui.
Partial Public Class WGCentroDiControllo

    Private _ytAudio As WGYoutubePlayer
    Private _ytAudioRimandato As WGYoutubePlayer

    Private Function UsaYoutubeAudio() As Boolean
        Try
            Return _ytAudio IsNot Nothing AndAlso Not _ytAudio.IsDisposed
        Catch
            Return False
        End Try
    End Function

    Private Sub AvviaYoutubeAudio(url As String)
        Try
            If Not UsaYoutubeAudio() Then
                _ytAudio = New WGYoutubePlayer()
                AddHandler _ytAudio.VideoTerminato, AddressOf GestisciFineTraccia
                AddHandler _ytAudio.ErroreMedia, AddressOf GestisciFineTraccia
                AddHandler _ytAudio.VideoNonDisponibile, AddressOf GestisciFineTraccia
                _ytAudio.ContinuaInSottofondo()
            End If
            _ytAudio.RiproduciVideoYoutube(url)
            AgganciaYoutubeAudioAPannello()
        Catch ex As Exception
            _log.ScriviLog("WGCentroDiControllo.AvviaYoutubeAudio: " & ex.Message)
        End Try
    End Sub

    ' Il video si vede nel pannello video della finestra principale, come faceva con mpv.
    Private Sub AgganciaYoutubeAudioAPannello()
        Try
            If Not UsaYoutubeAudio() Then Return
            Dim contenitore As WGContenitore = WGContenitore.Istanza
            If contenitore Is Nothing OrElse contenitore.IsDisposed Then Return
            Dim handlePannello As IntPtr = contenitore.OttieniHandlePannelloVideo()
            If handlePannello = IntPtr.Zero Then Return
            contenitore.MostraPannelloVideo()
            _ytAudio.AgganciaAPannelloVideo(handlePannello)
        Catch ex As Exception
            _log.ScriviLog("WGCentroDiControllo.AgganciaYoutubeAudioAPannello: " & ex.Message)
        End Try
    End Sub

    Private Sub ChiudiLettoreYoutube(lettore As WGYoutubePlayer)
        Try
            If lettore Is Nothing OrElse lettore.IsDisposed Then Return
            RemoveHandler lettore.VideoTerminato, AddressOf GestisciFineTraccia
            RemoveHandler lettore.ErroreMedia, AddressOf GestisciFineTraccia
            RemoveHandler lettore.VideoNonDisponibile, AddressOf GestisciFineTraccia
            lettore.Pausa()
            lettore.SganciaDaPannelloVideo()
            lettore.Dispose()
        Catch
        End Try
    End Sub

    Private Sub FermaYoutubeAudio()
        Try
            Dim lettore As WGYoutubePlayer = _ytAudio
            _ytAudio = Nothing
            ChiudiLettoreYoutube(lettore)
        Catch ex As Exception
            _log.ScriviLog("WGCentroDiControllo.FermaYoutubeAudio: " & ex.Message)
        End Try
    End Sub

    ' Passaggio senza interruzioni: il video che suonava continua finché il nuovo non è partito (lo chiude FermaAudioRimandato).
    Private Sub RimandaYoutubeAudio()
        Try
            If Not UsaYoutubeAudio() Then Return
            Dim vecchio As WGYoutubePlayer = _ytAudioRimandato
            _ytAudioRimandato = _ytAudio
            _ytAudio = Nothing
            RemoveHandler _ytAudioRimandato.VideoTerminato, AddressOf GestisciFineTraccia
            RemoveHandler _ytAudioRimandato.ErroreMedia, AddressOf GestisciFineTraccia
            RemoveHandler _ytAudioRimandato.VideoNonDisponibile, AddressOf GestisciFineTraccia
            ChiudiLettoreYoutube(vecchio)
        Catch ex As Exception
            _log.ScriviLog("WGCentroDiControllo.RimandaYoutubeAudio: " & ex.Message)
        End Try
    End Sub

    ''' <summary>Il nuovo ascolto è partito: si chiude il video di YouTube che suonava prima, se c'era.</summary>
    Public Sub FermaAudioRimandato()
        Try
            Dim lettore As WGYoutubePlayer = _ytAudioRimandato
            _ytAudioRimandato = Nothing
            ChiudiLettoreYoutube(lettore)
        Catch ex As Exception
            _log.ScriviLog("WGCentroDiControllo.FermaAudioRimandato: " & ex.Message)
        End Try
    End Sub

    Private Function AudioInPausa() As Boolean
        Try
            If UsaYoutubeAudio() Then Return _ytAudio.InPausa
            Return _mpv IsNot Nothing AndAlso _mpv.IsPaused
        Catch
            Return False
        End Try
    End Function

    Private Sub RiprendiAudio()
        If UsaYoutubeAudio() Then
            _ytAudio.Riproduci()
        ElseIf _mpv IsNot Nothing Then
            _mpv.Riproduci()
        End If
    End Sub

    Private Sub PausaAudio()
        If UsaYoutubeAudio() Then
            _ytAudio.Pausa()
        ElseIf _mpv IsNot Nothing Then
            _mpv.Pausa()
        End If
    End Sub

    Private Sub ScorriAudio(secondi As Integer)
        If UsaYoutubeAudio() Then
            _ytAudio.Scorri(secondi)
        ElseIf _mpv IsNot Nothing Then
            _mpv.Seek(secondi)
        End If
    End Sub

    Private Sub CambiaVolumeAudio(delta As Integer)
        If UsaYoutubeAudio() Then
            _ytAudio.CambiaVolume(delta / 100.0)
        ElseIf _mpv IsNot Nothing Then
            _mpv.Volume = Math.Max(0, Math.Min(100, _mpv.Volume + delta))
        End If
    End Sub

    Private Function DurataAudioSecondi() As Double
        If UsaYoutubeAudio() Then Return _ytAudio.Durata.TotalSeconds
        Return If(_mpv Is Nothing, 0, _mpv.Durata.TotalSeconds)
    End Function

    Private Function PosizioneAudioSecondi() As Double
        If UsaYoutubeAudio() Then Return _ytAudio.PosizioneTemporale.TotalSeconds
        Return If(_mpv Is Nothing, 0, _mpv.PosizioneTemporale.TotalSeconds)
    End Function

    ''' <summary>
    ''' Aggiunge video alla fine di quello che sta suonando (per esempio il resto di un mix letto mentre già si ascolta il primo).
    ''' Salta quelli già presenti. Non fa niente se non c'è un ascolto in corso.
    ''' </summary>
    Public Sub AccodaElementiAudio(indirizzi As List(Of String))
        Try
            If indirizzi Is Nothing OrElse Not _inEsecuzioneAudio Then Return
            Dim presenti As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)
            For Each e As elemento In _elementiAudio
                presenti.Add(e.path)
            Next
            For Each indirizzo As String In indirizzi
                If String.IsNullOrWhiteSpace(indirizzo) OrElse Not presenti.Add(indirizzo) Then Continue For
                Dim el As New elemento()
                el.path = indirizzo
                el.tipo = If(indirizzo.StartsWith("http", StringComparison.OrdinalIgnoreCase), ElementType.YouTube, ElementType.File)
                _elementiAudio.Add(el)
            Next
        Catch ex As Exception
            _log.ScriviLog("WGCentroDiControllo.AccodaElementiAudio: " & ex.Message)
        End Try
    End Sub

End Class
