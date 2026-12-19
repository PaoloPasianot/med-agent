# prova-modello.ps1: un lavoro con il modello vero. Crea il lavoro nella finestra di MedAgent, lo esegue e
# scrive che cosa è successo: il resoconto del modello, quante volte ha chiesto al medico, e che cosa è
# arrivato davvero nel gestionale di prova. Non dà un voto: un modello non risponde due volte uguale.
#
#     powershell -File tests\windows\prova-modello.ps1 -Exe <MedAgent.exe> -Python <python.exe> -Request "..." -OutDir <cartella>
#
# Il modello deve essere già acceso. Le pagine sono quelle di portale/, il programma è GestionaleDiProva.
# I lavori girano solo con il modello clinico: con -Model medgemma-2-e4b si controlla che restino bloccati.
# Alle richieste di conferma risponde No, salvo -Allow. Con -Daily il lavoro è «Ogni giorno», parte da solo
# dopo un minuto o due e nessuno preme Esegui adesso.
param(
    [Parameter(Mandatory = $true)][string]$Exe,
    [Parameter(Mandatory = $true)][string]$Request,
    [string]$Python = 'python',
    [string]$OutDir = (Join-Path $env:TEMP 'medagent-modello'),
    [string]$EngineHome = (Join-Path $env:USERPROFILE 'medagent'),
    [string]$Model = 'medgemma-2-26b',
    [string]$Sites = 'localhost',
    [string]$Programs = 'GestionaleDiProva',
    [int]$Port = 8474,
    [int]$Minutes = 10,
    [switch]$Daily,
    [switch]$Allow
)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'comune.ps1')

$medHome = Join-Path $OutDir 'casa'
if (Test-Path $medHome) { Remove-Item -Recurse -Force $medHome }
New-Item -ItemType Directory -Force -Path $medHome | Out-Null
Copy-Item (Join-Path $EngineHome 'medagent.json') $medHome
if ($Model) { [System.IO.File]::WriteAllText((Join-Path $medHome 'impostazioni.json'), "{ ""Model"": { ""ModelId"": ""$Model"" } }") }
$env:MEDAGENT_HOME = $medHome
$register = Join-Path $OutDir 'registro.txt'
if (Test-Path $register) { Remove-Item -Force $register }
$program = Join-Path $OutDir 'GestionaleDiProva.exe'
if (-not (Test-Path $program)) { & (Join-Path $PSScriptRoot 'gestionale-lavori.ps1') -OutFile $program }

function Set-Text([string]$name, [string]$text) {
    (Find-Named 'Edit' $name).Element.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue($text)
}

$pages = Start-Process $Python -ArgumentList '-m', 'http.server', $Port, '--bind', '127.0.0.1', '--directory', "`"$PSScriptRoot`"" -PassThru -WindowStyle Hidden
$target = Start-Process $program -ArgumentList "`"$register`"" -PassThru
$app = Start-Process $Exe -PassThru
try {
    Wait-For 'la finestra' { $app.MainWindowHandle -ne 0 } 60 | Out-Null
    Open-Page { $_.Name -eq 'Lavori' } 'Lavori'
    Invoke-Element (Find-Named 'Button' 'Nuovo lavoro')
    Wait-Name 'Dove può agire da solo' | Out-Null
    Set-Text 'Titolo' 'Prova'
    Set-Text 'Che cosa deve fare' $Request
    if ($Sites) { Set-Text 'Siti, uno per riga' $Sites }
    if ($Programs) { Set-Text 'Programmi, uno per riga' $Programs }
    if ($Daily) {
        Select-Choice 'Quando parte' 'Ogni giorno'
        $due = (Get-Date).AddSeconds(75)
        Set-Time 'Ora' $due
    }
    Invoke-Element (Find-Named 'Button' 'Salva')
    $button = Wait-For 'il pulsante Esegui adesso' { Get-Tree | Where-Object { $_.Type -eq 'Button' -and $_.Name -eq 'Esegui adesso' } | Select-Object -First 1 }
    $blocked = [bool](Get-Tree | Where-Object { $_.Name -like 'I lavori sono bloccati*' } | Select-Object -First 1)
    if ($blocked) { "BLOCCATO. Esegui adesso si può premere: $($button.Enabled)"; Save-Shot 'bloccato' }
    if ($blocked -and -not $Daily) { return }
    if ($Daily -and -not $blocked) {
        $due = $due.Date.AddHours($due.Hour).AddMinutes($due.Minute)
        Wait-For 'la partenza da solo' { Get-Tree | Where-Object { $_.Name -like '«Prova»: *' } | Select-Object -First 1 } 150 | Out-Null
        "Partito da solo $([int]((Get-Date) - $due).TotalSeconds) secondi dopo le $($due.ToString('HH:mm'))"
    } elseif (-not $blocked) {
        Invoke-Element (Wait-For 'il pulsante Esegui adesso' { Get-Tree | Where-Object { $_.Type -eq 'Button' -and $_.Name -eq 'Esegui adesso' -and $_.Enabled } | Select-Object -First 1 })
    }
    $limit = (Get-Date).AddMinutes($Minutes)
    $started = Get-Date
    $last = ''
    $asked = 0
    while ((Get-Date) -lt $limit) {
        Start-Sleep -Milliseconds 400
        $tree = @(Get-Tree)
        $waiting = $tree | Where-Object { $_.Name -eq 'Il lavoro è fermo: questa azione la decidi tu' }
        $header = $tree | Where-Object { $_.Name -match '^(Finito|Non riuscito|Fermato) · ' } | Select-Object -First 1
        $step = $tree | Where-Object { $_.Name -like '«Prova»: *' -or $_.Name -match '^(Clic|Doppio clic|Scrivere|Scegliere|Aprire|Premere|Far scorrere)' } | Select-Object -First 1
        if ($step -and $step.Name -ne $last) { $last = $step.Name; "$([int]((Get-Date) - $started).TotalSeconds)s  $last" }
        if ($waiting) {
            $asked++
            $answer = if ($Allow) { 'Consenti' } else { 'Nega' }
            "    CHIEDE AL MEDICO -> $answer"
            Save-Shot "chiede-$asked"
            Invoke-Element ($tree | Where-Object { $_.Type -eq 'Button' -and $_.Name -eq $answer } | Select-Object -First 1)
            Start-Sleep -Milliseconds 800
        }
        if ($header) { break }
    }
    # Il registro delle azioni sta chiuso sotto il resoconto: si apre per leggerlo.
    $log = Get-Tree | Where-Object { $_.Name -like 'Azioni fatte davvero*' } | Select-Object -First 1
    $expand = $null
    if ($log -and $log.Element.TryGetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern, [ref]$expand)) { $expand.Expand(); Start-Sleep -Milliseconds 600 }
    Save-Shot 'fine'
    '--- RISULTATO'
    $texts = @(Get-Tree | Where-Object { $_.Type -eq 'Text' } | ForEach-Object { $_.Name })
    $from = [array]::IndexOf($texts, 'Esecuzioni')
    $texts[($from + 1)..($texts.Count - 1)]
    '--- NEL GESTIONALE'
    if (Test-Path $register) { Get-Content $register -Encoding UTF8 } else { '(niente)' }
} finally {
    if (-not $app.HasExited) { $app.CloseMainWindow() | Out-Null; if (-not $app.WaitForExit(10000)) { Stop-Process -Id $app.Id -Force } }
    foreach ($process in $pages, $target) { if (-not $process.HasExited) { Stop-Process -Id $process.Id -Force } }
}
