Imports System.Collections
Imports System.Collections.Generic
Imports System.IO
Imports System.Linq
Imports System.Runtime.InteropServices
Imports Microsoft.Win32

' OneDrive visto dalle funzioni di Windows (senza finestre e senza account da configurare): le cartelle di OneDrive sono sincronizzate sul computer,
' e per ogni file Windows tiene lo stato "solo online" o "sul dispositivo". Qui si leggono le cartelle configurate e si cambia lo stato di file e cartelle,
' come fanno "Conserva sempre in questo dispositivo" e "Libera spazio" di Esplora risorse.
Public NotInheritable Class OneDriveLocale

    Private Const FILE_ATTRIBUTE_PINNED As UInteger = &H80000UI
    Private Const FILE_ATTRIBUTE_UNPINNED As UInteger = &H100000UI
    Private Const FILE_ATTRIBUTE_RECALL_ON_DATA_ACCESS As UInteger = &H400000UI
    Private Const FILE_ATTRIBUTE_OFFLINE As UInteger = &H1000UI
    Private Const FILE_ATTRIBUTE_DIRECTORY As UInteger = &H10UI
    Private Const INVALID_FILE_ATTRIBUTES As UInteger = &HFFFFFFFFUI

    <DllImport("kernel32.dll", CharSet:=CharSet.Unicode, SetLastError:=True)>
    Private Shared Function GetFileAttributesW(nomeFile As String) As UInteger
    End Function

    <DllImport("kernel32.dll", CharSet:=CharSet.Unicode, SetLastError:=True)>
    Private Shared Function SetFileAttributesW(nomeFile As String, attributi As UInteger) As Boolean
    End Function

    Private Shared ReadOnly _log As New wgcontrols.Logger()

    Private Sub New()
    End Sub

    ''' <summary>Le cartelle di OneDrive configurate su questo computer (personale, aziendali).</summary>
    Public Shared Function Radici() As List(Of String)
        Dim risultato As New List(Of String)
        Try
            For Each nome As String In New String() {"OneDriveConsumer", "OneDrive", "OneDriveCommercial"}
                Dim valore As String = Environment.GetEnvironmentVariable(nome)
                If Not String.IsNullOrWhiteSpace(valore) AndAlso Directory.Exists(valore) AndAlso Not risultato.Contains(valore, StringComparer.OrdinalIgnoreCase) Then risultato.Add(valore.TrimEnd("\"c))
            Next
            Using accounts As RegistryKey = Registry.CurrentUser.OpenSubKey("Software\Microsoft\OneDrive\Accounts")
                If accounts IsNot Nothing Then
                    For Each nomeAccount As String In accounts.GetSubKeyNames()
                        Using account As RegistryKey = accounts.OpenSubKey(nomeAccount)
                            Dim cartella As String = TryCast(account?.GetValue("UserFolder"), String)
                            If Not String.IsNullOrWhiteSpace(cartella) AndAlso Directory.Exists(cartella) AndAlso Not risultato.Contains(cartella.TrimEnd("\"c), StringComparer.OrdinalIgnoreCase) Then risultato.Add(cartella.TrimEnd("\"c))
                        End Using
                    Next
                End If
            End Using
        Catch ex As Exception
            _log.ScriviLog("OneDriveLocale.Radici: " & ex.Message)
        End Try
        Return risultato
    End Function

    ''' <summary>Vero se il percorso sta in una cartella di OneDrive.</summary>
    Public Shared Function InOneDrive(percorso As String) As Boolean
        Try
            If String.IsNullOrWhiteSpace(percorso) OrElse percorso.IndexOfAny(Path.GetInvalidPathChars()) >= 0 Then Return False
            For Each radice As String In Radici()
                If String.Equals(percorso.TrimEnd("\"c), radice, StringComparison.OrdinalIgnoreCase) OrElse percorso.StartsWith(radice & "\", StringComparison.OrdinalIgnoreCase) Then Return True
            Next
        Catch ex As Exception
            _log.ScriviLog("OneDriveLocale.InOneDrive: " & ex.Message)
        End Try
        Return False
    End Function

    ''' <summary>Lo stato di un file: "solo online", "sempre su questo dispositivo" o "sul dispositivo".</summary>
    Public Shared Function Stato(percorso As String) As String
        Dim a As UInteger = GetFileAttributesW(percorso)
        If a = INVALID_FILE_ATTRIBUTES Then Return ""
        If (a And FILE_ATTRIBUTE_RECALL_ON_DATA_ACCESS) <> 0 OrElse (a And FILE_ATTRIBUTE_OFFLINE) <> 0 Then Return "solo online"
        If (a And FILE_ATTRIBUTE_PINNED) <> 0 Then Return "sempre su questo dispositivo"
        Return "sul dispositivo"
    End Function

    ''' <summary>La cartella di OneDrive personale (quella dell'account Microsoft personale), oppure "".</summary>
    Public Shared Function RadicePersonale() As String
        Try
            Using account As RegistryKey = Registry.CurrentUser.OpenSubKey("Software\Microsoft\OneDrive\Accounts\Personal")
                Dim cartella As String = TryCast(account?.GetValue("UserFolder"), String)
                If Not String.IsNullOrWhiteSpace(cartella) AndAlso Directory.Exists(cartella) Then Return cartella.TrimEnd("\"c)
            End Using
            Dim valore As String = Environment.GetEnvironmentVariable("OneDriveConsumer")
            If Not String.IsNullOrWhiteSpace(valore) AndAlso Directory.Exists(valore) Then Return valore.TrimEnd("\"c)
        Catch ex As Exception
            _log.ScriviLog("OneDriveLocale.RadicePersonale: " & ex.Message)
        End Try
        Return ""
    End Function

    ''' <summary>Se l'elemento è condiviso e con chi: Windows lo sa da OneDrive e lo espone nelle proprietà del file, senza account e senza finestre.</summary>
    Public Shared Function Condivisione(percorso As String) As String
        Try
            Dim tipo As Type = Type.GetTypeFromProgID("Shell.Application")
            If tipo Is Nothing Then Return "Lo stato della condivisione non è disponibile."
            Dim shell As Object = Activator.CreateInstance(tipo)
            Dim cartella As Object = tipo.InvokeMember("NameSpace", Reflection.BindingFlags.InvokeMethod, Nothing, shell, New Object() {Path.GetDirectoryName(percorso)})
            If cartella Is Nothing Then Return "Lo stato della condivisione non è disponibile."
            Dim voce As Object = cartella.GetType().InvokeMember("ParseName", Reflection.BindingFlags.InvokeMethod, Nothing, cartella, New Object() {Path.GetFileName(percorso)})
            If voce Is Nothing Then Return "Lo stato della condivisione non è disponibile."
            Dim condiviso As Object = voce.GetType().InvokeMember("ExtendedProperty", Reflection.BindingFlags.InvokeMethod, Nothing, voce, New Object() {"System.IsShared"})
            Dim con As Object = voce.GetType().InvokeMember("ExtendedProperty", Reflection.BindingFlags.InvokeMethod, Nothing, voce, New Object() {"System.SharedWith"})
            Dim nomi As New List(Of String)
            Dim elenco As IEnumerable = TryCast(con, IEnumerable)
            If elenco IsNot Nothing AndAlso Not TypeOf con Is String Then
                For Each x As Object In elenco
                    If x IsNot Nothing AndAlso x.ToString().Trim() <> "" Then nomi.Add(x.ToString().Trim())
                Next
            ElseIf con IsNot Nothing AndAlso con.ToString().Trim() <> "" Then
                nomi.Add(con.ToString().Trim())
            End If
            Dim eCondiviso As Boolean = (condiviso IsNot Nothing AndAlso condiviso.ToString().Equals("True", StringComparison.OrdinalIgnoreCase)) OrElse nomi.Count > 0
            If Not eCondiviso Then Return Path.GetFileName(percorso) & " non è condiviso."
            Return Path.GetFileName(percorso) & " è condiviso" & If(nomi.Count > 0, " con " & String.Join(", ", nomi), "") & "."
        Catch ex As Exception
            _log.ScriviLog("OneDriveLocale.Condivisione: " & ex.Message)
            Return "Lo stato della condivisione non è disponibile."
        End Try
    End Function

    ''' <summary>Con conserva si chiede a OneDrive di tenere sempre i file sul computer (li scarica); altrimenti di liberare lo spazio (restano solo online).
    ''' Per le cartelle vale per tutto il contenuto. Restituisce quanti elementi non si sono potuti cambiare.</summary>
    Public Shared Function Imposta(percorso As String, conserva As Boolean, annullata As Func(Of Boolean), alProssimo As Action(Of String)) As Integer
        Dim errori As Integer = 0
        Try
            If annullata IsNot Nothing AndAlso annullata() Then Return errori
            Dim a As UInteger = GetFileAttributesW(percorso)
            If a = INVALID_FILE_ATTRIBUTES Then Return 1
            Dim nuovi As UInteger = If(conserva, (a Or FILE_ATTRIBUTE_PINNED) And Not FILE_ATTRIBUTE_UNPINNED, (a Or FILE_ATTRIBUTE_UNPINNED) And Not FILE_ATTRIBUTE_PINNED)
            If alProssimo IsNot Nothing Then alProssimo(Path.GetFileName(percorso))
            If nuovi <> a AndAlso Not SetFileAttributesW(percorso, nuovi) Then errori += 1
            If (a And FILE_ATTRIBUTE_DIRECTORY) <> 0 Then
                For Each figlio As String In Directory.EnumerateFileSystemEntries(percorso)
                    errori += Imposta(figlio, conserva, annullata, Nothing)
                Next
            End If
        Catch ex As Exception
            _log.ScriviLog("OneDriveLocale.Imposta: " & ex.Message)
            errori += 1
        End Try
        Return errori
    End Function

End Class
