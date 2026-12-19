# gestionale-finto.ps1: una finestra con una casella, al posto del gestionale, per provare la
# scrittura guidata: un altro programma, con il nome del paziente nel titolo. La casella riempie
# la finestra (un clic al centro le dà il cursore) e quel che riceve finisce nel file indicato.
param(
    [Parameter(Mandatory = $true)][string]$OutFile,
    [string]$Title = 'Gestionale di prova - Prova Finestra'
)
Add-Type -AssemblyName System.Windows.Forms
$form = New-Object System.Windows.Forms.Form
$form.Text = $Title
$form.TopMost = $true
$form.StartPosition = 'Manual'
$form.Left = 60
$form.Top = 60
$form.Width = 360
$form.Height = 200
$box = New-Object System.Windows.Forms.TextBox
$box.Multiline = $true
$box.Dock = 'Fill'
$box.Add_TextChanged({ [System.IO.File]::WriteAllText($OutFile, $box.Text) })
$form.Controls.Add($box)
[System.Windows.Forms.Application]::Run($form)
