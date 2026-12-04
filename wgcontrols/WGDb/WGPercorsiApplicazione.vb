Imports System
Imports System.IO

''' <summary>
''' Dove stanno le cose del programma che non sono dati dell'utente: la configurazione, i suoni e i programmi che WinGabriel scarica
''' (il riconoscimento degli spartiti, il traduttore, eSpeak). Nella cartella dei dati stanno solo i dati: spartiti scaricati e
''' riconosciuti, posta, rubrica, e così via.
'''
'''   Programma installato (in Programmi\WinGabriel):
'''       radice dell'applicazione = la cartella di installazione     configurazione = %LocalAppData%\WinGabriel\config
'''   Programma portatile (qualsiasi altra cartella):
'''       radice dell'applicazione = la cartella del programma       configurazione = config, accanto al programma
'''
''' Suoni e programmi stanno quindi sempre con il programma. Chi non può scrivere in Programmi (WinGabriel non avviato come amministratore)
''' ripiega su %LocalAppData%\WinGabriel. La cartella dei dati scelta dall'utente non c'entra e non sposta niente di quello che sta qui. Chi aggiorna dalla versione di prima trova le cartelle nei dati: la prima
''' volta si spostano da sole (MigraConfigurazione, MigraComponenti), senza sovrascrivere niente.
''' </summary>
Public NotInheritable Class WGPercorsiApplicazione

    Private Shared ReadOnly _blocco As New Object()
    Private Shared _configMigrata As Boolean
    Private Shared _componentiMigrati As Boolean

    ''' <summary>Le cartelle che contengono programmi e suoni: stanno nella radice dell'applicazione, non nei dati.</summary>
    Public Shared ReadOnly Componenti As String() = {"suoni", "audiveris", "traduttore", "espeak", "models", "trafilatura", "duckdb"}

    Private Sub New()
    End Sub

    Private Shared _logMigrati As Boolean
    Private Shared _cacheMigrata As Boolean
    Private Shared _browserMigrato As Boolean

    Private Shared Function CartellaLogSenzaSpostare() As String
        If WGScuolaNucleo.ProgrammaScuola Then Return Path.Combine(WGScuolaNucleo.CartellaScuola(), "logs")
        If EInstallato() Then Return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WinGabriel", "logs")
        Return Path.Combine(CartellaProgramma(), "logs")
    End Function

    '
    ' La cartella dei log: nei dati locali dell'utente (%LocalAppData%\WinGabriel\logs) se il programma è installato, nella radice
    ' dell'applicazione (logs, accanto al programma) se è portatile. I log delle versioni di prima stavano in dati\logs: la prima volta si
    ' spostano qui, senza sovrascrivere niente.

    Public Shared Function CartellaLog() As String
        Dim c As String = CartellaLogSenzaSpostare()
        Try
            SyncLock _blocco
                If Not _logMigrati Then
                    _logMigrati = True
                    Sposta(Path.Combine(CartellaProgramma(), "dati", "logs"), c)
                End If
            End SyncLock
            If Not Directory.Exists(c) Then Directory.CreateDirectory(c)
        Catch
        End Try
        Return c
    End Function

    Private Shared Sub Scrivi(testo As String)
        Try
            Dim cartella As String = CartellaLogSenzaSpostare()
            If Not Directory.Exists(cartella) Then Directory.CreateDirectory(cartella)
            File.AppendAllText(Path.Combine(cartella, "log.txt"), DateTime.Now.ToString("dd/MM/yyyy HH:mm:ss") & ": WGPercorsiApplicazione: " & testo & Environment.NewLine)
        Catch
        End Try
    End Sub

    ''' <summary>Vero se il programma gira con i privilegi di amministratore.</summary>
    Public Shared Function Elevato() As Boolean
        Try
            Using identita As System.Security.Principal.WindowsIdentity = System.Security.Principal.WindowsIdentity.GetCurrent()
                Return New System.Security.Principal.WindowsPrincipal(identita).IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator)
            End Using
        Catch ex As Exception
            Scrivi("Elevato: " & ex.Message)
            Return False
        End Try
    End Function

    ''' <summary>
    ''' Vero se il file (o la cartella) sta in Programmi o in Windows, dove un utente normale non può scrivere. Il programma che gira da
    ''' amministratore deve avviare o caricare solo cose che stanno lì: in %LOCALAPPDATA%, %TEMP% o in una cartella scelta dall'utente
    ''' chiunque giri come utente potrebbe cambiarle e farle partire come amministratore, senza nessuna conferma di Windows.
    ''' </summary>
    Public Shared Function InCartellaProtetta(percorso As String) As Boolean
        Try
            If String.IsNullOrWhiteSpace(percorso) Then Return False
            Dim completo As String = Path.GetFullPath(percorso)
            For Each radice As String In New String() {Environment.GetEnvironmentVariable("ProgramW6432"),
                                                       Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                                                       Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                                                       Environment.GetFolderPath(Environment.SpecialFolder.Windows)}
                If String.IsNullOrWhiteSpace(radice) Then Continue For
                Dim r As String = Path.GetFullPath(radice).TrimEnd("\"c) & "\"
                If completo.StartsWith(r, StringComparison.OrdinalIgnoreCase) Then Return True
            Next
        Catch ex As Exception
            Scrivi("InCartellaProtetta: " & ex.Message)
        End Try
        Return False
    End Function

    ''' <summary>
    ''' Vero se il programma può avviare o caricare il file senza regalare i suoi privilegi: senza amministratore sempre; con, solo per i
    ''' file in Programmi, in Windows o nella cartella del programma (se il programma è portatile la sua cartella è comunque dell'utente).
    ''' </summary>
    Public Shared Function AvvioSicuro(percorso As String) As Boolean
        Try
            If String.IsNullOrWhiteSpace(percorso) Then Return False
            If Not Elevato() Then Return True
            If InCartellaProtetta(percorso) Then Return True
            Dim completo As String = Path.GetFullPath(percorso)
            Return completo.StartsWith(CartellaProgramma() & "\", StringComparison.OrdinalIgnoreCase)
        Catch ex As Exception
            Scrivi("AvvioSicuro: " & ex.Message)
            Return False
        End Try
    End Function

    ''' <summary>
    ''' La cartella per i file di lavoro che poi si eseguono o si installano (programmi scaricati, pacchetti da estrarre, script). Senza
    ''' privilegi è %TEMP%. Con i privilegi e il programma in Programmi è Programmi\WinGabriel\temp: il %TEMP% dell'utente lo può scrivere
    ''' chiunque giri come utente, che potrebbe cambiare un file tra il controllo dell'impronta e l'installazione.
    ''' </summary>
    Public Shared Function CartellaTemporanea() As String
        Try
            If Elevato() AndAlso InCartellaProtetta(CartellaProgramma()) Then
                Dim c As String = Path.Combine(CartellaProgramma(), "temp")
                If Not Directory.Exists(c) Then Directory.CreateDirectory(c)
                Return c
            End If
        Catch ex As Exception
            Scrivi("CartellaTemporanea: " & ex.Message)
        End Try
        Return Path.GetTempPath()
    End Function

    ''' <summary>La cartella del programma, senza barra finale.</summary>
    Public Shared Function CartellaProgramma() As String
        Dim base As String = AppDomain.CurrentDomain.BaseDirectory.TrimEnd("\"c, "/"c)
        ' Una libreria caricata da un altro programma (PowerShell, per esempio) ha come base la cartella di quel programma, anche
        ' C:\Windows\System32\WindowsPowerShell: lì non si scrive e non ci sono i dati. In quel caso vale la cartella di questa libreria,
        ' che in WinGabriel sta sempre accanto al programma.
        Try
            Dim windows As String = Environment.GetFolderPath(Environment.SpecialFolder.Windows).TrimEnd("\"c)
            If windows <> "" AndAlso (base.Equals(windows, StringComparison.OrdinalIgnoreCase) OrElse base.StartsWith(windows & "\", StringComparison.OrdinalIgnoreCase)) Then
                Dim libreria As String = Path.GetDirectoryName(GetType(WGPercorsiApplicazione).Assembly.Location)
                If Not String.IsNullOrEmpty(libreria) Then Return libreria.TrimEnd("\"c, "/"c)
            End If
        Catch
        End Try
        Return base
    End Function

    Private Shared Function Uguali(a As String, b As String) As Boolean
        Try
            Return String.Equals(Path.GetFullPath(a).TrimEnd("\"c), Path.GetFullPath(b).TrimEnd("\"c), StringComparison.OrdinalIgnoreCase)
        Catch
            Return False
        End Try
    End Function

    ''' <summary>Vero se il programma gira dalla cartella di installazione, Programmi\WinGabriel.</summary>
    Public Shared Function NomeCartellaProgramma() As String
        Return If(WGScuolaNucleo.ProgrammaScuola, "WinGabriel Scuola", "WinGabriel")
    End Function

    Public Shared Function EInstallato() As Boolean
        Try
            Dim programma As String = CartellaProgramma()
            For Each cartella As Environment.SpecialFolder In New Environment.SpecialFolder() {Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86}
                Dim programmi As String = Environment.GetFolderPath(cartella)
                If programmi <> "" AndAlso Uguali(programma, Path.Combine(programmi, NomeCartellaProgramma())) Then Return True
            Next
        Catch
        End Try
        Return False
    End Function

    ''' <summary>La radice dell'applicazione: dove stanno i suoni e i programmi scaricati.</summary>
    Public Shared Function RadiceApplicazione() As String
        Dim programma As String = CartellaProgramma()
        If Not EInstallato() OrElse ProgrammaScrivibile() Then Return programma
        ' in Programmi si scrive solo con i privilegi di amministratore: senza, suoni e programmi vanno nei dati locali dell'utente
        Return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WinGabriel")
    End Function

    Private Shared _scrivibile As Integer = -1

    ' Vero se nella cartella del programma si può creare un file (una prova sola per esecuzione).
    Private Shared Function ProgrammaScrivibile() As Boolean
        If _scrivibile >= 0 Then Return _scrivibile = 1
        Dim ok As Boolean = False
        Try
            Dim prova As String = Path.Combine(CartellaProgramma(), "prova-scrittura-" & Guid.NewGuid().ToString("N") & ".tmp")
            File.WriteAllText(prova, "x")
            File.Delete(prova)
            ok = True
        Catch
        End Try
        _scrivibile = If(ok, 1, 0)
        Return ok
    End Function

    ''' <summary>La cartella della configurazione: nei dati locali dell'utente se il programma è installato, accanto al programma se è portatile.</summary>
    Public Shared Function CartellaConfig() As String
        ' In modalità scuola la configurazione è propria, separata da quella personale.
        If WGScuolaNucleo.Attiva Then Return WGScuolaNucleo.PreparaConfigurazioneScuola()
        Dim c As String
        If EInstallato() Then
            c = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WinGabriel", "config")
        Else
            c = Path.Combine(CartellaProgramma(), "config")
        End If
        MigraConfigurazione(c)
        Return c
    End Function

    ' La cartella della cache dell'aggiornamento (impronte dei file, ultimo elenco ricevuto, file preparati): come la configurazione, nei dati
    ' locali dell'utente se il programma è installato, accanto al programma (cache) se è portatile. Prima stava in dati\cacke.
    Public Shared Function CartellaCache() As String
        Dim c As String
        If WGScuolaNucleo.ProgrammaScuola Then
            c = Path.Combine(WGScuolaNucleo.CartellaScuola(), "cache")
        ElseIf EInstallato() Then
            c = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WinGabriel", "cache")
        Else
            c = Path.Combine(CartellaProgramma(), "cache")
        End If
        Try
            SyncLock _blocco
                If Not _cacheMigrata Then
                    _cacheMigrata = True
                    Sposta(Path.Combine(CartellaProgramma(), "dati", "cacke"), c)
                End If
            End SyncLock
            If Not Directory.Exists(c) Then Directory.CreateDirectory(c)
        Catch
        End Try
        Return c
    End Function

    ''' <summary>La cartella dei modelli di intelligenza artificiale scaricati (voce, riconoscimento del testo, traduzione): models, nella radice dell'applicazione.</summary>
    Public Shared Function CartellaModelli() As String
        Return CartellaComponente("models")
    End Function

    ' I dati del browser (profilo di WebView2: accessi, cookie, cache): come la configurazione, ognuno ha i suoi. Nei dati locali dell'utente
    ' (%LocalAppData%\WinGabriel\browser) se il programma è installato, nella cartella del programma (browser) se è portatile. Prima stavano
    ' in dati\browsercache.
    Public Shared Function CartellaDatiBrowser() As String
        ' In modalità scuola il browser ha accessi e cookie propri, separati da quelli personali.
        If WGScuolaNucleo.Attiva Then Return WGScuolaNucleo.CartellaBrowserScuola()
        Dim c As String
        If EInstallato() Then
            c = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WinGabriel", "browser")
        Else
            c = Path.Combine(CartellaProgramma(), "browser")
        End If
        Try
            SyncLock _blocco
                If Not _browserMigrato Then
                    _browserMigrato = True
                    Sposta(Path.Combine(CartellaProgramma(), "dati", "browsercache"), c)
                    Sposta(Path.Combine(RadiceApplicazione(), "traduttore", "profilo"), Path.Combine(c, "traduttore"))
                End If
            End SyncLock
            If Not Directory.Exists(c) Then Directory.CreateDirectory(c)
        Catch
        End Try
        Return c
    End Function

    ''' <summary>Il config.xml.</summary>
    Public Shared Function PercorsoConfig() As String
        Return Path.Combine(CartellaConfig(), "config.xml")
    End Function

    ''' <summary>Il percorso di una cartella della radice dell'applicazione (suoni, audiveris, traduttore, espeak), creata se manca.</summary>
    Public Shared Function CartellaComponente(nome As String) As String
        MigraComponenti()
        Dim c As String = Path.Combine(RadiceApplicazione(), nome)
        Try
            If Not Directory.Exists(c) Then Directory.CreateDirectory(c)
        Catch ex As Exception
            Scrivi("CartellaComponente (" & nome & "): " & ex.Message)
        End Try
        Return c
    End Function

    ' ---- lo spostamento dalla versione di prima ------------------------------------------------------------------

    Private Shared Sub CopiaSenzaSovrascrivere(origine As String, destinazione As String)
        Directory.CreateDirectory(destinazione)
        For Each f As String In Directory.GetFiles(origine)
            Dim d As String = Path.Combine(destinazione, Path.GetFileName(f))
            If Not File.Exists(d) Then File.Copy(f, d)
        Next
        For Each sotto As String In Directory.GetDirectories(origine)
            CopiaSenzaSovrascrivere(sotto, Path.Combine(destinazione, Path.GetFileName(sotto)))
        Next
    End Sub

    ''' <summary>
    ''' Sposta una cartella: se la destinazione non c'è (o è vuota) la si sposta intera, che sullo stesso disco è istantaneo; altrimenti si copia
    ''' quello che manca. Vero se la cartella di prima non c'è più alla fine.
    ''' </summary>
    Private Shared Function Sposta(origine As String, destinazione As String) As Boolean
        Try
            If Not Directory.Exists(origine) OrElse Uguali(origine, destinazione) Then Return False
            Dim destinazioneVuota As Boolean = Not Directory.Exists(destinazione) OrElse (Directory.GetFileSystemEntries(destinazione).Length = 0)
            If destinazioneVuota Then
                Try
                    If Directory.Exists(destinazione) Then Directory.Delete(destinazione)
                    Dim superiore As String = Path.GetDirectoryName(destinazione)
                    If Not Directory.Exists(superiore) Then Directory.CreateDirectory(superiore)
                    Directory.Move(origine, destinazione)
                    Scrivi("spostata " & origine & " in " & destinazione)
                    Return True
                Catch ex As Exception
                    Scrivi("Sposta (rinomina) " & origine & ": " & ex.Message & ", la copio")
                End Try
            End If
            CopiaSenzaSovrascrivere(origine, destinazione)
            Try
                Directory.Delete(origine, True)
            Catch ex As Exception
                Scrivi("Sposta (pulizia) " & origine & ": " & ex.Message)
                Return False
            End Try
            Return True
        Catch ex As Exception
            Scrivi("Sposta " & origine & ": " & ex.Message)
            Return False
        End Try
    End Function

    ''' <summary>La configurazione stava in dati\config, accanto al programma: la prima volta si sposta nella cartella nuova.</summary>
    Private Shared Sub MigraConfigurazione(nuova As String)
        SyncLock _blocco
            If _configMigrata Then Return
            _configMigrata = True
            Try
                Dim vecchia As String = Path.Combine(CartellaProgramma(), "dati", "config")
                If Directory.Exists(vecchia) AndAlso Not File.Exists(Path.Combine(nuova, "config.xml")) Then
                    Sposta(vecchia, nuova)
                End If
            Catch ex As Exception
                Scrivi("MigraConfigurazione: " & ex.Message)
            End Try
        End SyncLock
    End Sub

    ''' <summary>
    ''' Suoni, riconoscimento degli spartiti, traduttore ed eSpeak stavano nella cartella dei dati: la prima volta si spostano nella radice
    ''' dell'applicazione. Si cerca sia nei dati accanto al programma sia nella cartella dei dati scelta dall'utente, e nella vecchia
    ''' cartella dei suoni nei dati locali.
    ''' </summary>
    ''' <summary>
    ''' Vero per i componenti che contengono solo dati e nessun programma o libreria da eseguire: i suoni. (I modelli no: in models\vosk
    ''' ci sono anche le librerie native di Vosk.)
    ''' </summary>
    Private Shared Function ComponenteSenzaCodice(nome As String) As Boolean
        Return String.Equals(nome, "suoni", StringComparison.OrdinalIgnoreCase)
    End Function

    Private Shared Sub MigraComponenti()
        SyncLock _blocco
            If _componentiMigrati Then Return
            _componentiMigrati = True
            Try
                Dim radice As String = RadiceApplicazione()
                ' Se la destinazione è la cartella del programma installato (in Programmi, scrivibile solo dagli amministratori), dalle
                ' cartelle che l'utente può scrivere (dati locali, cartella dei dati scelta) non si porta dentro niente che contenga codice
                ' eseguibile: un programma qualunque dell'utente potrebbe lasciarci una dll o un .exe e farlo poi eseguire a WinGabriel
                ' con i privilegi di amministratore. Quei componenti si riscaricano dalle loro fonti.
                Dim destinazioneProtetta As Boolean = EInstallato() AndAlso Uguali(radice, CartellaProgramma())
                Dim basi As New System.Collections.Generic.List(Of String)()
                basi.Add(Path.Combine(CartellaProgramma(), "dati"))
                Try
                    Dim scelta As String = WGDatabase.CartellaBaseDatiEffettiva()
                    If Not String.IsNullOrWhiteSpace(scelta) AndAlso Not basi.Exists(Function(b) Uguali(b, scelta)) Then basi.Add(scelta)
                Catch ex As Exception
                    Scrivi("MigraComponenti (cartella dati): " & ex.Message)
                End Try
                For Each baseDati As String In basi
                    Dim dentroProgramma As Boolean = Uguali(baseDati, Path.Combine(CartellaProgramma(), "dati"))
                    Sposta(Path.Combine(baseDati, "suoni"), Path.Combine(radice, "suoni"))
                    If destinazioneProtetta AndAlso Not dentroProgramma Then Continue For
                    Sposta(Path.Combine(baseDati, "spartiti", "audiveris"), Path.Combine(radice, "audiveris"))
                    Sposta(Path.Combine(baseDati, "traduttore"), Path.Combine(radice, "traduttore"))
                    Sposta(Path.Combine(baseDati, "espeak"), Path.Combine(radice, "espeak"))
                Next
                ' i modelli di intelligenza artificiale stavano sparsi accanto al programma: adesso stanno tutti in models
                Dim programma As String = CartellaProgramma()
                Dim models As String = Path.Combine(radice, "models")
                Sposta(Path.Combine(programma, "modelli"), models)
                Sposta(Path.Combine(programma, "vosk"), Path.Combine(models, "vosk"))
                Sposta(Path.Combine(programma, "assistente"), Path.Combine(models, "assistente"))
                Sposta(Path.Combine(programma, "tessdata"), Path.Combine(models, "tessdata"))
                Sposta(Path.Combine(radice, "traduttore", "modelli"), Path.Combine(models, "traduttore"))
                ' le versioni che li tenevano nei dati locali dell'utente (e chi, in Programmi, non poteva scrivere e ripiegava lì)
                Dim locale As String = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WinGabriel")
                For Each nome As String In Componenti
                    ' verso Programmi solo i componenti fatti di dati (suoni e modelli), mai quelli con programmi o librerie
                    If destinazioneProtetta AndAlso Not ComponenteSenzaCodice(nome) Then Continue For
                    Sposta(Path.Combine(locale, nome), Path.Combine(radice, nome))
                Next
            Catch ex As Exception
                Scrivi("MigraComponenti: " & ex.Message)
            End Try
        End SyncLock
    End Sub

End Class
