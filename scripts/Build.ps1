param([ValidateSet('Debug','Release')][string]$Configuration='Release')
. "$PSScriptRoot/Env.ps1"
Push-Location $Root
try {
    $locks=Get-ChildItem src,tests -Filter packages.lock.json -Recurse
    $options=@('restore','Pulse.slnx','-m:1','--source','https://api.nuget.org/v3/index.json')
    if($locks.Count -ge 9){$options+='--locked-mode'}
    Invoke-CheckedDotnet @options
    Invoke-CheckedDotnet build Pulse.slnx -c $Configuration '--no-restore' '-m:1' '-p:UseSharedCompilation=false'
} finally { Pop-Location }
