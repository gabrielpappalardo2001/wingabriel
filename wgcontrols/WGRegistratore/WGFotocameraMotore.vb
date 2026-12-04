' ============================================================================================
' WGFotocameraMotore - la videocamera che manda i fotogrammi all'anteprima e, se serve, li registra
' ============================================================================================
'
' La videocamera si apre con le API di Windows (MediaCapture): l'anteprima arriva a fotogrammi, lo scatto aggiorna un jpeg, la
' registrazione scrive un mp4 con l'audio del microfono già in sincrono. ffmpeg resta per il ritaglio verticale e per unire effetti e
' sottofondo dopo la registrazione.
'
' Orizzontale o verticale: la verticale ritaglia al centro un'immagine 9:16, prima di tutto, così anteprima e video hanno lo stesso taglio.
' ============================================================================================
Imports System
Imports System.Collections.Generic
Imports System.Diagnostics
Imports System.Drawing
Imports System.Drawing.Imaging
Imports System.Globalization
Imports System.IO
Imports System.Text
Imports System.Threading

Public NotInheritable Class RipresaFotocamera
    Public Camera As String = ""
    Public Larghezza As Integer = 1280
    Public Altezza As Integer = 720
    Public Fps As Integer = 30
    Public Codec As String = ""
    Public FormatoPixel As String = ""
    Public Verticale As Boolean
    ''' <summary>0 alta, 1 media, 2 bassa.</summary>
    Public Qualita As Integer = 1
    ''' <summary>Se non è vuoto, il motore registra il video in questo file mp4 (con l'audio se c'è il microfono).</summary>
    Public FileVideo As String = ""
    ''' <summary>Se non è vuoto (modalità foto), il motore tiene aggiornato questo jpg con l'ultimo fotogramma.</summary>
    Public FileFotogramma As String = ""
End Class

Public NotInheritable Class MotoreFotocamera

    Private ReadOnly _log As New Logger()
    Private _sessione As FotocameraWindows.SessioneCattura
    Private _ripresa As RipresaFotocamera
    Private _fermato As Boolean

    ''' <summary>Un fotogramma dell'anteprima. Chi lo riceve ne diventa il proprietario e lo elimina.</summary>
    Public Event Fotogramma(immagine As Bitmap)
    ''' <summary>La videocamera si è fermata da sola (scollegata, occupata da un altro programma).</summary>
    Public Event Interrotta()

    ''' <summary>Di quanti millisecondi il primo fotogramma precede l'istante dato (preso con Stopwatch.GetTimestamp).</summary>
    Public Function MillisecondiPrimaDi(istante As Long) As Integer
        If _sessione Is Nothing Then Return 0
        Return _sessione.MillisecondiPrimaDi(istante)
    End Function

    Public ReadOnly Property ConAudioNativo As Boolean
        Get
            Return _sessione IsNot Nothing AndAlso _sessione.ConAudio
        End Get
    End Property

    ''' <summary>Apre la videocamera e aspetta il primo fotogramma. Restituisce "" se è andata bene, altrimenti il motivo.</summary>
    Public Function Avvia(r As RipresaFotocamera) As String
        Try
            Ferma()
            _fermato = False
            _ripresa = r
            Dim sessione As New FotocameraWindows.SessioneCattura()
            AddHandler sessione.Fotogramma, Sub(img As Bitmap) RaiseEvent Fotogramma(img)
            AddHandler sessione.Interrotta, Sub() If Not _fermato Then RaiseEvent Interrotta()
            Dim errore As String = sessione.Avvia(r, True)
            If errore = "negato" Then Return "Accesso alla fotocamera negato da Windows."
            If errore <> "" Then Return errore
            _sessione = sessione
            If r.FileVideo <> "" Then
                Dim rec As String = sessione.AvviaRegistrazione(r.FileVideo)
                If rec <> "" Then
                    _log.ScriviLog("MotoreFotocamera.Avvia (registrazione): " & rec)
                    Return "Non è stato possibile avviare la registrazione: " & rec
                End If
            End If
            Return ""
        Catch ex As Exception
            _log.ScriviLog("MotoreFotocamera.Avvia: " & ex.Message & Environment.NewLine & ex.StackTrace)
            Ferma()
            Return "Non è stato possibile aprire la videocamera: " & ex.Message
        End Try
    End Function

    ''' <summary>Avvia la registrazione sul file indicato senza chiudere l'anteprima. Restituisce "" se è andata bene.</summary>
    Public Function AvviaRegistrazione(percorso As String) As String
        Try
            If _sessione Is Nothing Then Return "La videocamera non è aperta."
            If _ripresa IsNot Nothing Then _ripresa.FileVideo = percorso
            Return _sessione.AvviaRegistrazione(percorso)
        Catch ex As Exception
            _log.ScriviLog("MotoreFotocamera.AvviaRegistrazione: " & ex.ToString())
            Return ex.Message
        End Try
    End Function

    ''' <summary>Ferma la registrazione e lascia accesa l'anteprima. Vero se il file video c'è.</summary>
    Public Function FermaRegistrazione() As Boolean
        Try
            If _sessione Is Nothing Then Return False
            Return _sessione.FermaRegistrazione()
        Catch ex As Exception
            _log.ScriviLog("MotoreFotocamera.FermaRegistrazione: " & ex.Message)
            Return False
        End Try
    End Function

    ''' <summary>Ferma la videocamera. Con la registrazione chiude bene il file mp4. Restituisce vero se il video c'è.</summary>
    Public Function Ferma() As Boolean
        _fermato = True
        Dim ok As Boolean = False
        Try
            If _sessione IsNot Nothing Then
                ok = _sessione.Ferma()
                _sessione.Dispose()
            End If
        Catch ex As Exception
            _log.ScriviLog("MotoreFotocamera.Ferma: " & ex.Message)
        End Try
        _sessione = Nothing
        Return ok
    End Function

    ''' <summary>I controlli hardware della videocamera attiva tramite le API di Windows.</summary>
    Public Function ElencoControlli() As List(Of ProprietaCamera)
        If _sessione IsNot Nothing Then Return _sessione.ElencoControlli()
        Return New List(Of ProprietaCamera)()
    End Function

    ''' <summary>Imposta un controllo sulla videocamera attiva tramite le API di Windows.</summary>
    Public Function ImpostaControllo(p As ProprietaCamera, valore As Integer, automatico As Boolean) As Boolean
        If _sessione IsNot Nothing Then Return _sessione.ImpostaControllo(p, valore, automatico)
        Return False
    End Function

    ''' <summary>Applica alla videocamera attiva tutti i controlli salvati nella configurazione.</summary>
    Public Sub ApplicaSalvati()
        If _sessione IsNot Nothing Then _sessione.ApplicaSalvati()
    End Sub

End Class
