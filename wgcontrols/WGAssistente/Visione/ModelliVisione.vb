Imports System.IO
Imports wgcontrols

''' <summary>
''' I modelli che descrivono le immagini sul computer. Il predefinito è Qwen3-VL-2B-Instruct (licenza Apache 2.0), in ONNX quantizzato a 4
''' bit, circa 1,5 GB: descrive in italiano. L'alternativa è SmolVLM-500M-Instruct (stessa licenza), circa 350 MB, in inglese da tradurre.
''' Si scaricano dal centro di controllo nella cartella dei modelli, sempre nell'ultima versione pubblicata, e si aggiornano da soli.
''' </summary>
Friend NotInheritable Class ModelliVisione

    Private Shared ReadOnly log As New Logger()

    Private Const ChiaveSmol As String = "descrizione-immagini"
    Private Const ChiaveQwen As String = "descrizione-immagini-qwen"
    Private Const RadiceSmol As String = "https://huggingface.co/HuggingFaceTB/SmolVLM-500M-Instruct/resolve/main/"
    Private Const RadiceQwen As String = "https://huggingface.co/onnx-community/Qwen3-VL-2B-Instruct-ONNX/resolve/main/"

    Public Const FileVisione As String = "visione.onnx"
    Public Const FileParole As String = "parole.onnx"
    Public Const FileDecodificatore As String = "decodificatore.onnx"
    Public Const FileTokenizzatore As String = "tokenizer.json"

    Public Const FileQwenVisione As String = "vision_encoder_q4.onnx"
    Public Const FileQwenVisioneDati As String = "vision_encoder_q4.onnx_data"
    Public Const FileQwenParole As String = "embed_tokens_q4.onnx"
    Public Const FileQwenParoleDati As String = "embed_tokens_q4.onnx_data"
    Public Const FileQwenDecodificatore As String = "decoder_model_merged_q4.onnx"
    Public Const FileQwenDecodificatoreDati As String = "decoder_model_merged_q4.onnx_data"
    Public Const FileQwenTokenizzatore As String = "tokenizer.json"

    Private Sub New()
    End Sub

    Public Shared Function Cartella() As String
        Return Path.Combine(WGDb.WGPercorsiApplicazione.CartellaModelli(), "descrizione-immagini")
    End Function

    Public Shared Function Percorso(nome As String) As String
        Return Path.Combine(Cartella(), nome)
    End Function

    Public Shared Function CartellaQwen() As String
        Return Path.Combine(WGDb.WGPercorsiApplicazione.CartellaModelli(), "descrizione-immagini-qwen")
    End Function

    Public Shared Function PercorsoQwen(nome As String) As String
        Return Path.Combine(CartellaQwen(), nome)
    End Function

    Private Shared Function Elemento(indirizzo As String, nome As String, minimo As Long) As ElementoModello
        Return New ElementoModello With {.Indirizzo = indirizzo, .NomeFile = nome, .DimensioneMinima = minimo}
    End Function

    Private Shared Function ElementiSmol() As List(Of ElementoModello)
        Return New List(Of ElementoModello) From {
            Elemento(RadiceSmol & "onnx/vision_encoder_q4.onnx", FileVisione, 66000000L),
            Elemento(RadiceSmol & "onnx/embed_tokens_int8.onnx", FileParole, 47000000L),
            Elemento(RadiceSmol & "onnx/decoder_model_merged_q4.onnx", FileDecodificatore, 229000000L),
            Elemento(RadiceSmol & "tokenizer.json", FileTokenizzatore, 3500000L)}
    End Function

    Private Shared Function ElementiQwen() As List(Of ElementoModello)
        Return New List(Of ElementoModello) From {
            Elemento(RadiceQwen & "onnx/vision_encoder_q4.onnx", FileQwenVisione, 300000L),
            Elemento(RadiceQwen & "onnx/vision_encoder_q4.onnx_data", FileQwenVisioneDati, 200000000L),
            Elemento(RadiceQwen & "onnx/embed_tokens_q4.onnx", FileQwenParole, 500L),
            Elemento(RadiceQwen & "onnx/embed_tokens_q4.onnx_data", FileQwenParoleDati, 180000000L),
            Elemento(RadiceQwen & "onnx/decoder_model_merged_q4.onnx", FileQwenDecodificatore, 500000L),
            Elemento(RadiceQwen & "onnx/decoder_model_merged_q4.onnx_data", FileQwenDecodificatoreDati, 1000000000L),
            Elemento(RadiceQwen & "tokenizer.json", FileQwenTokenizzatore, 8000000L)}
    End Function

    Private Shared Function Completi(elementi As List(Of ElementoModello), cartella As String) As Boolean
        Try
            For Each e As ElementoModello In elementi
                Dim p As String = Path.Combine(cartella, e.NomeFile)
                If Not File.Exists(p) OrElse New FileInfo(p).Length < e.DimensioneMinima Then Return False
            Next
            Return True
        Catch ex As Exception
            log.ScriviLog("ModelliVisione.Completi: " & ex.Message)
            Return False
        End Try
    End Function

    Public Shared Function Presenti() As Boolean
        If ImpostazioniVisione.SistemaScelto() = SistemaVisione.Qwen3Vl Then
            Return PresentiQwen()
        Else
            Return PresentiSmol()
        End If
    End Function

    Public Shared Function PresentiSmol() As Boolean
        Return Completi(ElementiSmol(), Cartella())
    End Function

    Public Shared Function PresentiQwen() As Boolean
        Return Completi(ElementiQwen(), CartellaQwen())
    End Function

    Private Shared Function InstallaInCartella(temporanea As String, elementi As List(Of ElementoModello), destinazioneCartella As String) As String
        Try
            Directory.CreateDirectory(destinazioneCartella)
            For Each e As ElementoModello In elementi
                Dim origine As String = Path.Combine(temporanea, e.NomeFile)
                Dim destinazione As String = Path.Combine(destinazioneCartella, e.NomeFile)
                If Not File.Exists(origine) Then Return TestiVisione.Componi(TestiVisione.ModelliMancaFile, "nome", e.NomeFile)
                If File.Exists(destinazione) Then File.Delete(destinazione)
                File.Move(origine, destinazione)
            Next
            Return ""
        Catch ex As Exception
            log.ScriviLog("ModelliVisione.InstallaInCartella: " & ex.ToString())
            Return TestiVisione.Componi(TestiVisione.ModelliInstallazione, "errore", ex.Message)
        End Try
    End Function

    Public Shared Function GruppoSmol() As GruppoModelli
        Return New GruppoModelli With {
            .Chiave = ChiaveSmol,
            .Descrizione = TestiVisione.ModelliDescrizioneSmol,
            .CartellaDestinazione = Cartella(),
            .Elementi = AddressOf ElementiSmol,
            .Installato = AddressOf PresentiSmol,
            .Installa = Function(temporanea As String, scaricati As List(Of ElementoModello)) InstallaInCartella(temporanea, scaricati, Cartella()),
            .DopoInstallazione = AddressOf DescrittoreLocale.Azzera}
    End Function

    Public Shared Function GruppoQwen() As GruppoModelli
        Return New GruppoModelli With {
            .Chiave = ChiaveQwen,
            .Descrizione = TestiVisione.ModelliDescrizioneQwen,
            .CartellaDestinazione = CartellaQwen(),
            .Elementi = AddressOf ElementiQwen,
            .Installato = AddressOf PresentiQwen,
            .Installa = Function(temporanea As String, scaricati As List(Of ElementoModello)) InstallaInCartella(temporanea, scaricati, CartellaQwen()),
            .DopoInstallazione = AddressOf DescrittoreQwen.Azzera}
    End Function

    Public Shared Sub RegistraAggiornamenti()
        Try
            AggiornamentoModelli.Registra(GruppoQwen())
            AggiornamentoModelli.Registra(GruppoSmol())
        Catch ex As Exception
            log.ScriviLog("ModelliVisione.RegistraAggiornamenti: " & ex.Message)
        End Try
    End Sub

    Private Shared Function MancantiDi(elementi As List(Of ElementoModello), cartella As String) As List(Of ElementoModello)
        Return elementi.Where(Function(e)
                                  Dim p As String = Path.Combine(cartella, e.NomeFile)
                                  Return Not File.Exists(p) OrElse New FileInfo(p).Length < e.DimensioneMinima
                              End Function).ToList()
    End Function

    Private Shared Sub AvviaScaricamentoGruppo(gruppo As GruppoModelli, cartella As String)
        Try
            If AggiornamentoModelli.InPreparazione(gruppo.Chiave) Then Return
            Dim mancanti As List(Of ElementoModello) = MancantiDi(gruppo.Elementi.Invoke(), cartella)
            If mancanti.Count = 0 Then Return
            AggiornamentoModelli.Scarica(gruppo, mancanti,
                Sub(esito As String)
                    If esito = "" Then WGCentroDiControllo.GetInstance().AvvisaUtente(TestiVisione.ModelliPronti)
                End Sub, TestiVisione.ModelliMancano)
        Catch ex As Exception
            log.ScriviLog("ModelliVisione.AvviaScaricamentoGruppo (" & gruppo.Chiave & "): " & ex.ToString())
        End Try
    End Sub

    ''' <summary>Avvia nel centro di controllo lo scaricamento dei modelli SmolVLM che mancano; alla fine un avviso dice che sono pronti.</summary>
    Public Shared Sub AvviaScaricamento()
        AvviaScaricamentoGruppo(GruppoSmol(), Cartella())
    End Sub

    ''' <summary>Avvia lo scaricamento dei modelli Qwen3-VL che mancano.</summary>
    Public Shared Sub AvviaScaricamentoQwen()
        AvviaScaricamentoGruppo(GruppoQwen(), CartellaQwen())
    End Sub

End Class
