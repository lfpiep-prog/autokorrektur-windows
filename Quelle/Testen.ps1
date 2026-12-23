# Prüft die Testsätze ohne zu tippen. Nutzt laufende Dienste oder startet sie für den Test selbst.
param([string]$Ziel = (Join-Path $env:USERPROFILE 'Tools\Autokorrektur'))
function Test-Port($p) { try { $c = New-Object Net.Sockets.TcpClient('127.0.0.1', $p); $c.Close(); $true } catch { $false } }
$eigene = @()
if (-not (Test-Port 8931)) {
    $eigene += Start-Process "$Ziel\Java\bin\java.exe" '-Xmx1g -XX:+UseSerialGC -cp languagetool-server.jar org.languagetool.server.HTTPServer --port 8931 --config ../languagetool.properties' -WorkingDirectory "$Ziel\LanguageTool" -WindowStyle Hidden -PassThru
}
if (-not (Test-Port 8932) -and (Test-Path "$Ziel\Satzzeichen\node.exe")) {
    $eigene += Start-Process "$Ziel\Satzzeichen\node.exe" 'dienst.js' -WorkingDirectory "$Ziel\Satzzeichen" -WindowStyle Hidden -PassThru
}
for ($i = 0; $i -lt 60 -and -not ((Test-Port 8931) -and (Test-Port 8932)); $i++) { Start-Sleep 1 }
$aus = Join-Path $env:TEMP 'autokorrektur-test.txt'; if (Test-Path $aus) { Remove-Item $aus }
Start-Process "$Ziel\Autokorrektur.exe" "--satztest `"$PSScriptRoot\Testsaetze.txt`" `"$aus`"" -Wait
$eigene | Stop-Process -Force
if (-not (Test-Path $aus)) { Write-Host 'Kein Ergebnis, der Prüfdienst war vermutlich noch nicht bereit.'; exit 1 }
$t = Get-Content $aus -Encoding UTF8; $t | Select-String 'FALSCH' -Context 0, 2; $t[-1]
if ($t -match '^\W*FALSCH') { exit 1 }
