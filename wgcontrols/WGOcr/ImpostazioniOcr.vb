''' <summary>
''' La scelta del sistema di riconoscimento dei caratteri (Impostazioni, voce Riconoscimento caratteri). PaddleOCR è quello predefinito;
''' Gemini si può scegliere solo con una chiave di Gemini nelle impostazioni dell'intelligenza artificiale, e se la chiave sparisce si torna
''' a PaddleOCR.
''' </summary>
Public NotInheritable Class ImpostazioniOcr

    Private Shared ReadOnly log As New wgcontrols.Logger()
    Private Const Chiave As String = "ocr_sistema"

    Private Sub New()
    End Sub

    ''' <summary>Registra i modelli del riconoscimento (PaddleOCR e Tesseract) per l'aggiornamento automatico.</summary>
    Public Shared Sub RegistraAggiornamenti()
        Try
            ModelliPaddle.RegistraAggiornamento()
            wgcontrols.AggiornamentoModelli.Registra(CLSOcr.GruppoTesseract())
        Catch ex As Exception
            log.ScriviLog("ImpostazioniOcr.RegistraAggiornamenti: " & ex.Message)
        End Try
    End Sub

    Public Shared Function GeminiDisponibile() As Boolean
        Try
            Return wgcontrols.WGAi.ChiaveApiConfigurata(wgcontrols.WGAi.ProviderAi.Gemini)
        Catch ex As Exception
            log.ScriviLog("ImpostazioniOcr.GeminiDisponibile: " & ex.Message)
            Return False
        End Try
    End Function

    ''' <summary>Il sistema scelto, così come è salvato (anche Gemini senza chiave).</summary>
    Public Shared Function SistemaSalvato() As SistemaOcr
        Try
            Dim valore As String = If(New wgcontrols.WGConfig().LeggiValore(Chiave), "").Trim().ToLowerInvariant()
            Select Case valore
                Case "tesseract" : Return SistemaOcr.Tesseract
                Case "gemini" : Return SistemaOcr.Gemini
                Case Else : Return SistemaOcr.PaddleOcr
            End Select
        Catch ex As Exception
            log.ScriviLog("ImpostazioniOcr.SistemaSalvato: " & ex.Message)
            Return SistemaOcr.PaddleOcr
        End Try
    End Function

    ''' <summary>Il sistema da usare adesso: Gemini senza chiave diventa PaddleOCR.</summary>
    Public Shared Function SistemaScelto() As SistemaOcr
        Dim sistema As SistemaOcr = SistemaSalvato()
        If sistema = SistemaOcr.Gemini AndAlso Not GeminiDisponibile() Then Return SistemaOcr.PaddleOcr
        Return sistema
    End Function

    Public Shared Sub ImpostaSistema(sistema As SistemaOcr)
        Try
            Dim valore As String
            Select Case sistema
                Case SistemaOcr.Tesseract : valore = "tesseract"
                Case SistemaOcr.Gemini : valore = "gemini"
                Case Else : valore = "paddle"
            End Select
            Call New wgcontrols.WGConfig().SalvaValore(Chiave, valore)
        Catch ex As Exception
            log.ScriviLog("ImpostazioniOcr.ImpostaSistema: " & ex.Message)
        End Try
    End Sub

    Public Shared Function NomeSistema(sistema As SistemaOcr) As String
        Select Case sistema
            Case SistemaOcr.Tesseract : Return "Tesseract"
            Case SistemaOcr.Gemini : Return "Gemini"
            Case Else : Return "PaddleOCR"
        End Select
    End Function

    ''' <summary>I sistemi che si possono scegliere adesso: Gemini c'è solo con la chiave.</summary>
    Public Shared Function SistemiDisponibili() As List(Of SistemaOcr)
        Dim elenco As New List(Of SistemaOcr) From {SistemaOcr.PaddleOcr, SistemaOcr.Tesseract}
        If GeminiDisponibile() Then elenco.Add(SistemaOcr.Gemini)
        Return elenco
    End Function

    ''' <summary>
    ''' Se il sistema scelto ha bisogno di modelli che mancano, ne avvia lo scaricamento dal centro di controllo (che avvisa l'utente).
    ''' Restituisce vero se è partito uno scaricamento.
    ''' </summary>
    Public Shared Function PreparaModelli(sistema As SistemaOcr) As Boolean
        Try
            Select Case sistema
                Case SistemaOcr.PaddleOcr
                    If ModelliPaddle.Presenti() Then Return False
                    Return ModelliPaddle.AvviaScaricamento()
                Case SistemaOcr.Tesseract
                    Return Not New CLSOcr().ModelloTesseractPronto(avviaScaricamento:=True)
                Case Else
                    Return False
            End Select
        Catch ex As Exception
            log.ScriviLog("ImpostazioniOcr.PreparaModelli: " & ex.Message)
            Return False
        End Try
    End Function

End Class
