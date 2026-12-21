# prova-finestra.ps1: apre MedAgent su Windows e lo usa come farebbe un lettore di schermo,
# attraverso l'accessibilità di Windows (UI Automation). Controlla che la finestra mostri i
# controlli e i testi attesi, manda un messaggio (a modello spento: deve comparire l'avviso, non
# un errore), visita le pagine, mette un documento nella cartella di arrivo e salva un'immagine della finestra a ogni passo.
#
#     powershell -File tests\windows\prova-finestra.ps1 -Exe <MedAgent.exe> -OutDir <cartella>
#
# Su un PC dove MedAgent è già installato si aggiunge -Port <porta libera>: usa una cartella di prova dentro
# OutDir invece di quella vera, e non tocca il motore acceso. Se al PC sta lavorando qualcuno si aggiunge
# -SenzaMouse: salta il pezzo che muove davvero il mouse e batte i tasti (la scrittura nel gestionale di prova).
#
# Va lanciato con Windows PowerShell 5.1 (powershell.exe), che ha le librerie di UI Automation.
param(
    [Parameter(Mandatory = $true)][string]$Exe,
    [string]$OutDir = (Join-Path $env:TEMP 'medagent-finestra'),
    [string]$Python = 'python',
    [int]$Port = 0,
    [switch]$SenzaMouse
)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'comune.ps1')

$engine = $null; $target = $null; $document = $null
if ($Port) {
    $env:MEDAGENT_HOME = Join-Path $OutDir 'casa'
    if (Test-Path $env:MEDAGENT_HOME) { Remove-Item -Recurse -Force $env:MEDAGENT_HOME }
    New-Item -ItemType Directory -Force -Path $env:MEDAGENT_HOME | Out-Null
    [System.IO.File]::WriteAllText((Join-Path $env:MEDAGENT_HOME 'impostazioni.json'), "{ ""Model"": { ""Port"": $Port } }")
} else { $Port = 8000 }
# La guida si apre da sola solo al primo avvio (FR-250): dopo, la prova la apre dal menu.
$settingsFile = Join-Path $(if ($env:MEDAGENT_HOME) { $env:MEDAGENT_HOME } else { Join-Path $HOME 'medagent' }) 'impostazioni.json'
$guideSeen = (Test-Path $settingsFile) -and (Get-Content -Raw $settingsFile).Contains('"Guide"')
$app = Start-Process $Exe -PassThru
try {
    Wait-For 'la finestra' { $app.MainWindowHandle -ne 0 } 60 | Out-Null

    # 1. All'avvio: navigazione, chat vuota, avviso del modello spento. I testi vengono dalle risorse.
    # Al primo avvio la guida (FR-250): otto passi, e i pulsanti portano alle pagine.
    if ($guideSeen) { Open-Page { $_.Name -eq 'Guida' } 'Guida' }
    foreach ($name in 'Guida', '1. Fai una domanda', '8. Resta tutto su questo PC', 'Apri la chat', 'Apri le schede', 'Apri i lavori',
        'Apri il browser', 'Apri le richieste pronte', 'Apri le conversazioni', 'Apri le impostazioni') {
        Wait-Name $name | Out-Null
    }
    Assert-Named 'la guida'
    Save-Shot '0-guida'
    Invoke-Element (Find-Named 'Button' 'Apri la chat')
    Wait-Name 'Come posso aiutarti?' | Out-Null
    if (Get-Tree | Where-Object { $_.Name -eq '1. Fai una domanda' }) { throw 'Dopo «Apri la chat» la guida è ancora aperta' }
    if (-not (Get-Content -Raw $settingsFile).Contains('"Guide"')) { throw 'La guida vista non è stata salvata' }

    foreach ($name in 'Nuova chat', 'Lavori', 'Schede', 'Richieste pronte', 'Browser', 'Tutte le conversazioni', 'Guida', 'Impostazioni', 'Come posso aiutarti?',
        'Allega', 'Usa una richiesta pronta', 'Modello', 'Invia', 'Leggi un documento', 'Prepara una scheda', 'Programma un lavoro', 'Il modello è spento: per fare domande va avviato.') {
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
    foreach ($name in 'Modifica', 'Azioni sulla conversazione') { Wait-Name $name | Out-Null }
    # La conversazione appena cominciata è già nella barra laterale, con il suo titolo.
    $chat = { $_.Type -eq 'ListItem' -and $_.Name -eq 'prova della finestra' }
    Wait-For 'la conversazione nella barra laterale' { Get-Tree | Where-Object $chat | Select-Object -First 1 } | Out-Null
    Assert-Named 'la conversazione'
    Save-Shot '2-messaggio'

    # 3. Le altre pagine.
    Open-Page { $_.Name -eq 'Tutte le conversazioni' } 'Tutte le conversazioni'
    foreach ($name in 'Cerca nelle conversazioni', 'Oggi', 'Azioni su tutte le conversazioni') { Wait-Name $name | Out-Null }
    Assert-Named 'la pagina delle conversazioni'
    Save-Shot '3-conversazioni'
    # Rinominare, esportare e cancellare stanno nel menu della conversazione.
    Invoke-Element (Find-Named 'Button' 'Azioni sulla conversazione')
    foreach ($name in 'Rinomina', 'Esporta', 'Cancella') { Wait-Name $name | Out-Null }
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
    # Anche le voci della barra laterale sono voci di elenco: quella del documento comincia con il suo nome.
    $queued = Get-Tree | Where-Object { $_.Type -eq 'ListItem' -and $_.Name -like 'prova-schede.txt*' } | Select-Object -First 1
    if (-not $queued) { throw "Il documento è in coda ma l'elenco non ha voci per le tecnologie assistive. Nella finestra: $(Get-Visible)" }
    if ($queued.Name -ne 'prova-schede.txt: In attesa del modello') { throw "La voce dell'elenco si chiama '$($queued.Name)': una tecnologia assistiva deve leggere il nome del documento e a che punto è" }
    Invoke-Element $queued
    Wait-For 'la spiegazione dell''attesa' { Get-Tree | Where-Object { $_.Name -like 'Di solito uno o due minuti*' } | Select-Object -First 1 } | Out-Null
    Save-Shot '3b-schede'

    # Con un motore (finto) acceso il documento viene trascritto e la scheda si apre da sola.
    $engine = Start-Process $Python -ArgumentList "`"$(Join-Path $PSScriptRoot 'motore-finto.py')`"", $Port -PassThru -WindowStyle Hidden
    Wait-For 'la scheda pronta' { Get-Tree | Where-Object { $_.Type -eq 'ListItem' -and $_.Name -like 'prova-schede.txt: PROVA FINESTRA*' } | Select-Object -First 1 } 90 | Out-Null
    foreach ($name in 'Trascrizione automatica: da rileggere prima di usarla', 'Esami', 'Copia gli esami scelti', '1 voce da controllare per prima', 'Questo valore nel documento non c''è.', 'Scrivere nel gestionale', 'Il testo letto dal documento', 'Fatto: lascia il documento nella cartella') { Wait-Name $name | Out-Null }
    Wait-For 'il paziente della scheda' { Get-Tree | Where-Object { $_.Name -like 'PROVA FINESTRA,*' } | Select-Object -First 1 } | Out-Null
    $record = @(Get-Tree)
    $unnamed = @($record | Where-Object { $_.Type -in 'Button', 'Edit', 'ComboBox', 'List', 'CheckBox', 'ProgressBar' -and -not $_.Name })
    if ($unnamed.Count -gt 0) { throw "Nella scheda ci sono controlli senza nome per le tecnologie assistive: " + (($unnamed | ForEach-Object { "$($_.Type)#$($_.Id)" }) -join ', ') }
    $chosen = (Find-Named 'CheckBox' 'Scrivi Glicemia nel gestionale').Element.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Current.ToggleState
    $notChosen = (Find-Named 'CheckBox' 'Scrivi Colesterolo nel gestionale').Element.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Current.ToggleState
    if ("$chosen/$notChosen" -ne 'On/Off') { throw "Di partenza va scelto solo l'esame ritrovato nel documento: Glicemia $chosen, Colesterolo $notChosen" }
    Save-Shot '3c-scheda'

    # Correggere un valore scrivendoci sopra: resta quello letto e il dubbio sparisce.
    $result = Find-Named 'Edit' 'Risultato di Colesterolo'
    $result.Element.SetFocus()
    $result.Element.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue('195')
    (Find-Named 'Button' 'Copia gli esami scelti').Element.SetFocus()
    Wait-Name 'letto: 245' | Out-Null
    Wait-For 'la voce corretta tolta dai dubbi' { -not (Get-Tree | Where-Object { $_.Name -eq '1 voce da controllare per prima' }) } | Out-Null

    # La scrittura guidata: senza la conferma del paziente non parte.
    $start = Find-Named 'Button' 'Inizia a scrivere'
    Invoke-Element $start
    Wait-For 'il rifiuto senza conferma del paziente' { Get-Tree | Where-Object { $_.Name -like 'Prima conferma di aver controllato*' } | Select-Object -First 1 } | Out-Null
    (Find-Named 'CheckBox' 'Ho controllato: nel gestionale è aperto questo paziente').Element.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Toggle()
    Invoke-Element (Find-Named 'Button' 'Inizia a scrivere')
    Wait-For 'la scrittura pronta' { Get-Tree | Where-Object { $_.Name -like 'Pronto: metti il cursore*' } | Select-Object -First 1 } | Out-Null
    $hotkeys = Get-Tree | Where-Object { $_.Name -like 'Windows non concede*' } | Select-Object -First 1
    if ($hotkeys) { throw "I tasti globali non sono stati concessi: $($hotkeys.Name)" }

    if (-not $SenzaMouse) {
        # Un "gestionale" di prova: un'altra finestra, di un altro programma, con una casella che la riempie.
        $received = Join-Path $OutDir 'gestionale-finto.txt'
        if (Test-Path $received) { Remove-Item -Force $received }
        $target = Start-Process powershell -ArgumentList '-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', "`"$(Join-Path $PSScriptRoot 'gestionale-finto.ps1')`"", '-OutFile', "`"$received`"" -PassThru
        $window = $null
        for ($i = 0; $i -lt 60 -and -not $window; $i++) {
            Start-Sleep -Milliseconds 500
            $window = $Automation::RootElement.FindAll([System.Windows.Automation.TreeScope]::Children, [System.Windows.Automation.Condition]::TrueCondition) |
                Where-Object { $_.Current.Name -eq 'Gestionale di prova - Prova Finestra' } | Select-Object -First 1
        }
        if (-not $window) { throw "La finestra del gestionale di prova non si è aperta (processo chiuso: $($target.HasExited))" }
        Start-Sleep -Seconds 1
        Click-Element $window                 # al centro: la casella prende il cursore e la finestra il primo piano
        Start-Sleep -Milliseconds 500
        Press-Keys 0x11, 0x12, 0x56          # Ctrl+Alt+V, come lo preme il medico
        $typed = ''
        for ($i = 0; $i -lt 20 -and $typed -ne '92'; $i++) {
            Start-Sleep -Milliseconds 500
            if (Test-Path $received) { $typed = [System.IO.File]::ReadAllText($received) }
        }
        $said = (Get-Tree | Where-Object { $_.Name -like 'Scritto:*' -or $_.Name -like 'Scrive in*' -or $_.Name -like '*cursore*' -or $_.Name -like '*rifiutat*' } | ForEach-Object { $_.Name }) -join ' | '
        if ($typed -ne '92') { throw "Nel gestionale di prova è arrivato '$typed' invece di '92'. MedAgent dice: $said" }
        Wait-For 'la conferma del valore scritto' { Get-Tree | Where-Object { $_.Name -like 'Scritto: Glicemia = 92*' } | Select-Object -First 1 } | Out-Null
        $where = Wait-For 'il programma di destinazione' { Get-Tree | Where-Object { $_.Name -like 'Scrive in *' } | Select-Object -First 1 }
        if ($where.Name -notlike '*Il titolo della finestra contiene il nome del paziente.') { throw "Il titolo del gestionale di prova contiene il nome del paziente, ma MedAgent dice: $($where.Name)" }
        Save-Shot '3d-scrittura'
        Annotate 'notice' 'Scheda e scrittura guidata provate su Windows' "Documento trascritto (motore finto), scheda aperta, valore corretto a mano, tasto globale: nel gestionale di prova è arrivato '$typed'. $($where.Name)"
        Stop-Process -Id $target.Id -Force
        $target = $null
    }

    # Fatto: chiede conferma, poi scheda e documento spariscono.
    Invoke-Element (Find-Named 'Button' 'Fatto: cancella scheda e documento')
    Wait-Name 'Cancellare scheda e documento?' | Out-Null
    Invoke-Element (Find-Named 'Button' 'Cancella')
    Wait-Name 'Nessun documento in attesa.' | Out-Null
    if (Test-Path $document) { throw "Il documento doveva essere cancellato dalla cartella di arrivo: $document" }
    Stop-Process -Id $engine.Id -Force
    $engine = $null
    Open-Page { $_.Name -eq 'Richieste pronte' } 'Richieste pronte'
    Wait-For 'la pagina delle richieste pronte' { Get-Tree | Where-Object { $_.Name -like 'Nessuna richiesta pronta*' } | Select-Object -First 1 } | Out-Null
    Wait-Name 'Nuova richiesta pronta' | Out-Null
    Save-Shot '4-richieste-pronte'
    Open-Page { $_.Id -eq 'SettingsItem' -or $_.Name -in 'Impostazioni', 'Settings' } 'Impostazioni'
    foreach ($name in 'Modello', 'Il modello è spento.', 'Avvia', 'Permessi', 'Scelte salvate con «Consenti sempre»', 'Che cosa può usare', 'Pagine web', 'Altri programmi, con mouse e tastiera',
        'Elenco delle cose da fare', 'Leggi un documento', 'Esegui un comando', 'Avanzate') { Wait-Name $name | Out-Null }
    Assert-Named 'le impostazioni'
    Save-Shot '5-impostazioni'
    Open-Expander 'Skill: istruzioni pronte per compiti precisi'
    Open-Expander "Estensioni: altri strumenti per l'agente"
    foreach ($name in 'Nessuna skill installata.', 'Apri la cartella delle skill', 'Salva') { Wait-Name $name | Out-Null }
    # Dalla barra laterale si torna alla conversazione di prima.
    Open-Page $chat 'della conversazione'
    Wait-For "l'avviso della conversazione riaperta" { Get-Tree | Where-Object { $_.Name -like '*modello non risponde*' } | Select-Object -First 1 } | Out-Null

    $app.Refresh()
    Annotate 'notice' 'Finestra provata su Windows' "Avvio, messaggio, cinque pagine, una scheda dalla cartella di arrivo al gestionale di prova: tutto trovato. Elementi: $($tree.Count) ($frameworks). Tipi: $types. Avviso: $($notice.Name). $([int]($app.WorkingSet64 / 1MB)) MB."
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
    foreach ($process in $engine, $target) { if ($process -and -not $process.HasExited) { Stop-Process -Id $process.Id -Force } }
    if ($document -and (Test-Path $document)) { Remove-Item -Force $document }
    if (-not $app.HasExited) { Stop-Process -Id $app.Id -Force }
}
exit $code
