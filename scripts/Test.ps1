param([ValidateSet('All','Unit','Windows','UI')][string]$Suite='All',
      [ValidateSet('Debug','Release')][string]$Configuration='Release')
. "$PSScriptRoot/Env.ps1"
$originalTemp=$env:TEMP; $originalTmp=$env:TMP; $originalOut=$env:PULSE_TEST_OUTPUT
Push-Location $Root
try {
    $stamp=Get-Date -Format 'yyyyMMdd-HHmmss-fff'
    $out=New-Item -ItemType Directory -Force "artifacts/test-results/$stamp"
    $env:PULSE_TEST_OUTPUT=$out.FullName
    $env:TEMP=(New-Item -ItemType Directory -Force "$out/owned").FullName
    $env:TMP=$env:TEMP
    $failures=@()
    foreach ($name in @('Unit','Windows','UI')){
        if ($Suite -notin 'All',$name){continue}
        $kind=@{Unit='Core';Windows='Windows';UI='Ui'}[$name]
        $framework=if ($name -eq 'Unit'){'net10.0'}else{'net10.0-windows'}
        $dll="tests/Pulse.$kind.Tests/bin/$Configuration/$framework/Pulse.$kind.Tests.dll"
        if (!(Test-Path $dll)){throw "Missing $dll. Run Build.ps1 first."}
        # Use the UI apphost so the test windows have Pulse's per-monitor DPI manifest.
        if($name -eq 'UI'){
            $hostExe=[IO.Path]::ChangeExtension($dll,'.exe')
            if(!(Test-Path -LiteralPath $hostExe)){throw 'Missing UI test apphost. Run Build.ps1 first.'}
            & $hostExe 2>&1 | Tee-Object -FilePath "$out/$name.log"
        } else {
            & dotnet $dll 2>&1 | Tee-Object -FilePath "$out/$name.log"
        }
        $code=$LASTEXITCODE
        "exit $code" | Add-Content "$out/$name.log"
        if ($code -ne 0){$failures+=$name}
        if ($name -eq "UI" -and (Test-Path "$out/screenshots")){
            New-Item -Force -ItemType Directory "artifacts/screenshots" | Out-Null
            Copy-Item -Recurse "$out/screenshots" "artifacts/screenshots/$stamp"
        }
    }
    if($Suite -eq 'All'){$stamp | Set-Content artifacts/test-results/latest.txt}
    if ($failures.Count){throw "Failed suites $failures"}
} finally { $env:TEMP=$originalTemp; $env:TMP=$originalTmp; $env:PULSE_TEST_OUTPUT=$originalOut; Pop-Location }


