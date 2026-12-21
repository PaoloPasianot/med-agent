# prova-lavori.ps1: crea ed esegue lavori veri nella finestra di MedAgent (funzione 003), con un motore
# che recita un copione al posto del modello e un portale inventato. Controlla: il modulo di un lavoro;
# il browser (finestre, avvisi, domande, download, PDF, pagine lente) mentre la sua pagina è nascosta;
# la richiesta al medico prima di «Invia»; un lavoro che parte da solo all'ora stabilita; il tasto di stop.
#
#     powershell -File tests\windows\prova-lavori.ps1 -Exe <MedAgent.exe> -Python <python.exe> -OutDir <cartella>
#
# Usa una cartella MedAgent sua, dentro OutDir: i dati di chi la lancia non si toccano.
param(
    [Parameter(Mandatory = $true)][string]$Exe,
    [string]$Python = 'python',
    [string]$OutDir = (Join-Path $env:TEMP 'medagent-lavori'),
    [int]$Port = 8473
)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'comune.ps1')

$medHome = Join-Path $OutDir 'casa'
if (Test-Path $medHome) { Remove-Item -Recurse -Force $medHome }
New-Item -ItemType Directory -Force -Path $medHome | Out-Null
[System.IO.File]::WriteAllText((Join-Path $medHome 'impostazioni.json'), "{ ""Model"": { ""Port"": $Port, ""ModelId"": ""medgemma-2-26b"" } }")
$env:MEDAGENT_HOME = $medHome
$site = "http://localhost:$Port/portale"
$script = Join-Path $OutDir 'copione.json'
$diary = Join-Path $OutDir 'diario.txt'
if (Test-Path $diary) { Remove-Item -Force $diary }

function Use([string]$tool, $with) { @{ usa = $tool; con = $with } }
# La prima volta torna il registro da ricontrollare, la seconda chiude.
function Finish([string]$report) { Use 'work_finish' @{ complete = $true; report = $report } }
function Click([string]$label) { Use 'browser_act' @{ id = "@$label"; action = 'click' } }
function Write-In([string]$label, [string]$text) { Use 'browser_act' @{ id = "@$label"; action = 'type'; text = $text } }
$windows = Use 'browser_open' @{ url = "$site/finestre.html" }
$steps = @(
    # Primo lavoro: tutto quello che succede intorno a una pagina.
    $windows
    (Click 'collegamento «Pagina lenta»')
    $windows
    (Click 'pulsante «Controlla sessione»')
    (Click "collegamento «Portale in un'altra finestra»")
    $windows
    (Click 'pulsante «Mostra referto»')
    $windows
    (Click 'collegamento «Scarica il testo»')
    (Click 'collegamento «Scarica il lettore»')
    (Click 'collegamento «Vedi il PDF»')
    $windows
    (Click 'pulsante «Chiudi visita»')
    (Finish 'Ho provato le finestre e i file.')
    (Finish 'Ho provato le finestre e i file.')
    # Secondo lavoro: scrive da solo, ma per inviare aspetta il medico.
    (Use 'browser_open' @{ url = "$site/index.html" })
    (Write-In 'casella «Cognome»' 'rossi')
    (Click 'pulsante «Cerca»')
    (Click 'elemento «ROSSI MARIO 12/03/1960 PRV001»')
    (Use 'browser_act' @{ id = '@elenco «Esame»'; action = 'select'; text = 'Glicemia' })
    (Write-In 'casella «Valore»' '104 mg/dL')
    (Click 'pulsante «Salva bozza»')
    (Click 'pulsante «Invia richiesta»')
    (Finish 'Bozza salvata e richiesta inviata per Rossi Mario.')
    (Finish 'Bozza salvata e richiesta inviata per Rossi Mario.')
    # Nella chat: apre una pagina mentre il medico guarda il Browser, e il permesso arriva dalla barra.
    $windows
    @{ testo = 'Ho aperto la pagina delle finestre.' }
    # Terzo lavoro: parte da solo, e si ferma con il tasto globale mentre aspetta.
    (Use 'browser_open' @{ url = 'https://example.com' })
)
[System.IO.File]::WriteAllText($script, (ConvertTo-Json $steps -Depth 5))

function Set-Text([string]$name, [string]$text) {
    (Find-Named 'Edit' $name).Element.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue($text)
}

function Wait-Like([string]$what, [string]$like, [int]$seconds = 60) {
    Wait-For $what { Get-Tree | Where-Object { $_.Name -like $like } | Select-Object -First 1 } $seconds
}

# Il diario è aperto dal motore, che ci sta ancora scrivendo.
function Read-Diary {
    $stream = [System.IO.File]::Open($diary, 'Open', 'Read', 'ReadWrite')
    try { (New-Object System.IO.StreamReader $stream).ReadToEnd() } finally { $stream.Dispose() }
}

function Assert-Diary([string[]]$texts) {
    $said = Read-Diary
    foreach ($text in $texts) { if (-not $said.Contains($text)) { throw "Nel diario degli strumenti manca: $text" } }
}

function New-Work([string]$title, [string]$prompt, [string]$sites) {
    Invoke-Element (Find-Named 'Button' 'Nuovo lavoro')
    Wait-Name 'Dove può agire da solo' | Out-Null
    Set-Text 'Titolo' $title
    Set-Text 'Che cosa deve fare' $prompt
    if ($sites) { Set-Text 'Siti, uno per riga' $sites }
}

$engine = Start-Process $Python -ArgumentList "`"$(Join-Path $PSScriptRoot 'motore-copione.py')`"", $Port, "`"$script`"", "`"$diary`"" -PassThru -WindowStyle Hidden
$app = Start-Process $Exe -PassThru
try {
    Wait-For 'la finestra' { $app.MainWindowHandle -ne 0 } 60 | Out-Null
    Open-Page { $_.Name -eq 'Lavori' } 'Lavori'
    Wait-Like 'la spiegazione dei lavori' 'Un lavoro è un*' | Out-Null
    Assert-Named 'la pagina dei lavori'
    Save-Shot '1-lavori'

    # Il modulo: senza titolo non si salva, e dice perché.
    Invoke-Element (Find-Named 'Button' 'Nuovo lavoro')
    Wait-Name 'Dove può agire da solo' | Out-Null
    Assert-Named 'il modulo di un lavoro'
    Invoke-Element (Find-Named 'Button' 'Salva')
    Wait-Name 'Manca il titolo.' | Out-Null
    Save-Shot '2-modulo'
    Invoke-Element (Find-Named 'Button' 'Annulla')

    # Primo lavoro, con la pagina Browser nascosta sotto quella dei lavori.
    New-Work 'Finestre e file' 'Prova le finestre e i file del portale.' 'localhost'
    Invoke-Element (Find-Named 'Button' 'Salva')
    Wait-Like 'dove agisce da solo' 'Agisce da solo in: localhost*' | Out-Null
    Invoke-Element (Find-Named 'Button' 'Esegui adesso')
    Wait-Like 'il lavoro in corso' '«Finestre e file»*' | Out-Null
    Wait-Name 'localhost chiede' 90 | Out-Null        # la domanda della pagina arriva al medico
    Save-Shot '3-domanda'
    Invoke-Element (Find-Named 'Button' 'OK')
    Wait-Name 'Ho provato le finestre e i file.' | Out-Null
    Save-Shot '4-finito'
    Assert-Diary "Arrivata dopo l'attesa", 'La pagina avvisa: «La sessione scade tra 5 minuti.»', 'Pagina: Portale di prova', 'Glicemia 104 mg/dL',
        'Scaricato: ', 'Non scaricato: programma.exe', 'È un documento PDF', 'Il medico ha risposto sì', 'Visita chiusa'
    foreach ($file in 'documento.txt', 'referto.pdf') {
        if (-not (Test-Path (Join-Path $medHome "arrivo\$file"))) { throw "Il file scaricato non è nella cartella di arrivo: $file" }
    }
    if (Get-ChildItem $medHome -Recurse -Filter 'programma*') { throw 'Un programma è stato scaricato: MedAgent deve scaricare solo documenti' }

    # Secondo lavoro: da solo fino alla bozza, poi aspetta il medico. Intanto si guarda un'altra pagina.
    New-Work 'Richiesta esami' 'Salva la bozza della glicemia di Rossi Mario e poi invia la richiesta.' 'localhost'
    Invoke-Element (Find-Named 'Button' 'Salva')
    Invoke-Element (Wait-For 'il pulsante Esegui adesso' { Get-Tree | Where-Object { $_.Type -eq 'Button' -and $_.Name -eq 'Esegui adesso' -and $_.Enabled } | Select-Object -First 1 })
    Open-Page { $_.Name -eq 'Nuova chat' } 'Nuova chat'
    Wait-Name 'Un lavoro chiede il permesso di:' 90 | Out-Null
    Wait-Like "l'azione da decidere, nella barra in alto" 'Clic su pulsante «Invia richiesta»*' | Out-Null
    Find-Named 'Button' 'Vedi' | Out-Null
    Assert-Named 'la barra del permesso'
    Save-Shot '5-aspetta'
    Assert-Diary 'Bozza salvata: Glicemia 104 mg/dL'
    if ((Read-Diary).Contains('Richiesta inviata')) { throw 'La richiesta è partita senza il medico' }
    # Il permesso si dà dalla barra, restando nella chat.
    Invoke-Element (Find-Named 'Button' 'Consenti')
    Wait-For 'la barra del permesso chiusa' { -not (Get-Tree | Where-Object { $_.Name -eq 'Un lavoro chiede il permesso di:' }) } | Out-Null
    Wait-For 'la richiesta inviata' { (Read-Diary).Contains('Richiesta inviata: Glicemia 104 mg/dL') } 60 | Out-Null
    Save-Shot '6-consentito'
    Open-Page { $_.Name -eq 'Lavori' } 'Lavori'
    Wait-Name 'Bozza salvata e richiesta inviata per Rossi Mario.' | Out-Null
    Open-Page { $_.Name -eq 'Browser' } 'Browser'
    $address = (Find-Named 'Edit' 'Indirizzo della pagina').Element.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).Current.Value
    if ($address -ne "$site/index.html") { throw "Nella pagina Browser c'è '$address' invece della pagina usata dal lavoro" }
    Assert-Named 'la pagina Browser'
    Save-Shot '7-browser'

    # La chat chiede di aprire una pagina mentre il medico è nel Browser: consente dalla barra, senza tornare alla chat.
    Open-Page { $_.Name -eq 'Nuova chat' } 'Nuova chat'
    $edit = Wait-For 'la casella del messaggio' { Get-Tree | Where-Object { $_.Type -eq 'Edit' -and $_.Name -eq 'Messaggio' } | Select-Object -First 1 }
    $edit.Element.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue('Apri la pagina delle finestre.')
    Invoke-Element (Wait-For 'il pulsante Invia attivo' { Get-Tree | Where-Object { $_.Type -eq 'Button' -and $_.Name -eq 'Invia' -and $_.Enabled } | Select-Object -First 1 })
    Open-Page { $_.Name -eq 'Browser' } 'Browser'
    Wait-Name 'La chat chiede il permesso di:' 60 | Out-Null
    Wait-Like "l'azione della chat, nella barra in alto" "*$site/finestre.html*" | Out-Null
    Assert-Named 'la barra del permesso della chat'
    Save-Shot '7b-chat-chiede'
    Invoke-Element (Find-Named 'Button' 'Consenti')
    Wait-For 'la pagina aperta dalla chat' {
        (Find-Named 'Edit' 'Indirizzo della pagina').Element.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).Current.Value -eq "$site/finestre.html"
    } | Out-Null
    if (Get-Tree | Where-Object { $_.Name -eq 'La chat chiede il permesso di:' }) { throw 'La barra del permesso della chat è rimasta aperta' }
    Save-Shot '7c-chat-consentito'
    Open-Page { $_.Type -eq 'ListItem' -and $_.Name -eq 'Apri la pagina delle finestre.' } 'della conversazione'
    Wait-Like 'la risposta della chat' 'Ho aperto la pagina delle finestre.*' | Out-Null

    # Terzo lavoro: tutti i giorni, al prossimo minuto. Nessuno tocca niente.
    Open-Page { $_.Name -eq 'Lavori' } 'Lavori'
    New-Work 'Ogni giorno' 'Apri la pagina.' ''
    Select-Choice 'Quando parte' 'Ogni giorno'
    $due = (Get-Date).AddSeconds(75)
    Set-Time 'Ora' $due
    Save-Shot '8-orario'
    Invoke-Element (Find-Named 'Button' 'Salva')
    Wait-Like "l'orario salvato" "Ogni giorno alle $($due.ToString('HH:mm')). La prossima volta*" | Out-Null
    Wait-Like 'il lavoro partito da solo che aspetta il medico' 'Aprire nel browser https://example.com/*' 120 | Out-Null
    $late = [int]((Get-Date) - $due.Date.AddHours($due.Hour).AddMinutes($due.Minute)).TotalSeconds
    Save-Shot '9-partito-da-solo'
    Press-Keys 0x11, 0x12, 0x51          # Ctrl+Alt+Q, da qualunque programma
    Wait-Like 'il lavoro fermato' 'Fermato · *' 20 | Out-Null
    Save-Shot '10-fermato'

    Annotate 'notice' 'Lavori provati su Windows' "Tre lavori: browser nascosto, finestre, file, domanda della pagina, richiesta al medico prima dell'invio, partenza da solo $late secondi dopo l'ora, stop con il tasto globale."
    $code = 0
} catch {
    $why = $_.Exception.Message + ' (riga ' + $_.InvocationInfo.ScriptLineNumber + ')'
    $crash = Get-WinEvent -FilterHashtable @{ LogName = 'Application'; ProviderName = '.NET Runtime' } -MaxEvents 1 -ErrorAction SilentlyContinue
    if ($app.HasExited -and $crash) { $why += " -- " + $crash.Message }
    Annotate 'error' 'Prova dei lavori' $why
    Save-Shot 'errore'
    $code = 1
} finally {
    if (-not $app.HasExited) { $app.CloseMainWindow() | Out-Null; if (-not $app.WaitForExit(10000)) { Stop-Process -Id $app.Id -Force } }
    if (-not $engine.HasExited) { Stop-Process -Id $engine.Id -Force }
}
exit $code
