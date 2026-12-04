Imports System.IO
Imports System.Text
Imports System.Windows.Forms ' Necessario per il controllo del thread della GUI
Imports Ude
Imports wgcontrols

' Gestione di basso livello per i file dell'editor: lettura con rilevamento della codifica e scrittura sicura.
Friend Class EditorSystem
    Private Shared log As New wgcontrols.Logger()

    ' Oltre questa dimensione il file non si carica in memoria nell'editor.
    Private Const DIMENSIONE_MASSIMA As Long = 256L * 1024L * 1024L

    Private Sub MostraMessaggioErroreGUI(ByVal messaggioErrore As String)
        If Application.OpenForms.Count > 0 Then
            Dim mainForm As Form = Application.OpenForms(0)
            If mainForm.InvokeRequired Then
                mainForm.Invoke(Sub()
                                    Dim messaggio As New WGMessaggi()
                                    messaggio.Messaggio(messaggioErrore)
                                    messaggio.ShowDialog()
                                End Sub)
            Else
                Dim messaggio As New WGMessaggi()
                messaggio.Messaggio(messaggioErrore)
                messaggio.ShowDialog()
            End If
        Else
            Dim messaggio As New WGMessaggi()
            messaggio.Messaggio(messaggioErrore)
            messaggio.ShowDialog()
        End If
    End Sub

    ' Ordine: BOM, UTF-8 rigoroso, rilevamento automatico (Ude), Windows-1252.
    ' L'UTF-8 valido va provato per primo: un testo italiano con poche lettere accentate viene spesso scambiato da Ude
    ' per una codifica ANSI e letto con caratteri sbagliati, che poi il salvataggio renderebbe permanenti.
    Private Function DecodificaTesto(ByVal byteArray As Byte(), ByVal percorso As String) As String
        If byteArray.Length >= 3 AndAlso byteArray(0) = &HEF AndAlso byteArray(1) = &HBB AndAlso byteArray(2) = &HBF Then
            Return Encoding.UTF8.GetString(byteArray, 3, byteArray.Length - 3)
        End If
        If byteArray.Length >= 4 AndAlso byteArray(0) = &HFF AndAlso byteArray(1) = &HFE AndAlso byteArray(2) = 0 AndAlso byteArray(3) = 0 Then
            Return New UTF32Encoding(False, True).GetString(byteArray, 4, byteArray.Length - 4)
        End If
        If byteArray.Length >= 4 AndAlso byteArray(0) = 0 AndAlso byteArray(1) = 0 AndAlso byteArray(2) = &HFE AndAlso byteArray(3) = &HFF Then
            Return New UTF32Encoding(True, True).GetString(byteArray, 4, byteArray.Length - 4)
        End If
        If byteArray.Length >= 2 AndAlso byteArray(0) = &HFF AndAlso byteArray(1) = &HFE Then
            Return Encoding.Unicode.GetString(byteArray, 2, byteArray.Length - 2)
        End If
        If byteArray.Length >= 2 AndAlso byteArray(0) = &HFE AndAlso byteArray(1) = &HFF Then
            Return Encoding.BigEndianUnicode.GetString(byteArray, 2, byteArray.Length - 2)
        End If

        Try
            Return New UTF8Encoding(False, True).GetString(byteArray)
        Catch ex As ArgumentException
            ' Non è UTF-8 valido: si prosegue con il rilevamento.
        End Try

        Dim codifica As Encoding = Nothing
        Try
            Dim detector As New Ude.CharsetDetector()
            detector.Feed(byteArray, 0, byteArray.Length)
            detector.DataEnd()
            If detector.Charset IsNot Nothing Then codifica = Encoding.GetEncoding(detector.Charset)
        Catch ex As Exception
            log.ScriviLog($"EditorSystem.DecodificaTesto - Rilevamento codifica non riuscito per '{percorso}': {ex.Message}")
            codifica = Nothing
        End Try

        If codifica Is Nothing Then codifica = Encoding.GetEncoding(1252)
        Return codifica.GetString(byteArray)
    End Function

    Public Function LeggiFile(ByVal percorso As String, ByRef contenuto As String) As Boolean
        contenuto = String.Empty
        Try
            If Not WGRete.EsisteFile(percorso, 8000) Then
                MostraMessaggioErroreGUI($"File non trovato o non raggiungibile: '{percorso}'.")
                Return False
            End If

            Dim byteArray As Byte()
            ' FileShare.ReadWrite e Delete: si può leggere anche un file tenuto aperto da un altro programma.
            Using fs As New FileStream(percorso, FileMode.Open, FileAccess.Read, FileShare.ReadWrite Or FileShare.Delete)
                If fs.Length > DIMENSIONE_MASSIMA Then
                    MostraMessaggioErroreGUI($"Il file '{percorso}' è troppo grande per essere aperto nell'editor.")
                    Return False
                End If
                If fs.Length = 0 Then Return True
                ' Lettura completa in ciclo: una singola lettura può restituire meno byte del previsto (soprattutto in rete)
                ' e un testo troncato, una volta salvato, cancellerebbe la parte mancante.
                byteArray = New Byte(CInt(fs.Length) - 1) {}
                Dim letti As Integer = 0
                While letti < byteArray.Length
                    Dim n As Integer = fs.Read(byteArray, letti, byteArray.Length - letti)
                    If n <= 0 Then Exit While
                    letti += n
                End While
                If letti < byteArray.Length Then Array.Resize(byteArray, letti)
            End Using

            contenuto = DecodificaTesto(byteArray, percorso)
            Return True
        Catch ex As FileNotFoundException
            log.ScriviLog($"EditorSystem.LeggiFile - File non trovato: '{percorso}'. Errore: {ex.Message} (HResult: {ex.HResult})")
            MostraMessaggioErroreGUI($"File non trovato: '{percorso}'. Errore: {ex.Message}")
        Catch ex As DirectoryNotFoundException
            log.ScriviLog($"EditorSystem.LeggiFile - Directory non trovata per il percorso: '{percorso}'. Errore: {ex.Message} (HResult: {ex.HResult})")
            MostraMessaggioErroreGUI($"Directory non trovata per il percorso: '{percorso}'. Errore: {ex.Message}")
        Catch ex As UnauthorizedAccessException
            log.ScriviLog($"EditorSystem.LeggiFile - Accesso negato al file '{percorso}'. Errore: {ex.Message} (HResult: {ex.HResult})")
            MostraMessaggioErroreGUI($"Accesso negato al file '{percorso}'. Errore: {ex.Message}")
        Catch ex As PathTooLongException
            log.ScriviLog($"EditorSystem.LeggiFile - Il percorso del file è troppo lungo: '{percorso}'. Errore: {ex.Message} (HResult: {ex.HResult})")
            MostraMessaggioErroreGUI($"Il percorso del file è troppo lungo: '{percorso}'. Errore: {ex.Message}")
        Catch ex As OutOfMemoryException
            log.ScriviLog($"EditorSystem.LeggiFile - Memoria insufficiente durante la lettura del file '{percorso}'. Errore: {ex.Message} (HResult: {ex.HResult})")
            MostraMessaggioErroreGUI($"Memoria insufficiente durante la lettura del file '{percorso}'. Errore: {ex.Message}")
        Catch ex As IOException
            log.ScriviLog($"EditorSystem.LeggiFile - Errore I/O durante la lettura del file '{percorso}'. Errore: {ex.Message} (HResult: {ex.HResult})")
            MostraMessaggioErroreGUI($"Errore I/O durante la lettura del file '{percorso}'. Errore: {ex.Message}")
        Catch ex As Exception
            log.ScriviLog($"EditorSystem.LeggiFile - Errore generico durante la lettura del file '{percorso}': {ex.Message} (HResult: {ex.HResult})")
            MostraMessaggioErroreGUI($"Errore generico durante la lettura del file '{percorso}': {ex.Message}")
        End Try
        contenuto = String.Empty
        Return False
    End Function

    ' Scrittura sicura: i dati vanno prima in un file temporaneo nella stessa cartella e solo a scrittura riuscita
    ' sostituiscono l'originale. Prima il file veniva svuotato e poi riempito: con il disco pieno o un errore a metà
    ' il contenuto precedente andava perso.
    Public Function ScriviFile(ByVal percorso As String, ByVal contenuto As String) As Boolean
        Dim lastException As Exception = Nothing
        Try
            If String.IsNullOrWhiteSpace(percorso) Then Return False
            Dim byteDaScrivere As Byte() = New UTF8Encoding(False).GetBytes(If(contenuto, String.Empty))
            Dim cartella As String = Path.GetDirectoryName(Path.GetFullPath(percorso))
            Dim temporaneo As String = Path.Combine(cartella, "." & Path.GetFileName(percorso) & "." & Guid.NewGuid().ToString("N") & ".tmp")
            Dim sostituito As Boolean = False

            Try
                Using fs As New FileStream(temporaneo, FileMode.CreateNew, FileAccess.Write, FileShare.None)
                    fs.Write(byteDaScrivere, 0, byteDaScrivere.Length)
                    fs.Flush(True)
                End Using
                If WGRete.EsisteFile(percorso, 8000) Then
                    File.Replace(temporaneo, percorso, Nothing)
                Else
                    File.Move(temporaneo, percorso)
                End If
                sostituito = True
            Catch ex As Exception
                lastException = ex
                log.ScriviLog($"EditorSystem.ScriviFile - Scrittura con file temporaneo non riuscita per '{percorso}': {ex.Message} (HResult: {ex.HResult})")
            Finally
                Try
                    If Not sostituito AndAlso File.Exists(temporaneo) Then File.Delete(temporaneo)
                Catch
                End Try
            End Try
            If sostituito Then Return True

            ' Ultima possibilità (cartella in cui non si possono creare file ma il file è modificabile, alcune unità di rete):
            ' scrittura diretta. A questo punto l'originale non è stato ancora toccato.
            Try
                Using fs As New FileStream(percorso, FileMode.Create, FileAccess.Write, FileShare.Read)
                    fs.Write(byteDaScrivere, 0, byteDaScrivere.Length)
                    fs.Flush(True)
                End Using
                Return True
            Catch ex As Exception
                lastException = ex
                log.ScriviLog($"EditorSystem.ScriviFile - Scrittura diretta non riuscita per '{percorso}': {ex.GetType().Name}: {ex.Message} (HResult: {ex.HResult})")
            End Try
        Catch ex As Exception
            lastException = ex
            log.ScriviLog($"EditorSystem.ScriviFile - Errore generico per '{percorso}': {ex.Message} (HResult: {ex.HResult})")
        End Try

        Dim dettaglio As String = If(lastException IsNot Nothing, lastException.Message, "sconosciuto")
        If TypeOf lastException Is UnauthorizedAccessException OrElse TypeOf lastException Is Security.SecurityException Then
            MostraMessaggioErroreGUI($"Il file '{percorso}' è protetto e WinGabriel non ha il permesso di modificarlo. Per salvarlo avvia WinGabriel come amministratore.")
        Else
            MostraMessaggioErroreGUI($"Errore fatale: Impossibile scrivere il file '{percorso}'. Ultimo errore: {dettaglio}")
        End If
        Return False
    End Function

    ' ---------------------------------------------------------------------------------------------
    ' Riconoscimento degli elementi RTF che un testo semplice non può conservare.
    ' Il campo dell'editor è sempre un controllo RTF, anche quando l'utente scrive testo normale (o codice HTML):
    ' l'avviso "si perderà la formattazione" ha senso solo se nel contenuto ci sono davvero tabelle, elenchi,
    ' grassetto, immagini, collegamenti ecc. Un RTF che contiene solo testo non perde nulla.
    ' ---------------------------------------------------------------------------------------------
    Private Shared ReadOnly DestinazioniIntestazioneRtf As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase) From {
        "fonttbl", "colortbl", "stylesheet", "info", "listtable", "listoverridetable", "rsidtbl", "generator",
        "themedata", "colorschememapping", "datastore", "latentstyles", "xmlnstbl", "pgptbl", "revtbl", "filetbl",
        "mmathpr", "userprops", "wgrffmtfilter", "fchars", "lchars"}

    ' Parole che indicano una formattazione quando compaiono senza parametro o con parametro diverso da 0 (\b attiva, \b0 disattiva).
    Private Shared ReadOnly ParoleAttivaDisattivaRtf As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase) From {
        "b", "i", "ul", "uld", "uldb", "ulw", "ulth", "ulwave", "strike", "striked", "scaps", "caps", "outl", "shad", "embo", "impr"}

    ' Parole che indicano sempre un elemento che il testo semplice non ha: tabelle, elenchi, immagini e oggetti,
    ' campi (collegamenti), apice e pedice, allineamento al centro, a destra o giustificato, riquadri.
    Private Shared ReadOnly ParoleSempreFormattazioneRtf As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase) From {
        "trowd", "intbl", "pntext", "listtext", "pict", "objdata", "object", "shppict", "field",
        "super", "sub", "qc", "qr", "qj", "box"}

    Private Shared Function EsLetteraAscii(ByVal c As Char) As Boolean
        Return (c >= "a"c AndAlso c <= "z"c) OrElse (c >= "A"c AndAlso c <= "Z"c)
    End Function

    Private Shared Function EsCifra(ByVal c As Char) As Boolean
        Return c >= "0"c AndAlso c <= "9"c
    End Function

    ' Legge le lettere di una parola di controllo RTF a partire da "inizio" (dopo la barra rovesciata).
    Private Shared Function ParolaRtf(ByVal rtf As String, ByVal inizio As Integer) As String
        Dim fine As Integer = inizio
        While fine < rtf.Length AndAlso EsLetteraAscii(rtf(fine))
            fine += 1
        End While
        If fine = inizio Then Return String.Empty
        Return rtf.Substring(inizio, fine - inizio)
    End Function

    ' Indici della tabella colori che non sono il colore automatico né il nero (\cf0 e il nero non sono formattazione).
    Private Shared Function ColoriRtfNonPredefiniti(ByVal rtf As String) As HashSet(Of Integer)
        Dim risultato As New HashSet(Of Integer)()
        Try
            Dim m As System.Text.RegularExpressions.Match = System.Text.RegularExpressions.Regex.Match(rtf, "\{\\colortbl([^}]*)\}")
            If Not m.Success Then Return risultato
            Dim parti As String() = m.Groups(1).Value.Split(";"c)
            Dim quanti As Integer = If(parti.Length > 1, parti.Length - 1, parti.Length)
            For indice As Integer = 0 To quanti - 1
                Dim r As Integer = 0, g As Integer = 0, b As Integer = 0
                Dim mr As System.Text.RegularExpressions.Match = System.Text.RegularExpressions.Regex.Match(parti(indice), "\\red(\d+)")
                Dim mg As System.Text.RegularExpressions.Match = System.Text.RegularExpressions.Regex.Match(parti(indice), "\\green(\d+)")
                Dim mb As System.Text.RegularExpressions.Match = System.Text.RegularExpressions.Regex.Match(parti(indice), "\\blue(\d+)")
                If mr.Success AndAlso mg.Success AndAlso mb.Success Then
                    Integer.TryParse(mr.Groups(1).Value, r)
                    Integer.TryParse(mg.Groups(1).Value, g)
                    Integer.TryParse(mb.Groups(1).Value, b)
                    If r <> 0 OrElse g <> 0 OrElse b <> 0 Then risultato.Add(indice)
                End If
            Next
        Catch ex As Exception
            log.ScriviLog($"EditorSystem.ColoriRtfNonPredefiniti - {ex.Message}")
        End Try
        Return risultato
    End Function

    ''' <summary>True se il testo RTF contiene elementi che un file di testo semplice non può conservare.
    ''' Font e dimensione contano solo se cambiano all'interno del documento: il font e la dimensione di base
    ''' che il controllo scrive sempre non sono una formattazione dell'utente. Se il contenuto non è RTF
    ''' o non si riesce ad analizzarlo restituisce False (nessun elemento riconosciuto).</summary>
    Friend Shared Function RtfHaElementiNonTestuali(ByVal rtf As String) As Boolean
        Try
            If String.IsNullOrEmpty(rtf) Then Return False
            If Not rtf.TrimStart().StartsWith("{\rtf", StringComparison.Ordinal) Then Return False

            Dim colori As HashSet(Of Integer) = ColoriRtfNonPredefiniti(rtf)
            Dim n As Integer = rtf.Length
            Dim i As Integer = 0
            Dim profondita As Integer = 0
            Dim saltaDa As Integer = 0
            Dim fontBase As Integer = Integer.MinValue
            Dim dimensioneBase As Integer = Integer.MinValue

            While i < n
                Dim c As Char = rtf(i)

                If c = "{"c Then
                    profondita += 1
                    If saltaDa = 0 AndAlso i + 2 < n AndAlso rtf(i + 1) = "\"c Then
                        If rtf(i + 2) = "*"c Then
                            ' Gruppo di destinazione facoltativa: si ignora, tranne le immagini.
                            If i + 3 < n AndAlso rtf(i + 3) = "\"c Then
                                Dim nomeDestinazione As String = ParolaRtf(rtf, i + 4)
                                If String.Equals(nomeDestinazione, "shppict", StringComparison.OrdinalIgnoreCase) OrElse String.Equals(nomeDestinazione, "objdata", StringComparison.OrdinalIgnoreCase) Then Return True
                            End If
                            saltaDa = profondita
                        Else
                            If DestinazioniIntestazioneRtf.Contains(ParolaRtf(rtf, i + 2)) Then saltaDa = profondita
                        End If
                    End If
                    i += 1
                    Continue While
                End If

                If c = "}"c Then
                    If profondita = saltaDa Then saltaDa = 0
                    profondita -= 1
                    i += 1
                    Continue While
                End If

                If c <> "\"c Then
                    i += 1
                    Continue While
                End If

                If i + 1 >= n Then Exit While
                Dim successivo As Char = rtf(i + 1)
                If successivo = "\"c OrElse successivo = "{"c OrElse successivo = "}"c Then
                    i += 2
                    Continue While
                End If
                If successivo = "'"c Then
                    i += 4
                    Continue While
                End If
                If Not EsLetteraAscii(successivo) Then
                    i += 2
                    Continue While
                End If

                Dim parola As String = ParolaRtf(rtf, i + 1)
                Dim k As Integer = i + 1 + parola.Length
                Dim haParametro As Boolean = False
                Dim parametro As Integer = 0
                If k < n AndAlso (rtf(k) = "-"c OrElse EsCifra(rtf(k))) Then
                    Dim inizioNumero As Integer = k
                    If rtf(k) = "-"c Then k += 1
                    While k < n AndAlso EsCifra(rtf(k))
                        k += 1
                    End While
                    haParametro = Integer.TryParse(rtf.Substring(inizioNumero, k - inizioNumero), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, parametro)
                End If
                If k < n AndAlso rtf(k) = " "c Then k += 1
                i = k

                If saltaDa <> 0 Then Continue While

                If ParoleSempreFormattazioneRtf.Contains(parola) Then Return True
                If parola.StartsWith("brdr", StringComparison.OrdinalIgnoreCase) Then Return True
                If String.Equals(parola, "ls", StringComparison.OrdinalIgnoreCase) AndAlso haParametro Then Return True
                If ParoleAttivaDisattivaRtf.Contains(parola) AndAlso Not (haParametro AndAlso parametro = 0) Then Return True

                Select Case parola.ToLowerInvariant()
                    Case "highlight", "cbpat", "chcbpat", "cb", "shading"
                        If haParametro AndAlso parametro > 0 Then Return True
                    Case "up", "dn"
                        If haParametro AndAlso parametro <> 0 Then Return True
                    Case "cf"
                        If haParametro AndAlso colori.Contains(parametro) Then Return True
                    Case "li", "ri", "fi", "lin", "rin"
                        If haParametro AndAlso parametro <> 0 Then Return True
                    Case "f"
                        If haParametro Then
                            If fontBase = Integer.MinValue Then
                                fontBase = parametro
                            ElseIf fontBase <> parametro Then
                                Return True
                            End If
                        End If
                    Case "fs"
                        If haParametro Then
                            If dimensioneBase = Integer.MinValue Then
                                dimensioneBase = parametro
                            ElseIf dimensioneBase <> parametro Then
                                Return True
                            End If
                        End If
                End Select
            End While
            Return False
        Catch ex As Exception
            log.ScriviLog($"EditorSystem.RtfHaElementiNonTestuali - {ex.Message}")
            Return False
        End Try
    End Function
End Class