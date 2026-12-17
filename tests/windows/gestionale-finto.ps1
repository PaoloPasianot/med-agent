# gestionale-finto.ps1: una finestra con una casella, al posto del gestionale, per provare la
# scrittura guidata: un altro programma, con il nome del paziente nel titolo.
param([string]$Title = 'Gestionale di prova - Prova Finestra')
Add-Type -AssemblyName System.Windows.Forms
$form = New-Object System.Windows.Forms.Form
$form.Text = $Title
$form.TopMost = $true
$form.StartPosition = 'Manual'
$form.Left = 60
$form.Top = 60
$box = New-Object System.Windows.Forms.TextBox
$box.Width = 240
$box.Left = 16
$box.Top = 16
$form.Controls.Add($box)
[System.Windows.Forms.Application]::Run($form)
