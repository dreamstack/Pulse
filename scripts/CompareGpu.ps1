# Independent, read-only comparison. Only aggregate sizes and adapter IDs are emitted.
. "$PSScriptRoot/Env.ps1"
Push-Location $Root
try {
    $binary="tests/Pulse.Windows.Tests/bin/Release/net10.0-windows/Pulse.Windows.Tests.dll"
    if(!(Test-Path -LiteralPath $binary)){throw 'Run Build.ps1 -Configuration Release first.'}
    $run=New-Item -ItemType Directory "artifacts/verification/gpu-$(Get-Date -Format yyyyMMdd-HHmmss-fff)"
    $log=Join-Path $run.FullName 'comparison.log'
    function Write-GpuObservation([string]$line) {
        $line | Tee-Object -FilePath $log -Append
    }
    function Get-GpuReference {
        Write-GpuObservation "Windows reference at $([datetime]::UtcNow.ToString('O'))"
        $parents=Get-CimInstance Win32_Process -Filter "Name='OpenWhispr.exe'" -Property ProcessId,CreationDate
        $servers=Get-CimInstance Win32_Process -Filter "Name LIKE 'llama-server%.exe'" -Property ProcessId,CreationDate,ParentProcessId
        $selected=@(foreach($server in $servers){
            if($parents | Where-Object {$_.ProcessId -eq $server.ParentProcessId -and $_.CreationDate -lt $server.CreationDate}){$server}
        })
        if(!$selected.Count){Write-GpuObservation 'No OpenWhispr llama-server observed in the reference sample.'}
        $sample=Get-Counter -Counter '\GPU Process Memory(*)\Dedicated Usage','\GPU Adapter Memory(*)\Dedicated Usage' -ErrorAction SilentlyContinue
        if(!$sample){Write-GpuObservation 'Windows performance counter names unavailable in this locale.';return}
        $active=@(foreach($item in $selected){
            $again=Get-Process -Id $item.ProcessId -ErrorAction SilentlyContinue
            if($again -and [Math]::Abs(($again.StartTime-$item.CreationDate).TotalMilliseconds) -lt 1){$item.ProcessId}
        })
        foreach($record in $sample.CounterSamples){
            if($record.Status -notin 0,1){continue}
            if($record.InstanceName -match '^pid_(\d+)_luid_(0x[0-9a-f]+_0x[0-9a-f]+)_phys_(\d+)$'){
                if(([int]$Matches[1]) -notin $active){continue}
                Write-GpuObservation ('OpenWhispr language helper · {0} node {1} · {2:F1} MiB dedicated' -f $Matches[2],$Matches[3],($record.CookedValue/1MB))
            }elseif($record.InstanceName -match '^luid_(0x[0-9a-f]+_0x[0-9a-f]+)_phys_(\d+)$'){
                Write-GpuObservation ('Windows adapter · {0} node {1} · {2:F1} MiB dedicated' -f $Matches[1],$Matches[2],($record.CookedValue/1MB))
            }
        }
        $tool=Join-Path ([Environment]::SystemDirectory) 'nvidia-smi.exe'
        if(Test-Path -LiteralPath $tool) {
            & $tool --query-gpu=name,pci.bus_id,memory.used --format=csv | Tee-Object -FilePath $log -Append
            if($LASTEXITCODE -ne 0){throw 'NVIDIA comparison unavailable'}
        }
    }
    Get-GpuReference
    Write-GpuObservation "Pulse samples"
    & dotnet $binary runtimes | Tee-Object -FilePath $log -Append
    if($LASTEXITCODE -ne 0){throw 'Pulse runtime probe failed'}
    Get-GpuReference
} finally { Pop-Location }
