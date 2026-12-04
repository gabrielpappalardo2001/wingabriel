Imports WGOcr

''' <summary>I testi della configurazione dello scanner, presi da TestiOcr (riveduti da Gemini) con i segnaposto già riempiti.</summary>
Friend NotInheritable Class TestiScanner

    Private Sub New()
    End Sub

    Public Shared ReadOnly Property CercoScanner As String = TestiOcr.AttesaCercoScanner
    Public Shared ReadOnly Property Colori As String = TestiOcr.VoceColori
    Public Shared ReadOnly Property Grigi As String = TestiOcr.VoceGrigi
    Public Shared ReadOnly Property BiancoENero As String = TestiOcr.VoceBiancoNero
    Public Shared ReadOnly Property AlimentatoreAttivato As String = TestiOcr.MsgAlimentatoreAttivato
    Public Shared ReadOnly Property AlimentatoreDisattivato As String = TestiOcr.MsgAlimentatoreDisattivato

    Public Shared Function ScannerScelto(nome As String) As String
        Return TestiOcr.Componi(TestiOcr.MsgScannerScelto, "nome", nome)
    End Function

    Public Shared Function PuntiPerPollice(risoluzione As Integer) As String
        Return TestiOcr.Componi(TestiOcr.VocePuntiPollice, "risoluzione", risoluzione.ToString())
    End Function

    Public Shared Function RisoluzioneImpostata(risoluzione As Integer) As String
        Return TestiOcr.Componi(TestiOcr.MsgRisoluzione, "risoluzione", risoluzione.ToString())
    End Function

    Public Shared Function ColoreImpostato(colore As String) As String
        Select Case colore
            Case "grigi" : Return TestiOcr.MsgColoreGrigi
            Case "biancoenero" : Return TestiOcr.MsgColoreBiancoNero
            Case Else : Return TestiOcr.MsgColoreColori
        End Select
    End Function

    Public Shared Function FormatoImpostato(formato As String) As String
        Return TestiOcr.Componi(TestiOcr.MsgFormato, "formato", formato)
    End Function

    Public Shared Function CartellaImpostata(cartella As String) As String
        Return TestiOcr.Componi(TestiOcr.MsgCartella, "cartella", cartella)
    End Function

    Public Shared Function ControlloIndirizzo(indirizzo As String) As String
        Return TestiOcr.Componi(TestiOcr.AttesaControlloIndirizzo, "indirizzo", indirizzo)
    End Function

    Public Shared Function IndirizzoSenzaScanner(indirizzo As String) As String
        Return TestiOcr.Componi(TestiOcr.MsgIndirizzoSenzaScanner, "indirizzo", indirizzo)
    End Function

End Class
