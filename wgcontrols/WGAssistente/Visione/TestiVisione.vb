' Testi della descrizione dell'ambiente nell'assistente vocale, riveduti da Gemini (italiano naturale, senza calchi, in forma impersonale).
''' <summary>I testi della descrizione dell'ambiente. I segnaposto tra graffe si riempiono con Componi.</summary>
Public NotInheritable Class TestiVisione

    Private Sub New()
    End Sub

    Public Const AttesaDescrizione As String = "Preparazione della descrizione"
    Public Const FaseScatto As String = "Scatto della foto"
    Public Const FaseAnalisi As String = "Analisi dell'immagine"
    Public Const FaseGemini As String = "Invio della foto a Gemini"
    Public Const FaseTraduzione As String = "Traduzione della descrizione"
    Public Const ErrFotocameraNegata As String = "Accesso alla fotocamera negato da Windows."
    Public Const ErrNessunaFotocamera As String = "Nessuna fotocamera collegata."
    Public Const ErrScattoNonRiuscito As String = "Scatto della foto non riuscito."
    Public Const ErrFotocameraCoperta As String = "Immagine buia o uniforme: fotocamera coperta o disattivata."
    Public Const ErrAnalisi As String = "Descrizione dell'immagine non riuscita: {errore}."
    Public Const ErrTraduzione As String = "Traduzione della descrizione non riuscita: {errore}."
    Public Const NessunaDescrizione As String = "Nessuna descrizione ottenuta."
    Public Const ModelliDescrizione As String = "modelli per la descrizione delle immagini"
    Public Const ModelliDescrizioneQwen As String = "modelli Qwen3-VL per la descrizione delle immagini"
    Public Const ModelliDescrizioneSmol As String = "modelli SmolVLM per la descrizione delle immagini"
    Public Const ModelliPronti As String = "Modelli per la descrizione delle immagini pronti."
    Public Const ModelliMancano As String = "Modelli per la descrizione delle immagini assenti. Scaricamento dal centro di controllo in corso."
    Public Const TraduttorePronto As String = "Traduttore offline per le descrizioni pronto."
    Public Const TraduttoreMancante As String = "Traduttore offline per le descrizioni assente. Scaricamento dal centro di controllo in corso."
    Public Const ImpDescrizioneImmagini As String = "Descrizione delle immagini"
    Public Const MsgSistemaVisione As String = "Descrizione delle immagini: {sistema}."
    Public Const NomeQwen As String = "Qwen3-VL"
    Public Const NomeSmol As String = "SmolVLM"
    Public Const ModelliMancaFile As String = "File {nome} assente."
    Public Const ModelliInstallazione As String = "Preparazione dei modelli non riuscita: {errore}."

    Public Shared Function Componi(modello As String, ParamArray coppie As String()) As String
        Dim testo As String = If(modello, "")
        Try
            For i As Integer = 0 To coppie.Length - 2 Step 2
                Dim valore As String = If(coppie(i + 1), "")
                If coppie(i) = "errore" Then valore = valore.Trim().TrimEnd("."c)
                testo = testo.Replace("{" & coppie(i) & "}", valore)
            Next
        Catch ex As Exception
            Call New wgcontrols.Logger().ScriviLog("TestiVisione.Componi: " & ex.Message)
        End Try
        Return testo
    End Function

End Class
