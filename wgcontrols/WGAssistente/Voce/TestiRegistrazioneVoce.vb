Imports System.Collections.Generic
Imports wgcontrols

''' <summary>
''' I testi della registrazione guidata della voce e dei messaggi del menu "Riconoscimento della voce dell'utente", scritti da Gemini. I segnaposto
''' ({parola}, {n}, {tot}, {frase}, {testo}, {motore}) si sostituiscono in Testo.
''' </summary>
Friend NotInheritable Class TestiRegistrazioneVoce

    Private Shared ReadOnly _testi As New Dictionary(Of String, String)()

    Shared Sub New()
        _testi("titolo") = "Registrazione voce"
        _testi("intro") = "Adesso registreremo la tua voce. Dirai cinque volte la parola di attivazione {parola}, e poi cinque comandi di esempio. Questo serve per far riconoscere la tua voce. Da quel momento l'assistente risponderà solo a te. Parla con la tua voce di sempre, alla solita distanza dal microfono. Inizia solo dopo il segnale. Durante la registrazione l'assistente vocale resterà spento."
        _testi("prova_chiamata") = "Prova {n} di {tot}. Dopo il segnale devi dire {parola}."
        _testi("prova_chiamata_ripetizione") = "Riprova. Dopo il segnale devi dire {parola}."
        _testi("non_sentito") = "Non ho sentito niente. Controlla che il microfono sia acceso e prova a parlare un po' più forte."
        _testi("troppo_breve") = "La registrazione era troppo breve. Prova a dire la frase con più calma."
        _testi("chiamata_ok") = "Ho sentito {testo}. Bene."
        _testi("chiamata_non_riconosciuta") = "Non ho riconosciuto la parola {parola}. Ho sentito {testo}."
        _testi("passiamo_avanti") = "Abbiamo fatto troppi tentativi. Passiamo avanti."
        _testi("esempio") = "Esempio {n} di {tot}. Dopo il segnale devi dire {parola}, seguito dal comando {frase}."
        _testi("esempio_ripetizione") = "Riprova. Dopo il segnale devi dire {parola}, seguito dal comando {frase}."
        _testi("esempio_capito") = "Ho capito {frase}. Perfetto."
        _testi("esempio_non_capito") = "Ho sentito {frase}, ma la tua voce va bene lo stesso."
        _testi("esempio_nessun_testo") = "Non ho capito niente di chiaro, ma la tua voce è stata registrata lo stesso."
        _testi("fine_ok") = "La registrazione è finita bene. La tua voce è registrata e da adesso l'assistente risponde solo a te quando dici {parola}."
        _testi("fine_motore") = "Abbiamo anche scelto per i comandi il motore {motore}, perché con la tua voce ha capito meglio."
        _testi("fine_poche_prese") = "Non ci sono abbastanza registrazioni buone per ricavare l'impronta della tua voce. Ti invito a rifare la registrazione in un posto più silenzioso e più vicino al microfono."
        _testi("stato_annuncio") = "Annuncio"
        _testi("stato_ascolto") = "In ascolto"
        _testi("stato_elaborazione") = "Elaborazione"
        _testi("stato_impronta") = "Impronta vocale"
        _testi("istruzione_inizio") = "Invio per iniziare, Esc per uscire."
        _testi("istruzione_fine") = "Invio per le impostazioni."
        _testi("aiuto") = "Invio continua, Esc esce."
        _testi("risultato_chiamata_ok") = "Prova {n}, ho sentito {testo}."
        _testi("risultato_chiamata_no") = "Prova {n}, ho sentito {testo}, non è {parola}."
        _testi("risultato_non_sentito") = "Prova {n}, non ti ho sentito."
        _testi("risultato_breve") = "Prova {n}, registrazione troppo breve."
        _testi("risultato_esempio_ok") = "Esempio {n}, ho capito {frase}."
        _testi("risultato_esempio_no") = "Esempio {n}, ho sentito {testo}, non l'ho capito del tutto."
        _testi("msg_attivato") = "Il riconoscimento della tua voce è stato attivato. L'assistente risponde solo a te."
        _testi("msg_disattivato") = "Il riconoscimento della tua voce è stato disattivato. L'assistente risponde a chiunque. La voce registrata resta salvata."
        _testi("msg_calibrato") = "La tua voce è stata calibrata di nuovo."
        _testi("msg_manca_modelli") = "Per registrare la voce servono i modelli dell'assistente vocale, che non sono ancora stati scaricati. Puoi scaricarli in Impostazioni, Assistente, Scarica il modello vocale."
        _testi("msg_parola_non_adatta") = "La registrazione della voce serve per le parole di attivazione Ehi Gabriel ed Ehi Minerva. Scegline una in Impostazioni, Assistente, Parola di attivazione."
        _testi("msg_errore") = "La registrazione si è interrotta per un errore."
        _testi("msg_annullata") = "La registrazione è stata annullata. Il riconoscimento della voce resta com'era."
    End Sub

    Private Sub New()
    End Sub

    ''' <summary>Il testo con la chiave data; i segnaposto si danno a coppie (nome, valore): Testo("prova_chiamata", "n", "1", "tot", "5", "parola", nome).</summary>
    Friend Shared Function Testo(chiave As String, ParamArray coppie As String()) As String
        Dim t As String = ""
        If Not _testi.TryGetValue(chiave, t) Then Return ""
        If coppie IsNot Nothing Then
            Dim i As Integer = 0
            While i + 1 < coppie.Length
                t = t.Replace("{" & coppie(i) & "}", coppie(i + 1))
                i += 2
            End While
        End If
        Return t
    End Function

End Class
