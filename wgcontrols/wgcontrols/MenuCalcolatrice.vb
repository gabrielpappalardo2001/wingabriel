Imports System
Imports System.Collections.Generic
Imports System.Globalization
Imports System.Text.RegularExpressions
Imports System.Threading.Tasks
Imports wgcontrols

''' <summary>
''' La calcolatrice di WinGabriel: un'operazione alla volta, come una calcolatrice vera.
'''   - Non c'è nessun campo in cui scrivere un'espressione da risolvere: ogni campo accetta un solo numero.
'''   - Il valore attuale è il titolo del menu; si sceglie l'operazione e, se serve, si scrive il secondo numero.
'''   - Operazioni a due numeri: più, meno, per, diviso, potenza, percentuale, resto.
'''   - Funzioni su un numero: radice quadrata, quadrato, cubo, inverso, valore assoluto, seno, coseno, tangente (in gradi), logaritmo
'''     decimale e naturale, fattoriale, cambio di segno.
'''   - Memoria: somma, sottrai, richiama, azzera.
'''   - Passaggi: l'elenco di quello che è stato fatto.
''' </summary>
Public NotInheritable Class MenuCalcolatrice

    ' Segna che un sottomenu è stato chiuso da una scelta e non da Esc.
    Private NotInheritable Class Bandiera
        Public Fatto As Boolean
    End Class

    Private Shared ReadOnly log As New Logger()
    Private Shared ReadOnly Italiano As CultureInfo = CultureInfo.GetCultureInfo("it-IT")
    Private Shared ReadOnly FormatoNumero As New Regex("^[+-]?\d+([.,]\d+)?$", RegexOptions.Compiled)

    Private _valore As Double
    Private _haValore As Boolean
    Private _memoria As Double
    Private ReadOnly _passaggi As New List(Of String)()

    Public Sub Avvia()
        Try
            If Not _haValore Then
                ChiediNumero("Primo numero", Sub(n As Double)
                                                 _valore = n
                                                 _haValore = True
                                                 _passaggi.Add("Partenza da " & Formatta(n))
                                                 MostraOperazioni()
                                             End Sub)
            Else
                MostraOperazioni()
            End If
        Catch ex As Exception
            log.ScriviLog("MenuCalcolatrice.Avvia: " & ex.ToString())
        End Try
    End Sub

#Region "Menu"

    Private Sub MostraOperazioni()
        Try
            Dim m As New WGMenu()
            m.aggiungi("Più", Sub() DueNumeri(m, "più", Function(a As Double, b As Double) a + b))
            m.aggiungi("Meno", Sub() DueNumeri(m, "meno", Function(a As Double, b As Double) a - b))
            m.aggiungi("Per", Sub() DueNumeri(m, "per", Function(a As Double, b As Double) a * b))
            m.aggiungi("Diviso", Sub() DueNumeri(m, "diviso", Function(a As Double, b As Double) a / b))
            m.aggiungi("Potenza", Sub() DueNumeri(m, "elevato a", Function(a As Double, b As Double) Math.Pow(a, b)))
            m.aggiungi("Percentuale", Sub() DueNumeri(m, "per cento di", Function(a As Double, b As Double) a * b / 100.0R, "Percentuale"))
            m.aggiungi("Resto", Sub() DueNumeri(m, "resto della divisione per", Function(a As Double, b As Double) a - b * Math.Truncate(a / b)))
            m.aggiungi("Radice", Sub() DueNumeri(m, "radice di indice", Function(a As Double, n As Double) RadiceEnnesima(a, n), "Indice della radice"))
            m.aggiungi("Conversioni", Sub()
                                          m.chiudi()
                                          MostraConversioni()
                                      End Sub)
            m.aggiungi("Funzioni", Sub()
                                       m.chiudi()
                                       MostraFunzioni()
                                   End Sub)
            m.aggiungi("Memoria", Sub()
                                      m.chiudi()
                                      MostraMemoria()
                                  End Sub)
            m.aggiungi("Passaggi", Sub()
                                       m.chiudi()
                                       MostraPassaggi()
                                   End Sub)
            m.aggiungi("Nuovo calcolo", Sub()
                                            m.chiudi()
                                            _haValore = False
                                            _passaggi.Clear()
                                            Avvia()
                                        End Sub)
            m.avvia("Calcolatrice, valore " & Formatta(_valore))
        Catch ex As Exception
            log.ScriviLog("MenuCalcolatrice.MostraOperazioni: " & ex.ToString())
        End Try
    End Sub

    Private Sub MostraFunzioni()
        Try
            Dim m As New WGMenu()
            Dim b As New Bandiera()
            Voce(m, b, "Radice quadrata", "radice quadrata di", Function(a As Double) Math.Sqrt(a))
            Voce(m, b, "Radice cubica", "radice cubica di", Function(a As Double) RadiceEnnesima(a, 3.0R))
            Voce(m, b, "Quadrato", "al quadrato", Function(a As Double) a * a)
            Voce(m, b, "Cubo", "al cubo", Function(a As Double) a * a * a)
            Voce(m, b, "Inverso", "inverso di", Function(a As Double) 1.0R / a)
            Voce(m, b, "Valore assoluto", "valore assoluto di", Function(a As Double) Math.Abs(a))
            Voce(m, b, "Cambia segno", "cambiato di segno", Function(a As Double) -a)
            Voce(m, b, "Seno", "seno in gradi di", Function(a As Double) Math.Sin(a * Math.PI / 180.0R))
            Voce(m, b, "Coseno", "coseno in gradi di", Function(a As Double) Math.Cos(a * Math.PI / 180.0R))
            Voce(m, b, "Tangente", "tangente in gradi di", Function(a As Double) Math.Tan(a * Math.PI / 180.0R))
            Voce(m, b, "Logaritmo decimale", "logaritmo in base dieci di", Function(a As Double) Math.Log10(a))
            Voce(m, b, "Logaritmo naturale", "logaritmo naturale di", Function(a As Double) Math.Log(a))
            Voce(m, b, "Fattoriale", "fattoriale di", Function(a As Double) Fattoriale(a))
            m.avvia("Funzioni", True)
            AddHandler m.abbandonato, Sub(s As Object, e As EventArgs)
                                          If Not b.Fatto Then MostraOperazioni()
                                      End Sub
        Catch ex As Exception
            log.ScriviLog("MenuCalcolatrice.MostraFunzioni: " & ex.ToString())
        End Try
    End Sub

    Private Sub Voce(m As WGMenu, b As Bandiera, nome As String, descrizione As String, f As Func(Of Double, Double))
        m.aggiungi(nome, Sub()
                             Try
                                 b.Fatto = True
                                 m.chiudi()
                                 Dim r As Double = f(_valore)
                                 If Double.IsNaN(r) OrElse Double.IsInfinity(r) Then
                                     Messaggio("Operazione non possibile.")
                                 Else
                                     r = Arrotonda(r)
                                     _passaggi.Add(descrizione & " " & Formatta(_valore) & " uguale " & Formatta(r))
                                     _valore = r
                                 End If
                             Catch ex As Exception
                                 log.ScriviLog("MenuCalcolatrice.Voce (" & nome & "): " & ex.ToString())
                                 Messaggio("Operazione non possibile.")
                             End Try
                             MostraOperazioni()
                         End Sub)
    End Sub

    Private Sub MostraMemoria()
        Try
            Dim m As New WGMenu()
            Dim b As New Bandiera()
            m.aggiungi("Somma alla memoria", Sub()
                                                 b.Fatto = True
                                                 b.Fatto = True
                                                m.chiudi()
                                                 _memoria = Arrotonda(_memoria + _valore)
                                                 _passaggi.Add("Memoria: sommato " & Formatta(_valore) & ", ora " & Formatta(_memoria))
                                                 MostraOperazioni()
                                             End Sub)
            m.aggiungi("Sottrai dalla memoria", Sub()
                                                    b.Fatto = True
                                                 b.Fatto = True
                                                m.chiudi()
                                                    _memoria = Arrotonda(_memoria - _valore)
                                                    _passaggi.Add("Memoria: sottratto " & Formatta(_valore) & ", ora " & Formatta(_memoria))
                                                    MostraOperazioni()
                                                End Sub)
            m.aggiungi("Richiama la memoria", Sub()
                                                  b.Fatto = True
                                                 b.Fatto = True
                                                m.chiudi()
                                                  _valore = _memoria
                                                  _passaggi.Add("Richiamata la memoria: " & Formatta(_memoria))
                                                  MostraOperazioni()
                                              End Sub)
            m.aggiungi("Azzera la memoria", Sub()
                                                b.Fatto = True
                                                m.chiudi()
                                                _memoria = 0
                                                _passaggi.Add("Memoria azzerata")
                                                MostraOperazioni()
                                            End Sub)
            m.avvia("Memoria, contiene " & Formatta(_memoria), True)
            AddHandler m.abbandonato, Sub(s As Object, e As EventArgs)
                                          If Not b.Fatto Then MostraOperazioni()
                                      End Sub
        Catch ex As Exception
            log.ScriviLog("MenuCalcolatrice.MostraMemoria: " & ex.ToString())
        End Try
    End Sub

    Private Sub MostraPassaggi()
        Try
            Dim m As New WGMenu()
            For i As Integer = _passaggi.Count - 1 To 0 Step -1
                m.aggiungi(_passaggi(i), Sub()
                                         End Sub)
            Next
            m.avvia("Passaggi", True)
            AddHandler m.abbandonato, Sub(s As Object, e As EventArgs) MostraOperazioni()
        Catch ex As Exception
            log.ScriviLog("MenuCalcolatrice.MostraPassaggi: " & ex.ToString())
        End Try
    End Sub

#End Region

#Region "Calcoli"

    ' Un'operazione a due numeri: si chiude il menu, si chiede il secondo numero, si calcola e si torna al menu.
    Private Sub DueNumeri(m As WGMenu, descrizione As String, f As Func(Of Double, Double, Double), Optional titolo As String = "Secondo numero")
        Try
            m.chiudi()
            ChiediNumero(titolo, Sub(b As Double)
                                     Try
                                         Dim r As Double = f(_valore, b)
                                         If Double.IsNaN(r) OrElse Double.IsInfinity(r) Then
                                             Messaggio(If(descrizione.StartsWith("diviso", StringComparison.Ordinal) OrElse descrizione.StartsWith("resto", StringComparison.Ordinal), "Divisione per zero.", "Operazione non possibile."))
                                         Else
                                             r = Arrotonda(r)
                                             _passaggi.Add(Formatta(_valore) & " " & descrizione & " " & Formatta(b) & " uguale " & Formatta(r))
                                             _valore = r
                                         End If
                                     Catch ex As Exception
                                         log.ScriviLog("MenuCalcolatrice.DueNumeri: " & ex.ToString())
                                         Messaggio("Operazione non possibile.")
                                     End Try
                                     MostraOperazioni()
                                 End Sub,
                         Sub() MostraOperazioni())
        Catch ex As Exception
            log.ScriviLog("MenuCalcolatrice.DueNumeri (apertura): " & ex.ToString())
        End Try
    End Sub

    ' Radice di indice n: con indice dispari vale anche per i numeri negativi (la radice cubica di meno otto è meno due).
    Private Shared Function RadiceEnnesima(a As Double, n As Double) As Double
        If n = 0 OrElse Double.IsNaN(n) Then Return Double.NaN
        If a >= 0 Then Return Math.Pow(a, 1.0R / n)
        If n = Math.Floor(n) AndAlso Math.Abs(n) Mod 2 = 1 Then Return -Math.Pow(-a, 1.0R / n)
        Return Double.NaN
    End Function

    Private Shared Function Fattoriale(a As Double) As Double
        If a < 0 OrElse a > 170 OrElse a <> Math.Floor(a) Then Return Double.NaN
        Dim r As Double = 1
        For i As Integer = 2 To CInt(a)
            r *= i
        Next
        Return r
    End Function

    ' Dodici cifre significative: 0,1 più 0,2 fa 0,3 e non 0,30000000000000004.
    Private Shared Function Arrotonda(x As Double) As Double
        If x = 0 Then Return 0
        Return Double.Parse(x.ToString("G12", CultureInfo.InvariantCulture), CultureInfo.InvariantCulture)
    End Function

    ' Il numero come si legge: virgola decimale, e la notazione scientifica a parole.
    Private Shared Function Formatta(x As Double) As String
        Dim s As String = x.ToString("G12", Italiano)
        s = s.Replace("E+", " per dieci alla ").Replace("E-", " per dieci alla meno ")
        Return s
    End Function

#End Region

#Region "Conversioni"

    ' Un'unità: il nome al plurale, e come si arriva all'unità di base della categoria: (valore + spostamento) per fattore.
    Private NotInheritable Class Unita
        Public Nome As String
        Public Fattore As Double
        Public Spostamento As Double
        Public Sub New(nome As String, fattore As Double, Optional spostamento As Double = 0.0R)
            Me.Nome = nome
            Me.Fattore = fattore
            Me.Spostamento = spostamento
        End Sub
    End Class

    Private Shared Function Categorie() As List(Of KeyValuePair(Of String, List(Of Unita)))
        Dim c As New List(Of KeyValuePair(Of String, List(Of Unita)))()
        c.Add(New KeyValuePair(Of String, List(Of Unita))("Lunghezza", New List(Of Unita) From {
            New Unita("millimetri", 0.001R), New Unita("centimetri", 0.01R), New Unita("decimetri", 0.1R), New Unita("metri", 1.0R), New Unita("chilometri", 1000.0R),
            New Unita("pollici", 0.0254R), New Unita("piedi", 0.3048R), New Unita("iarde", 0.9144R), New Unita("miglia", 1609.344R), New Unita("miglia nautiche", 1852.0R)}))
        c.Add(New KeyValuePair(Of String, List(Of Unita))("Massa", New List(Of Unita) From {
            New Unita("milligrammi", 0.000001R), New Unita("grammi", 0.001R), New Unita("etti", 0.1R), New Unita("chilogrammi", 1.0R), New Unita("quintali", 100.0R), New Unita("tonnellate", 1000.0R),
            New Unita("once", 0.028349523125R), New Unita("libbre", 0.45359237R)}))
        c.Add(New KeyValuePair(Of String, List(Of Unita))("Superficie", New List(Of Unita) From {
            New Unita("millimetri quadrati", 0.000001R), New Unita("centimetri quadrati", 0.0001R), New Unita("decimetri quadrati", 0.01R), New Unita("metri quadrati", 1.0R),
            New Unita("are", 100.0R), New Unita("ettari", 10000.0R), New Unita("chilometri quadrati", 1000000.0R), New Unita("pollici quadrati", 0.00064516R), New Unita("piedi quadrati", 0.09290304R), New Unita("acri", 4046.8564224R)}))
        c.Add(New KeyValuePair(Of String, List(Of Unita))("Volume", New List(Of Unita) From {
            New Unita("millilitri", 0.001R), New Unita("centilitri", 0.01R), New Unita("decilitri", 0.1R), New Unita("litri", 1.0R), New Unita("ettolitri", 100.0R),
            New Unita("centimetri cubi", 0.001R), New Unita("decimetri cubi", 1.0R), New Unita("metri cubi", 1000.0R), New Unita("galloni", 3.785411784R), New Unita("pinte", 0.473176473R)}))
        c.Add(New KeyValuePair(Of String, List(Of Unita))("Temperatura", New List(Of Unita) From {
            New Unita("gradi Celsius", 1.0R), New Unita("gradi Fahrenheit", 5.0R / 9.0R, -32.0R), New Unita("kelvin", 1.0R, -273.15R)}))
        c.Add(New KeyValuePair(Of String, List(Of Unita))("Tempo", New List(Of Unita) From {
            New Unita("millisecondi", 0.001R), New Unita("secondi", 1.0R), New Unita("minuti", 60.0R), New Unita("ore", 3600.0R), New Unita("giorni", 86400.0R), New Unita("settimane", 604800.0R), New Unita("anni di 365 giorni", 31536000.0R)}))
        c.Add(New KeyValuePair(Of String, List(Of Unita))("Velocità", New List(Of Unita) From {
            New Unita("metri al secondo", 1.0R), New Unita("chilometri all'ora", 1.0R / 3.6R), New Unita("miglia all'ora", 0.44704R), New Unita("nodi", 1852.0R / 3600.0R)}))
        c.Add(New KeyValuePair(Of String, List(Of Unita))("Angoli", New List(Of Unita) From {
            New Unita("gradi", 1.0R), New Unita("primi", 1.0R / 60.0R), New Unita("secondi d'arco", 1.0R / 3600.0R), New Unita("radianti", 180.0R / Math.PI), New Unita("giri", 360.0R)}))
        c.Add(New KeyValuePair(Of String, List(Of Unita))("Energia", New List(Of Unita) From {
            New Unita("joule", 1.0R), New Unita("chilojoule", 1000.0R), New Unita("calorie", 4.184R), New Unita("chilocalorie", 4184.0R), New Unita("wattora", 3600.0R), New Unita("chilowattora", 3600000.0R)}))
        c.Add(New KeyValuePair(Of String, List(Of Unita))("Potenza", New List(Of Unita) From {
            New Unita("watt", 1.0R), New Unita("chilowatt", 1000.0R), New Unita("cavalli vapore", 735.49875R), New Unita("cavalli HP", 745.69987158227022R)}))
        c.Add(New KeyValuePair(Of String, List(Of Unita))("Pressione", New List(Of Unita) From {
            New Unita("pascal", 1.0R), New Unita("ettopascal", 100.0R), New Unita("bar", 100000.0R), New Unita("atmosfere", 101325.0R), New Unita("millimetri di mercurio", 133.322387415R)}))
        c.Add(New KeyValuePair(Of String, List(Of Unita))("Dati", New List(Of Unita) From {
            New Unita("byte", 1.0R), New Unita("chilobyte", 1000.0R), New Unita("megabyte", 1000000.0R), New Unita("gigabyte", 1000000000.0R), New Unita("terabyte", 1000000000000.0R),
            New Unita("kibibyte", 1024.0R), New Unita("mebibyte", 1048576.0R), New Unita("gibibyte", 1073741824.0R)}))
        Return c
    End Function

    Private Sub MostraConversioni()
        Try
            Dim m As New WGMenu()
            Dim b As New Bandiera()
            For Each categoria As KeyValuePair(Of String, List(Of Unita)) In Categorie()
                Dim cat As KeyValuePair(Of String, List(Of Unita)) = categoria
                m.aggiungi(cat.Key, Sub()
                                        b.Fatto = True
                                        m.chiudi()
                                        ScegliUnita("Converti " & Formatta(_valore) & " da", cat.Value, Sub(da As Unita)
                                                                                                         ScegliUnita(Formatta(_valore) & " " & da.Nome & " in", cat.Value, Sub(a As Unita) Converti(da, a))
                                                                                                     End Sub)
                                    End Sub)
            Next
            m.avvia("Conversioni, valore " & Formatta(_valore), True)
            AddHandler m.abbandonato, Sub(s As Object, e As EventArgs)
                                          If Not b.Fatto Then MostraOperazioni()
                                      End Sub
        Catch ex As Exception
            log.ScriviLog("MenuCalcolatrice.MostraConversioni: " & ex.ToString())
        End Try
    End Sub

    Private Sub ScegliUnita(titolo As String, unita As List(Of Unita), seScelta As Action(Of Unita))
        Try
            Dim m As New WGMenu()
            Dim b As New Bandiera()
            For Each u As Unita In unita
                Dim scelta As Unita = u
                m.aggiungi(Char.ToUpper(scelta.Nome(0), Italiano) & scelta.Nome.Substring(1), Sub()
                                                                                                  b.Fatto = True
                                                                                                  m.chiudi()
                                                                                                  seScelta(scelta)
                                                                                              End Sub)
            Next
            m.avvia(titolo, True)
            AddHandler m.abbandonato, Sub(s As Object, e As EventArgs)
                                          If Not b.Fatto Then MostraOperazioni()
                                      End Sub
        Catch ex As Exception
            log.ScriviLog("MenuCalcolatrice.ScegliUnita: " & ex.ToString())
        End Try
    End Sub

    Private Sub Converti(da As Unita, a As Unita)
        Try
            Dim r As Double = ((_valore + da.Spostamento) * da.Fattore) / a.Fattore - a.Spostamento
            If Double.IsNaN(r) OrElse Double.IsInfinity(r) Then
                Messaggio("Operazione non possibile.")
            Else
                r = Arrotonda(r)
                Dim testo As String = Formatta(_valore) & " " & da.Nome & " sono " & Formatta(r) & " " & a.Nome
                _passaggi.Add(testo)
                _valore = r
                Messaggio(testo & ".")
            End If
        Catch ex As Exception
            log.ScriviLog("MenuCalcolatrice.Converti: " & ex.ToString())
            Messaggio("Operazione non possibile.")
        End Try
        MostraOperazioni()
    End Sub

#End Region

#Region "Numero"

    ' Un solo numero, mai un'espressione: cifre, virgola o punto decimale, segno davanti.
    Private Sub ChiediNumero(titolo As String, seNumero As Action(Of Double), Optional seAnnulla As Action = Nothing)
        Try
            Dim campi As New Campi()
            campi.Aggiungi(titolo, "calcolatrice.numero", True)
            Dim risposto As Boolean = False
            AddHandler campi.Fine, Sub()
                                       Try
                                           risposto = True
                                           Dim testo As String = If(campi.RecuperaValore("calcolatrice.numero"), "").Trim()
                                           If Not FormatoNumero.IsMatch(testo) Then
                                               Messaggio("Numero non valido.")
                                               ChiediNumero(titolo, seNumero, seAnnulla)
                                               Return
                                           End If
                                           Dim n As Double
                                           If Not Double.TryParse(testo.Replace(","c, "."c), NumberStyles.Float, CultureInfo.InvariantCulture, n) Then
                                               Messaggio("Numero non valido.")
                                               ChiediNumero(titolo, seNumero, seAnnulla)
                                               Return
                                           End If
                                           seNumero(n)
                                       Catch ex As Exception
                                           log.ScriviLog("MenuCalcolatrice.ChiediNumero: " & ex.ToString())
                                       End Try
                                   End Sub
            AddHandler campi.Chiusura, Sub()
                                           Task.Delay(600).ContinueWith(Sub(t)
                                                                            Try
                                                                                If Not risposto AndAlso seAnnulla IsNot Nothing Then
                                                                                    SuInterfaccia(seAnnulla)
                                                                                End If
                                                                            Catch exAnnulla As Exception
                                                                                log.ScriviLog("MenuCalcolatrice.ChiediNumero (annulla): " & exAnnulla.Message)
                                                                            End Try
                                                                        End Sub)
                                       End Sub
            campi.Avvia()
        Catch ex As Exception
            log.ScriviLog("MenuCalcolatrice.ChiediNumero (apertura): " & ex.ToString())
        End Try
    End Sub

    Private Shared Sub Messaggio(testo As String)
        Dim m As New WGMessaggi() : m.Messaggio(testo) : m.ShowDialog()
    End Sub

    Private Shared Sub SuInterfaccia(azione As Action)
        Try
            Dim c As WGContenitore = WGContenitore.Istanza
            If c IsNot Nothing AndAlso Not c.IsDisposed AndAlso c.IsHandleCreated Then
                c.BeginInvoke(azione)
            Else
                azione()
            End If
        Catch ex As Exception
            log.ScriviLog("MenuCalcolatrice.SuInterfaccia: " & ex.Message)
        End Try
    End Sub

#End Region

End Class
