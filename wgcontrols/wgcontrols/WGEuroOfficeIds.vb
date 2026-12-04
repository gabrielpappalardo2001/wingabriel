Imports System.Collections.Generic
Imports System.IO
Imports System.IO.Compression
Imports System.Linq
Imports System.Text
Imports System.Xml.Linq

' Mappa degli identificatori di un documento: il documento com'è nell'editor online, come modello di oggetti.
Friend NotInheritable Class WGEoMappa
    Public Property Supportato As Boolean = False
    Public Property Motivo As String = ""
    Public ReadOnly Property Modello As New WGEoModello()
    ' Gli indirizzi esterni dei collegamenti del documento: identificatore della relazione -> indirizzo.
    Public ReadOnly Indirizzi As New Dictionary(Of String, String)
End Class

' Calcola gli identificatori che l'editor di Euro-Office assegna agli oggetti del documento quando lo apre.
' Sono numeri progressivi (1, 2, 3...) dati nell'ordine in cui il programma di lettura crea gli oggetti: prima quelli di base, poi uno per
' ogni stile, per la grafica del tema, per le definizioni e le numerazioni, per le intestazioni e i piè di pagina, poi quelli del corpo.
' Le regole sono state ricavate dal programma di costruzione dei documenti del server (docbuilder) su documenti di prova e su file veri,
' e valgono per la versione del server indicata in VersioniNote. Se il documento contiene qualcosa di cui la regola non è nota
' (elenchi puntati nel corpo, collegamenti, immagini, commenti, segnalibri, note con testo...) la mappa non è "supportata":
' chi la usa non deve mandare modifiche al server per quel documento.
Friend NotInheritable Class WGEuroOfficeIds
    ' Oggetti creati prima di qualunque contenuto del documento nella versione 9.3.8 (build 37) del server, senza il tema e senza stili.
    Private Shared ReadOnly OggettiDiBase As Integer = LeggiBase()

    ' Di norma 663. La variabile d'ambiente WG_EO_BASE serve solo alle prove con documenti costruiti a mano, che hanno un oggetto in meno.
    Private Shared Function LeggiBase() As Integer
        Try
            Dim v As String = Environment.GetEnvironmentVariable("WG_EO_BASE")
            Dim n As Integer
            If Not String.IsNullOrEmpty(v) AndAlso Integer.TryParse(v, n) AndAlso n > 600 AndAlso n < 700 Then Return n
        Catch
        End Try
        Return 663
    End Function

    Private Shared ReadOnly W As XNamespace = "http://schemas.openxmlformats.org/wordprocessingml/2006/main"
    Private Shared ReadOnly NsR As XNamespace = "http://schemas.openxmlformats.org/officeDocument/2006/relationships"
    Private Shared ReadOnly NsXml As XNamespace = "http://www.w3.org/XML/1998/namespace"

    ' Versioni del server per cui le regole sono state verificate.
    Public Shared ReadOnly VersioniNote As String() = {"9.3.8"}

    Public Shared Function VersioneSupportata(versione As String) As Boolean
        Try
            If String.IsNullOrEmpty(versione) Then Return False
            Return VersioniNote.Any(Function(v) versione.StartsWith(v, StringComparison.Ordinal))
        Catch ex As Exception
            Dim l As New Logger()
            l.ScriviLog("WGEuroOfficeIds.VersioneSupportata: " & ex.Message)
            Return False
        End Try
    End Function

    Public Shared Function Calcola(docx As Byte()) As WGEoMappa
        Dim esito As New WGEoMappa()
        Try
            Using ms As New MemoryStream(docx, False)
                Using zip As New ZipArchive(ms, ZipArchiveMode.Read)
                    Dim corrente As Integer = OggettiDiBase
                    Dim motivo As String = ""
                    Dim rels As List(Of KeyValuePair(Of String, String)) = LeggiRelazioni(zip)
                    LeggiIndirizzi(zip, esito)

                    For Each r In rels
                        Dim tipo As String = r.Key
                        Dim parte As String = r.Value
                        If tipo = "theme" Then
                            corrente += 1
                        ElseIf tipo = "styles" Then
                            Dim x As XDocument = CaricaParte(zip, parte)
                            If x IsNot Nothing Then corrente += x.Descendants(W + "style").Count()
                        ElseIf tipo = "numbering" Then
                            Dim x As XDocument = CaricaParte(zip, parte)
                            If x IsNot Nothing Then
                                ' le definizioni nascono prima di tutto il resto, poi le numerazioni che le usano
                                Dim nAbs As Integer = x.Descendants(W + "abstractNum").Count()
                                Dim k As Integer = 0
                                For Each nm As XElement In x.Descendants(W + "num")
                                    Dim idw As Integer
                                    If Integer.TryParse(CStr(nm.Attribute(W + "numId")), idw) Then esito.Modello.Numerazioni(idw) = (OggettiDiBase + nAbs + k).ToString(Globalization.CultureInfo.InvariantCulture)
                                    k += 1
                                Next
                                corrente += nAbs + k
                            End If
                        ElseIf tipo = "header" OrElse tipo = "footer" Then
                            Dim x As XDocument = CaricaParte(zip, parte)
                            If x IsNot Nothing Then
                                If x.Descendants(W + "tbl").Any() Then
                                    motivo = "intestazione o piè di pagina con tabelle"
                                ElseIf Not ContenutoSemplice(x.Root) Then
                                    motivo = "intestazione o piè di pagina con elementi non gestiti"
                                Else
                                    corrente += 6
                                    For Each p As XElement In x.Root.Elements(W + "p")
                                        corrente += 3 + Math.Max(1, p.Elements(W + "r").Count())
                                    Next
                                End If
                            End If
                        ElseIf tipo = "footnotes" OrElse tipo = "endnotes" Then
                            ' Solo le note standard che l'editor online scrive in ogni file (i due separatori): nove oggetti l'una; con le note di
                            ' chiusura presenti se ne aggiunge uno.
                            Dim x As XDocument = CaricaParte(zip, parte)
                            If x IsNot Nothing Then
                                Dim nome As XName = If(tipo = "footnotes", W + "footnote", W + "endnote")
                                Dim note As List(Of XElement) = x.Root.Elements(nome).ToList()
                                For Each n As XElement In note
                                    Dim t As String = CStr(n.Attribute(W + "type"))
                                    If t <> "separator" AndAlso t <> "continuationSeparator" Then motivo = "note a piè di pagina o di chiusura con testo"
                                Next
                                corrente += 9 * note.Count + If(tipo = "endnotes", 1, 0)
                            End If
                        End If
                    Next

                    If motivo <> "" Then
                        esito.Motivo = motivo
                        Return esito
                    End If

                    Dim doc As XDocument = CaricaParte(zip, "word/document.xml")
                    If doc Is Nothing Then
                        esito.Motivo = "documento senza corpo"
                        Return esito
                    End If
                    Dim corpo As XElement = doc.Root.Element(W + "body")
                    If corpo Is Nothing Then
                        esito.Motivo = "documento senza corpo"
                        Return esito
                    End If

                    Dim modello As WGEoModello = esito.Modello
                    Dim radice As WGEoNodo = modello.Documento
                    For Each el As XElement In corpo.Elements()
                        If el.Name = W + "p" Then
                            Dim id As String = Nothing
                            If Not Paragrafo(el, corrente, modello, radice.Id, id, esito) Then Return esito
                            radice.Contenuto.Add(id)
                        ElseIf el.Name = W + "tbl" Then
                            Dim id As String = Nothing
                            If Not Tabella(el, corrente, modello, radice.Id, id, esito) Then Return esito
                            radice.Contenuto.Add(id)
                        ElseIf el.Name = W + "sectPr" Then
                            ' non crea oggetti prima dei paragrafi
                        Else
                            esito.Motivo = "elemento del corpo non gestito: " & el.Name.LocalName
                            Return esito
                        End If
                    Next
                    esito.Supportato = True
                End Using
            End Using
        Catch ex As Exception
            Dim l As New Logger()
            l.ScriviLog("WGEuroOfficeIds.Calcola: " & ex.Message)
            esito.Supportato = False
            esito.Motivo = "documento non leggibile"
        End Try
        Return esito
    End Function

    Private Shared Function Tabella(tbl As XElement, ByRef corrente As Integer, modello As WGEoModello, padre As String, ByRef id As String, esito As WGEoMappa) As Boolean
        Dim t As New WGEoNodo()
        t.Id = corrente.ToString(Globalization.CultureInfo.InvariantCulture)
        t.Tipo = WGEoTipoNodo.Tabella
        t.Padre = padre
        Dim colonne As XElement = tbl.Element(W + "tblGrid")
        If colonne IsNot Nothing Then
            Dim griglia As New List(Of Integer)
            For Each gc As XElement In colonne.Elements(W + "gridCol")
                Dim tw As Integer
                If Integer.TryParse(CStr(gc.Attribute(W + "w")), tw) Then griglia.Add(CInt(Math.Round(tw * 25.4 / 1440.0 * 100000.0)))
            Next
            If griglia.Count > 0 Then t.Props("grid") = griglia
        End If
        modello.Aggiungi(t)
        id = t.Id
        corrente += 1 ' la tabella
        For Each r As XElement In tbl.Elements()
            If r.Name = W + "tr" Then
                Dim riga As New WGEoNodo()
                riga.Id = corrente.ToString(Globalization.CultureInfo.InvariantCulture)
                riga.Tipo = WGEoTipoNodo.Riga
                riga.Padre = t.Id
                modello.Aggiungi(riga)
                t.Contenuto.Add(riga.Id)
                corrente += 1 ' la riga
                For Each c As XElement In r.Elements()
                    If c.Name = W + "tc" Then
                        Dim cella As New WGEoNodo()
                        cella.Id = corrente.ToString(Globalization.CultureInfo.InvariantCulture)
                        cella.IdContenitore = (corrente + 1).ToString(Globalization.CultureInfo.InvariantCulture)
                        cella.Tipo = WGEoTipoNodo.Cella
                        cella.Padre = riga.Id
                        modello.Aggiungi(cella)
                        riga.Contenuto.Add(cella.Id)
                        corrente += 6 ' la cella, il suo contenitore e quattro oggetti delle proprietà
                        For Each f As XElement In c.Elements()
                            If f.Name = W + "p" Then
                                Dim idp As String = Nothing
                                If Not Paragrafo(f, corrente, modello, cella.Id, idp, esito) Then Return False
                                cella.Contenuto.Add(idp)
                            ElseIf f.Name = W + "tbl" Then
                                esito.Motivo = "tabella dentro una tabella"
                                Return False
                            ElseIf f.Name <> W + "tcPr" Then
                                esito.Motivo = "contenuto di cella non gestito: " & f.Name.LocalName
                                Return False
                            End If
                        Next
                    ElseIf c.Name <> W + "trPr" AndAlso c.Name <> W + "tblPrEx" Then
                        esito.Motivo = "elemento di riga non gestito: " & c.Name.LocalName
                        Return False
                    End If
                Next
            ElseIf r.Name <> W + "tblPr" AndAlso r.Name <> W + "tblGrid" Then
                esito.Motivo = "elemento di tabella non gestito: " & r.Name.LocalName
                Return False
            End If
        Next
        Return True
    End Function

    Private Shared Function Paragrafo(p As XElement, ByRef corrente As Integer, modello As WGEoModello, padre As String, ByRef id As String, esito As WGEoMappa) As Boolean
        Dim par As New WGEoNodo()
        par.Id = corrente.ToString(Globalization.CultureInfo.InvariantCulture)
        par.Tipo = WGEoTipoNodo.Paragrafo
        par.Padre = padre
        id = par.Id
        Dim finale As New WGEoNodo()
        finale.Id = (corrente + 2).ToString(Globalization.CultureInfo.InvariantCulture)
        finale.Tipo = WGEoTipoNodo.Run
        finale.Padre = par.Id
        finale.Elementi.Add(New WGEoElemento(WGEuroOfficeCodec.ElFineParagrafo, 0))
        corrente += 3 ' il paragrafo, le sue proprietà e il run finale
        ' le voci del paragrafo nell'ordine del documento: run, collegamenti (con i loro run) e segnalibri
        Dim voci As New List(Of WGEoNodo)
        For Each c As XElement In p.Elements()
            If c.Name = W + "pPr" OrElse c.Name = W + "proofErr" Then
                ' non crea oggetti
            ElseIf c.Name = W + "r" Then
                Dim run As WGEoNodo = CreaRun(c, par.Id, corrente, esito)
                If run Is Nothing AndAlso esito.Motivo <> "" Then Return False
                If run IsNot Nothing Then
                    modello.Aggiungi(run)
                    voci.Add(run)
                End If
            ElseIf c.Name = W + "hyperlink" Then
                Dim link As New WGEoNodo()
                link.Id = corrente.ToString(Globalization.CultureInfo.InvariantCulture)
                link.Tipo = WGEoTipoNodo.Collegamento
                link.Padre = par.Id
                Dim rid As String = CStr(c.Attribute(NsR + "id"))
                Dim ancora As String = CStr(c.Attribute(W + "anchor"))
                Dim url As String = ""
                If rid IsNot Nothing Then esito.Indirizzi.TryGetValue(rid, url)
                If url = "" AndAlso ancora IsNot Nothing Then url = "#" & ancora
                link.Props("href") = If(url, "")
                corrente += 1
                For Each f As XElement In c.Elements()
                    If f.Name = W + "r" Then
                        Dim run As WGEoNodo = CreaRun(f, link.Id, corrente, esito)
                        If run Is Nothing AndAlso esito.Motivo <> "" Then Return False
                        If run IsNot Nothing Then
                            modello.Aggiungi(run)
                            link.Contenuto.Add(run.Id)
                        End If
                    ElseIf f.Name <> W + "proofErr" Then
                        esito.Motivo = "contenuto di collegamento non gestito: " & f.Name.LocalName
                        Return False
                    End If
                Next
                modello.Aggiungi(link)
                voci.Add(link)
            ElseIf c.Name = W + "bookmarkStart" OrElse c.Name = W + "bookmarkEnd" OrElse c.Name = W + "commentRangeStart" OrElse c.Name = W + "commentRangeEnd" Then
                Dim seg As New WGEoNodo()
                seg.Id = corrente.ToString(Globalization.CultureInfo.InvariantCulture)
                seg.Tipo = WGEoTipoNodo.Segnalibro
                seg.Padre = par.Id
                corrente += 1
                modello.Aggiungi(seg)
                voci.Add(seg)
            Else
                esito.Motivo = "contenuto di paragrafo non gestito: " & c.Name.LocalName
                Return False
            End If
        Next
        If voci.Count = 0 Then
            Dim vuoto As New WGEoNodo()
            vuoto.Id = corrente.ToString(Globalization.CultureInfo.InvariantCulture)
            vuoto.Tipo = WGEoTipoNodo.Run
            vuoto.Padre = par.Id
            corrente += 1
            modello.Aggiungi(vuoto)
            voci.Add(vuoto)
        End If
        ' accanto a un collegamento deve esserci un run: dove manca ne nasce uno vuoto (si numerano a partire dall'ultimo posto)
        Dim posti As New List(Of Integer)
        For g As Integer = 0 To voci.Count
            Dim prima As WGEoNodo = If(g > 0, voci(g - 1), Nothing)
            Dim dopo As WGEoNodo = If(g < voci.Count, voci(g), Nothing)
            Dim serve As Boolean = False
            If prima IsNot Nothing AndAlso (prima.Tipo = WGEoTipoNodo.Collegamento OrElse prima.Tipo = WGEoTipoNodo.Segnalibro) AndAlso (dopo Is Nothing OrElse dopo.Tipo <> WGEoTipoNodo.Run) Then serve = True
            If dopo IsNot Nothing AndAlso (dopo.Tipo = WGEoTipoNodo.Collegamento OrElse dopo.Tipo = WGEoTipoNodo.Segnalibro) AndAlso (prima Is Nothing OrElse prima.Tipo <> WGEoTipoNodo.Run) Then serve = True
            If serve Then posti.Add(g)
        Next
        Dim vuoti As New Dictionary(Of Integer, WGEoNodo)
        For k As Integer = posti.Count - 1 To 0 Step -1
            Dim vuoto As New WGEoNodo()
            vuoto.Id = corrente.ToString(Globalization.CultureInfo.InvariantCulture)
            vuoto.Tipo = WGEoTipoNodo.Run
            vuoto.Padre = par.Id
            corrente += 1
            modello.Aggiungi(vuoto)
            vuoti(posti(k)) = vuoto
        Next
        For g As Integer = 0 To voci.Count
            If vuoti.ContainsKey(g) Then par.Contenuto.Add(vuoti(g).Id)
            If g < voci.Count Then par.Contenuto.Add(voci(g).Id)
        Next
        modello.Aggiungi(finale)
        par.Contenuto.Add(finale.Id)
        modello.Aggiungi(par)
        Return True
    End Function

    ' Un run del file. Nothing senza motivo se il run non crea oggetti (senza contenuto e senza proprietà); Nothing con un motivo se non si sa leggere.
    Private Shared Function CreaRun(c As XElement, padre As String, ByRef corrente As Integer, esito As WGEoMappa) As WGEoNodo
        Dim run As New WGEoNodo()
        run.Tipo = WGEoTipoNodo.Run
        run.Padre = padre
        If Not LeggiElementi(c, run, esito) Then Return Nothing
        If run.Elementi.Count > 0 OrElse run.RiferimentoCommento OrElse c.Element(W + "rPr") IsNot Nothing Then
            run.Id = corrente.ToString(Globalization.CultureInfo.InvariantCulture)
            corrente += 1 + 11 * run.Disegni ' il run e, per ogni disegno, il disegno e dieci oggetti che contiene
            Return run
        End If
        Return Nothing
    End Function

    Private Shared Function LeggiElementi(el As XElement, run As WGEoNodo, esito As WGEoMappa) As Boolean
        For Each c As XElement In el.Elements()
            If c.Name = W + "rPr" Then
                ' formattazione: nessun oggetto
            ElseIf c.Name = W + "t" Then
                Dim testo As String = c.Value
                Dim conserva As Boolean = False
                Dim a As XAttribute = c.Attribute(NsXml + "space")
                If a IsNot Nothing AndAlso a.Value = "preserve" Then conserva = True
                If Not conserva AndAlso testo <> testo.Trim() Then
                    esito.Motivo = "testo con spazi ai margini senza xml:space"
                    Return False
                End If
                For Each el2 As WGEoElemento In WGEuroOfficeCodec.ElementiDaTesto(testo)
                    run.Elementi.Add(el2)
                Next
            ElseIf c.Name = W + "drawing" Then
                Dim incorporato As XElement = c.Elements().FirstOrDefault()
                If incorporato Is Nothing OrElse incorporato.Name.LocalName <> "inline" OrElse Not c.Descendants().Any(Function(x) x.Name.LocalName = "pic") OrElse c.Descendants().Any(Function(x) x.Name.LocalName = "chart" OrElse x.Name.LocalName = "wsp" OrElse x.Name.LocalName = "txbx") Then
                    esito.Motivo = "disegno non gestito (solo immagini nel testo)"
                    Return False
                End If
                run.Elementi.Add(New WGEoElemento(WGEuroOfficeCodec.ElDisegno, 0))
                run.Disegni += 1
            ElseIf c.Name = W + "commentReference" Then
                run.RiferimentoCommento = True
            ElseIf c.Name = W + "tab" Then
                run.Elementi.Add(New WGEoElemento(WGEuroOfficeCodec.ElTabulazione, 0))
            ElseIf c.Name = W + "br" Then
                Dim tipoBr As XAttribute = c.Attribute(W + "type")
                If tipoBr IsNot Nothing AndAlso tipoBr.Value = "page" Then
                    run.Elementi.Add(New WGEoElemento(WGEuroOfficeCodec.ElACapo, WGEuroOfficeCodec.AcapoPagina))
                ElseIf tipoBr IsNot Nothing AndAlso tipoBr.Value <> "textWrapping" Then
                    esito.Motivo = "interruzione di colonna"
                    Return False
                Else
                    run.Elementi.Add(New WGEoElemento(WGEuroOfficeCodec.ElACapo, 1))
                End If
            Else
                esito.Motivo = "contenuto di run non gestito: " & c.Name.LocalName
                Return False
            End If
        Next
        Return True
    End Function

    Private Shared Function ContenutoSemplice(radice As XElement) As Boolean
        For Each p As XElement In radice.Elements()
            If p.Name <> W + "p" Then Return False
            For Each c As XElement In p.Elements()
                If c.Name = W + "pPr" OrElse c.Name = W + "proofErr" Then Continue For
                If c.Name <> W + "r" Then Return False
            Next
        Next
        Return True
    End Function

    Private Shared Function CaricaParte(zip As ZipArchive, nome As String) As XDocument
        Dim voce As ZipArchiveEntry = TrovaVoce(zip, nome)
        If voce Is Nothing Then Return Nothing
        Using s As Stream = voce.Open()
            Return XDocument.Load(s)
        End Using
    End Function

    Private Shared Function TrovaVoce(zip As ZipArchive, nome As String) As ZipArchiveEntry
        Dim pulito As String = nome.TrimStart("/"c).Replace("\"c, "/"c)
        For Each e As ZipArchiveEntry In zip.Entries
            If String.Equals(e.FullName, pulito, StringComparison.OrdinalIgnoreCase) Then Return e
        Next
        Return Nothing
    End Function

    Private Shared Sub LeggiIndirizzi(zip As ZipArchive, esito As WGEoMappa)
        Dim x As XDocument = CaricaParte(zip, "word/_rels/document.xml.rels")
        If x Is Nothing Then Return
        For Each r As XElement In x.Descendants()
            If r.Name.LocalName <> "Relationship" Then Continue For
            Dim tipo As String = CStr(r.Attribute("Type"))
            If tipo Is Nothing OrElse Not tipo.EndsWith("/hyperlink") Then Continue For
            Dim id As String = CStr(r.Attribute("Id"))
            If id IsNot Nothing Then esito.Indirizzi(id) = CStr(r.Attribute("Target"))
        Next
    End Sub

    ' Le relazioni del documento principale: tipo (ultima parte del nome) e percorso della parte, nell'ordine in cui compaiono.
    Private Shared Function LeggiRelazioni(zip As ZipArchive) As List(Of KeyValuePair(Of String, String))
        Dim res As New List(Of KeyValuePair(Of String, String))
        Dim x As XDocument = CaricaParte(zip, "word/_rels/document.xml.rels")
        If x Is Nothing Then Return res
        For Each r As XElement In x.Descendants()
            If r.Name.LocalName <> "Relationship" Then Continue For
            Dim tipo As String = CStr(r.Attribute("Type"))
            Dim dest As String = CStr(r.Attribute("Target"))
            Dim modo As String = CStr(r.Attribute("TargetMode"))
            If String.IsNullOrEmpty(tipo) OrElse String.IsNullOrEmpty(dest) OrElse modo = "External" Then Continue For
            Dim corto As String = tipo.Substring(tipo.LastIndexOf("/"c) + 1)
            Dim parte As String = If(dest.StartsWith("/"), dest.TrimStart("/"c), "word/" & dest)
            res.Add(New KeyValuePair(Of String, String)(corto, parte))
        Next
        Return res
    End Function
End Class
