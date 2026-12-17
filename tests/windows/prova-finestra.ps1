# prova-finestra.ps1: apre MedAgent su Windows e lo usa come farebbe un lettore di schermo,
# attraverso l'accessibilità di Windows (UI Automation). Controlla che la finestra mostri i
# controlli e i testi attesi, manda un messaggio (a modello spento: deve comparire l'avviso, non
# un errore), visita le pagine, mette un documento nella cartella di arrivo e salva un'immagine della finestra a ogni passo.
#
#     powershell -File tests\windows\prova-finestra.ps1 -Exe <MedAgent.exe> -OutDir <cartella>
#
# Va lanciato con Windows PowerShell 5.1 (powershell.exe), che ha le librerie di UI Automation.
param(
    [Parameter(Mandatory = $true)][string]$Exe,
    [string]$OutDir = (Join-Path $env:TEMP 'medagent-finestra')
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes
Add-Type -AssemblyName System.Drawing
$Automation = [System.Windows.Automation.AutomationElement]
New-Item -ItemType Directory -Force -Path $OutDir | Out-Null

# Un'annotazione di GitHub Actions; fuori da GitHub è una riga qualunque.
function Annotate([string]$kind, [string]$title, [string]$text) {
    $line = $text -replace '\s+', ' '
    if ($line.Length -gt 1800) { $line = $line.Substring(0, 1800) + '…' }
    Write-Host "::$kind title=$title::$line"
}

function Get-Tree {
    # Mentre la finestra si compone la lettura dell'albero può fallire: si riprova.
    for ($attempt = 0; $attempt -lt 6; $attempt++) {
        try {
            $root = $Automation::FromHandle($script:app.MainWindowHandle)
            $all = $root.FindAll([System.Windows.Automation.TreeScope]::Descendants, [System.Windows.Automation.Condition]::TrueCondition)
            $items = foreach ($element in $all) {
                try {
                    [pscustomobject]@{
                        Element   = $element
                        Type      = $element.Current.ControlType.ProgrammaticName -replace 'ControlType\.', ''
                        Name      = $element.Current.Name
                        Id        = $element.Current.AutomationId
                        Framework = $element.Current.FrameworkId
                        Enabled   = $element.Current.IsEnabled
                    }
                } catch { }   # un elemento sparito mentre lo si leggeva
            }
            return $items
        } catch { Start-Sleep -Milliseconds 400 }
    }
}

function Get-Visible { (Get-Tree | Where-Object { $_.Name } | ForEach-Object { "$($_.Type):$($_.Name)" } | Select-Object -Unique) -join ' | ' }

function Wait-For([string]$what, [scriptblock]$test, [int]$seconds = 30) {
    for ($i = 0; $i -lt $seconds * 2; $i++) {
        $script:app.Refresh()
        if ($script:app.HasExited) { throw "L'applicazione si è chiusa mentre aspettavo: $what" }
        $found = & $test
        if ($found) { return $found }
        Start-Sleep -Milliseconds 500
    }
    throw "Non trovato dopo $seconds secondi: $what. Nella finestra: $(Get-Visible)"
}

function Wait-Name([string]$name, [int]$seconds = 30) {
    Wait-For "'$name'" { Get-Tree | Where-Object { $_.Name -eq $name } | Select-Object -First 1 } $seconds
}

# Sceglie una voce del menu o preme un pulsante, come fa una tecnologia assistiva.
function Invoke-Element($item) {
    $pattern = $null
    if ($item.Element.TryGetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern, [ref]$pattern)) { $pattern.Select(); return }
    if ($item.Element.TryGetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern, [ref]$pattern)) { $pattern.Invoke(); return }
    throw "'$($item.Name)' non si può né scegliere né premere"
}

function Open-Page([scriptblock]$match, [string]$what) {
    $item = Wait-For "la voce di menu $what" {
        Get-Tree | Where-Object $match | Where-Object {
            $p = $null
            $_.Element.TryGetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern, [ref]$p) -or
            $_.Element.TryGetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern, [ref]$p)
        } | Select-Object -First 1
    }
    Invoke-Element $item
}

function Save-Shot([string]$name) {
    try {
        $r = $Automation::FromHandle($script:app.MainWindowHandle).Current.BoundingRectangle
        $bitmap = New-Object System.Drawing.Bitmap ([int]$r.Width), ([int]$r.Height)
        $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
        $graphics.CopyFromScreen([int]$r.X, [int]$r.Y, 0, 0, $bitmap.Size)
        $bitmap.Save((Join-Path $OutDir "$name.png"))
        $graphics.Dispose(); $bitmap.Dispose()
    } catch { Write-Host "Immagine $name non salvata: $($_.Exception.Message)" }
}

$app = Start-Process $Exe -PassThru
try {
    Wait-For 'la finestra' { $app.MainWindowHandle -ne 0 } 60 | Out-Null

    # 1. All'avvio: navigazione, chat vuota, avviso del modello spento. I testi vengono dalle risorse.
    foreach ($name in 'Chat', 'Schede', 'Cronologia', 'Ricette', 'Impostazioni', 'Nuova chat', 'Riassumi', 'Rifai', 'Modifica', 'Allega', 'Invia', 'Come posso aiutarti?', 'Il modello è spento') {
        Wait-Name $name 60 | Out-Null
    }
    $tree = @(Get-Tree)
    $frameworks = ($tree | Group-Object Framework | ForEach-Object { "$($_.Name)=$($_.Count)" }) -join ', '
    $types = ($tree | Group-Object Type | Sort-Object Count -Descending | ForEach-Object { "$($_.Name)=$($_.Count)" }) -join ', '
    $unnamed = @($tree | Where-Object { $_.Type -in 'Button', 'Edit', 'ComboBox', 'List', 'ProgressBar' -and -not $_.Name })
    if ($unnamed.Count -gt 0) { throw "Controlli senza nome per le tecnologie assistive: " + (($unnamed | ForEach-Object { "$($_.Type)#$($_.Id)" }) -join ', ') }
    Save-Shot '1-avvio'

    # 2. Un messaggio a modello spento: compare nella conversazione, poi l'avviso; l'applicazione resta aperta.
    $edit = Wait-For 'la casella del messaggio' { Get-Tree | Where-Object { $_.Type -eq 'Edit' } | Select-Object -First 1 }
    if ($edit.Name -ne 'Messaggio') { throw "La casella del messaggio si chiama '$($edit.Name)' invece di 'Messaggio'" }
    $edit.Element.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue('prova della finestra')
    $send = Wait-For 'il pulsante Invia attivo' { Get-Tree | Where-Object { $_.Type -eq 'Button' -and $_.Name -eq 'Invia' -and $_.Enabled } | Select-Object -First 1 }
    Invoke-Element $send
    Wait-Name 'prova della finestra' | Out-Null
    $notice = Wait-For "l'avviso che il modello non risponde" { Get-Tree | Where-Object { $_.Name -like '*modello non risponde*' } | Select-Object -First 1 } 90
    Save-Shot '2-messaggio'

    # 3. Le altre pagine.
    Open-Page { $_.Name -eq 'Cronologia' } 'Cronologia'
    Wait-Name 'Cancella tutto' | Out-Null
    Wait-Name 'Rinomina' | Out-Null          # la conversazione appena fatta è stata salvata
    Wait-Name 'Esporta' | Out-Null
    Wait-Name 'Cerca nelle conversazioni' | Out-Null
    Save-Shot '3-cronologia'
    # Le schede: la pagina, e un documento salvato nella cartella di arrivo che entra in coda da solo.
    Open-Page { $_.Name -eq 'Schede' } 'Schede'
    foreach ($name in 'Aggiungi documenti', 'Apri la cartella di arrivo', 'Nessun documento in attesa.', 'Dal documento alla scheda') { Wait-Name $name | Out-Null }
    $medHome = if ($env:MEDAGENT_HOME) { $env:MEDAGENT_HOME } else { Join-Path $env:USERPROFILE 'medagent' }
    $inbox = Join-Path $medHome 'arrivo'
    if (-not (Test-Path $inbox)) { throw "La cartella di arrivo non è stata creata: $inbox" }
    $document = Join-Path $inbox 'prova-schede.txt'
    Set-Content -Path $document -Value 'Paziente: PROVA FINESTRA', 'Glicemia 92 mg/dL 70 - 100' -Encoding UTF8
    Wait-For 'il documento nella coda delle schede' { Get-Tree | Where-Object { $_.Type -eq 'Text' -and $_.Name -eq 'prova-schede.txt' } | Select-Object -First 1 } 40 | Out-Null
    Wait-Name 'In attesa del modello' | Out-Null      # a modello spento il documento aspetta, non va in errore
    # Anche le voci del menu sono voci di elenco: quella del documento è l'altra.
    $menu = 'Chat', 'Schede', 'Cronologia', 'Ricette', 'Impostazioni', 'Settings'
    $queued = Get-Tree | Where-Object { $_.Type -eq 'ListItem' -and $_.Name -notin $menu } | Select-Object -First 1
    if (-not $queued) { throw "Il documento è in coda ma l'elenco non ha voci per le tecnologie assistive. Nella finestra: $(Get-Visible)" }
    if ($queued.Name -ne 'prova-schede.txt: In attesa del modello') { throw "La voce dell'elenco si chiama '$($queued.Name)': una tecnologia assistiva deve leggere il nome del documento e a che punto è" }
    Invoke-Element $queued
    Wait-For 'la spiegazione dell''attesa' { Get-Tree | Where-Object { $_.Name -like 'Di solito uno o due minuti*' } | Select-Object -First 1 } | Out-Null
    Save-Shot '3b-schede'
    Remove-Item -Force $document
    Open-Page { $_.Name -eq 'Ricette' } 'Ricette'
    Wait-For 'la pagina delle ricette' { Get-Tree | Where-Object { $_.Name -like 'Nessuna ricetta*' } | Select-Object -First 1 } | Out-Null
    Wait-Name 'Nuova ricetta' | Out-Null
    Save-Shot '4-ricette'
    Open-Page { $_.Id -eq 'SettingsItem' -or $_.Name -in 'Impostazioni', 'Settings' } 'Impostazioni'
    foreach ($name in 'Permessi', 'Scelte salvate', 'Strumenti', 'Leggi un documento', 'Esegui un comando', 'Il modello è spento.', 'Ferma', 'Controllo del desktop', 'Estensioni', 'Salva') { Wait-Name $name | Out-Null }
    Save-Shot '5-impostazioni'
    Open-Page { $_.Name -eq 'Chat' } 'Chat'
    Wait-Name 'prova della finestra' | Out-Null

    $app.Refresh()
    Annotate 'notice' 'Finestra provata su Windows' "Avvio, messaggio, cinque pagine, un documento in coda: tutto trovato. Elementi: $($tree.Count) ($frameworks). Tipi: $types. Avviso: $($notice.Name). $([int]($app.WorkingSet64 / 1MB)) MB."
    Annotate 'notice' 'Testi nella finestra all''avvio' (($tree | Where-Object { $_.Name } | ForEach-Object { "$($_.Type):$($_.Name)" } | Select-Object -Unique) -join ' | ')
    $code = 0
} catch {
    $why = $_.Exception.Message
    $crash = Get-WinEvent -FilterHashtable @{ LogName = 'Application'; ProviderName = '.NET Runtime' } -MaxEvents 1 -ErrorAction SilentlyContinue
    if ($app.HasExited -and $crash) { $why += " -- " + $crash.Message }
    Annotate 'error' 'Prova della finestra' $why
    Save-Shot 'errore'
    $code = 1
} finally {
    if (-not $app.HasExited) { Stop-Process -Id $app.Id -Force }
}
exit $code
