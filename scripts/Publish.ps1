param([ValidateSet('win-x64')][string]$Runtime='win-x64')
. "$PSScriptRoot/Env.ps1"
Push-Location $Root
try {
    $stamp=Get-Date -Format 'yyyyMMdd-HHmmss-fff'
    $build=New-Item -ItemType Directory "artifacts/staging/$stamp" -Force
    $out=New-Item -ItemType Directory "$build/package"
    $dest=New-Item -ItemType Directory artifacts/publish -Force
    $release=New-Item -ItemType Directory artifacts/release -Force
    Invoke-CheckedDotnet publish src/Pulse.App/Pulse.App.csproj -c Release -r $Runtime '--self-contained' true '--no-restore' '-p:PublishTrimmed=false' '-p:UseSharedCompilation=false' '-m:1' -o $out.FullName
    $config=Get-Content -Raw "$out/Pulse.runtimeconfig.json" | ConvertFrom-Json
    $version=($config.runtimeOptions.includedFrameworks | Where-Object name -eq 'Microsoft.NETCore.App').version
    if($version -notlike '10.0.*'){throw 'Self-contained .NET 10 runtime absent'}
    $runtimePack="$env:NUGET_PACKAGES/microsoft.netcore.app.runtime.win-x64/$version"
    Copy-Item -LiteralPath "$runtimePack/LICENSE.TXT" -Destination "$out/Runtime-license.txt"
    Copy-Item -LiteralPath "$runtimePack/THIRD-PARTY-NOTICES.TXT" -Destination "$out/Runtime-notices.txt"
    Copy-Item -LiteralPath "$env:NUGET_PACKAGES/microsoft.windowsdesktop.app.runtime.win-x64/$version/LICENSE" -Destination "$out/Desktop-license.txt"
    Copy-Item -LiteralPath "$PSScriptRoot/Portable.txt" -Destination "$out/Read me.txt"
    Copy-Item -LiteralPath "$Root/LICENSE" -Destination "$out/Pulse-license.txt"
    $files=Get-ChildItem -LiteralPath $out -Recurse -File
    if($files | Where-Object {$_.Name -match '(?i)TestHost|\.Tests\.|fixtures|\.pdb$|\.cs$|\.png$|\.pfx$|\.log$|settings.json'}){ throw 'Development or profile file in package' }
    $manifest=foreach($file in $files){
        $relative=[IO.Path]::GetRelativePath($out.FullName,$file.FullName).Replace('\','/')
        [ordered]@{name=$relative; bytes=$file.Length; sha256=(Get-FileHash -LiteralPath $file.FullName).Hash}
    }
    $manifest | ConvertTo-Json | Set-Content "$out/manifest.json" -Encoding utf8NoBOM
    if(Test-Path "$dest/$Runtime"){
        $prev=Get-Item -LiteralPath "$dest/$Runtime"
        if($prev.LinkType -or $prev.FullName -ne [IO.Path]::GetFullPath("$Root/artifacts/publish/win-x64") -or !(Test-Path "$prev/manifest.json")){throw 'Existing directory not owned by Publish.ps1'}
        Move-Item -LiteralPath $prev.FullName -Destination "$build/previous"
    }
    Move-Item -LiteralPath $out.FullName -Destination "$dest/$Runtime"
    $zip="$release/Pulse-$Runtime.zip"
    if(Test-Path $zip){ Copy-Item -LiteralPath $zip -Destination "$build/previous.zip" }
    [IO.Compression.ZipFile]::CreateFromDirectory("$dest/$Runtime","$build/archive.zip",[IO.Compression.CompressionLevel]::Fastest,$false)
    Copy-Item -LiteralPath "$build/archive.zip" -Destination $zip -Force
    $hash=(Get-FileHash -LiteralPath $zip).Hash
    "$hash  Pulse-$Runtime.zip" | Set-Content -LiteralPath "$zip.sha256" -Encoding ascii
    if ((Get-FileHash -LiteralPath "$build/archive.zip").Hash -ne $hash){throw 'Archive hash mismatch'}
    "Published $($files.Count) files plus manifest, runtime $version. SHA-256 $hash" | Tee-Object -FilePath "$build/publish.log"
} finally {Pop-Location}
