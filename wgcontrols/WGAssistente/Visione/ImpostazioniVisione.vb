Imports wgcontrols

''' <summary>Il sistema che descrive le immagini sul computer, scelto nelle impostazioni.</summary>
Public Enum SistemaVisione
    ''' <summary>Qwen3-VL, predefinito: descrive in italiano.</summary>
    Qwen3Vl
    ''' <summary>SmolVLM, alternativa più leggera: descrive in inglese, poi si traduce.</summary>
    SmolVlm
End Enum

''' <summary>
''' La scelta del sistema per descrivere le immagini (Impostazioni, Intelligenza artificiale, Descrizione delle immagini). Qwen3-VL è
''' quello predefinito; SmolVLM resta l'alternativa.
''' </summary>
Public NotInheritable Class ImpostazioniVisione

    Private Shared ReadOnly log As New Logger()
    Private Const Chiave As String = "visione_sistema"

    Private Sub New()
    End Sub

    Public Shared Sub RegistraAggiornamenti()
        Try
            ModelliVisione.RegistraAggiornamenti()
        Catch ex As Exception
            log.ScriviLog("ImpostazioniVisione.RegistraAggiornamenti: " & ex.Message)
        End Try
    End Sub

    Public Shared Function SistemaScelto() As SistemaVisione
        Try
            Dim valore As String = If(New WGConfig().LeggiValore(Chiave), "").Trim().ToLowerInvariant()
            If valore = "smolvlm" OrElse valore = "smol" Then Return SistemaVisione.SmolVlm
            Return SistemaVisione.Qwen3Vl
        Catch ex As Exception
            log.ScriviLog("ImpostazioniVisione.SistemaScelto: " & ex.Message)
            Return SistemaVisione.Qwen3Vl
        End Try
    End Function

    Public Shared Sub ImpostaSistema(sistema As SistemaVisione)
        Try
            Call New WGConfig().SalvaValore(Chiave, If(sistema = SistemaVisione.SmolVlm, "smolvlm", "qwen"))
        Catch ex As Exception
            log.ScriviLog("ImpostazioniVisione.ImpostaSistema: " & ex.Message)
        End Try
    End Sub

    Public Shared Function NomeSistema(sistema As SistemaVisione) As String
        If sistema = SistemaVisione.SmolVlm Then Return TestiVisione.NomeSmol
        Return TestiVisione.NomeQwen
    End Function

    Public Shared Function SistemiDisponibili() As List(Of SistemaVisione)
        Return New List(Of SistemaVisione) From {SistemaVisione.Qwen3Vl, SistemaVisione.SmolVlm}
    End Function

    ''' <summary>
    ''' Se il sistema scelto ha bisogno di modelli che mancano, ne avvia lo scaricamento dal centro di controllo. Restituisce vero se è
    ''' partito uno scaricamento.
    ''' </summary>
    Public Shared Function PreparaModelli(sistema As SistemaVisione) As Boolean
        Try
            If sistema = SistemaVisione.SmolVlm Then
                If ModelliVisione.PresentiSmol() Then Return False
                ModelliVisione.AvviaScaricamento()
                Return True
            End If
            If ModelliVisione.PresentiQwen() Then Return False
            ModelliVisione.AvviaScaricamentoQwen()
            Return True
        Catch ex As Exception
            log.ScriviLog("ImpostazioniVisione.PreparaModelli: " & ex.Message)
            Return False
        End Try
    End Function

End Class
