Imports System.Collections.Generic
Imports System.Diagnostics
Imports System.IO
Imports System.IO.Compression
Imports System.Linq
Imports System.Net.Http
Imports System.Net.Http.Headers
Imports System.Security.Cryptography
Imports System.Text
Imports System.Text.RegularExpressions
Imports System.Threading
Imports System.Threading.Tasks
Imports Newtonsoft.Json.Linq

''' <summary>
''' Condivisioni di OneDrive personale senza registrare un'app: si usa rclone (programma libero, licenza MIT), che ha una sua app Microsoft già registrata.
''' L'accesso si fa nel browser scelto dall'utente. Qui ci sono lo scaricamento di rclone, l'accesso, la lettura dei permessi di un elemento
''' e la creazione e rimozione dei collegamenti pubblici.
''' </summary>
Public NotInheritable Class OneDriveRclone

    Public Const NomeRemoto As String = "wgonedrive"

    ''' <summary>Un permesso di un elemento: un collegamento pubblico oppure una persona invitata.</summary>
    Public NotInheritable Class PermessoOd
        Public Property Id As String = ""
        Public Property Ruoli As String = ""
        Public Property Chi As String = ""
        Public Property Url As String = ""
        Public ReadOnly Property ECollegamento As Boolean
            Get
                Return Url <> ""
            End Get
        End Property
        Public ReadOnly Property Modificabile As Boolean
            Get
                Return Ruoli.IndexOf("write", StringComparison.OrdinalIgnoreCase) >= 0
            End Get
        End Property
    End Class

    Private Shared ReadOnly _log As New Logger()

    Private Sub New()
    End Sub

    Public Shared Function PercorsoRclone() As String
        Return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "rclone.exe")
    End Function

    Public Shared Function Disponibile() As Boolean
        Return File.Exists(PercorsoRclone())
    End Function

    Private Shared Function PercorsoConfigurazione() As String
        Dim cartella As String = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "WinGabriel")
        Directory.CreateDirectory(cartella)
        Return Path.Combine(cartella, "rclone-onedrive.conf")
    End Function

    ''' <summary>Vero se l'accesso a OneDrive con rclone è stato fatto.</summary>
    Public Shared Function Configurato() As Boolean
        Try
            Dim p As String = PercorsoConfigurazione()
            Return File.Exists(p) AndAlso File.ReadAllText(p).Contains("[" & NomeRemoto & "]")
        Catch ex As Exception
            _log.ScriviLog("OneDriveRclone.Configurato: " & ex.Message)
            Return False
        End Try
    End Function

    Public Shared Sub Esci()
        Try
            Dim p As String = PercorsoConfigurazione()
            If File.Exists(p) Then File.Delete(p)
        Catch ex As Exception
            _log.ScriviLog("OneDriveRclone.Esci: " & ex.Message)
        End Try
    End Sub

    Private Shared Function Q(testo As String) As String
        Return """" & testo.Replace("""", "\""") & """"
    End Function

    ' Esegue rclone con la configurazione di WinGabriel e restituisce l'uscita; errore resta vuoto se è andato tutto bene.
    Private Shared Function Esegui(argomenti As String, attesaMs As Integer, ByRef errore As String) As String
        errore = ""
        Try
            If Not Disponibile() Then
                errore = "rclone non c'è."
                Return ""
            End If
            Dim avvio As New ProcessStartInfo(PercorsoRclone(), "--config " & Q(PercorsoConfigurazione()) & " " & argomenti)
            avvio.UseShellExecute = False
            avvio.CreateNoWindow = True
            avvio.RedirectStandardOutput = True
            avvio.RedirectStandardError = True
            avvio.StandardOutputEncoding = Encoding.UTF8
            avvio.StandardErrorEncoding = Encoding.UTF8
            Using processo As Process = Process.Start(avvio)
                Dim uscita As Task(Of String) = processo.StandardOutput.ReadToEndAsync()
                Dim errori As Task(Of String) = processo.StandardError.ReadToEndAsync()
                If Not processo.WaitForExit(attesaMs) Then
                    Try
                        processo.Kill()
                    Catch
                    End Try
                    errore = "rclone non ha risposto in tempo."
                    Return ""
                End If
                If processo.ExitCode <> 0 Then errore = If(errori.Result.Trim() = "", "rclone ha dato errore " & processo.ExitCode.ToString() & ".", errori.Result.Trim())
                Return uscita.Result
            End Using
        Catch ex As Exception
            _log.ScriviLog("OneDriveRclone.Esegui: " & ex.Message)
            errore = ex.Message
            Return ""
        End Try
    End Function

    Private Shared Function Remoto(relativo As String) As String
        Return Q(NomeRemoto & ":" & relativo)
    End Function

    ' ---------- Collegamenti e permessi ----------

    ''' <summary>Crea (o rilegge) il collegamento pubblico dell'elemento: in sola lettura o con la possibilità di modificare. Restituisce l'indirizzo, o "" con il motivo in errore.</summary>
    Public Shared Function CreaCollegamento(relativo As String, modificabile As Boolean, ByRef errore As String) As String
        Dim uscita As String = Esegui("link " & Remoto(relativo) & " --onedrive-link-type " & If(modificabile, "edit", "view"), 120000, errore)
        Return If(errore = "", uscita.Trim(), "")
    End Function

    ''' <summary>Toglie i collegamenti pubblici dell'elemento. Vero se è riuscito.</summary>
    Public Shared Function RimuoviCollegamenti(relativo As String, ByRef errore As String) As Boolean
        Esegui("link --unlink " & Remoto(relativo), 120000, errore)
        Return errore = ""
    End Function

    ''' <summary>I permessi dell'elemento (collegamenti e persone invitate, senza il proprietario). Nullo se non si riesce a leggerli.</summary>
    Public Shared Function Permessi(relativo As String, ByRef errore As String) As List(Of PermessoOd)
        Dim uscita As String = Esegui("lsjson --stat -M --onedrive-metadata-permissions read " & Remoto(relativo), 120000, errore)
        If errore <> "" Then Return Nothing
        Dim risultato As New List(Of PermessoOd)
        Try
            Dim radice As JObject = JObject.Parse(uscita)
            Dim token As JToken = radice.SelectToken("Metadata.permissions")
            Dim elenco As JArray = Nothing
            If token IsNot Nothing Then
                If token.Type = JTokenType.String Then elenco = JArray.Parse(CStr(token)) Else elenco = TryCast(token, JArray)
            End If
            If elenco Is Nothing Then Return risultato
            For Each voce As JToken In elenco
                Dim ruoli As String = String.Join(",", voce("roles")?.Select(Function(x) CStr(x)))
                If ruoli.IndexOf("owner", StringComparison.OrdinalIgnoreCase) >= 0 Then Continue For
                Dim p As New PermessoOd()
                p.Id = If(CStr(voce("id")), "")
                p.Ruoli = ruoli
                p.Url = If(CStr(voce.SelectToken("link.webUrl")), "")
                p.Chi = If(CStr(voce.SelectToken("grantedTo.user.displayName")), If(CStr(voce.SelectToken("grantedToIdentities[0].user.displayName")), If(CStr(voce.SelectToken("invitation.email")), If(CStr(voce.SelectToken("grantedTo.user.id")), ""))))
                risultato.Add(p)
            Next
        Catch ex As Exception
            _log.ScriviLog("OneDriveRclone.Permessi: " & ex.Message)
            errore = "I permessi non si sono potuti leggere."
            Return Nothing
        End Try
        Return risultato
    End Function

    ' ---------- Accesso ----------

    ''' <summary>
    ''' Fa accedere a OneDrive: rclone aspetta l'accesso su una porta di questo computer e apriLink (chiamato con l'indirizzo da aprire) lo mostra nel browser
    ''' scelto dall'utente. Restituisce "" se l'accesso è riuscito, altrimenti il motivo.
    ''' </summary>
    Private Shared _processoAccesso As Process

    ' Un accesso rimasto in attesa (per esempio di un tentativo precedente) tiene occupata la porta 53682: si chiude prima di cominciare.
    Private Shared Sub TerminaAccessiPrecedenti()
        Try
            Dim vecchio As Process = _processoAccesso
            If vecchio IsNot Nothing Then
                Try
                    If Not vecchio.HasExited Then vecchio.Kill()
                Catch
                End Try
            End If
            For Each p As Process In Process.GetProcessesByName("rclone")
                Try
                    If String.Equals(p.MainModule.FileName, PercorsoRclone(), StringComparison.OrdinalIgnoreCase) Then
                        p.Kill()
                        p.WaitForExit(3000)
                    End If
                Catch
                End Try
            Next
        Catch ex As Exception
            _log.ScriviLog("OneDriveRclone.TerminaAccessiPrecedenti: " & ex.Message)
        End Try
    End Sub

    Public Shared Async Function AccediAsync(apriLink As Action(Of String), token As CancellationToken) As Task(Of String)
        Try
            If Not Disponibile() Then Return "rclone non c'è."
            TerminaAccessiPrecedenti()
            Dim tutto As New StringBuilder()
            Dim linkAperto As Boolean = False
            Dim avvio As New ProcessStartInfo(PercorsoRclone(), "authorize ""onedrive"" --auth-no-open-browser")
            avvio.UseShellExecute = False
            avvio.CreateNoWindow = True
            avvio.RedirectStandardOutput = True
            avvio.RedirectStandardError = True
            avvio.StandardOutputEncoding = Encoding.UTF8
            avvio.StandardErrorEncoding = Encoding.UTF8
            Dim gestore As DataReceivedEventHandler = Sub(mittente As Object, e As DataReceivedEventArgs)
                                                          If e.Data Is Nothing Then Return
                                                          SyncLock tutto
                                                              tutto.AppendLine(e.Data)
                                                          End SyncLock
                                                          If Not linkAperto Then
                                                              Dim m As Match = Regex.Match(e.Data, "http://127\.0\.0\.1:\d+/auth\S*")
                                                              If m.Success Then
                                                                  linkAperto = True
                                                                  ' il browser va aperto da un thread con apartment STA: da quelli di sfondo l'apertura "come utente normale" non riesce
                                                                  ' e il browser partirebbe con i privilegi di amministratore, con una scheda vuota
                                                                  If apriLink IsNot Nothing Then
                                                                      Dim indirizzoDaAprire As String = m.Value
                                                                      Dim aprente As New Thread(Sub() apriLink(indirizzoDaAprire))
                                                                      aprente.SetApartmentState(ApartmentState.STA)
                                                                      aprente.IsBackground = True
                                                                      aprente.Start()
                                                                  End If
                                                              End If
                                                          End If
                                                      End Sub
            Using processo As New Process()
                processo.StartInfo = avvio
                AddHandler processo.OutputDataReceived, gestore
                AddHandler processo.ErrorDataReceived, gestore
                processo.Start()
                _processoAccesso = processo
                processo.BeginOutputReadLine()
                processo.BeginErrorReadLine()
                Dim finito As Task = Task.Run(Sub() processo.WaitForExit())
                Dim scadenza As Task = Task.Delay(TimeSpan.FromMinutes(5), token)
                If Await Task.WhenAny(finito, scadenza).ConfigureAwait(False) IsNot finito Then
                    Try
                        processo.Kill()
                    Catch
                    End Try
                    If token.IsCancellationRequested Then Return "annullato"
                    Return "L'accesso non è stato completato in tempo."
                End If
                processo.WaitForExit()
            End Using
            Dim testo As String
            SyncLock tutto
                testo = tutto.ToString()
            End SyncLock
            Dim m2 As Match = Regex.Match(testo, "--->\s*(\{.*?\})\s*<---End paste", RegexOptions.Singleline)
            If Not m2.Success Then
                _log.ScriviLog("OneDriveRclone.AccediAsync: nessun permesso nell'uscita di rclone: " & testo)
                If testo.IndexOf("bind", StringComparison.OrdinalIgnoreCase) >= 0 OrElse testo.IndexOf("53682", StringComparison.Ordinal) >= 0 Then Return "La porta usata per l'accesso (53682) è occupata da un altro programma: chiuderlo e riprovare."
                If Not linkAperto Then Return "rclone non ha dato l'indirizzo di accesso: riprovare tra poco."
                Return "L'accesso a OneDrive non è stato completato nel browser."
            End If
            Dim tokenJson As String = Regex.Replace(m2.Groups(1).Value, "\s+", " ").Trim()
            Dim accesso As String = CStr(JObject.Parse(tokenJson)("access_token"))

            Using client As New HttpClient()
                client.Timeout = TimeSpan.FromSeconds(60)
                client.DefaultRequestHeaders.Authorization = New AuthenticationHeaderValue("Bearer", accesso)
                Dim risposta As HttpResponseMessage = Await client.GetAsync("https://graph.microsoft.com/v1.0/me/drive", token).ConfigureAwait(False)
                If Not risposta.IsSuccessStatusCode Then Return "Microsoft non ha dato l'identificativo di OneDrive (risposta " & CInt(risposta.StatusCode).ToString() & ")."
                Dim drive As JObject = JObject.Parse(Await risposta.Content.ReadAsStringAsync().ConfigureAwait(False))
                Dim idDrive As String = CStr(drive("id"))
                Dim tipoDrive As String = If(CStr(drive("driveType")), "personal")
                If String.IsNullOrEmpty(idDrive) Then Return "Microsoft non ha dato l'identificativo di OneDrive."
                Dim conf As New StringBuilder()
                conf.AppendLine("[" & NomeRemoto & "]")
                conf.AppendLine("type = onedrive")
                conf.AppendLine("token = " & tokenJson)
                conf.AppendLine("drive_id = " & idDrive)
                conf.AppendLine("drive_type = " & tipoDrive)
                File.WriteAllText(PercorsoConfigurazione(), conf.ToString(), New UTF8Encoding(False))
            End Using
            Return ""
        Catch ex As OperationCanceledException
            Return "annullato"
        Catch ex As Exception
            _log.ScriviLog("OneDriveRclone.AccediAsync: " & ex.Message)
            Return "L'accesso a OneDrive non è riuscito: " & ex.Message
        End Try
    End Function

    ' ---------- Scaricamento di rclone ----------

    ''' <summary>Scarica rclone dal sito ufficiale (controllando l'impronta SHA-256 pubblicata) e mette rclone.exe accanto al programma. Restituisce "" se è riuscito, altrimenti il motivo. Va chiamato dal centro di controllo.</summary>
    Public Shared Function ScaricaRclone(op As OperazioneCloud) As String
        Dim temporaneo As String = Path.Combine(Path.GetTempPath(), "WinGabriel_rclone_" & Guid.NewGuid().ToString("N") & ".zip")
        Dim attesa As String = ""
        Try
            Using client As New HttpClient()
                client.Timeout = TimeSpan.FromMinutes(20)
                client.DefaultRequestHeaders.UserAgent.ParseAdd("WinGabriel")
                op.Imposta(2, "ricerca dell'ultima versione")
                Dim versione As String = client.GetStringAsync("https://downloads.rclone.org/version.txt").GetAwaiter().GetResult().Trim()
                Dim m As Match = Regex.Match(versione, "v\d+\.\d+\.\d+")
                If Not m.Success Then Return "La versione di rclone non è leggibile."
                Dim v As String = m.Value
                Dim architettura As String = If(Environment.Is64BitOperatingSystem, "amd64", "386")
                Dim nomeZip As String = "rclone-" & v & "-windows-" & architettura & ".zip"
                Dim impronte As String = client.GetStringAsync("https://downloads.rclone.org/" & v & "/SHA256SUMS").GetAwaiter().GetResult()
                For Each riga As String In impronte.Split(New Char() {ChrW(10)}, StringSplitOptions.RemoveEmptyEntries)
                    Dim parti() As String = riga.Trim().Split(New Char() {" "c}, StringSplitOptions.RemoveEmptyEntries)
                    If parti.Length >= 2 AndAlso parti(1) = nomeZip AndAlso parti(0).Length = 64 Then attesa = parti(0).ToLowerInvariant()
                Next
                ' senza l'impronta non si scarica: è un programma che poi si esegue
                If attesa = "" Then Return "L'impronta di controllo di rclone non è disponibile: scaricamento rimandato."

                op.Imposta(5, "scaricamento di " & nomeZip)
                Using risposta As HttpResponseMessage = client.GetAsync("https://downloads.rclone.org/" & v & "/" & nomeZip, HttpCompletionOption.ResponseHeadersRead, op.Token).GetAwaiter().GetResult()
                    risposta.EnsureSuccessStatusCode()
                    Dim totale As Long = If(risposta.Content.Headers.ContentLength.HasValue, risposta.Content.Headers.ContentLength.Value, 0)
                    Using sorgente As Stream = risposta.Content.ReadAsStreamAsync().GetAwaiter().GetResult()
                        Using destinazione As New FileStream(temporaneo, FileMode.Create, FileAccess.Write)
                            Dim buffer(81919) As Byte
                            Dim letti As Long = 0
                            Dim n As Integer = sorgente.Read(buffer, 0, buffer.Length)
                            While n > 0
                                op.ControllaPausa()
                                destinazione.Write(buffer, 0, n)
                                letti += n
                                If totale > 0 Then op.Imposta(5 + CInt(letti * 90 / totale), Nothing)
                                n = sorgente.Read(buffer, 0, buffer.Length)
                            End While
                        End Using
                    End Using
                End Using
            End Using

            op.Imposta(96, "controllo e installazione")
            Dim impronta As String
            Using sha As SHA256 = SHA256.Create()
                Using f As New FileStream(temporaneo, FileMode.Open, FileAccess.Read)
                    impronta = BitConverter.ToString(sha.ComputeHash(f)).Replace("-", "").ToLowerInvariant()
                End Using
            End Using
            If attesa = "" OrElse attesa <> impronta Then Return "Il file scaricato non corrisponde all'impronta di controllo: non è stato installato."

            Using archivio As System.IO.Compression.ZipArchive = System.IO.Compression.ZipFile.OpenRead(temporaneo)
                Dim voce As System.IO.Compression.ZipArchiveEntry = archivio.Entries.FirstOrDefault(Function(x) x.FullName.EndsWith("/rclone.exe", StringComparison.OrdinalIgnoreCase) OrElse x.FullName.Equals("rclone.exe", StringComparison.OrdinalIgnoreCase))
                If voce Is Nothing Then Return "Nell'archivio di rclone manca rclone.exe."
                Dim parziale As String = PercorsoRclone() & ".nuovo"
                voce.ExtractToFile(parziale, True)
                If File.Exists(PercorsoRclone()) Then File.Delete(PercorsoRclone())
                File.Move(parziale, PercorsoRclone())
            End Using
            Return ""
        Catch ex As OperationCanceledException
            Return "annullato"
        Catch ex As Exception
            _log.ScriviLog("OneDriveRclone.ScaricaRclone: " & ex.Message)
            Return "Lo scaricamento di rclone non è riuscito: " & ex.Message
        Finally
            Try
                If File.Exists(temporaneo) Then File.Delete(temporaneo)
            Catch
            End Try
        End Try
    End Function

End Class
