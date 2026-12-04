Imports System
Imports System.Collections.Generic
Imports System.IO
Imports System.Net.Http
Imports System.Security.Cryptography

''' <summary>
''' Scarica un prodotto dal rilascio firmato (manifest con le impronte, firma sul puntatore) in una cartella. Lo usano WinGabriel, per
''' installare WinGabriel Scuola, e WinGabriel Scuola, per aggiornarsi. I file già uguali non si riscaricano; quelli in uso si
''' rinominano in .vecchio (si cancellano al riavvio) e al loro posto va il nuovo.
''' </summary>
Public NotInheritable Class InstallazioneProdotto

    Private Const DimensioneMassima As Long = 300L * 1024L * 1024L
    Private Const Estensione As String = ".vecchio"

    Private Shared ReadOnly log As New Logger()

    Private Sub New()
    End Sub

    ''' <summary>Cancella i file .vecchio lasciati da un aggiornamento precedente.</summary>
    Public Shared Sub PulisciVecchi(cartella As String)
        Try
            If Not Directory.Exists(cartella) Then Return
            For Each f As String In Directory.GetFiles(cartella, "*" & Estensione, SearchOption.AllDirectories)
                Try
                    File.Delete(f)
                Catch
                End Try
            Next
        Catch ex As Exception
            log.ScriviLog("InstallazioneProdotto.PulisciVecchi: " & ex.Message)
        End Try
    End Sub

    ''' <summary>
    ''' Scarica nella cartella i file del prodotto, ognuno con l'impronta scritta nel manifest firmato. Restituisce "" se è andato tutto
    ''' bene, altrimenti il motivo da dire. nomeVisibile è il nome del prodotto nei messaggi.
    ''' </summary>
    Public Shared Function Scarica(prodotto As String, cartella As String, nomeVisibile As String) As String
        Try
            Dim errore As String = ""
            Dim canale As String = RilascioFirmato.NormalizzaCanale(New WGConfig().LeggiValore("canale_aggiornamenti"))
            Dim manifest As RilascioFirmato.Manifest = RilascioFirmato.Leggi(prodotto, canale, errore)
            If manifest Is Nothing OrElse manifest.Voci.Count = 0 Then
                log.ScriviLog("InstallazioneProdotto: manifest di " & prodotto & " non disponibile (" & errore & ")")
                Return nomeVisibile & " non è disponibile al momento. Controlla la connessione e riprova più tardi."
            End If
            Dim radice As String = Path.GetFullPath(cartella).TrimEnd(Path.DirectorySeparatorChar) & Path.DirectorySeparatorChar
            Dim scaricati As New List(Of Tuple(Of String, Byte()))()
            Dim totale As Long = 0
            Using client As New HttpClient()
                client.Timeout = TimeSpan.FromMinutes(5)
                client.DefaultRequestHeaders.UserAgent.ParseAdd("WinGabriel-Prodotti/1.0")
                For Each voce As RilascioFirmato.VoceManifest In manifest.Voci
                    If voce.Libmpv OrElse String.IsNullOrWhiteSpace(voce.Percorso) OrElse RilascioFirmato.FileDaNonScaricare(voce.Percorso) Then Continue For
                    If String.IsNullOrWhiteSpace(voce.Impronta) Then Return "Il rilascio di " & nomeVisibile & " non è valido."
                    Dim relativo As String = voce.Percorso.Replace("/"c, Path.DirectorySeparatorChar).TrimStart(Path.DirectorySeparatorChar)
                    Dim arrivo As String = Path.GetFullPath(Path.Combine(cartella, relativo))
                    If Not arrivo.StartsWith(radice, StringComparison.OrdinalIgnoreCase) Then Return "Il rilascio di " & nomeVisibile & " non è valido."
                    If File.Exists(arrivo) AndAlso String.Equals(ImprontaFile(arrivo), voce.Impronta, StringComparison.OrdinalIgnoreCase) Then Continue For
                    Dim dati As Byte() = Nothing
                    ' Prima si cerca lo stesso file tra quelli di WinGabriel (stessa impronta del manifest firmato): così librerie, voce
                    ' eSpeak, tabelle braille, dizionario e suoni non si riscaricano.
                    Dim locale As String = TrovaInWinGabriel(relativo, arrivo, voce.Impronta)
                    If locale <> "" Then
                        Try
                            dati = File.ReadAllBytes(locale)
                        Catch
                            dati = Nothing
                        End Try
                    End If
                    If dati Is Nothing Then
                        Using risposta As HttpResponseMessage = client.GetAsync(RilascioFirmato.UrlFile(manifest.UrlBaseFile, voce.Percorso)).GetAwaiter().GetResult()
                            If Not risposta.IsSuccessStatusCode Then
                                log.ScriviLog("InstallazioneProdotto: " & voce.Percorso & " risposta " & CInt(risposta.StatusCode).ToString())
                                Return "Non è stato possibile scaricare " & nomeVisibile & ". Riprova più tardi."
                            End If
                            dati = risposta.Content.ReadAsByteArrayAsync().GetAwaiter().GetResult()
                        End Using
                        totale += dati.Length
                        If totale > DimensioneMassima Then Return "Il rilascio di " & nomeVisibile & " non è valido."
                    End If
                    Dim impronta As String
                    Using sha As SHA256 = SHA256.Create()
                        impronta = BitConverter.ToString(sha.ComputeHash(dati)).Replace("-", "").ToLowerInvariant()
                    End Using
                    If Not String.Equals(impronta, voce.Impronta, StringComparison.OrdinalIgnoreCase) Then
                        log.ScriviLog("InstallazioneProdotto: l'impronta di " & voce.Percorso & " non corrisponde al manifest firmato")
                        Return "Il file scaricato non è quello atteso: " & nomeVisibile & " non è stato installato."
                    End If
                    scaricati.Add(Tuple.Create(arrivo, dati))
                Next
            End Using
            ' Solo a scaricamento finito e controllato si scrive nella cartella.
            For Each f As Tuple(Of String, Byte()) In scaricati
                Directory.CreateDirectory(Path.GetDirectoryName(f.Item1))
                Scrivi(f.Item1, f.Item2)
            Next
            Try
                RilascioFirmato.SalvaStato(WGDb.WGPercorsiApplicazione.CartellaCache(), manifest.Puntatore)
            Catch
            End Try
            Return ""
        Catch ex As Exception
            log.ScriviLog("InstallazioneProdotto.Scarica: " & ex.ToString())
            Return "Non è stato possibile installare " & nomeVisibile & "."
        End Try
    End Function

    ''' <summary>
    ''' Controlla se sul sito c'è un rilascio diverso da quello nella cartella (manca un file o ha un'altra impronta). Falso anche se il sito non
    ''' risponde. nome è il nome della versione pubblicata.
    ''' </summary>
    Public Shared Function DaAggiornare(prodotto As String, cartella As String, ByRef nome As String) As Boolean
        nome = ""
        Try
            Dim errore As String = ""
            Dim canale As String = RilascioFirmato.NormalizzaCanale(New WGConfig().LeggiValore("canale_aggiornamenti"))
            Dim manifest As RilascioFirmato.Manifest = RilascioFirmato.Leggi(prodotto, canale, errore)
            If manifest Is Nothing OrElse manifest.Voci.Count = 0 Then Return False
            nome = RilascioFirmato.NomeVisibile(manifest.Puntatore)
            For Each voce As RilascioFirmato.VoceManifest In manifest.Voci
                If voce.Libmpv OrElse String.IsNullOrWhiteSpace(voce.Percorso) OrElse RilascioFirmato.FileDaNonScaricare(voce.Percorso) Then Continue For
                Dim relativo As String = voce.Percorso.Replace("/"c, Path.DirectorySeparatorChar).TrimStart(Path.DirectorySeparatorChar)
                Dim locale As String = Path.GetFullPath(Path.Combine(cartella, relativo))
                If Not File.Exists(locale) Then Return True
                If Not String.Equals(ImprontaFile(locale), voce.Impronta, StringComparison.OrdinalIgnoreCase) Then Return True
            Next
            Return False
        Catch ex As Exception
            log.ScriviLog("InstallazioneProdotto.DaAggiornare: " & ex.Message)
            Return False
        End Try
    End Function

    ''' <summary>
    ''' Il percorso di un file di WinGabriel uguale a quello del manifest (stessa impronta), da copiare invece di scaricare; "" se non c'è.
    ''' Si guarda accanto al programma e, per le cartelle dei componenti (suoni, espeak...), nella loro cartella dei dati.
    ''' </summary>
    Private Shared Function TrovaInWinGabriel(relativo As String, arrivo As String, impronta As String) As String
        Try
            Dim candidati As New List(Of String)()
            candidati.Add(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, relativo))
            Dim separatore As Integer = relativo.IndexOf(Path.DirectorySeparatorChar)
            If separatore > 0 Then
                Dim primo As String = relativo.Substring(0, separatore)
                For Each nome As String In WGDb.WGPercorsiApplicazione.Componenti
                    If String.Equals(nome, primo, StringComparison.OrdinalIgnoreCase) Then
                        candidati.Add(Path.Combine(WGDb.WGPercorsiApplicazione.CartellaComponente(nome), relativo.Substring(separatore + 1)))
                        Exit For
                    End If
                Next
            End If
            For Each c As String In candidati
                If String.Equals(Path.GetFullPath(c), arrivo, StringComparison.OrdinalIgnoreCase) Then Continue For
                If File.Exists(c) AndAlso String.Equals(ImprontaFile(c), impronta, StringComparison.OrdinalIgnoreCase) Then Return c
            Next
        Catch ex As Exception
            log.ScriviLog("InstallazioneProdotto.TrovaInWinGabriel: " & ex.Message)
        End Try
        Return ""
    End Function

    Private Shared Function ImprontaFile(percorso As String) As String
        Try
            Using sha As SHA256 = SHA256.Create()
                Using s As FileStream = New FileStream(percorso, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)
                    Return BitConverter.ToString(sha.ComputeHash(s)).Replace("-", "").ToLowerInvariant()
                End Using
            End Using
        Catch
            Return ""
        End Try
    End Function

    Private Shared Sub Scrivi(percorso As String, dati As Byte())
        Try
            File.WriteAllBytes(percorso, dati)
        Catch ex As IOException
            ' Il file è in uso: si mette da parte con un altro nome e si scrive il nuovo al suo posto.
            Dim vecchio As String = percorso & Estensione
            If File.Exists(vecchio) Then File.Delete(vecchio)
            File.Move(percorso, vecchio)
            File.WriteAllBytes(percorso, dati)
        End Try
    End Sub

End Class
