param([string]$Executable)
. "$PSScriptRoot/Env.ps1"
Push-Location $Root
$old=$env:PULSE_MEASURE
try {
    if(!$Executable){$Executable="$Root/artifacts/publish/win-x64/Pulse.exe"}
    $env:PULSE_MEASURE='1'
    $stamp=Get-Date -Format 'yyyyMMdd-HHmmss'
    $output=New-Item -ItemType Directory "artifacts/performance/$stamp" -Force
    & ./tests/Pulse.Ui.Tests/bin/Release/net10.0-windows/Pulse.Ui.Tests.exe live $Executable $output.FullName 2>&1 | Tee-Object -FilePath "$output/idle.log"
    if ($LASTEXITCODE -ne 0) {throw 'Performance runner failed'}
} finally { $env:PULSE_MEASURE=$old; Pop-Location }
