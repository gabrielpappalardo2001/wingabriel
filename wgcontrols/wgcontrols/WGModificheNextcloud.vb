Imports System.Collections.Generic
Imports System.IO
Imports System.Threading
Imports System.Threading.Tasks

''' <summary>
''' Tiene d'occhio i file di Nextcloud aperti sul computer (scaricati in una cartella temporanea): quando l'utente li salva con l'editor, con Word o con
''' un altro programma, le modifiche tornano su Nextcloud. Se nel frattempo qualcuno ha cambiato il file sul server, quello del server non si
''' sovrascrive: le modifiche si salvano accanto, con un altro nome, e l'utente è avvisato.
''' </summary>
Public NotInheritable Class ModificheNextcloud

    Private NotInheritable Class Voce
        Public Dav As WGNextcloudDav
        Public Remoto As String = ""
        Public Locale As String = ""
        Public Etag As String = ""
        Public UltimaFirma As String = ""
        Public Osservatore As FileSystemWatcher
        Public Temporizzatore As System.Threading.Timer
        Public Tentativi As Integer = 0
        Public InCorso As Integer = 0
        Public UltimaAttivita As DateTime = DateTime.Now
    End Class

    Private Shared ReadOnly _voci As New Dictionary(Of String, Voce)(StringComparer.OrdinalIgnoreCase)
    Private Shared ReadOnly _blocco As New Object()
    Private Shared ReadOnly _log As New Logger()

    Private Sub New()
    End Sub

    Private Shared Function Firma(percorso As String) As String
        Try
            Dim i As New FileInfo(percorso)
            Return i.LastWriteTimeUtc.Ticks.ToString() & "|" & i.Length.ToString()
        Catch
            Return ""
        End Try
    End Function

    ''' <summary>Comincia a seguire un file scaricato da Nextcloud: ogni salvataggio torna sul server. etag è il segno di versione che aveva al momento dello scaricamento.</summary>
    Public Shared Sub Segui(dav As WGNextcloudDav, percorsoRemoto As String, percorsoLocale As String, etag As String)
        Try
            If dav Is Nothing OrElse String.IsNullOrEmpty(percorsoRemoto) OrElse Not File.Exists(percorsoLocale) Then Return
            SyncLock _blocco
                Pulisci()
                Dim vecchia As Voce = Nothing
                If _voci.TryGetValue(percorsoLocale, vecchia) Then Chiudi(vecchia)
                Dim v As New Voce()
                v.Dav = dav
                v.Remoto = percorsoRemoto
                v.Locale = percorsoLocale
                v.Etag = If(etag, "")
                v.UltimaFirma = Firma(percorsoLocale)
                v.Osservatore = New FileSystemWatcher(Path.GetDirectoryName(percorsoLocale))
                v.Osservatore.NotifyFilter = NotifyFilters.LastWrite Or NotifyFilters.Size Or NotifyFilters.FileName
                v.Osservatore.IncludeSubdirectories = False
                Dim voce As Voce = v
                Dim cambiato As FileSystemEventHandler = Sub(s As Object, e As FileSystemEventArgs) Programma(voce, e.FullPath)
                Dim rinominato As RenamedEventHandler = Sub(s As Object, e As RenamedEventArgs) Programma(voce, e.FullPath)
                AddHandler v.Osservatore.Changed, cambiato
                AddHandler v.Osservatore.Created, cambiato
                AddHandler v.Osservatore.Renamed, rinominato
                v.Temporizzatore = New System.Threading.Timer(Sub(stato As Object) ControllaESalva(voce), Nothing, Timeout.Infinite, Timeout.Infinite)
                v.Osservatore.EnableRaisingEvents = True
                _voci(percorsoLocale) = v
            End SyncLock
        Catch ex As Exception
            _log.ScriviLog("ModificheNextcloud.Segui: " & ex.Message)
        End Try
    End Sub

    Private Shared Sub Chiudi(v As Voce)
        Try
            If v.Osservatore IsNot Nothing Then
                v.Osservatore.EnableRaisingEvents = False
                v.Osservatore.Dispose()
            End If
            If v.Temporizzatore IsNot Nothing Then v.Temporizzatore.Dispose()
        Catch
        End Try
    End Sub

    ' Si smette di seguire i file che non si toccano da più di un giorno.
    Private Shared Sub Pulisci()
        Dim vecchi As New List(Of String)
        For Each coppia As KeyValuePair(Of String, Voce) In _voci
            If (DateTime.Now - coppia.Value.UltimaAttivita).TotalHours > 24 Then vecchi.Add(coppia.Key)
        Next
        For Each chiave As String In vecchi
            Chiudi(_voci(chiave))
            _voci.Remove(chiave)
        Next
    End Sub

    ' Il file è cambiato: si aspetta che il programma finisca di scrivere (due secondi senza altre modifiche) e poi si carica.
    Private Shared Sub Programma(v As Voce, percorso As String)
        Try
            If Not String.Equals(percorso, v.Locale, StringComparison.OrdinalIgnoreCase) Then Return
            v.Tentativi = 0
            v.Temporizzatore.Change(2000, Timeout.Infinite)
        Catch ex As Exception
            _log.ScriviLog("ModificheNextcloud.Programma: " & ex.Message)
        End Try
    End Sub

    Private Shared Sub ControllaESalva(v As Voce)
        Try
            If Interlocked.Exchange(v.InCorso, 1) = 1 Then Return
            Dim ignora As Task = SalvaAsync(v)
        Catch ex As Exception
            _log.ScriviLog("ModificheNextcloud.ControllaESalva: " & ex.Message)
        End Try
    End Sub

    Private Shared Function ApribileInLettura(percorso As String) As Boolean
        Try
            Using f As New FileStream(percorso, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)
                Return True
            End Using
        Catch
            Return False
        End Try
    End Function

    Private Shared Async Function SalvaAsync(v As Voce) As Task
        Try
            If Not File.Exists(v.Locale) Then Return
            Dim firma As String = Firma(v.Locale)
            If firma = "" OrElse firma = v.UltimaFirma Then Return
            ' il programma può avere ancora il file in uso: si riprova per qualche secondo
            If Not ApribileInLettura(v.Locale) Then
                v.Tentativi += 1
                If v.Tentativi < 10 Then v.Temporizzatore.Change(2000, Timeout.Infinite)
                Return
            End If
            v.UltimaAttivita = DateTime.Now
            Dim nome As String = Path.GetFileName(v.Locale)
            Dim esito As WGNextcloudDav.RisultatoDav = Await v.Dav.CaricaDaFileAsync(v.Locale, v.Remoto, CancellationToken.None, False, 0, v.Etag).ConfigureAwait(False)
            If esito.Riuscito Then
                v.UltimaFirma = firma
                If esito.Etag <> "" Then v.Etag = esito.Etag
                Avvisa("Salvato su Nextcloud: " & nome & ".")
                Return
            End If
            If esito.Stato = 412 Then
                ' qualcuno ha cambiato il file sul server: le modifiche si salvano accanto, senza sovrascrivere
                Dim cartellaRemota As String = ""
                Dim i As Integer = v.Remoto.LastIndexOf("/"c)
                If i >= 0 Then cartellaRemota = v.Remoto.Substring(0, i + 1)
                Dim estensione As String = Path.GetExtension(nome)
                Dim altroNome As String = Path.GetFileNameWithoutExtension(nome) & " (modifiche di " & Environment.MachineName & ", " & DateTime.Now.ToString("dd-MM-yyyy HH-mm") & ")" & estensione
                Dim copia As WGNextcloudDav.RisultatoDav = Await v.Dav.CaricaDaFileAsync(v.Locale, cartellaRemota & altroNome, CancellationToken.None, True).ConfigureAwait(False)
                v.UltimaFirma = firma
                If copia.Riuscito Then
                    Avvisa(nome & " è stato cambiato su Nextcloud nel frattempo: le tue modifiche sono state salvate come " & altroNome & ", accanto all'originale.")
                Else
                    Avvisa(nome & " è stato cambiato su Nextcloud nel frattempo e le tue modifiche non si sono potute salvare. Restano sul computer, in " & v.Locale & ".")
                End If
                Return
            End If
            Avvisa("Il salvataggio di " & nome & " su Nextcloud non è riuscito" & If(esito.Stato > 0, " (risposta " & esito.Stato.ToString() & ")", "") & ". Le modifiche restano sul computer, in " & v.Locale & ".")
        Catch ex As Exception
            _log.ScriviLog("ModificheNextcloud.SalvaAsync: " & ex.Message)
        Finally
            Interlocked.Exchange(v.InCorso, 0)
        End Try
    End Function

    Private Shared Sub Avvisa(testo As String)
        Try
            WGCentroDiControllo.GetInstance().AvvisaUtente(testo)
        Catch ex As Exception
            _log.ScriviLog("ModificheNextcloud.Avvisa: " & ex.Message)
        End Try
    End Sub

End Class
