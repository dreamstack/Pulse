param([ValidateSet('win-x64')][string]$Runtime='win-x64')
. "$PSScriptRoot/Env.ps1"
Push-Location $Root
try {
    $package="$Root/artifacts/publish/$Runtime"
    $archive="$Root/artifacts/release/Pulse-$Runtime.zip"
    $digest=(Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash
    if($digest -ne ((Get-Content "$archive.sha256" -Raw).Trim().Split(' ')[0])){throw 'Archive checksum mismatch'}
    if(Get-Process -Name Pulse -ErrorAction SilentlyContinue){throw 'Exit Pulse first to isolate the launch test.'}
    $stamp=Get-Date -Format 'yyyyMMdd-HHmmss-fff'
    $run=New-Item -ItemType Directory "artifacts/verification/$stamp" -Force
    $extract=Join-Path $run.FullName 'Portable Pulse'
    $manifest=Get-Content -LiteralPath "$package/manifest.json" -Raw | ConvertFrom-Json
    $manifestHash=(Get-FileHash -LiteralPath "$package/manifest.json").Hash
    $zip=[IO.Compression.ZipFile]::OpenRead($archive)
    try {
        if ($zip.Entries.Count -ne $manifest.Count+1){throw 'Archive entry count differs'}
        foreach ($entry in $zip.Entries){
            if ($entry.FullName -match '(^/|\.\.|:|\\|\.cs$|\.pdb$|\.log$|\.pfx$|fixture|\.Tests\.|testhost|\.env$|settings.json|\.png$)'){throw 'Unexpected archive entry'}
        }
    } finally {$zip.Dispose()}
    [IO.Compression.ZipFile]::ExtractToDirectory($archive,$extract)
    foreach ($dir in $package,$extract){
        if ((Get-FileHash -LiteralPath "$dir/manifest.json").Hash -ne $manifestHash){throw 'Changed manifest'}
        if ((Get-ChildItem -LiteralPath $dir -File -Recurse).Count -ne $manifest.Count+1){throw 'Unexpected payload file'}
        foreach ($file in $manifest) {
            if($file.name -match '(^/|\.\.|:|\\)'){throw 'Unsafe manifest path'}
            $item=Get-Item -LiteralPath "$dir/$($file.name)"
            if($item.Length -ne $file.bytes -or (Get-FileHash -LiteralPath $item.FullName).Hash -ne $file.sha256){throw "Changed $($file.name)"}
        }
        foreach($name in 'Pulse.exe','Pulse.dll','coreclr.dll','hostfxr.dll','PresentationFramework.dll','Read me.txt','Runtime-notices.txt','Desktop-license.txt'){
            if (!(Test-Path -LiteralPath "$dir/$name")){throw "Missing $name"}
        }
        foreach($dll in Get-ChildItem -LiteralPath $dir -Filter 'Pulse*.dll'){
            $content=[IO.File]::ReadAllBytes($dll.FullName)
            foreach($encoding in [Text.Encoding]::ASCII,[Text.Encoding]::Unicode){
                $str=$encoding.GetString($content)
                if($str.Contains($env:USERPROFILE,[StringComparison]::OrdinalIgnoreCase) -or $str.Contains($Root,[StringComparison]::OrdinalIgnoreCase) -or $str -match 'dashboard.json|studio-llm.gguf|adapter-A|BEGIN PRIVATE KEY'){throw 'Private or fixture content detected'}
            }
        }
    }
    $signature=(Get-AuthenticodeSignature -LiteralPath "$package/Pulse.exe").Status
    "Manifest $manifestHash, $($manifest.Count) files, package and extracted copy match. Archive SHA-256 $digest. Signature $signature." | Tee-Object "$run/verification.log"
    foreach($case in 'publication','extracted'){
        $dir=if ($case -eq 'publication'){$package}else{$extract}
        $mode=if($case -eq 'extracted'){'sign-in'}else{'live'}
        & ./tests/Pulse.Ui.Tests/bin/Release/net10.0-windows/Pulse.Ui.Tests.exe $mode "$dir/Pulse.exe" $run.FullName 2>&1 | Tee-Object "$run/$case.log"
        if($LASTEXITCODE -ne 0){throw "Launch failed for $case"}
        if(!(Select-String -Quiet -Path "$run/$case.log" -SimpleMatch 'PASS clean exit')){throw "Missing exit evidence for $case"}
    }
    $stamp | Set-Content artifacts/verification/latest.txt
    $cases=(Get-Content tests/fixtures/acceptance.json -Raw|ConvertFrom-Json).cases
    $reportPath='artifacts/ACCEPTANCE.md'
    $report=if(Test-Path $reportPath){Get-Content $reportPath -Raw}else{''}
    $pending=@()
    foreach($case in $cases){
        $match=[regex]::Matches($report,"(?m)^\| $($case.id) \| (PASS|FAIL|BLOCKED|NOT RUN) \|")
        if($match.Count -ne 1 -or $match[0].Groups[1].Value -ne 'PASS'){$pending+=$case.id}
    }
    if($report -notmatch $digest){$pending+='report checksum'}
    $latest=(Get-Content artifacts/test-results/latest.txt -Raw).Trim()
    foreach($suite in 'Unit','Windows','UI'){
        $log=Get-Content "artifacts/test-results/$latest/$suite.log" -Raw
        if($log -notmatch 'Failed 0 Blocked 0' -or $log -notmatch 'exit 0' -or $report -notmatch $latest){$pending+="$suite evidence"}
    }
    if($pending.Count){
        "INCOMPLETE. Outstanding checks $pending" | Tee-Object "$run/verification.log" -Append
        exit 2
    }
    "PASS. All $($cases.Count) checks verified." | Tee-Object "$run/verification.log" -Append
} finally {Pop-Location}
