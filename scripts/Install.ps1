# Install this project's verified MSI as the current user. No elevation.
[CmdletBinding()]
param([switch]$MigrateStartup, [switch]$VerifyOnly, [switch]$Update)
$ErrorActionPreference='Stop'
$root=Split-Path -Parent $PSScriptRoot
$msi=Join-Path $root 'artifacts\release\Pulse-win-x64.msi'
$package=Join-Path $root 'artifacts\publish\win-x64'
$dest=Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'Programs\Pulse'
$exe=Join-Path $dest 'Pulse.exe'
$shortcut=Join-Path ([Environment]::GetFolderPath('Programs')) 'Pulse.lnk'
$runKey='HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
$product='{AC716094-CC89-470F-BFC4-D7E98C78FA50}'
$previous='{1191A75A-5D87-4C26-85B7-9836599323C1}'
$startup='"'+$exe+'" --startup'
function Get-PulseStartup { (Get-ItemProperty -LiteralPath $runKey -Name Pulse -ErrorAction SilentlyContinue).Pulse }
function Get-PulseProductState([string]$code=$product) {
    $installer=New-Object -ComObject WindowsInstaller.Installer
    $installer.GetType().InvokeMember('ProductState','GetProperty',$null,$installer,@($code))
}
$expected=(Get-Content -LiteralPath "$msi.sha256" -Raw).Trim().Split(' ')[0]
if((Get-FileHash -LiteralPath $msi).Hash -ne $expected){throw 'MSI checksum mismatch.'}
$state=Get-PulseProductState
if($Update -and ($VerifyOnly -or $MigrateStartup)){throw 'Use -Update on its own to preserve existing startup preferences.'}
if($Update -and $state -ne 5){
    if((Get-PulseProductState $previous) -ne 5){$previous='{9C7881AD-EC56-4864-A499-32CDBDFCF0C6}'}
    if((Get-PulseProductState $previous) -ne 5){$previous='{1079DB87-B5F2-4AF4-9B99-FCF5DD8719A6}'}
    if((Get-PulseProductState $previous) -ne 5){$previous='{CD045854-6E30-4BEA-90BF-5ADEE97F9BF2}'}
    if((Get-PulseProductState $previous) -ne 5){$previous='{4DB65826-6639-43AA-87AF-550713B03C19}'}
    if((Get-PulseProductState $previous) -ne 5){$previous='{7A95617E-239C-43BB-9478-9A721A041932}'}
    if($state -ne -1 -or (Get-PulseProductState $previous) -ne 5){throw 'Only an installed copy of Pulse 1.0.0, 1.1.0, 1.2.0, 1.2.1, 1.2.2 or 1.3.0 can be updated.'}
    if(Get-Process -Name Pulse -ErrorAction SilentlyContinue){throw 'Exit Pulse from Settings first.'}
    $location=(Get-ItemPropertyValue -LiteralPath 'HKCU:\Software\Pulse\Setup' -Name Location).TrimEnd('\')
    if($location -ne $dest -or (Get-Item -LiteralPath $dest).LinkType -or
        !(Test-Path -LiteralPath "$dest\manifest.json") -or (Get-Item -LiteralPath $exe).VersionInfo.ProductName -ne 'Pulse'){
        throw 'Installed Pulse location could not be verified.'
    }
    $old=Get-PulseStartup
    if($null -ne $old -and $old -ne $startup){throw 'A different Pulse startup command is registered.'}
    $options=@('/i',('"'+$msi+'"'),'/qn','/norestart','UPDATING=1')
    if($old -eq $startup){$options+='PULSESTART=1'}
    $result=Start-Process -FilePath "$env:SystemRoot\System32\msiexec.exe" -ArgumentList $options -WindowStyle Hidden -Wait -PassThru
    if($result.ExitCode -ne 0){throw "Windows Installer update returned $($result.ExitCode)."}
    $state=Get-PulseProductState
    if($state -ne 5 -or (Get-PulseProductState $previous) -eq 5){throw 'The product upgrade was not completed.'}
    if((Get-PulseStartup) -ne $old){throw 'Sign-in preference changed during the update.'}
    'Windows Installer update returned 0. Sign-in preference preserved.'
}
if(!$VerifyOnly -and $state -ne 5){
    if($state -ne -1){throw "Pulse installer state $state. Check Installed apps before proceeding."}
    if(Test-Path -LiteralPath $dest){throw 'The Pulse destination already exists. No files changed.'}
    if(Test-Path -LiteralPath $shortcut){throw 'There is already a Pulse shortcut. No changes made.'}
    if(Get-Process -Name Pulse -ErrorAction SilentlyContinue){throw 'Exit Pulse from Settings first.'}
    $options=@('/i',('"'+$msi+'"'),'/qn','/norestart')
    $old=Get-PulseStartup
    if($null -ne $old){
        # Never redirect a startup entry for a different product, custom
        # command or path. Migrate only an explicit launch from this project.
        $allowed=foreach($dir in 'artifacts\performance\candidate','artifacts\publish\win-x64'){
            $path=Join-Path $root "$dir\Pulse.exe"
            if((Test-Path -LiteralPath $path) -and (Get-Item -LiteralPath $path).VersionInfo.ProductName -eq 'Pulse'){
                '"'+$path+'"'
                '"'+$path+'" --startup'
            }
        }
        if(!$MigrateStartup -or $old -notin $allowed){throw 'An existing Pulse sign-in entry was left untouched. Check its source before migrating.'}
        $options+='PULSESTART=1'
    } elseif($MigrateStartup){throw 'No existing sign-in preference to migrate.'}
    $result=Start-Process -FilePath "$env:SystemRoot\System32\msiexec.exe" -ArgumentList $options -WindowStyle Hidden -Wait -PassThru
    if($result.ExitCode -ne 0){throw "Windows Installer returned $($result.ExitCode)."}
    'Windows Installer returned 0.'
}
if((Get-PulseProductState) -ne 5){throw 'Pulse is not registered as installed.'}
$files=Get-Content -LiteralPath "$package\manifest.json" -Raw | ConvertFrom-Json
foreach($file in $files){
    if($file.name -notmatch '^[\w .-]+(/[\w .-]+)?$' -or $file.name.Contains('..')){throw 'Invalid release path.'}
}
# Windows Installer can return success after removing unchanged files shared
# with the previous package. Repair missing payload once, then verify all bytes.
if($Update){
    $required=@($shortcut,"$dest\manifest.json") + @($files | ForEach-Object {Join-Path $dest $_.name})
    $missing=$required | Where-Object {!(Test-Path -LiteralPath $_ -PathType Leaf)} | Select-Object -First 1
    if($missing){
        if(Get-Process -Name Pulse -ErrorAction SilentlyContinue){throw 'Exit Pulse from Settings before repairing.'}
        $location=(Get-ItemPropertyValue -LiteralPath 'HKCU:\Software\Pulse\Setup' -Name Location).TrimEnd('\')
        if($location -ne $dest -or (Get-Item -LiteralPath $dest).LinkType){throw 'Unexpected installation directory.'}
        $registered=Get-PulseStartup
        if($null -ne $registered -and $registered -ne $startup){throw 'Unexpected sign-in target.'}
        $options=@('/i',('"'+$msi+'"'),'/qn','/norestart','REINSTALL=ALL','REINSTALLMODE=amus')
        if($registered -eq $startup){$options+='PULSESTART=1'}
        $result=Start-Process -FilePath "$env:SystemRoot\System32\msiexec.exe" -ArgumentList $options -WindowStyle Hidden -Wait -PassThru
        if($result.ExitCode -ne 0){throw "Windows Installer repair returned $($result.ExitCode)."}
        if((Get-PulseStartup) -ne $registered){throw 'Sign-in preference changed during repair.'}
        'Repaired incomplete installation. Checking again.'
    }
}
if(!(Test-Path -LiteralPath $shortcut -PathType Leaf)){throw 'Start menu shortcut missing.'}
$link=(New-Object -ComObject WScript.Shell).CreateShortcut($shortcut)
if($link.TargetPath -ne $exe -or $link.Arguments){throw 'Start menu shortcut target mismatch.'}
if($MigrateStartup -and (Get-PulseStartup) -ne $startup){throw 'Sign-in command does not match the installation.'}
if((Get-FileHash -LiteralPath "$dest\manifest.json").Hash -ne (Get-FileHash -LiteralPath "$package\manifest.json").Hash){throw 'Installed manifest mismatch.'}
foreach($file in $files){
    if((Get-FileHash -LiteralPath "$dest\$($file.name)").Hash -ne $file.sha256){throw "Installed file mismatch: $($file.name)"}
}
"PASS current-user registration, Start menu target and $($files.Count) files plus the manifest. Sign-in matches the installed app: $((Get-PulseStartup) -eq $startup)."

