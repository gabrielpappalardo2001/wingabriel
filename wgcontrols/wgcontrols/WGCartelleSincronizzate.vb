Imports System.Collections.Generic
Imports System.IO
Imports System.Linq
Imports System.Threading
Imports System.Threading.Tasks
Imports Newtonsoft.Json
Imports Newtonsoft.Json.Linq

''' <summary>
''' Cartelle del computer tenute uguali a cartelle di Nextcloud, in entrambe le direzioni, in sottofondo. Ogni coppia ricorda com'erano i file
''' all'ultima sincronizzazione: così distingue chi ha cambiato cosa. Se un file è cambiato da tutte e due le parti, non si perde niente: la copia
''' del computer resta con un altro nome ("conflitto"). Le eliminazioni passano dal cestino (quello di Windows e quello di Nextcloud) e, se
''' sembrano troppe in una volta, la sincronizzazione si ferma e avvisa.
''' </summary>
Public NotInheritable Class CartelleSincronizzate

    Public NotInheritable Class Coppia
        Public Property Id As String = Guid.NewGuid().ToString("N")
        Public Property ChiaveAccount As String = ""
        Public Property Locale As String = ""
        Public Property Remoto As String = ""
        Public Property Attiva As Boolean = True
        Public Property UltimaEsito As String = ""
        Public Property UltimaVolta As DateTime = DateTime.MinValue
    End Class

    Private NotInheritable Class VoceStato
        Public Property Cartella As Boolean
        Public Property Dimensione As Long
        Public Property Modificato As Long
        Public Property Etag As String = ""
        Public Property DimensioneRemota As Long
    End Class

    Private NotInheritable Class Elemento
        Public Property Cartella As Boolean
        Public Property Dimensione As Long
        Public Property Modificato As Long
        Public Property Etag As String = ""
        Public Property Percorso As String = ""
    End Class

    Private Const ChiaveElenco As String = "nc_cartelle_sincronizzate"
    Private Const IntervalloMs As Integer = 5 * 60 * 1000
    Private Shared ReadOnly _log As New Logger()
    Private Shared ReadOnly _bloccoElenco As New Object()
    Private Shared _timer As System.Threading.Timer
    Private Shared _inCorso As Integer = 0

    Private Sub New()
    End Sub

    ' ---------- Elenco delle coppie ----------

    Public Shared Function Elenco() As List(Of Coppia)
        SyncLock _bloccoElenco
            Try
                Dim testo As String = LeggiValoreConfigurazione(ChiaveElenco)
                If String.IsNullOrWhiteSpace(testo) Then Return New List(Of Coppia)()
                Return JsonConvert.DeserializeObject(Of List(Of Coppia))(testo)
            Catch ex As Exception
                _log.ScriviLog("CartelleSincronizzate.Elenco: " & ex.Message)
                Return New List(Of Coppia)()
            End Try
        End SyncLock
    End Function

    Private Shared Sub Salva(elenco As List(Of Coppia))
        SyncLock _bloccoElenco
            Try
                ScriviValoreConfigurazione(ChiaveElenco, JsonConvert.SerializeObject(elenco))
            Catch ex As Exception
                _log.ScriviLog("CartelleSincronizzate.Salva: " & ex.Message)
            End Try
        End SyncLock
    End Sub

    Public Shared Sub Aggiungi(coppia As Coppia)
        Dim e As List(Of Coppia) = Elenco()
        e.Add(coppia)
        Salva(e)
    End Sub

    Public Shared Sub Togli(id As String)
        Dim e As List(Of Coppia) = Elenco()
        e.RemoveAll(Function(c) c.Id = id)
        Salva(e)
        Try
            Dim f As String = PercorsoStato(id)
            If File.Exists(f) Then File.Delete(f)
        Catch
        End Try
    End Sub

    Public Shared Sub ImpostaAttiva(id As String, attiva As Boolean)
        Dim e As List(Of Coppia) = Elenco()
        For Each c As Coppia In e
            If c.Id = id Then c.Attiva = attiva
        Next
        Salva(e)
    End Sub

    Private Shared Sub RegistraEsito(id As String, esito As String)
        Dim e As List(Of Coppia) = Elenco()
        For Each c As Coppia In e
            If c.Id = id Then
                c.UltimaEsito = esito
                c.UltimaVolta = DateTime.Now
            End If
        Next
        Salva(e)
    End Sub

    ' ---------- Avvio in sottofondo ----------

    Public Shared Sub Avvia()
        Try
            If _timer IsNot Nothing Then Return
            _timer = New System.Threading.Timer(AddressOf ControlloPeriodico, Nothing, 60000, IntervalloMs)
        Catch ex As Exception
            _log.ScriviLog("CartelleSincronizzate.Avvia: " & ex.Message)
        End Try
    End Sub

    Private Shared Sub ControlloPeriodico(stato As Object)
        Try
            If Interlocked.Exchange(_inCorso, 1) = 1 Then Return
            Try
                For Each c As Coppia In Elenco()
                    If Not c.Attiva Then Continue For
                    Dim esito As String = Sincronizza(c, Nothing, CancellationToken.None)
                    RegistraEsito(c.Id, If(esito = "", "sincronizzata", esito))
                    If esito <> "" Then Avvisa("Cartella sincronizzata " & Path.GetFileName(c.Locale.TrimEnd("\"c)) & ": " & esito)
                Next
            Finally
                Interlocked.Exchange(_inCorso, 0)
            End Try
        Catch ex As Exception
            _log.ScriviLog("CartelleSincronizzate.ControlloPeriodico: " & ex.Message)
        End Try
    End Sub

    ''' <summary>Sincronizza subito una coppia (dal centro di controllo). Restituisce "" se è andato tutto bene, altrimenti cosa non è andato.</summary>
    Public Shared Function SincronizzaOra(coppia As Coppia, op As OperazioneCloud) As String
        If Interlocked.Exchange(_inCorso, 1) = 1 Then Return "C'è già una sincronizzazione in corso."
        Try
            Dim esito As String = Sincronizza(coppia, op, If(op IsNot Nothing, op.Token, CancellationToken.None))
            RegistraEsito(coppia.Id, If(esito = "", "sincronizzata", esito))
            Return esito
        Finally
            Interlocked.Exchange(_inCorso, 0)
        End Try
    End Function

    Private Shared Sub Avvisa(testo As String)
        Try
            WGCentroDiControllo.GetInstance().AvvisaUtente(testo)
        Catch ex As Exception
            _log.ScriviLog("CartelleSincronizzate.Avvisa: " & ex.Message)
        End Try
    End Sub

    ' ---------- Stato ----------

    Private Shared Function PercorsoStato(id As String) As String
        Dim cartella As String = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "WinGabriel", "sincronizzazione-cartelle")
        Directory.CreateDirectory(cartella)
        Return Path.Combine(cartella, id & ".json")
    End Function

    Private Shared Function CaricaStato(id As String) As Dictionary(Of String, VoceStato)
        Try
            Dim f As String = PercorsoStato(id)
            If Not File.Exists(f) Then Return New Dictionary(Of String, VoceStato)(StringComparer.OrdinalIgnoreCase)
            Dim d As Dictionary(Of String, VoceStato) = JsonConvert.DeserializeObject(Of Dictionary(Of String, VoceStato))(File.ReadAllText(f))
            Return New Dictionary(Of String, VoceStato)(d, StringComparer.OrdinalIgnoreCase)
        Catch ex As Exception
            _log.ScriviLog("CartelleSincronizzate.CaricaStato: " & ex.Message)
            Return New Dictionary(Of String, VoceStato)(StringComparer.OrdinalIgnoreCase)
        End Try
    End Function

    Private Shared Sub SalvaStato(id As String, stato As Dictionary(Of String, VoceStato))
        Try
            Dim f As String = PercorsoStato(id)
            Dim t As String = f & ".nuovo"
            File.WriteAllText(t, JsonConvert.SerializeObject(stato))
            If File.Exists(f) Then File.Delete(f)
            File.Move(t, f)
        Catch ex As Exception
            _log.ScriviLog("CartelleSincronizzate.SalvaStato: " & ex.Message)
        End Try
    End Sub

    ' ---------- Scansioni ----------

    Private Shared Function DaIgnorare(nome As String) As Boolean
        If nome.StartsWith("~$", StringComparison.Ordinal) OrElse nome.StartsWith(".~lock.", StringComparison.Ordinal) Then Return True
        If nome.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase) OrElse nome.EndsWith(".part", StringComparison.OrdinalIgnoreCase) Then Return True
        Return String.Equals(nome, "desktop.ini", StringComparison.OrdinalIgnoreCase) OrElse String.Equals(nome, "Thumbs.db", StringComparison.OrdinalIgnoreCase)
    End Function

    Private Shared Sub ScansionaLocale(radice As String, relativa As String, risultato As Dictionary(Of String, Elemento))
        Dim cartella As String = If(relativa = "", radice, Path.Combine(radice, relativa.Replace("/"c, "\"c)))
        For Each voce As String In Directory.EnumerateFileSystemEntries(cartella)
            Dim nome As String = Path.GetFileName(voce)
            If DaIgnorare(nome) Then Continue For
            Dim rel As String = If(relativa = "", nome, relativa & "/" & nome)
            Dim eCartella As Boolean = Directory.Exists(voce)
            Dim e As New Elemento() With {.Cartella = eCartella, .Percorso = voce}
            If eCartella Then
                risultato(rel) = e
                ScansionaLocale(radice, rel, risultato)
            Else
                Dim info As New FileInfo(voce)
                e.Dimensione = info.Length
                e.Modificato = info.LastWriteTimeUtc.Ticks
                risultato(rel) = e
            End If
        Next
    End Sub

    Private Shared Function ScansionaRemoto(dav As WGNextcloudDav, radice As String, relativa As String, risultato As Dictionary(Of String, Elemento), token As CancellationToken) As Boolean
        Dim percorso As String = If(relativa = "", radice, radice.TrimEnd("/"c) & "/" & relativa)
        Dim elenco As List(Of WGNextcloudDav.ElementoNc) = dav.ElencoDettagliatoAsync(percorso, token).GetAwaiter().GetResult()
        If elenco Is Nothing Then Return False
        For Each e As WGNextcloudDav.ElementoNc In elenco
            If DaIgnorare(e.Nome) Then Continue For
            Dim rel As String = If(relativa = "", e.Nome, relativa & "/" & e.Nome)
            Dim voce As New Elemento() With {.Cartella = e.EraCartella, .Dimensione = e.Dimensione, .Etag = e.Etag, .Percorso = e.Percorso,
                                              .Modificato = If(e.Modificato = DateTime.MinValue, 0, e.Modificato.Ticks)}
            risultato(rel) = voce
            If e.EraCartella AndAlso Not ScansionaRemoto(dav, radice, rel, risultato, token) Then Return False
        Next
        Return True
    End Function

    Private Shared Function PercorsoLocale(radice As String, rel As String) As String
        Return Path.Combine(radice, rel.Replace("/"c, "\"c))
    End Function

    Private Shared Function PercorsoRemoto(radice As String, rel As String) As String
        Return radice.TrimEnd("/"c) & "/" & rel
    End Function

    ' ---------- Sincronizzazione ----------

    Private Shared Function Sincronizza(coppia As Coppia, op As OperazioneCloud, token As CancellationToken) As String
        Try
            Dim account As WGAccountNextcloud.AccountNc = WGAccountNextcloud.Tutti().FirstOrDefault(Function(a) a.Chiave = coppia.ChiaveAccount)
            If account Is Nothing Then Return "L'account di Nextcloud non c'è più."
            Dim dav As WGNextcloudDav = WGAccountNextcloud.Dav(account)
            If dav Is Nothing Then Return "L'account di Nextcloud non si può usare."
            If Not Directory.Exists(coppia.Locale) Then Return "La cartella " & coppia.Locale & " non c'è."

            If op IsNot Nothing Then op.Imposta(2, "lettura delle cartelle")
            ' la cartella remota si crea se manca
            Dim presente As List(Of WGNextcloudDav.ElementoNc) = dav.ElencoDettagliatoAsync(coppia.Remoto, token).GetAwaiter().GetResult()
            If presente Is Nothing Then
                CreaCartelleRemote(dav, coppia.Remoto, token)
            End If
            Dim remoti As New Dictionary(Of String, Elemento)(StringComparer.OrdinalIgnoreCase)
            If Not ScansionaRemoto(dav, coppia.Remoto, "", remoti, token) Then Return "Nextcloud non ha risposto: non è stato cambiato niente."
            Dim locali As New Dictionary(Of String, Elemento)(StringComparer.OrdinalIgnoreCase)
            ScansionaLocale(coppia.Locale, "", locali)
            Dim stato As Dictionary(Of String, VoceStato) = CaricaStato(coppia.Id)

            Dim tutte As New SortedSet(Of String)(StringComparer.OrdinalIgnoreCase)
            For Each k As String In locali.Keys : tutte.Add(k) : Next
            For Each k As String In remoti.Keys : tutte.Add(k) : Next
            For Each k As String In stato.Keys : tutte.Add(k) : Next

            ' difesa contro le eliminazioni di massa (cartella svuotata per errore, disco scollegato...)
            Dim daEliminare As Integer = 0
            For Each rel As String In tutte
                Dim s As VoceStato = Nothing
                stato.TryGetValue(rel, s)
                If s IsNot Nothing AndAlso Not s.Cartella AndAlso ((Not locali.ContainsKey(rel)) <> (Not remoti.ContainsKey(rel))) Then daEliminare += 1
            Next
            Dim nelloStato As Integer = stato.Values.Where(Function(v) Not v.Cartella).Count()
            If daEliminare > 10 AndAlso daEliminare * 2 > nelloStato Then
                Return "Troppi file da eliminare in una volta (" & daEliminare.ToString() & "): la sincronizzazione è sospesa per sicurezza. Controllare le cartelle."
            End If

            Dim nuovoStato As New Dictionary(Of String, VoceStato)(StringComparer.OrdinalIgnoreCase)
            Dim problemi As New List(Of String)
            Dim fatti As Integer = 0
            Dim totale As Integer = Math.Max(1, tutte.Count)
            Dim cartelleDaTogliere As New List(Of String)

            For Each rel As String In tutte
                token.ThrowIfCancellationRequested()
                If op IsNot Nothing Then
                    op.ControllaPausa()
                    fatti += 1
                    If fatti Mod 10 = 0 Then op.Imposta(5 + CInt(fatti * 90 / totale), rel)
                End If
                Dim L As Elemento = Nothing : locali.TryGetValue(rel, L)
                Dim R As Elemento = Nothing : remoti.TryGetValue(rel, R)
                Dim S As VoceStato = Nothing : stato.TryGetValue(rel, S)
                Try
                    ElaboraVoce(dav, coppia, rel, L, R, S, nuovoStato, cartelleDaTogliere, token)
                Catch exAnnullata As OperationCanceledException
                    Throw
                Catch exVoce As Exception
                    _log.ScriviLog("CartelleSincronizzate.Sincronizza (" & rel & "): " & exVoce.Message)
                    problemi.Add(rel)
                    If S IsNot Nothing Then nuovoStato(rel) = S
                End Try
            Next

            ' le cartelle sparite da una parte si tolgono dall'altra solo se sono rimaste vuote (le più profonde per prime)
            For Each rel As String In cartelleDaTogliere.OrderByDescending(Function(x) x.Length)
                Try
                    Dim loc As String = PercorsoLocale(coppia.Locale, rel)
                    If Directory.Exists(loc) AndAlso Not Directory.EnumerateFileSystemEntries(loc).Any() Then
                        Microsoft.VisualBasic.FileIO.FileSystem.DeleteDirectory(loc, Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin)
                    End If
                Catch exCartella As Exception
                    _log.ScriviLog("CartelleSincronizzate.Sincronizza cartella (" & rel & "): " & exCartella.Message)
                End Try
            Next

            SalvaStato(coppia.Id, nuovoStato)
            If problemi.Count > 0 Then Return problemi.Count.ToString() & If(problemi.Count = 1, " elemento non si è potuto sincronizzare", " elementi non si sono potuti sincronizzare") & " (in uso o non permessi): si riprova alla prossima volta."
            Return ""
        Catch ex As OperationCanceledException
            Return "annullata"
        Catch ex As Exception
            _log.ScriviLog("CartelleSincronizzate.Sincronizza: " & ex.Message & Environment.NewLine & ex.StackTrace)
            Return "Errore durante la sincronizzazione: " & ex.Message
        End Try
    End Function

    Private Shared Sub CreaCartelleRemote(dav As WGNextcloudDav, percorso As String, token As CancellationToken)
        Dim attuale As String = ""
        For Each parte As String In percorso.Split("/"c)
            If parte = "" Then Continue For
            attuale = If(attuale = "", parte, attuale & "/" & parte)
            dav.CreaCartellaAsync(attuale, token).GetAwaiter().GetResult()
        Next
    End Sub

    Private Shared Function NomeConflitto(rel As String) As String
        Dim cartella As String = ""
        Dim i As Integer = rel.LastIndexOf("/"c)
        Dim nome As String = rel
        If i >= 0 Then
            cartella = rel.Substring(0, i + 1)
            nome = rel.Substring(i + 1)
        End If
        Return cartella & Path.GetFileNameWithoutExtension(nome) & " (conflitto " & Environment.MachineName & ", " & DateTime.Now.ToString("dd-MM-yyyy HH-mm-ss") & ")" & Path.GetExtension(nome)
    End Function

    Private Shared Function FirmaLocale(L As Elemento) As VoceStato
        Return New VoceStato() With {.Cartella = False, .Dimensione = L.Dimensione, .Modificato = L.Modificato}
    End Function

    Private Shared Sub ElaboraVoce(dav As WGNextcloudDav, coppia As Coppia, rel As String, L As Elemento, R As Elemento, S As VoceStato, nuovoStato As Dictionary(Of String, VoceStato), cartelleDaTogliere As List(Of String), token As CancellationToken)
        Dim eCartella As Boolean = (L IsNot Nothing AndAlso L.Cartella) OrElse (R IsNot Nothing AndAlso R.Cartella) OrElse (S IsNot Nothing AndAlso S.Cartella)

        ' ----- cartelle -----
        If eCartella Then
            If L IsNot Nothing AndAlso R IsNot Nothing Then
                nuovoStato(rel) = New VoceStato() With {.Cartella = True}
            ElseIf L IsNot Nothing AndAlso R Is Nothing Then
                If S Is Nothing Then
                    dav.CreaCartellaAsync(PercorsoRemoto(coppia.Remoto, rel), token).GetAwaiter().GetResult()
                    nuovoStato(rel) = New VoceStato() With {.Cartella = True}
                Else
                    cartelleDaTogliere.Add(rel) ' tolta dal server: si toglie qui se resta vuota
                End If
            ElseIf L Is Nothing AndAlso R IsNot Nothing Then
                If S Is Nothing Then
                    Directory.CreateDirectory(PercorsoLocale(coppia.Locale, rel))
                    nuovoStato(rel) = New VoceStato() With {.Cartella = True}
                Else
                    ' tolta dal computer: sul server si toglie solo se vuota
                    Dim contenuto As List(Of WGNextcloudDav.ElementoNc) = dav.ElencoDettagliatoAsync(PercorsoRemoto(coppia.Remoto, rel), token).GetAwaiter().GetResult()
                    If contenuto IsNot Nothing AndAlso contenuto.Count = 0 Then
                        dav.EliminaAsync(PercorsoRemoto(coppia.Remoto, rel), token).GetAwaiter().GetResult()
                    Else
                        Directory.CreateDirectory(PercorsoLocale(coppia.Locale, rel))
                        nuovoStato(rel) = New VoceStato() With {.Cartella = True}
                    End If
                End If
            End If
            Return
        End If

        ' ----- file -----
        Dim loc As String = PercorsoLocale(coppia.Locale, rel)
        Dim remoto As String = PercorsoRemoto(coppia.Remoto, rel)
        If L IsNot Nothing AndAlso R IsNot Nothing Then
            If S Is Nothing Then
                If L.Dimensione = R.Dimensione Then
                    ' già uguali (stessa dimensione): si ricorda e basta
                    nuovoStato(rel) = New VoceStato() With {.Dimensione = L.Dimensione, .Modificato = L.Modificato, .Etag = R.Etag, .DimensioneRemota = R.Dimensione}
                Else
                    Conflitto(dav, coppia, rel, L, R, nuovoStato, token)
                End If
                Return
            End If
            Dim localeCambiato As Boolean = L.Dimensione <> S.Dimensione OrElse L.Modificato <> S.Modificato
            Dim remotoCambiato As Boolean = R.Etag <> S.Etag
            If Not localeCambiato AndAlso Not remotoCambiato Then
                nuovoStato(rel) = S
            ElseIf localeCambiato AndAlso Not remotoCambiato Then
                Carica(dav, loc, remoto, L, S.Etag, nuovoStato, rel, token)
            ElseIf remotoCambiato AndAlso Not localeCambiato Then
                Scarica(dav, loc, remoto, R, nuovoStato, rel, token)
            Else
                Conflitto(dav, coppia, rel, L, R, nuovoStato, token)
            End If
        ElseIf L IsNot Nothing AndAlso R Is Nothing Then
            If S Is Nothing Then
                Carica(dav, loc, remoto, L, "", nuovoStato, rel, token)
            ElseIf L.Dimensione = S.Dimensione AndAlso L.Modificato = S.Modificato Then
                ' tolto dal server e qui non toccato: va nel cestino di Windows
                Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(loc, Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin)
            Else
                ' tolto dal server ma cambiato qui: si tiene e si ricarica
                Carica(dav, loc, remoto, L, "", nuovoStato, rel, token)
            End If
        ElseIf L Is Nothing AndAlso R IsNot Nothing Then
            If S Is Nothing Then
                Scarica(dav, loc, remoto, R, nuovoStato, rel, token)
            ElseIf R.Etag = S.Etag Then
                ' tolto dal computer e sul server non toccato: va nel cestino di Nextcloud
                dav.EliminaAsync(remoto, token).GetAwaiter().GetResult()
            Else
                ' tolto qui ma cambiato sul server: si riscarica
                Scarica(dav, loc, remoto, R, nuovoStato, rel, token)
            End If
        End If
    End Sub

    Private Shared Sub Carica(dav As WGNextcloudDav, loc As String, remoto As String, L As Elemento, etagAtteso As String, nuovoStato As Dictionary(Of String, VoceStato), rel As String, token As CancellationToken)
        Dim modificatoUnix As Long = CLng(Math.Floor((New DateTime(L.Modificato, DateTimeKind.Utc) - New DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalSeconds))
        Dim esito As WGNextcloudDav.RisultatoDav = dav.CaricaDaFileAsync(loc, remoto, token, False, modificatoUnix, etagAtteso).GetAwaiter().GetResult()
        If Not esito.Riuscito Then Throw New IOException("Caricamento non riuscito (" & esito.Stato.ToString() & ")")
        nuovoStato(rel) = New VoceStato() With {.Dimensione = L.Dimensione, .Modificato = L.Modificato, .Etag = esito.Etag, .DimensioneRemota = L.Dimensione}
    End Sub

    Private Shared Sub Scarica(dav As WGNextcloudDav, loc As String, remoto As String, R As Elemento, nuovoStato As Dictionary(Of String, VoceStato), rel As String, token As CancellationToken)
        Dim cartella As String = Path.GetDirectoryName(loc)
        If Not Directory.Exists(cartella) Then Directory.CreateDirectory(cartella)
        Dim temporaneo As String = loc & "." & Guid.NewGuid().ToString("N") & ".part"
        Try
            Dim esito As WGNextcloudDav.RisultatoDav = dav.ScaricaSuFileAsync(remoto, temporaneo, token).GetAwaiter().GetResult()
            If Not esito.Riuscito Then Throw New IOException("Scaricamento non riuscito (" & esito.Stato.ToString() & ")")
            If R.Modificato > 0 Then File.SetLastWriteTimeUtc(temporaneo, New DateTime(R.Modificato, DateTimeKind.Utc))
            If File.Exists(loc) Then
                File.Replace(temporaneo, loc, Nothing)
            Else
                File.Move(temporaneo, loc)
            End If
            Dim info As New FileInfo(loc)
            nuovoStato(rel) = New VoceStato() With {.Dimensione = info.Length, .Modificato = info.LastWriteTimeUtc.Ticks, .Etag = R.Etag, .DimensioneRemota = R.Dimensione}
        Finally
            Try
                If File.Exists(temporaneo) Then File.Delete(temporaneo)
            Catch
            End Try
        End Try
    End Sub

    ' Cambiato da tutte e due le parti: la copia del computer resta con un altro nome (e a sua volta sale su Nextcloud), quella del server arriva al suo posto.
    Private Shared Sub Conflitto(dav As WGNextcloudDav, coppia As Coppia, rel As String, L As Elemento, R As Elemento, nuovoStato As Dictionary(Of String, VoceStato), token As CancellationToken)
        Dim loc As String = PercorsoLocale(coppia.Locale, rel)
        Dim nomeCopia As String = NomeConflitto(rel)
        Dim locCopia As String = PercorsoLocale(coppia.Locale, nomeCopia)
        File.Move(loc, locCopia)
        Scarica(dav, loc, PercorsoRemoto(coppia.Remoto, rel), R, nuovoStato, rel, token)
        Avvisa("Il file " & rel & " era cambiato sul computer e su Nextcloud: la copia del computer è salvata come " & nomeCopia & ".")
    End Sub

End Class
