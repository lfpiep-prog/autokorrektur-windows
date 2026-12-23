# Richtet die Autokorrektur ein: lädt die Bestandteile, prüft Prüfsummen, baut das Programm, trägt den Autostart ein.
# Schon Vorhandenes wird übersprungen, eigene Wortlisten bleiben erhalten.
param(
    [string]$Ziel = (Join-Path $env:USERPROFILE 'Tools\Autokorrektur'),
    [string]$Downloads = (Join-Path $env:TEMP 'Autokorrektur-Downloads'),
    [switch]$OhneSatzzeichen,   # Satzzeichen-Modell (1,1 GB) weglassen
    [switch]$NurAufbauen        # weder Autostart noch Start
)
$ErrorActionPreference = 'Stop'
$tar = "$env:WINDIR\System32\tar.exe"; $curl = "$env:WINDIR\System32\curl.exe"
$hf = 'https://huggingface.co/1-800-BAD-CODE/xlm-roberta_punctuation_fullstop_truecase/resolve/main'
$dateien = @{
    lt     = @('LanguageTool-6.6.zip', 'https://languagetool.org/download/LanguageTool-6.6.zip', '53600506b399bb5ffe1e4c8dec794fd378212f14aaf38ccef9b6f89314d11631')
    java   = @('jre21.zip', 'https://github.com/adoptium/temurin21-binaries/releases/download/jdk-21.0.13.1%2B2/OpenJDK21U-jre_x64_windows_hotspot_21.0.13.1_2.zip', 'e15ee1e54a5a3b38027a09cedfa87bc3348d7dd3ce50866dd3d9671d7fffc6c1')
    node   = @('node.exe', 'https://nodejs.org/dist/v25.4.0/win-x64/node.exe', '39a867f03ecb065ac3e7944361c0fc2a22ec466fdff2dc3281a068a09bffe810')
    ortc   = @('onnxruntime-common-1.31.1.tgz', 'https://registry.npmjs.org/onnxruntime-common/-/onnxruntime-common-1.31.1.tgz', '17e9e760d890b66349f7957a47f8ac049aa2569740342aec30483539a17e0646e5dc602dcd62d1ecd835ecb77442d62d609ca8b4e1cf2733909f563a3cb663a6')
    ortn   = @('onnxruntime-node-1.31.1.tgz', 'https://registry.npmjs.org/onnxruntime-node/-/onnxruntime-node-1.31.1.tgz', '8a39d28216c31d559a4369c33e655c70f9421c8f241f5331d5a2786bfab344fd7a6c1715b3813712a6502990a48569dba8dd6db905b16a08a616d0e96cf61843')
    modell = @('model.onnx', "$hf/model.onnx", 'c43ca686dabc237c3b06be834b9423c07580fef7e2b1a6c09976f7d60caa5d89')
    sp     = @('sp.model', "$hf/sp.model", '7f944d0be93b275f62e1913fd409f378ddbba108e57fe4a9cb47e8c047f6bef1')
}

function Get-Datei($name) {
    $n, $url, $soll = $dateien[$name]; $f = Join-Path $Downloads $n
    $art = if ($soll.Length -eq 128) { 'SHA512' } else { 'SHA256' }
    if (-not (Test-Path $f) -or (Get-FileHash $f -Algorithm $art).Hash -ne $soll) {
        Write-Host "Lade $n ..."; & $curl -fL --retry 3 --progress-bar -o $f $url
        if ($LASTEXITCODE -ne 0) { throw "Download fehlgeschlagen: $url" }
        if ((Get-FileHash $f -Algorithm $art).Hash -ne $soll) { Remove-Item $f; throw "Prüfsumme stimmt nicht: $n" }
    }
    $f
}
function Expand-Nach($archiv, $ordner) {   # Archiv enthält genau einen Oberordner
    $tmp = "$ordner.neu"; if (Test-Path $tmp) { Remove-Item $tmp -Recurse -Force }
    New-Item -ItemType Directory -Force $tmp | Out-Null
    & $tar -xf $archiv -C $tmp; if ($LASTEXITCODE -ne 0) { throw "Entpacken fehlgeschlagen: $archiv" }
    Move-Item (Get-ChildItem $tmp -Directory | Select-Object -First 1).FullName $ordner; Remove-Item $tmp -Recurse -Force
}

New-Item -ItemType Directory -Force $Ziel, $Downloads, (Join-Path $Ziel 'Quelle'), (Join-Path $Ziel 'Satzzeichen') | Out-Null
$exe = Join-Path $Ziel 'Autokorrektur.exe'
Get-Process Autokorrektur -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $exe } | Stop-Process -Force
Start-Sleep 1

if (-not (Test-Path "$Ziel\LanguageTool")) { Expand-Nach (Get-Datei 'lt') "$Ziel\LanguageTool" }
if (-not (Test-Path "$Ziel\Java")) { Expand-Nach (Get-Datei 'java') "$Ziel\Java" }
if (-not $OhneSatzzeichen) {
    $z = "$Ziel\Satzzeichen"
    foreach ($d in @('node', 'node.exe'), @('modell', 'model.onnx'), @('sp', 'sp.model')) {
        if (-not (Test-Path "$z\$($d[1])")) { Copy-Item (Get-Datei $d[0]) "$z\$($d[1])" }
    }
    New-Item -ItemType Directory -Force "$z\node_modules" | Out-Null
    foreach ($d in @('ortc', 'onnxruntime-common'), @('ortn', 'onnxruntime-node')) {
        if (-not (Test-Path "$z\node_modules\$($d[1])")) { Expand-Nach (Get-Datei $d[0]) "$z\node_modules\$($d[1])" }
    }
    $bin = "$z\node_modules\onnxruntime-node\bin\napi-v6"   # andere Systeme werden nicht gebraucht
    foreach ($x in 'darwin', 'linux', 'win32\arm64') { if (Test-Path "$bin\$x") { Remove-Item "$bin\$x" -Recurse -Force } }
}

if ($PSScriptRoot -ne $Ziel) {
    Copy-Item "$PSScriptRoot\Quelle\*" "$Ziel\Quelle" -Force
    Copy-Item "$PSScriptRoot\Satzzeichen\*.js" "$Ziel\Satzzeichen" -Force
    Copy-Item "$PSScriptRoot\languagetool.properties" $Ziel -Force
    Get-ChildItem "$PSScriptRoot\Vorlagen" | Where-Object { -not (Test-Path (Join-Path $Ziel $_.Name)) } | Copy-Item -Destination $Ziel
}
& cmd /c "`"$Ziel\Quelle\Bauen.bat`""
if ($LASTEXITCODE -ne 0) { throw 'Bauen fehlgeschlagen' }

if ($NurAufbauen) { Write-Host "Fertig aufgebaut in $Ziel"; return }
$lnk = Join-Path ([Environment]::GetFolderPath('Startup')) 'Autokorrektur.lnk'
$s = (New-Object -ComObject WScript.Shell).CreateShortcut($lnk)
$s.TargetPath = $exe; $s.WorkingDirectory = $Ziel; $s.Save()
Start-Process $exe -WorkingDirectory $Ziel
Write-Host "Fertig. Das Symbol 'Ab' neben der Uhr wird nach etwa einer Minute grün."
Write-Host "Die Downloads in $Downloads kannst du löschen."
