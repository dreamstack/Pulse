$ErrorActionPreference='Stop'
$Root = Split-Path -Parent $PSScriptRoot
$env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
$env:DOTNET_CLI_HOME=Join-Path $Root 'artifacts/cli'
$env:NUGET_PACKAGES=Join-Path $Root 'artifacts/packages'
$env:DOTNET_NOLOGO='1'
if (Test-Path "$Root/artifacts/sdk/dotnet.exe") {
    $env:DOTNET_ROOT = Join-Path $Root 'artifacts/sdk'
    if (-not $env:PATH.StartsWith($env:DOTNET_ROOT)) { $env:PATH="$env:DOTNET_ROOT;$env:PATH" }
}
function Invoke-CheckedDotnet {
    & dotnet @args
    if ($LASTEXITCODE -ne 0) { throw "dotnet $($args[0]) failed with exit $LASTEXITCODE" }
}
