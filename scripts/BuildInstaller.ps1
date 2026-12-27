# Build a per-user MSI offline using the Windows Installer automation API.
# No custom actions, external downloads, services or machine registry keys.
[CmdletBinding()]
param()
. "$PSScriptRoot/Env.ps1"
$source=Get-Item -LiteralPath "$Root/artifacts/publish/win-x64"
$release=Get-Item -LiteralPath "$Root/artifacts/release"
$work=(New-Item -ItemType Directory -Path "$Root/artifacts/staging/installer-$(Get-Date -Format yyyyMMdd-HHmmss-fff)").FullName
$manifest=Get-Content -LiteralPath "$source/manifest.json" -Raw | ConvertFrom-Json
$files=@($manifest.name)+@('manifest.json')
if ($files.Count -ne @(Get-ChildItem -LiteralPath $source -File -Recurse).Count) {throw 'Unexpected release contents.'}
foreach($f in $manifest) {
    if($f.name -notmatch '^[\w .-]+(/[\w .-]+)?$' -or $f.name.Contains('..')){throw 'Invalid release path.'}
    if((Get-FileHash -LiteralPath "$source/$($f.name)").Hash -ne $f.sha256){throw "Payload changed: $($f.name)"}
}

# MSI text archives. Each row is tab separated and the first three rows
# declare column names, types and the table's primary key.
$engine=New-Object -ComObject WindowsInstaller.Installer
function Invoke-InstallerMethod($object,[string]$method,[object[]]$parameters=@()){
    $object.GetType().InvokeMember($method,'InvokeMethod',$null,$object,$parameters)
}
function Add-InstallerTable($name,$columns,$types,$keys,[string[]]$rows) {
    $body=@($columns,$types,"$name|$keys")+$rows
    $count=$columns.Split('|').Length
    foreach($row in $rows){ if($row.Split('|').Length -ne $count){throw "Invalid $name row: $row"} }
    $body=$body.Replace('|',"`t").Replace('~','|')
    [IO.File]::WriteAllLines("$work\$name.idt",$body,[Text.Encoding]::ASCII)
    try {Invoke-InstallerMethod $database Import @($work,"$name.idt")}
    catch {throw "MSI table $name failed: $_"}
}
function Add-InstallerStream($table,$name,$path) {
    $sql='INSERT INTO `'+$table+'` (`Name`, `Data`) VALUES (?, ?)'
    $view=Invoke-InstallerMethod $database OpenView @($sql)
    $record=Invoke-InstallerMethod $engine CreateRecord @(2)
    $record.GetType().InvokeMember('StringData','SetProperty',$null,$record,@(1,$name))
    Invoke-InstallerMethod $record SetStream @(2,$path)
    Invoke-InstallerMethod $view Execute @($record)
    Invoke-InstallerMethod $view Close
}
function Get-ComponentCode([string]$name){
    # Stable component identity for the same local target in later rebuilds.
    $bytes=[Text.Encoding]::UTF8.GetBytes("Pulse.win-x64.LocalAppData.Programs/$name")
    $digest=[Security.Cryptography.SHA256]::HashData($bytes)
    [guid]::new([byte[]]$digest[0..15]).ToString('B').ToUpperInvariant()
}

Push-Location -LiteralPath $work
try {
    $msi="$work\Pulse-win-x64.msi"
    $database=Invoke-InstallerMethod $engine OpenDatabase @($msi,3)
    $summary=$database.GetType().InvokeMember('SummaryInformation','GetProperty',$null,$database,@(12))
    # x64, compressed long filenames, no elevation (summary word count 2 + 8).
    $properties=@{ 1=1252; 2='Installation Database'; 3='Pulse'; 4='Pulse'; 7='x64;1033'
        9=[guid]::NewGuid().ToString('B').ToUpperInvariant(); 14=500; 15=10; 18='Pulse'; 19=2 }
    foreach($p in $properties.GetEnumerator()){
        $summary.GetType().InvokeMember('Property','SetProperty',$null,$summary,@($p.Key,$p.Value))
    }
    Invoke-InstallerMethod $summary Persist
    Add-InstallerTable Property 'Property|Value' 's72|l0' Property @(
        'ProductName|Pulse','ProductVersion|1.3.0','Manufacturer|Pulse','ProductLanguage|1033',
        'ProductCode|{1191A75A-5D87-4C26-85B7-9836599323C1}',
        'REINSTALLMODE|amus',
        'UpgradeCode|{0D105838-A79A-456A-84EE-88164CD66CBE}',
        'SecureCustomProperties|OLDPULSE;NEWPULSE;PULSESTART;UPDATING',
        'ARPPRODUCTICON|Pulse.ico','ARPNOMODIFY|1','MSIFASTINSTALL|1'
    )
    Add-InstallerTable LaunchCondition 'Condition|Description' 's255|l255' Condition @(
        'NOT ALLUSERS AND VersionNT64|Install Pulse for the current user on 64-bit Windows.',
        'Installed OR NOT NEWPULSE|A more recent Pulse version is installed.',
        'NOT UPDATING OR (OLDPULSE AND NOT OLDPULSE><";")|The previous Pulse installation could not be identified.'
    )
    # Windows Installer removes the identified previous version within the same
    # rollback transaction as the new files. Never remove unrelated products.
    Add-InstallerTable Upgrade 'UpgradeCode|VersionMin|VersionMax|Language|Attributes|Remove|ActionProperty' 's38|S20|S20|S255|i4|S255|s72' 'UpgradeCode|VersionMin|VersionMax|Language|Attributes' @(
        '{0D105838-A79A-456A-84EE-88164CD66CBE}|1.0.0|1.3.0||256||OLDPULSE',
        '{0D105838-A79A-456A-84EE-88164CD66CBE}|1.3.0|||258||NEWPULSE'
    )
    Add-InstallerTable Feature 'Feature|Feature_Parent|Title|Description|Display|Level|Directory_|Attributes' 's38|S38|L64|L255|I2|i2|S72|i2' Feature @(
        'Pulse||Pulse|Local Windows monitor|1|1|INSTALLDIR|8'
    )
    $dirs=@('TARGETDIR||SourceDir','LocalAppDataFolder|TARGETDIR|.','ProgramsDir|LocalAppDataFolder|Programs',
        'INSTALLDIR|ProgramsDir|Pulse','ProgramMenuFolder|TARGETDIR|.')
    $folders=@{''='INSTALLDIR'}
    $components=@()
    $features=@()
    $rows=@()
    $cab=@('.OPTION EXPLICIT','.Set CabinetNameTemplate=Pulse.cab','.Set DiskDirectoryTemplate=.',
        '.Set MaxDiskSize=0','.Set MaxCabinetSize=0','.Set Cabinet=on','.Set Compress=on','.Set CompressionType=MSZIP')
    $index=0
    foreach($relative in $files) {
        $index++
        $file=Get-Item -LiteralPath "$source/$relative"
        $folder=[IO.Path]::GetDirectoryName($relative)
        if(!$folders.ContainsKey($folder)){
            $folders[$folder]='Lang'+$folders.Count
            $dirs+="$($folders[$folder])|INSTALLDIR|$folder"
        }
        $id="F$index"
        if($relative -eq 'Pulse.exe'){$id='PulseExe'}
        $cab+='"'+$file.FullName+'" '+$id
        $component="C$index"
        $rows+="$id|$component|P$index.BIN~$($file.Name)|$($file.Length)|||512|$index"
        $components+="$component|$(Get-ComponentCode $relative)|$($folders[$folder])|256||$id"
        $features+="Pulse|$component"
    }
    [IO.File]::WriteAllLines("$work\payload.ddf",$cab,[Text.Encoding]::ASCII)
    & "$env:SystemRoot\System32\makecab.exe" /V0 /F payload.ddf | Out-Null
    if($LASTEXITCODE -ne 0 -or !(Test-Path -LiteralPath "$work\Pulse.cab")){ throw "Cabinet creation failed ($LASTEXITCODE)" }
    Add-InstallerTable Directory 'Directory|Directory_Parent|DefaultDir' 's72|S72|l255' Directory $dirs
    Add-InstallerTable File 'File|Component_|FileName|FileSize|Version|Language|Attributes|Sequence' 's72|s72|l255|i4|S72|S20|I2|i2' File $rows
    Add-InstallerTable Media 'DiskId|LastSequence|DiskPrompt|Cabinet|VolumeLabel|Source' 'i2|i2|L64|S255|S32|S72' DiskId @("1|$index||#Pulse.cab||")
    Add-InstallerStream '_Streams' 'Pulse.cab' "$work\Pulse.cab"

    $components+=@("MenuLink|$(Get-ComponentCode 'MenuLink')|INSTALLDIR|260||InstallMark",
        "SignIn|$(Get-ComponentCode 'SignIn')|INSTALLDIR|260|PULSESTART=1|RunValue")
    $features+=@('Pulse|MenuLink','Pulse|SignIn')
    Add-InstallerTable Component 'Component|ComponentId|Directory_|Attributes|Condition|KeyPath' 's72|S38|s72|i2|S255|S72' Component $components
    Add-InstallerTable FeatureComponents 'Feature_|Component_' 's38|s72' 'Feature_|Component_' $features
    Add-InstallerTable Registry 'Registry|Root|Key|Name|Value|Component_' 's72|i2|l255|L255|L0|s72' Registry @(
        'InstallMark|1|Software\Pulse\Setup|Location|[INSTALLDIR]|MenuLink',
        'RunValue|1|Software\Microsoft\Windows\CurrentVersion\Run|Pulse|"[#PulseExe]" --startup|SignIn'
    )
    Add-InstallerTable Icon 'Name|Data' 's72|v0' Name @()
    Add-InstallerStream Icon Pulse.ico "$Root\src\Pulse.App\Assets\Pulse.ico"
    Add-InstallerTable Shortcut 'Shortcut|Directory_|Name|Component_|Target|Arguments|Description|Hotkey|Icon_|IconIndex|ShowCmd|WkDir' 's72|s72|l128|s72|s72|S255|L255|I2|S72|I2|I2|S72' Shortcut @(
        'PulseMenu|ProgramMenuFolder|Pulse|MenuLink|[#PulseExe]||Pulse system monitor||Pulse.ico|0|1|INSTALLDIR'
    )
    $sequence=@('FindRelatedProducts||50','LaunchConditions||100','CostInitialize||800','FileCost||900','CostFinalize||1000',
        'InstallValidate||1400','InstallInitialize||1500','RemoveExistingProducts|OLDPULSE|1550',
        'ProcessComponents||1600','UnpublishFeatures||1800',
        'RemoveRegistryValues||2600','RemoveShortcuts||3200','RemoveFiles||3500','RemoveFolders||3600',
        'CreateFolders||3700','InstallFiles||4000','CreateShortcuts||4500','WriteRegistryValues||5000',
        'RegisterUser||6000','RegisterProduct||6100','PublishFeatures||6300','PublishProduct||6400','InstallFinalize||6600')
    Add-InstallerTable InstallExecuteSequence 'Action|Condition|Sequence' 's72|S255|I2' Action $sequence
    Invoke-InstallerMethod $database Commit
    foreach($obj in @($summary,$database,$engine)){[void][Runtime.InteropServices.Marshal]::FinalReleaseComObject($obj)}
    $dest="$release\Pulse-win-x64.msi"
    if(Test-Path -LiteralPath $dest){Copy-Item -LiteralPath $dest -Destination "$work\previous.msi"}
    Copy-Item -LiteralPath $msi -Destination $dest -Force
    $hash=(Get-FileHash -LiteralPath $dest).Hash
    "$hash  Pulse-win-x64.msi" | Set-Content -LiteralPath "$dest.sha256" -Encoding ascii
    "Prepared per-user MSI. $index files including manifest. SHA-256 $hash" | Tee-Object -FilePath "$work\setup.log"
} finally {Pop-Location}

