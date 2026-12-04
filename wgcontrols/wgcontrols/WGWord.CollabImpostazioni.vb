Imports System.Collections.Generic
Imports System.Linq
Imports Newtonsoft.Json
Imports Newtonsoft.Json.Linq

' Impostazioni della collaborazione su Nextcloud: come si collabora (tempo reale con l'editor online oppure sincronizzazione del file) e gli account.
Partial Public Class WGWord

    Private Const ChiaveCollabModo As String = "collab_modo"
    Private Const ChiaveCollabElenco As String = "collab_account_elenco"
    Private Const ChiaveCollabAttivo As String = "collab_account_attivo"

    ''' <summary>Vero se la collaborazione usa il tempo reale con l'editor online (impostazione predefinita); falso se solo la sincronizzazione del file.</summary>
    Friend Shared Function CollabTempoRealeAttivo() As Boolean
        Try
            Return LeggiValoreConfigurazione(ChiaveCollabModo) <> "file"
        Catch
            Return True
        End Try
    End Function

    ' ---------- Menu delle impostazioni ----------

    Private Sub VoceCollabImpostazioni(sender As Object, e As EventArgs)
        Try
            Dim m As New WGMenu()
            m.aggiungi("Tempo reale con l'editor online", AddressOf VoceCollabModo)
            m.aggiungi("Account di Nextcloud", Sub(s As Object, ev As EventArgs) WGAccountNextcloud.MostraGestione())
            m.avvia("Impostazioni di collaborazione", True)
        Catch ex As Exception
            logger.ScriviLog("WGWord.VoceCollabImpostazioni: " & ex.Message)
        End Try
    End Sub

    Private Sub VoceCollabModo(sender As Object, e As EventArgs)
        Try
            Dim m As New WGMenu()
            m.aggiungi("Attivato", Sub(s As Object, ev As EventArgs) ImpostaModoCollab(True))
            m.aggiungi("Disattivato", Sub(s As Object, ev As EventArgs) ImpostaModoCollab(False))
            m.posiziona(If(CollabTempoRealeAttivo(), 0, 1))
            m.avvia("Tempo reale con l'editor online", True)
        Catch ex As Exception
            logger.ScriviLog("WGWord.VoceCollabModo: " & ex.Message)
        End Try
    End Sub

    Private Sub ImpostaModoCollab(tempoReale As Boolean)
        Try
            ScriviValoreConfigurazione(ChiaveCollabModo, If(tempoReale, "tempo-reale", "file"))
            If tempoReale Then
                CollabMessaggio("Tempo reale attivato: le modifiche si vedono subito, nello stesso documento, con l'editor online di Nextcloud. Vale dal prossimo documento aperto in collaborazione.")
            Else
                CollabMessaggio("Tempo reale disattivato: il documento si sincronizza con Nextcloud ogni pochi secondi, senza l'editor online. Vale dal prossimo documento aperto in collaborazione.")
            End If
        Catch ex As Exception
            logger.ScriviLog("WGWord.ImpostaModoCollab: " & ex.Message)
        End Try
    End Sub

End Class
