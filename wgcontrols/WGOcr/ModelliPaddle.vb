Imports System.IO
Imports System.Text

''' <summary>
''' I modelli ONNX di PaddleOCR (licenza Apache 2.0, pubblicati da PaddlePaddle su Hugging Face): rilevamento e riconoscimento delle righe
''' (PP-OCRv6 small, 50 lingue), orientamento della pagina (PP-LCNet doc_ori), impaginazione (PP-DocLayout_plus-L) e struttura delle tabelle
''' (SLANet_plus). Si scaricano dal centro di controllo nella cartella dei modelli, sempre nell'ultima versione pubblicata, e si aggiornano da soli (AggiornamentoModelli).
''' </summary>
Friend NotInheritable Class ModelliPaddle

    Private Shared ReadOnly log As New wgcontrols.Logger()

    Private Const ChiaveScaricamento As String = "ocr-paddle"
    Private Const Radice As String = "https://huggingface.co/PaddlePaddle/"

    Public Const FileRilevamento As String = "rilevamento.onnx"
    Public Const FileRiconoscimento As String = "riconoscimento.onnx"
    Public Const FileDizionario As String = "riconoscimento.yml"
    Public Const FileOrientamento As String = "orientamento.onnx"
    Public Const FileImpaginazione As String = "impaginazione.onnx"
    Public Const FileEtichetteImpaginazione As String = "impaginazione.yml"
    Public Const FileTabelle As String = "tabelle.onnx"
    Public Const FileDizionarioTabelle As String = "tabelle.yml"

    Private Sub New()
    End Sub

    Public Shared Function Cartella() As String
        Return Path.Combine(WGDb.WGPercorsiApplicazione.CartellaModelli(), "paddleocr")
    End Function

    Public Shared Function Percorso(nomeFile As String) As String
        Return Path.Combine(Cartella(), nomeFile)
    End Function

    ' Sempre l'ultima versione pubblicata (main): l'impronta SHA-256 si prende dal server al momento dello scaricamento e si controlla.
    Private Shared Function Elementi() As List(Of wgcontrols.ElementoModello)
        Return New List(Of wgcontrols.ElementoModello) From {
            Elemento("PP-OCRv6_small_det_onnx/resolve/main/inference.onnx", FileRilevamento, 9000000L),
            Elemento("PP-OCRv6_small_rec_onnx/resolve/main/inference.onnx", FileRiconoscimento, 20000000L),
            Elemento("PP-OCRv6_small_rec_onnx/resolve/main/inference.yml", FileDizionario, 100000L),
            Elemento("PP-LCNet_x1_0_doc_ori_onnx/resolve/main/inference.onnx", FileOrientamento, 6000000L),
            Elemento("PP-DocLayout_plus-L_onnx/resolve/main/inference.onnx", FileImpaginazione, 120000000L),
            Elemento("PP-DocLayout_plus-L_onnx/resolve/main/inference.yml", FileEtichetteImpaginazione, 500L),
            Elemento("SLANet_plus_onnx/resolve/main/inference.onnx", FileTabelle, 7000000L),
            Elemento("SLANet_plus_onnx/resolve/main/inference.yml", FileDizionarioTabelle, 500L)}
    End Function

    Private Shared Function Elemento(indirizzo As String, nome As String, minimo As Long) As wgcontrols.ElementoModello
        Return New wgcontrols.ElementoModello With {.Indirizzo = Radice & indirizzo, .NomeFile = nome, .DimensioneMinima = minimo}
    End Function

    ''' <summary>Il gruppo dei modelli per lo scaricamento e l'aggiornamento automatico.</summary>
    Public Shared Function Gruppo() As wgcontrols.GruppoModelli
        Return New wgcontrols.GruppoModelli With {
            .Chiave = ChiaveScaricamento,
            .Descrizione = TestiOcr.ModelliDescrizione,
            .CartellaDestinazione = Cartella(),
            .Elementi = AddressOf Elementi,
            .Installato = AddressOf Presenti,
            .DopoInstallazione = AddressOf MotorePaddle.Azzera}
    End Function

    Public Shared Sub RegistraAggiornamento()
        wgcontrols.AggiornamentoModelli.Registra(Gruppo())
    End Sub

    ''' <summary>Vero se tutti i modelli sono al loro posto e completi.</summary>
    Public Shared Function Presenti() As Boolean
        Try
            For Each e As wgcontrols.ElementoModello In Elementi()
                Dim p As String = Percorso(e.NomeFile)
                If Not File.Exists(p) Then Return False
                If New FileInfo(p).Length < e.DimensioneMinima Then Return False
            Next
            Return True
        Catch ex As Exception
            log.ScriviLog("ModelliPaddle.Presenti: " & ex.Message)
            Return False
        End Try
    End Function

    Public Shared Function InScaricamento() As Boolean
        Try
            Return wgcontrols.WGCentroDiControllo.GetInstance().ScaricamentoModelliInCorso(ChiaveScaricamento)
        Catch ex As Exception
            log.ScriviLog("ModelliPaddle.InScaricamento: " & ex.Message)
            Return False
        End Try
    End Function

    ''' <summary>
    ''' Avvia nel centro di controllo lo scaricamento dei modelli che mancano (circa 180 MB la prima volta) e avvisa l'utente; alla fine un
    ''' avviso dice che sono pronti. Restituisce vero se lo scaricamento è partito o era già in corso.
    ''' </summary>
    Public Shared Function AvviaScaricamento() As Boolean
        Try
            If wgcontrols.AggiornamentoModelli.InPreparazione(ChiaveScaricamento) Then Return True
            Dim mancanti As New List(Of wgcontrols.ElementoModello)()
            For Each e As wgcontrols.ElementoModello In Elementi()
                Dim p As String = Percorso(e.NomeFile)
                If Not File.Exists(p) OrElse New FileInfo(p).Length < e.DimensioneMinima Then mancanti.Add(e)
            Next
            If mancanti.Count = 0 Then Return False
            Dim centro As wgcontrols.WGCentroDiControllo = wgcontrols.WGCentroDiControllo.GetInstance()
            wgcontrols.AggiornamentoModelli.Scarica(Gruppo(), mancanti,
                Sub(esito As String)
                    If esito = "" Then centro.AvvisaUtente(TestiOcr.ModelliPronti)
                End Sub, TestiOcr.ModelliMancano)
            Return True
        Catch ex As Exception
            log.ScriviLog("ModelliPaddle.AvviaScaricamento: " & ex.ToString())
            Return False
        End Try
    End Function

    ''' <summary>
    ''' Legge un elenco YAML scritto come "  - valore" sotto la chiave indicata (il dizionario dei caratteri o le etichette), togliendo gli
    ''' apici come fa YAML.
    ''' </summary>
    Public Shared Function LeggiElencoYaml(percorsoYaml As String, chiave As String) As List(Of String)
        Dim risultato As New List(Of String)()
        Try
            Dim righe As String() = File.ReadAllLines(percorsoYaml, Encoding.UTF8)
            Dim inizio As Integer = -1
            Dim rientro As String = ""
            For i As Integer = 0 To righe.Length - 1
                Dim pulita As String = righe(i).TrimEnd()
                If pulita.Trim() = chiave & ":" Then
                    inizio = i + 1
                    rientro = pulita.Substring(0, pulita.Length - pulita.TrimStart().Length)
                    Exit For
                End If
            Next
            If inizio < 0 Then Return risultato
            For i As Integer = inizio To righe.Length - 1
                Dim riga As String = righe(i)
                Dim spazi As String = riga.Substring(0, riga.Length - riga.TrimStart(" "c).Length)
                If Not riga.TrimStart(" "c).StartsWith("- ", StringComparison.Ordinal) AndAlso riga.TrimStart(" "c) <> "-" Then Exit For
                If spazi.Length < rientro.Length Then Exit For
                Dim valore As String = If(riga.TrimStart(" "c).Length > 2, riga.TrimStart(" "c).Substring(2), "")
                risultato.Add(ValoreYaml(valore))
            Next
        Catch ex As Exception
            log.ScriviLog("ModelliPaddle.LeggiElencoYaml: " & ex.ToString())
        End Try
        Return risultato
    End Function

    Private Shared Function ValoreYaml(testo As String) As String
        If testo.Length >= 2 AndAlso testo.StartsWith("'", StringComparison.Ordinal) AndAlso testo.EndsWith("'", StringComparison.Ordinal) Then
            Return testo.Substring(1, testo.Length - 2).Replace("''", "'")
        End If
        If testo.Length >= 2 AndAlso testo.StartsWith("""", StringComparison.Ordinal) AndAlso testo.EndsWith("""", StringComparison.Ordinal) Then
            Dim interno As String = testo.Substring(1, testo.Length - 2)
            Dim sb As New StringBuilder()
            Dim i As Integer = 0
            While i < interno.Length
                Dim c As Char = interno(i)
                If c = "\"c AndAlso i + 1 < interno.Length Then
                    Dim n As Char = interno(i + 1)
                    Select Case n
                        Case "n"c : sb.Append(vbLf) : i += 2
                        Case "t"c : sb.Append(vbTab) : i += 2
                        Case """"c : sb.Append(""""c) : i += 2
                        Case "\"c : sb.Append("\"c) : i += 2
                        Case "/"c : sb.Append("/"c) : i += 2
                        Case "x"c
                            If i + 3 < interno.Length Then sb.Append(ChrW(Convert.ToInt32(interno.Substring(i + 2, 2), 16))) : i += 4 Else sb.Append(n) : i += 2
                        Case "u"c
                            If i + 5 < interno.Length Then sb.Append(ChrW(Convert.ToInt32(interno.Substring(i + 2, 4), 16))) : i += 6 Else sb.Append(n) : i += 2
                        Case "U"c
                            If i + 9 < interno.Length Then sb.Append(Char.ConvertFromUtf32(Convert.ToInt32(interno.Substring(i + 2, 8), 16))) : i += 10 Else sb.Append(n) : i += 2
                        Case Else : sb.Append(n) : i += 2
                    End Select
                Else
                    sb.Append(c)
                    i += 1
                End If
            End While
            Return sb.ToString()
        End If
        Return testo
    End Function

End Class
