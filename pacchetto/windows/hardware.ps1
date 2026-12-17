# hardware.ps1: le due cose del PC che hardware.py non può chiedere a Windows senza PowerShell,
# cioè i moduli di RAM (quanti, quanto grandi, a che velocità) e le NPU. Stampa un oggetto JSON
# in UTF-8. Non modifica niente, non usa la rete, non serve essere amministratore; una domanda
# che Windows non sa rispondere lascia la sua voce vuota. Windows PowerShell 5.1 (Windows 10 e 11).
$ErrorActionPreference = 'SilentlyContinue'
[Console]::OutputEncoding = New-Object System.Text.UTF8Encoding $false

$moduli = @(Get-CimInstance Win32_PhysicalMemory | ForEach-Object {
    [ordered]@{ byte = [string]$_.Capacity; mhz = [int]$_.ConfiguredClockSpeed; mhz_max = [int]$_.Speed
                tipo = [int]$_.SMBIOSMemoryType; posto = [string]$_.DeviceLocator }
})
# Una NPU è un dispositivo della classe ComputeAccelerator (Windows 11 24H2); prima di allora
# compare con il suo nome tra i dispositivi di sistema.
$filtro = "PNPClass='ComputeAccelerator' OR Name LIKE '%AI Boost%' OR Name LIKE '%NPU%' OR Name LIKE '%Neural Process%'"
# (il filtro non distingue le maiuscole e prende anche "Input": la parola intera la controlla -cmatch)
$npu = @(Get-CimInstance Win32_PnPEntity -Filter $filtro |
    Where-Object { $_.Status -eq 'OK' -and ($_.PNPClass -eq 'ComputeAccelerator' -or $_.Name -cmatch '\bNPU\b' -or $_.Name -match 'AI Boost|Neural Process') } |
    ForEach-Object { [string]$_.Name } | Sort-Object -Unique)

ConvertTo-Json -Compress -Depth 4 ([ordered]@{ moduli = $moduli; npu = $npu })
