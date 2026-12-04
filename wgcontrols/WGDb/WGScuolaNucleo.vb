Imports System
Imports System.Collections.Generic
Imports System.Globalization
Imports System.IO
Imports System.Security.Cryptography
Imports System.Text
Imports Microsoft.Win32

''' <summary>Il livello di restrizione di WinGabriel, deciso una volta all'avvio.</summary>
Public Enum LivelloScuola
    ''' <summary>WinGabriel di sempre.</summary>
    Normale = 0
    ''' <summary>Modalità scuola: dati separati, internet chiuso, intelligenza artificiale spenta salvo permesso dell'insegnante.</summary>
    Scuola = 1
    ''' <summary>Modalità verifica: solo editor e calcolatrice, tutto il resto chiuso.</summary>
    Verifica = 2
    ''' <summary>Come la verifica, ma per manomissione: dura finché l'insegnante non la toglie con la sua password.</summary>
    Stretta = 3
End Enum

''' <summary>
''' Il nucleo della modalità scuola: stato, password dell'insegnante e difesa dalle manomissioni.
'''
'''   - Il livello (normale, scuola, verifica, stretta) si legge una volta all'avvio e resta quello per tutta la sessione: i cambiamenti
'''     valgono dal prossimo avvio, perché menu, cartelle e servizi si costruiscono secondo il livello.
'''   - Lo stato sta nell'archivio cifrato della scuola (WGScuolaArchivio): un file in un percorso casuale, cifrato con la chiave dell'account
'''     di Windows e legato alla cartella del programma, con tutte le impostazioni della scuola tranne voce e avvio. Se il file o il suo
'''     puntatore sono cancellati, o WinGabriel è spostato o l'account è un altro, la modalità riparte normale. Niente registro di Windows.
'''   - La password è conservata solo come impronta (PBKDF2 con sale). Dopo ogni password sbagliata l'attesa cresce.
'''
''' Limite: con un account di Windows normale chi conosce il codice può comunque aggirare qualcosa (il codice è pubblico). Qui si alza la
''' difficoltà e si lascia traccia; la protezione vera sono un account standard e i permessi sulle cartelle.
'''
'''   WGScuolaNucleo.Livello            ' il livello di questa sessione
'''   WGScuolaNucleo.Attiva             ' vero se non è normale
''' </summary>
Public NotInheritable Class WGScuolaNucleo

    Private Const VersioneFormato As Integer = 1
    Private Const IterazioniPassword As Integer = 150000
    Private Const MassimoRegistro As Integer = 80
    ' La chiave unica della configurazione che tiene lo stato.
    Private Const ChiaveConfigurazione As String = "scuola_stato"
    ' Del formato a tre file, da togliere.
    Private Const NomeFileStato As String = "scuola.wgstato"
    Private Const NomeFileMarcatore As String = "attiva.wgsegno"
    ' Del primo formato, da togliere.
    Private Const ChiaveRegistroVecchia As String = "Software\WinGabriel\Scuola"
    Private Const NomeFileStatoVecchio As String = "scuola.stato"
    Private Const NomeFileMarcatoreVecchio As String = "attiva.txt"

    Private Shared ReadOnly _blocco As New Object()
    Private Shared _caricato As Boolean
    Private Shared _stato As StatoScuola
    Private Shared _livello As LivelloScuola = LivelloScuola.Normale
    Private Shared _errori As Integer
    ' Internet in questa sessione: si decide all'avvio come il livello, perché il browser riceve la chiusura solo quando parte.
    Private Shared _internetSessione As Boolean = True

    Private NotInheritable Class StatoScuola
        Public Scuola As Boolean
        Public Verifica As Boolean
        Public Ia As Boolean
        Public Traduttore As Boolean
        Public Internet As Boolean
        Public Sale As String = ""
        Public Hash As String = ""
        Public Contatore As Long
        Public Manomesso As Boolean
        ''' <summary>Le voci del menu principale scelte dall'insegnante; Nothing finché non ne sceglie (valgono le predefinite).</summary>
        Public VociMenu As List(Of String)
        Public ReadOnly Registro As New List(Of String)()
    End Class

    Private Sub New()
    End Sub

#Region "Livello"

    Private Shared _programmaScuola As Boolean

    ''' <summary>
    ''' Vero se questo è il programma WGScuola (WinGabriel scolastico): sempre in modalità scuola almeno. WinGabriel normale non la ha mai, e la
    ''' scuola non si accende né si spegne da dentro. Lo imposta WGScuola prima di tutto il resto.
    ''' </summary>
    Public Shared Property ProgrammaScuola As Boolean
        Get
            Return _programmaScuola
        End Get
        Set(value As Boolean)
            _programmaScuola = value
        End Set
    End Property

    ''' <summary>Il livello di questa sessione, letto una volta.</summary>
    Public Shared ReadOnly Property Livello As LivelloScuola
        Get
            Try
                Assicura()
            Catch ex As Exception
                RegistroErrori.Registra("WGScuolaNucleo.Livello", ex)
            End Try
            Return _livello
        End Get
    End Property

    ''' <summary>Vero se WinGabriel gira in modalità scuola, verifica o stretta.</summary>
    Public Shared ReadOnly Property Attiva As Boolean
        Get
            Return Livello <> LivelloScuola.Normale
        End Get
    End Property

    ''' <summary>Vero in verifica e in stretta: solo editor e calcolatrice.</summary>
    Public Shared ReadOnly Property Ristretta As Boolean
        Get
            Dim l As LivelloScuola = Livello
            Return l = LivelloScuola.Verifica OrElse l = LivelloScuola.Stretta
        End Get
    End Property

    ''' <summary>Vero se l'intelligenza artificiale si può usare in questa sessione: sempre in modalità normale, in scuola solo se l'insegnante l'ha accesa.</summary>
    Public Shared ReadOnly Property IaConsentita As Boolean
        Get
            Try
                Select Case Livello
                    Case LivelloScuola.Normale
                        Return True
                    Case LivelloScuola.Scuola
                        SyncLock _blocco
                            Return _stato IsNot Nothing AndAlso _stato.Ia
                        End SyncLock
                    Case Else
                        Return False
                End Select
            Catch ex As Exception
                RegistroErrori.Registra("WGScuolaNucleo.IaConsentita", ex)
                Return False
            End Try
        End Get
    End Property

    ''' <summary>Vero se internet è aperto in questa sessione: sempre in modalità normale, in scuola solo se l'insegnante l'ha acceso, mai in verifica e in stretta.</summary>
    Public Shared ReadOnly Property InternetConsentito As Boolean
        Get
            Try
                Assicura()
                Return _internetSessione
            Catch ex As Exception
                RegistroErrori.Registra("WGScuolaNucleo.InternetConsentito", ex)
                Return False
            End Try
        End Get
    End Property

    ''' <summary>Vero se l'insegnante ha acceso internet per la scuola (anche se in questa sessione non è in scuola).</summary>
    Public Shared ReadOnly Property InternetAccesoDallInsegnante As Boolean
        Get
            Try
                Assicura()
                SyncLock _blocco
                    Return _stato IsNot Nothing AndAlso _stato.Internet
                End SyncLock
            Catch ex As Exception
                RegistroErrori.Registra("WGScuolaNucleo.InternetAccesoDallInsegnante", ex)
                Return False
            End Try
        End Get
    End Property

    ''' <summary>Vero se il traduttore si può usare in questa sessione: sempre in modalità normale, in scuola solo se l'insegnante l'ha acceso (di default è spento), mai in verifica e in stretta.</summary>
    Public Shared ReadOnly Property TraduttoreConsentito As Boolean
        Get
            Try
                Select Case Livello
                    Case LivelloScuola.Normale
                        Return True
                    Case LivelloScuola.Scuola
                        SyncLock _blocco
                            Return _stato IsNot Nothing AndAlso _stato.Traduttore
                        End SyncLock
                    Case Else
                        Return False
                End Select
            Catch ex As Exception
                RegistroErrori.Registra("WGScuolaNucleo.TraduttoreConsentito", ex)
                Return False
            End Try
        End Get
    End Property

    ''' <summary>Vero se l'insegnante ha acceso il traduttore per la scuola.</summary>
    Public Shared ReadOnly Property TraduttoreAccesoDallInsegnante As Boolean
        Get
            Try
                Assicura()
                SyncLock _blocco
                    Return _stato IsNot Nothing AndAlso _stato.Traduttore
                End SyncLock
            Catch ex As Exception
                RegistroErrori.Registra("WGScuolaNucleo.TraduttoreAccesoDallInsegnante", ex)
                Return False
            End Try
        End Get
    End Property

    ''' <summary>Vero se l'insegnante ha acceso l'IA per la scuola (anche se in questa sessione non è in scuola).</summary>
    Public Shared ReadOnly Property IaAccesaDallInsegnante As Boolean
        Get
            Try
                Assicura()
                SyncLock _blocco
                    Return _stato IsNot Nothing AndAlso _stato.Ia
                End SyncLock
            Catch ex As Exception
                RegistroErrori.Registra("WGScuolaNucleo.IaAccesaDallInsegnante", ex)
                Return False
            End Try
        End Get
    End Property

    ''' <summary>Vero se la modalità scuola è scelta per il prossimo avvio.</summary>
    Public Shared ReadOnly Property ScuolaAlProssimoAvvio As Boolean
        Get
            Try
                Assicura()
                SyncLock _blocco
                    Return _stato IsNot Nothing AndAlso _stato.Scuola
                End SyncLock
            Catch ex As Exception
                RegistroErrori.Registra("WGScuolaNucleo.ScuolaAlProssimoAvvio", ex)
                Return False
            End Try
        End Get
    End Property

    ''' <summary>Vero se la verifica è scelta per il prossimo avvio.</summary>
    Public Shared ReadOnly Property VerificaAlProssimoAvvio As Boolean
        Get
            Try
                Assicura()
                SyncLock _blocco
                    Return _stato IsNot Nothing AndAlso _stato.Verifica
                End SyncLock
            Catch ex As Exception
                RegistroErrori.Registra("WGScuolaNucleo.VerificaAlProssimoAvvio", ex)
                Return False
            End Try
        End Get
    End Property

    ''' <summary>Vero se c'è una password dell'insegnante.</summary>
    Public Shared ReadOnly Property ConPassword As Boolean
        Get
            Try
                Assicura()
                SyncLock _blocco
                    Return _stato IsNot Nothing AndAlso _stato.Hash <> ""
                End SyncLock
            Catch ex As Exception
                RegistroErrori.Registra("WGScuolaNucleo.ConPassword", ex)
                Return False
            End Try
        End Get
    End Property

    ''' <summary>Vero se lo stato della scuola è sparito e serve la copia dell'insegnante per ripristinarlo.</summary>
    Public Shared ReadOnly Property StatoPerso As Boolean
        Get
            Try
                Assicura()
                SyncLock _blocco
                    Return _stato IsNot Nothing AndAlso _stato.Hash = "-"
                End SyncLock
            Catch ex As Exception
                RegistroErrori.Registra("WGScuolaNucleo.StatoPerso", ex)
                Return False
            End Try
        End Get
    End Property

    ''' <summary>Vero se è stata trovata una manomissione non ancora tolta dall'insegnante.</summary>
    Public Shared ReadOnly Property ManomissioneInCorso As Boolean
        Get
            Try
                Assicura()
                SyncLock _blocco
                    Return _stato IsNot Nothing AndAlso _stato.Manomesso
                End SyncLock
            Catch ex As Exception
                RegistroErrori.Registra("WGScuolaNucleo.ManomissioneInCorso", ex)
                Return False
            End Try
        End Get
    End Property

    ''' <summary>Vero se l'insegnante ha scelto le voci del menu principale (altrimenti valgono le predefinite della scuola).</summary>
    Public Shared ReadOnly Property VociMenuScelte As Boolean
        Get
            Try
                Assicura()
                SyncLock _blocco
                    Return _stato IsNot Nothing AndAlso _stato.VociMenu IsNot Nothing
                End SyncLock
            Catch ex As Exception
                RegistroErrori.Registra("WGScuolaNucleo.VociMenuScelte", ex)
                Return False
            End Try
        End Get
    End Property

    ''' <summary>
    ''' Vero se la voce del menu principale compare in modalità scuola: quella scelta dall'insegnante o, se non ha mai scelto, la predefinita.
    ''' </summary>
    Public Shared Function VoceMenuConsentita(nome As String, predefinita As Boolean) As Boolean
        Try
            Assicura()
            SyncLock _blocco
                If _stato Is Nothing OrElse _stato.VociMenu Is Nothing Then Return predefinita
                For Each v As String In _stato.VociMenu
                    If String.Equals(v, nome, StringComparison.OrdinalIgnoreCase) Then Return True
                Next
                Return False
            End SyncLock
        Catch ex As Exception
            RegistroErrori.Registra("WGScuolaNucleo.VoceMenuConsentita", ex)
            Return predefinita
        End Try
    End Function

#End Region

#Region "Cartelle"

    ''' <summary>La cartella delle materie, Documenti\Scuola (anche se non esiste ancora).</summary>
    Public Shared Function CartellaMaterie() As String
        Try
            Return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Scuola")
        Catch ex As Exception
            RegistroErrori.Registra("WGScuolaNucleo.CartellaMaterie", ex)
            Return ""
        End Try
    End Function

    ''' <summary>
    ''' Vero se il percorso sta nella cartella delle materie (o è la cartella stessa) e il livello è ristretto (verifica o stretta): durante
    ''' una verifica gli appunti delle materie non si aprono e non si copiano.
    ''' </summary>
    Public Shared Function PercorsoVietato(percorso As String) As Boolean
        Try
            If String.IsNullOrWhiteSpace(percorso) OrElse Not Ristretta Then Return False
            ' Solo percorsi di file veri (C:\... o \\server\...): gli elementi speciali della gestione file (dischi portatili, cloud,
            ' ricerche) non c'entrano.
            Dim locale As Boolean = percorso.Length >= 3 AndAlso percorso(1) = ":"c AndAlso percorso(2) = "\"c
            If Not locale AndAlso Not percorso.StartsWith("\\", StringComparison.Ordinal) Then Return False
            If percorso.IndexOfAny(Path.GetInvalidPathChars()) >= 0 OrElse percorso.IndexOf("|"c) >= 0 Then Return False
            Dim radice As String = CartellaMaterie()
            If radice = "" Then Return False
            Dim pieno As String = Path.GetFullPath(percorso).TrimEnd("\"c)
            radice = Path.GetFullPath(radice).TrimEnd("\"c)
            Return String.Equals(pieno, radice, StringComparison.OrdinalIgnoreCase) OrElse
                   pieno.StartsWith(radice & "\", StringComparison.OrdinalIgnoreCase)
        Catch ex As Exception
            RegistroErrori.Registra("WGScuolaNucleo.PercorsoVietato", ex)
            Return False
        End Try
    End Function

    Public Const TestoCartellaVietata As String = "La cartella della scuola non è accessibile durante la verifica."

    ''' <summary>La cartella della modalità scuola: configurazione, dati e browser propri, separati da quelli personali.</summary>
    Public Shared Function CartellaScuola() As String
        Try
            If WGPercorsiApplicazione.EInstallato() Then
                Return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WinGabriel", "scuola")
            End If
            Return Path.Combine(WGPercorsiApplicazione.CartellaProgramma(), "scuola")
        Catch ex As Exception
            RegistroErrori.Registra("WGScuolaNucleo.CartellaScuola", ex)
            Return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "scuola")
        End Try
    End Function

    ''' <summary>La cartella della configurazione della scuola, creata se manca.</summary>
    Public Shared Function CartellaConfigScuola() As String
        Return Sottocartella("config")
    End Function

    ''' <summary>La cartella dei dati della scuola, creata se manca.</summary>
    Public Shared Function CartellaDatiScuola() As String
        Return Sottocartella("dati")
    End Function

    ''' <summary>La cartella del browser della scuola, creata se manca.</summary>
    Public Shared Function CartellaBrowserScuola() As String
        Return Sottocartella("browser")
    End Function

    Private Shared Function Sottocartella(nome As String) As String
        Dim c As String = ""
        Try
            c = Path.Combine(CartellaScuola(), nome)
            If Not Directory.Exists(c) Then Directory.CreateDirectory(c)
        Catch ex As Exception
            RegistroErrori.Registra("WGScuolaNucleo.Sottocartella (" & nome & ")", ex)
        End Try
        Return c
    End Function

#End Region

#Region "Configurazione della scuola"

    Private Shared _configPreparata As Boolean

    ' Le impostazioni che si portano nella scuola la prima volta, se WinGabriel c'è: voce, audio, braille, tastiera, stampa e gli account
    ' di sincronizzazione (Nextcloud, Filen). Mai chiavi di servizi, indirizzi di posta o altro che sia personale.
    Private Shared ReadOnly PrefissiCopiati As String() = {"Sapi", "braille_", "tastiera_", "touch_", "stampa_", "ocr_", "scanner_", "mp3_", "collab_", "filen", "SincronizzazioneCloud", "CloudBackup", "livello_punteggiatura_", "voce_volume"}
    Private Shared ReadOnly IdCopiati As String() = {"MotoreVocale", "SuoniAttivi", "echo_digitazione", "leggistato", "leggititolo", "leggidettaglibbrano",
                                                     "memorizzavolume", "ultimoVolume", "volumedipartenza", "passoscorrimento", "passoscorrimentolungo",
                                                     "passovelocita", "passovolume", "ModalitaLettura", "stampante_predefinita", "condizioni_uso_accettate",
                                                     "condizioni_uso_impronta_programma", "accoglienza_nuova_versione", "notifiche_non_disturbare"}

    ''' <summary>
    ''' Prepara la configurazione della scuola la prima volta: un config.xml con solo le impostazioni di voce, audio, braille e tastiera
    ''' del profilo personale, senza chiavi o account, e con la configurazione guidata già fatta. Non fa niente se esiste già.
    ''' </summary>
    Public Shared Function PreparaConfigurazioneScuola() As String
        Dim cartella As String = CartellaConfigScuola()
        If _configPreparata Then Return cartella
        _configPreparata = True
        Try
            Dim percorso As String = Path.Combine(cartella, "config.xml")
            If File.Exists(percorso) Then Return cartella
            Dim doc As New System.Xml.XmlDocument()
            doc.XmlResolver = Nothing
            doc.LoadXml("<?xml version=""1.0"" encoding=""UTF-8""?><Configurazioni />")
            Dim personale As String = PercorsoConfigPersonale()
            If File.Exists(personale) Then
                Dim origine As New System.Xml.XmlDocument()
                origine.XmlResolver = Nothing
                origine.Load(personale)
                If origine.DocumentElement IsNot Nothing Then
                    For Each nodo As System.Xml.XmlNode In origine.DocumentElement.ChildNodes
                        Dim e As System.Xml.XmlElement = TryCast(nodo, System.Xml.XmlElement)
                        If e Is Nothing Then Continue For
                        If IdCopiabile(e.GetAttribute("id")) Then doc.DocumentElement.AppendChild(doc.ImportNode(e, True))
                    Next
                End If
            End If
            ImpostaValoreConfig(doc, "avvio_amministratore", "false")
            ImpostaValoreConfig(doc, "configurazione_guidata_fatta", "true")
            ImpostaValoreConfig(doc, "modalita_wingabriel", "classica")
            ImpostaValoreConfig(doc, "verifica_aggiornamenti_avvio", "false")
            ImpostaValoreConfig(doc, "crea_icona_desktop", "false")
            ImpostaValoreConfig(doc, "avvioautomatico", "false")
            doc.Save(percorso)
        Catch ex As Exception
            RegistroErrori.Registra("WGScuolaNucleo.PreparaConfigurazioneScuola", ex)
        End Try
        Return cartella
    End Function

    ' La configurazione personale, quella di sempre, senza passare dalla cartella che in scuola cambia.
    Friend Shared Function PercorsoConfigPersonale() As String
        Try
            ' Nel programma della scuola la configurazione personale è quella di WinGabriel, se c'è sul computer.
            If ProgrammaScuola Then
                Return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WinGabriel", "config", "config.xml")
            End If
            If WGPercorsiApplicazione.EInstallato() Then
                Return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WinGabriel", "config", "config.xml")
            End If
            Return Path.Combine(WGPercorsiApplicazione.CartellaProgramma(), "config", "config.xml")
        Catch ex As Exception
            RegistroErrori.Registra("WGScuolaNucleo.PercorsoConfigPersonale", ex)
            Return ""
        End Try
    End Function

    ' Le impostazioni che in modalità scuola restano nel config.xml della scuola, in chiaro: quelle della voce e dell'avvio, che servono
    ' prima che l'archivio cifrato sia pronto. Tutte le altre stanno nell'archivio.
    Private Shared ReadOnly PrefissiInChiaro As String() = {"Sapi", "Espeak", "lettura_punteggiatura_", "volume_", "abbassa_musica_", "disattiva_", "WGDb."}
    Private Shared ReadOnly IdInChiaroFissi As String() = {"VolumeGlobale", "avvio_amministratore", "configurazione_guidata_fatta", "modalita_wingabriel",
                                                           "verifica_aggiornamenti_avvio", "crea_icona_desktop", "avvioautomatico"}

    ''' <summary>Vero se l'impostazione sta in chiaro nel config.xml della scuola (voce, audio, braille, tastiera e avvio); falso se va nell'archivio cifrato.</summary>
    Public Shared Function IdInChiaro(id As String) As Boolean
        If String.IsNullOrEmpty(id) Then Return True
        If IdCopiabile(id) Then Return True
        For Each i As String In IdInChiaroFissi
            If String.Equals(i, id, StringComparison.OrdinalIgnoreCase) Then Return True
        Next
        For Each p As String In PrefissiInChiaro
            If id.StartsWith(p, StringComparison.OrdinalIgnoreCase) Then Return True
        Next
        Return False
    End Function

    Private Shared Function IdCopiabile(id As String) As Boolean
        If String.IsNullOrEmpty(id) Then Return False
        For Each i As String In IdCopiati
            If String.Equals(i, id, StringComparison.OrdinalIgnoreCase) Then Return True
        Next
        For Each p As String In PrefissiCopiati
            If id.StartsWith(p, StringComparison.OrdinalIgnoreCase) Then Return True
        Next
        Return False
    End Function

    Friend Shared Sub ImpostaValoreConfig(doc As System.Xml.XmlDocument, id As String, valore As String)
        Dim nodo As System.Xml.XmlElement = Nothing
        For Each n As System.Xml.XmlNode In doc.DocumentElement.ChildNodes
            Dim e As System.Xml.XmlElement = TryCast(n, System.Xml.XmlElement)
            If e IsNot Nothing AndAlso e.GetAttribute("id") = id Then
                nodo = e
                Exit For
            End If
        Next
        If nodo Is Nothing Then
            nodo = doc.CreateElement("Configurazione")
            doc.DocumentElement.AppendChild(nodo)
        End If
        nodo.RemoveAll()
        nodo.SetAttribute("id", id)
        Dim v As System.Xml.XmlElement = doc.CreateElement("Valore")
        v.InnerText = valore
        nodo.AppendChild(v)
    End Sub

#End Region

#Region "Cambiamenti (valgono dal prossimo avvio)"

    ''' <summary>Verifica la password dell'insegnante. Senza password impostata vale sempre. Dopo ogni errore l'attesa cresce.</summary>
    Public Shared Function VerificaPassword(password As String) As Boolean
        Try
            Assicura()
            Dim sale As String
            Dim hash As String
            SyncLock _blocco
                If _stato Is Nothing OrElse _stato.Hash = "" Then Return True
                sale = _stato.Sale
                hash = _stato.Hash
            End SyncLock
            Dim giusta As Boolean = Uguali(Impronta(If(password, ""), sale), hash)
            If giusta Then
                _errori = 0
                Return True
            End If
            _errori += 1
            Dim attesa As Integer = Math.Min(8000, _errori * _errori * 400)
            System.Threading.Thread.Sleep(attesa)
            Return False
        Catch ex As Exception
            RegistroErrori.Registra("WGScuolaNucleo.VerificaPassword", ex)
            Return False
        End Try
    End Function

    ''' <summary>Cambia la password: serve quella attuale (se c'è). Una nuova vuota toglie la password. Vero se è riuscito.</summary>
    Public Shared Function CambiaPassword(attuale As String, nuova As String) As Boolean
        Try
            If Not VerificaPassword(attuale) Then Return False
            Assicura()
            SyncLock _blocco
                Dim s As StatoScuola = StatoPerModifica()
                If String.IsNullOrEmpty(nuova) Then
                    s.Sale = ""
                    s.Hash = ""
                    Annota(s, "Password dell'insegnante tolta.")
                Else
                    Dim sale As String = NuovoSale()
                    s.Sale = sale
                    s.Hash = Impronta(nuova, sale)
                    Annota(s, "Password dell'insegnante cambiata.")
                End If
                Salva(s)
            End SyncLock
            Return True
        Catch ex As Exception
            RegistroErrori.Registra("WGScuolaNucleo.CambiaPassword", ex)
            Return False
        End Try
    End Function

    ''' <summary>Sceglie se la modalità scuola parte al prossimo avvio. Chi chiama ha già verificato la password.</summary>
    Public Shared Function ImpostaScuola(attiva As Boolean) As Boolean
        Return Modifica(Sub(s As StatoScuola)
                            s.Scuola = attiva
                            If Not attiva Then s.Verifica = False
                            Annota(s, If(attiva, "Modalità scuola attivata.", "Modalità scuola disattivata."))
                        End Sub)
    End Function

    ''' <summary>Sceglie se la verifica parte al prossimo avvio (la verifica implica la scuola). Chi chiama ha già verificato la password.</summary>
    Public Shared Function ImpostaVerifica(attiva As Boolean) As Boolean
        Return Modifica(Sub(s As StatoScuola)
                            s.Verifica = attiva
                            If attiva Then s.Scuola = True
                            Annota(s, If(attiva, "Verifica avviata.", "Verifica terminata."))
                        End Sub)
    End Function

    ''' <summary>Accende o spegne il traduttore per la scuola. Chi chiama ha già verificato la password.</summary>
    Public Shared Function ImpostaTraduttore(acceso As Boolean) As Boolean
        Return Modifica(Sub(s As StatoScuola)
                            s.Traduttore = acceso
                            Annota(s, If(acceso, "Traduttore acceso.", "Traduttore spento."))
                        End Sub)
    End Function

    ''' <summary>Accende o spegne l'intelligenza artificiale per la scuola. Chi chiama ha già verificato la password.</summary>
    Public Shared Function ImpostaIa(accesa As Boolean) As Boolean
        Return Modifica(Sub(s As StatoScuola)
                            s.Ia = accesa
                            Annota(s, If(accesa, "Intelligenza artificiale accesa.", "Intelligenza artificiale spenta."))
                        End Sub)
    End Function

    ''' <summary>
    ''' Salva le voci del menu principale che compaiono in modalità scuola. Chi chiama passa l'elenco completo delle voci attive, già
    ''' ricavato con le predefinite se l'insegnante non aveva ancora scelto. Chi chiama ha già verificato la password.
    ''' </summary>
    Public Shared Function ImpostaVociMenu(voci As List(Of String), nome As String, attiva As Boolean) As Boolean
        Return Modifica(Sub(s As StatoScuola)
                            s.VociMenu = New List(Of String)()
                            For Each v As String In voci
                                If Not String.IsNullOrEmpty(v) AndAlso Not s.VociMenu.Contains(v) Then s.VociMenu.Add(v)
                            Next
                            Annota(s, "Menu principale: voce " & nome & If(attiva, " attivata.", " disattivata."))
                        End Sub)
    End Function

    ''' <summary>Apre o chiude internet per la scuola dal prossimo avvio (in verifica resta sempre chiuso). Chi chiama ha già verificato la password.</summary>
    Public Shared Function ImpostaInternet(acceso As Boolean) As Boolean
        Return Modifica(Sub(s As StatoScuola)
                            s.Internet = acceso
                            Annota(s, If(acceso, "Internet acceso.", "Internet spento."))
                        End Sub)
    End Function

    ''' <summary>Toglie la manomissione: la scuola riparte normale dal prossimo avvio. Chi chiama ha già verificato la password.</summary>
    Public Shared Function TogliManomissione() As Boolean
        Return Modifica(Sub(s As StatoScuola)
                            s.Manomesso = False
                            Annota(s, "Manomissione tolta dall'insegnante.")
                        End Sub)
    End Function

    ''' <summary>Le voci del registro dell'insegnante, dalla più recente.</summary>
    Public Shared Function Registro() As List(Of String)
        Dim r As New List(Of String)()
        Try
            Assicura()
            SyncLock _blocco
                If _stato IsNot Nothing Then
                    For i As Integer = _stato.Registro.Count - 1 To 0 Step -1
                        r.Add(_stato.Registro(i))
                    Next
                End If
            End SyncLock
        Catch ex As Exception
            RegistroErrori.Registra("WGScuolaNucleo.Registro", ex)
        End Try
        Return r
    End Function

    ''' <summary>Salva in un file la copia dello stato, da tenere dall'insegnante per ripristinare la scuola se lo stato viene cancellato.</summary>
    Public Shared Function EsportaStato(percorso As String) As Boolean
        Try
            Assicura()
            SyncLock _blocco
                If _stato Is Nothing Then Return False
                File.WriteAllText(percorso, Serializza(_stato), Encoding.UTF8)
            End SyncLock
            Return True
        Catch ex As Exception
            RegistroErrori.Registra("WGScuolaNucleo.EsportaStato", ex)
            Return False
        End Try
    End Function

    ''' <summary>Ripristina lo stato da una copia dell'insegnante: serve che la copia sia valida e che si conosca la sua password (se c'è).</summary>
    Public Shared Function ImportaStato(percorso As String, password As String) As Boolean
        Try
            Dim testo As String = File.ReadAllText(percorso, Encoding.UTF8)
            Dim s As StatoScuola = Deserializza(testo)
            If s Is Nothing Then Return False
            If s.Hash <> "" AndAlso Not Uguali(Impronta(If(password, ""), s.Sale), s.Hash) Then
                _errori += 1
                System.Threading.Thread.Sleep(Math.Min(8000, _errori * _errori * 400))
                Return False
            End If
            SyncLock _blocco
                Assicura()
                s.Manomesso = False
                s.Contatore = Math.Max(s.Contatore, If(_stato IsNot Nothing, _stato.Contatore, 0)) + 1
                Annota(s, "Stato ripristinato dalla copia dell'insegnante.")
                Salva(s)
            End SyncLock
            Return True
        Catch ex As Exception
            RegistroErrori.Registra("WGScuolaNucleo.ImportaStato", ex)
            Return False
        End Try
    End Function

    ''' <summary>Annota nel registro dell'insegnante un tentativo di aggirare la protezione e, se serve, passa a "stretta" dal prossimo avvio.</summary>
    Public Shared Sub SegnalaTentativo(testo As String, Optional rendiStretta As Boolean = False)
        Try
            Assicura()
            SyncLock _blocco
                Dim s As StatoScuola = StatoPerModifica()
                Annota(s, testo)
                If rendiStretta Then s.Manomesso = True
                Salva(s)
            End SyncLock
        Catch ex As Exception
            RegistroErrori.Registra("WGScuolaNucleo.SegnalaTentativo", ex)
        End Try
    End Sub

    Private Shared Function Modifica(azione As Action(Of StatoScuola)) As Boolean
        Try
            Assicura()
            SyncLock _blocco
                Dim s As StatoScuola = StatoPerModifica()
                azione(s)
                Salva(s)
            End SyncLock
            Return True
        Catch ex As Exception
            RegistroErrori.Registra("WGScuolaNucleo.Modifica", ex)
            Return False
        End Try
    End Function

    ' Lo stato su cui lavorare: quello che c'è, o uno nuovo se la scuola non è mai stata usata.
    Private Shared Function StatoPerModifica() As StatoScuola
        If _stato Is Nothing Then _stato = New StatoScuola()
        Return _stato
    End Function

    Private Shared Sub Annota(s As StatoScuola, testo As String)
        s.Registro.Add(DateTime.Now.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) & "|" & testo.Replace("|", "/").Replace(vbCr, " ").Replace(vbLf, " "))
        While s.Registro.Count > MassimoRegistro
            s.Registro.RemoveAt(0)
        End While
    End Sub

#End Region

#Region "Caricamento e difesa"

    Private Shared Sub Assicura()
        If _caricato Then Return
        SyncLock _blocco
            If _caricato Then Return
            _caricato = True
            ' WinGabriel normale non ha modalità scuola: non legge nemmeno l'archivio della scuola.
            If Not _programmaScuola Then
                _stato = Nothing
                _livello = LivelloScuola.Normale
                _internetSessione = True
                Return
            End If
            Try
                Carica()
            Catch ex As Exception
                RegistroErrori.Registra("WGScuolaNucleo.Assicura", ex)
                _livello = LivelloScuola.Normale
            End Try
        End SyncLock
    End Sub

    Private Shared Sub Carica()
        Dim testo As String = LeggiChiave()
        If testo Is Nothing Then
            ' Nessuna chiave: la scuola non è in uso, si torna normali. I file dei formati precedenti si tolgono senza recuperare niente.
            TogliFormatoVecchio()
            _stato = Nothing
            _livello = LivelloScuola.Scuola
            _internetSessione = False
            Return
        End If
        TogliFormatoVecchio()

        Dim s As StatoScuola = Deserializza(testo)
        If s Is Nothing Then
            ' La lettura non ha dato uno stato valido: per questa sessione resta la modalità stretta (il programma non si blocca), ma
            ' sul disco non si scrive niente: se la lettura era sbagliata e la volta dopo torna giusta, lo stato vero funziona subito.
            Dim nuovo As New StatoScuola()
            nuovo.Scuola = True
            nuovo.Manomesso = True
            ' Un'impronta che nessuna password può avere: senza la copia dell'insegnante non si esce dalla modalità stretta.
            nuovo.Sale = NuovoSale()
            nuovo.Hash = "-"
            Annota(nuovo, "Lo stato della scuola è stato alterato.")
            _stato = nuovo
            _livello = LivelloScuola.Stretta
            _internetSessione = False
            Return
        End If
        ' Uno stato segnato "perso" (impronta "-") su disco è il resto di una lettura sbagliata di prima: ora che si legge si ripristina
        ' una scuola normale, senza password, da rimettere dall'insegnante.
        If s.Hash = "-" Then
            s.Hash = ""
            s.Sale = ""
            s.Manomesso = False
            Annota(s, "Stato ripristinato dopo un errore di lettura: la password va impostata di nuovo.")
            Salva(s)
        End If
        _stato = s
        ImpostaLivello(s)
    End Sub

    Private Shared Sub ImpostaLivello(s As StatoScuola)
        If s.Manomesso Then
            _livello = LivelloScuola.Stretta
        ElseIf s.Verifica Then
            _livello = LivelloScuola.Verifica
        Else
            _livello = LivelloScuola.Scuola
        End If
        _internetSessione = (_livello = LivelloScuola.Normale) OrElse (_livello = LivelloScuola.Scuola AndAlso s.Internet)
    End Sub

    Private Shared Sub Salva(s As StatoScuola)
        s.Contatore += 1
        ScriviChiave(Serializza(s))
    End Sub

    ' Lo stato sta nell'archivio cifrato della scuola (WGScuolaArchivio), alla chiave "scuola_stato": il valore è lo stato firmato, in base64.
    ' Il testo dello stato, Nothing se l'archivio manca, non si decifra (altro account, programma spostato) o la chiave non c'è.
    Private Shared Function LeggiChiave() As String
        Try
            SyncLock WGScuolaArchivio.Blocco
                If Not WGScuolaArchivio.Carica() Then Return Nothing
                For Each n As System.Xml.XmlNode In WGScuolaArchivio.Documento().DocumentElement.ChildNodes
                    Dim e As System.Xml.XmlElement = TryCast(n, System.Xml.XmlElement)
                    If e IsNot Nothing AndAlso e.GetAttribute("id") = ChiaveConfigurazione Then
                        Dim v As String = e.InnerText
                        If String.IsNullOrWhiteSpace(v) Then Return ""
                        Try
                            Return Encoding.UTF8.GetString(Convert.FromBase64String(v.Trim()))
                        Catch
                            Return ""
                        End Try
                    End If
                Next
                Return Nothing
            End SyncLock
        Catch ex As Exception
            RegistroErrori.Registra("WGScuolaNucleo.LeggiChiave", ex)
            Return Nothing
        End Try
    End Function

    Private Shared Sub ScriviChiave(testo As String)
        Try
            SyncLock WGScuolaArchivio.Blocco
                ImpostaValoreConfig(WGScuolaArchivio.Documento(), ChiaveConfigurazione, Convert.ToBase64String(Encoding.UTF8.GetBytes(testo)))
                WGScuolaArchivio.Salva()
            End SyncLock
        Catch ex As Exception
            RegistroErrori.Registra("WGScuolaNucleo.ScriviChiave", ex)
        End Try
    End Sub

    ' Il primo formato teneva una copia nel registro di Windows e il segno in un file di testo: si toglie tutto, chiave compresa. Era una
    ' versione mai pubblicata, quindi non si porta niente nel formato nuovo.
    Private Shared Sub TogliFormatoVecchio()
        Try
            Registry.CurrentUser.DeleteSubKeyTree(ChiaveRegistroVecchia, False)
        Catch ex As Exception
            RegistroErrori.Registra("WGScuolaNucleo.TogliFormatoVecchio (registro)", ex)
        End Try
        Try
            Dim personale As String = PercorsoConfigPersonale()
            If personale <> "" AndAlso File.Exists(personale) Then
                Dim doc As New System.Xml.XmlDocument()
                doc.XmlResolver = Nothing
                doc.Load(personale)
                Dim daTogliere As System.Xml.XmlNode = Nothing
                If doc.DocumentElement IsNot Nothing Then
                    For Each n As System.Xml.XmlNode In doc.DocumentElement.ChildNodes
                        Dim e As System.Xml.XmlElement = TryCast(n, System.Xml.XmlElement)
                        If e IsNot Nothing AndAlso e.GetAttribute("id") = ChiaveConfigurazione Then daTogliere = n
                    Next
                    If daTogliere IsNot Nothing Then
                        doc.DocumentElement.RemoveChild(daTogliere)
                        doc.Save(personale)
                    End If
                End If
            End If
        Catch ex As Exception
            RegistroErrori.Registra("WGScuolaNucleo.TogliFormatoVecchio (config personale)", ex)
        End Try
        Dim vecchi As New List(Of String)()
        Try
            vecchi.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WinGabriel", NomeFileStatoVecchio))
            vecchi.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "WinGabriel", NomeFileStatoVecchio))
            vecchi.Add(Path.Combine(CartellaScuola(), NomeFileMarcatoreVecchio))
            vecchi.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WinGabriel", NomeFileStato))
            vecchi.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "WinGabriel", NomeFileStato))
            vecchi.Add(Path.Combine(CartellaScuola(), NomeFileStato))
            vecchi.Add(Path.Combine(CartellaScuola(), NomeFileMarcatore))
        Catch ex As Exception
            RegistroErrori.Registra("WGScuolaNucleo.TogliFormatoVecchio (percorsi)", ex)
        End Try
        For Each f As String In vecchi
            Try
                If File.Exists(f) Then File.Delete(f)
            Catch ex As Exception
                RegistroErrori.Registra("WGScuolaNucleo.TogliFormatoVecchio (file)", ex)
            End Try
        Next
    End Sub

#End Region

#Region "Formato e firma"

    Private Shared Function Serializza(s As StatoScuola) As String
        Dim sb As New StringBuilder()
        sb.Append("v=").Append(VersioneFormato.ToString(CultureInfo.InvariantCulture)).Append(vbLf)
        sb.Append("n=").Append(s.Contatore.ToString(CultureInfo.InvariantCulture)).Append(vbLf)
        sb.Append("scuola=").Append(If(s.Scuola, "1", "0")).Append(vbLf)
        sb.Append("verifica=").Append(If(s.Verifica, "1", "0")).Append(vbLf)
        sb.Append("ia=").Append(If(s.Ia, "1", "0")).Append(vbLf)
        sb.Append("internet=").Append(If(s.Internet, "1", "0")).Append(vbLf)
        If s.Traduttore Then sb.Append("traduttore=1").Append(vbLf)
        sb.Append("manomesso=").Append(If(s.Manomesso, "1", "0")).Append(vbLf)
        sb.Append("sale=").Append(s.Sale).Append(vbLf)
        sb.Append("hash=").Append(s.Hash).Append(vbLf)
        If s.VociMenu IsNot Nothing Then
            ' Una sola riga anche senza voci: così si distingue "nessuna voce" da "mai scelto".
            Dim codificate As New List(Of String)()
            For Each v As String In s.VociMenu
                codificate.Add(Convert.ToBase64String(Encoding.UTF8.GetBytes(v)))
            Next
            sb.Append("menu=").Append(String.Join(",", codificate)).Append(vbLf)
        End If
        For Each r As String In s.Registro
            sb.Append("reg=").Append(Convert.ToBase64String(Encoding.UTF8.GetBytes(r))).Append(vbLf)
        Next
        Dim corpo As String = sb.ToString()
        Return corpo & "firma=" & Firma(corpo) & vbLf
    End Function

    ' Lo stato dal testo, Nothing se il formato o la firma non tornano.
    Private Shared Function Deserializza(testo As String) As StatoScuola
        Try
            If String.IsNullOrWhiteSpace(testo) Then Return Nothing
            Dim t As String = testo.Replace(vbCrLf, vbLf)
            Dim posFirma As Integer = t.LastIndexOf("firma=", StringComparison.Ordinal)
            If posFirma < 0 Then Return Nothing
            Dim corpo As String = t.Substring(0, posFirma)
            ' Attenzione: in VB i nomi non distinguono maiuscole e minuscole, e una variabile "firma" nasconderebbe la funzione Firma.
            Dim firmaLetta As String = t.Substring(posFirma + 6).Trim()
            If Not Uguali(Firma(corpo), firmaLetta) Then Return Nothing
            Dim s As New StatoScuola()
            For Each riga As String In corpo.Split(New Char() {ChrW(10)}, StringSplitOptions.RemoveEmptyEntries)
                Dim i As Integer = riga.IndexOf("="c)
                If i <= 0 Then Continue For
                Dim k As String = riga.Substring(0, i)
                Dim v As String = riga.Substring(i + 1)
                Select Case k
                    Case "n" : Long.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, s.Contatore)
                    Case "scuola" : s.Scuola = (v = "1")
                    Case "verifica" : s.Verifica = (v = "1")
                    Case "ia" : s.Ia = (v = "1")
                    Case "internet" : s.Internet = (v = "1")
                    Case "traduttore" : s.Traduttore = (v = "1")
                    Case "manomesso" : s.Manomesso = (v = "1")
                    Case "sale" : s.Sale = v
                    Case "hash" : s.Hash = v
                    Case "menu"
                        s.VociMenu = New List(Of String)()
                        For Each pezzo As String In v.Split(New Char() {","c}, StringSplitOptions.RemoveEmptyEntries)
                            s.VociMenu.Add(Encoding.UTF8.GetString(Convert.FromBase64String(pezzo)))
                        Next
                    Case "reg" : s.Registro.Add(Encoding.UTF8.GetString(Convert.FromBase64String(v)))
                End Select
            Next
            Return s
        Catch ex As Exception
            RegistroErrori.Registra("WGScuolaNucleo.Deserializza", ex)
            Return Nothing
        End Try
    End Function

    Private Shared Function Firma(corpo As String) As String
        Using h As New HMACSHA256(ChiaveFirma())
            Return Convert.ToBase64String(h.ComputeHash(Encoding.UTF8.GetBytes(corpo)))
        End Using
    End Function

    Private Shared Function ChiaveFirma() As Byte()
        Dim macchina As String = ""
        Try
            ' Sempre la vista a 64 bit: in un processo a 32 bit la chiave normale finisce in Wow6432Node, dove MachineGuid non c'è, e la
            ' firma cambierebbe tra la versione a 32 e quella a 64 bit (lo stato sembrerebbe manomesso).
            Dim vista As RegistryView = If(Environment.Is64BitOperatingSystem, RegistryView.Registry64, RegistryView.Default)
            Using radice As RegistryKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, vista)
                Using k As RegistryKey = radice.OpenSubKey("SOFTWARE\Microsoft\Cryptography")
                    If k IsNot Nothing Then macchina = Convert.ToString(k.GetValue("MachineGuid"))
                End Using
            End Using
        Catch ex As Exception
            RegistroErrori.Registra("WGScuolaNucleo.ChiaveFirma", ex)
        End Try
        Using sha As SHA256 = SHA256.Create()
            Return sha.ComputeHash(Encoding.UTF8.GetBytes("WGScuola/" & VersioneFormato.ToString(CultureInfo.InvariantCulture) & "/" & macchina))
        End Using
    End Function

    Private Shared Function NuovoSale() As String
        Dim b(15) As Byte
        Using r As RandomNumberGenerator = RandomNumberGenerator.Create()
            r.GetBytes(b)
        End Using
        Return Convert.ToBase64String(b)
    End Function

    Private Shared Function Impronta(password As String, sale As String) As String
        Try
            Dim s As Byte() = Convert.FromBase64String(sale)
            Using d As New Rfc2898DeriveBytes(password, s, IterazioniPassword, HashAlgorithmName.SHA256)
                Return Convert.ToBase64String(d.GetBytes(32))
            End Using
        Catch ex As Exception
            RegistroErrori.Registra("WGScuolaNucleo.Impronta", ex)
            Return ""
        End Try
    End Function

    ' Il confronto in tempo costante.
    Private Shared Function Uguali(a As String, b As String) As Boolean
        If a Is Nothing OrElse b Is Nothing Then Return False
        Dim x As Byte() = Encoding.UTF8.GetBytes(a)
        Dim y As Byte() = Encoding.UTF8.GetBytes(b)
        Dim diff As Integer = x.Length Xor y.Length
        For i As Integer = 0 To Math.Min(x.Length, y.Length) - 1
            diff = diff Or (x(i) Xor y(i))
        Next
        Return diff = 0
    End Function

#End Region

End Class
