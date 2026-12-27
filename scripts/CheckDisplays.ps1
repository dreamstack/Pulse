# Operate solely on a new test profile and the widget HWND of our child.
$ErrorActionPreference='Stop'
$root=Split-Path -Parent $PSScriptRoot
if(Get-Process Pulse -ErrorAction SilentlyContinue){throw 'Exit Pulse before this test.'}
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
if (!('DisplayProbe' -as [type])) {
Add-Type @"
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
public static class DisplayProbe {
    [StructLayout(LayoutKind.Sequential)] public struct Rect {
        public int X,Y,Right,Bottom;
        public int W => Right-X;
        public int H => Bottom-Y;
        public override string ToString() => X+","+Y+" "+W+"x"+H;
    }
    delegate bool Visit(IntPtr monitor,IntPtr dc,ref Rect bounds,IntPtr data);
    [DllImport("user32.dll")] static extern bool EnumDisplayMonitors(IntPtr dc,IntPtr clip,Visit callback,IntPtr data);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hwnd,out Rect rect);
    [DllImport("user32.dll")] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr value);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr hwnd,IntPtr z,int x,int y,int w,int h,uint flags);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd,out uint pid);
    [DllImport("user32.dll")] static extern IntPtr SendMessageTimeoutW(IntPtr hwnd,uint msg,IntPtr w,IntPtr l,uint flags,uint ms,out IntPtr result);
    [DllImport("user32.dll")] public static extern int GetDpiForWindow(IntPtr hwnd);
    [DllImport("user32.dll")] public static extern int GetWindowLongW(IntPtr hwnd,int key);
    public static Rect[] Screens() {
        var ctx=SetThreadDpiAwarenessContext((IntPtr)(-4));
        try {
            var list=new List<Rect>();
            EnumDisplayMonitors(IntPtr.Zero,IntPtr.Zero,(IntPtr m,IntPtr dc,ref Rect r,IntPtr d)=>{list.Add(r);return true;},IntPtr.Zero);
            return list.ToArray();
        } finally { SetThreadDpiAwarenessContext(ctx); }
    }
    public static Rect Bounds(IntPtr h) {
        var ctx=SetThreadDpiAwarenessContext((IntPtr)(-4));
        try {if(!GetWindowRect(h,out var rect))throw new Exception("No widget bounds");return rect;}
        finally {SetThreadDpiAwarenessContext(ctx);}
    }
    public static void Move(IntPtr h,int owner,int x,int y,int w,int height) {
        GetWindowThreadProcessId(h,out var pid);
        if(pid!=owner || owner<=0)throw new Exception("Unexpected window owner.");
        var ctx=SetThreadDpiAwarenessContext((IntPtr)(-4));
        try {
            SendMessageTimeoutW(h,0x231,IntPtr.Zero,IntPtr.Zero,2,2000,out _);
            if(!SetWindowPos(h,IntPtr.Zero,x,y,w,height,20))throw new Exception("Window move refused.");
            SendMessageTimeoutW(h,0x232,IntPtr.Zero,IntPtr.Zero,2,2000,out _);
        } finally {SetThreadDpiAwarenessContext(ctx);}
    }
}
"@
}
$monitors=[DisplayProbe]::Screens()
if($monitors.Length -lt 2){throw 'Two displays required.'}
$second=$monitors | Where-Object { $_.X -ne 0 -or $_.Y -ne 0 } | Select-Object -First 1
$dir=New-Item -ItemType Directory -Path "$root/artifacts/verification/displays-$([guid]::NewGuid().ToString('N'))"
$info=[Diagnostics.ProcessStartInfo]::new("$root/artifacts/publish/win-x64/Pulse.exe")
$info.UseShellExecute=$false
foreach($name in 'LOCALAPPDATA','TEMP','TMP'){$info.Environment[$name]=$dir.FullName}
function Write-DisplayEvidence($line) {
    $line | Tee-Object -FilePath "$dir/display.log" -Append
}
function Find-PulseTestElement($parent,$property,$target,[switch]$Window) {
    $filter=[System.Windows.Automation.PropertyCondition]::new($property,$target)
    $scope=[System.Windows.Automation.TreeScope]::Descendants
    if($Window) {
        $pidFilter=[System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::ProcessIdProperty,[int]$child.Id)
        $filter=[System.Windows.Automation.AndCondition]::new($pidFilter,$filter)
        $scope=[System.Windows.Automation.TreeScope]::Children
    }
    for($i=0;$i -lt 60;$i++){
        $found=$parent.FindFirst($scope,$filter)
        if($found){return $found}
        Start-Sleep -Milliseconds 120
    }
    throw "Missing test control $target"
}
function Invoke-PulseTestButton($parent,$property,$label) {
    $control=Find-PulseTestElement $parent $property $label
    $control.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    Start-Sleep -Milliseconds 550
}
$desktop=[System.Windows.Automation.AutomationElement]::RootElement
$byName=[System.Windows.Automation.AutomationElement]::NameProperty
$byId=[System.Windows.Automation.AutomationElement]::AutomationIdProperty
Write-DisplayEvidence "Monitors $monitors."
$profilePath="$dir/Pulse/settings.json"
# The display probe deliberately exercises the optional desktop widget.
New-Item -ItemType Directory -Path "$dir/Pulse" | Out-Null
'{"FloatingWidget":true}' | Set-Content -LiteralPath $profilePath
foreach ($stage in 'move','restore','orphan') {
    if($stage -eq 'orphan') {
        $state=Get-Content -LiteralPath $profilePath -Raw | ConvertFrom-Json
        $state.Left=60000; $state.Top=45000
        $state | ConvertTo-Json -Depth 10 | Set-Content -LiteralPath $profilePath
    }
    $child=[Diagnostics.Process]::Start($info)
    $child.Id | Add-Content -LiteralPath "$dir/owned.pid"
    try {
        $main=Find-PulseTestElement $desktop $byName 'Pulse' -Window
        $widget=Find-PulseTestElement $desktop $byName 'Pulse widget' -Window
        $handle=[intptr]$widget.Current.NativeWindowHandle
        Start-Sleep -Milliseconds 950
        $r=[DisplayProbe]::Bounds($handle)
        $dpi=[DisplayProbe]::GetDpiForWindow($handle)
        Write-DisplayEvidence "$stage startup $r DPI $dpi."
        if(!([DisplayProbe]::GetWindowLongW($handle,-20) -band 8)){throw 'Missing topmost flag'}
        if($stage -eq 'move'){
            $originDpi=$dpi
            Invoke-PulseTestButton $widget $byId 'ExpandWidget'
            $r=[DisplayProbe]::Bounds($handle)
            # Exercise window placement over our own normally stacked dashboard before changing displays.
            $dashboard=[intptr]$main.Current.NativeWindowHandle
            $area=[DisplayProbe]::Bounds($dashboard)
            [DisplayProbe]::Move($handle,$child.Id,($area.X+120),($area.Y+90),$r.W,$r.H)
            Start-Sleep -Milliseconds 550
            $over=[DisplayProbe]::Bounds($handle)
            if($over.X -ge $area.Right -or $over.Y -ge $area.Bottom -or
                $over.Right -le $area.X -or $over.Bottom -le $area.Y -or
                ([DisplayProbe]::GetWindowLongW($dashboard,-20) -band 8) -or
                !([DisplayProbe]::GetWindowLongW($handle,-20) -band 8)){throw 'Widget stacking did not match.'}
            Invoke-PulseTestButton $widget $byName 'Unpin widget, always on top is on'
            if([DisplayProbe]::GetWindowLongW($handle,-20) -band 8){throw 'Widget remained pinned.'}
            Invoke-PulseTestButton $widget $byName 'Pin widget, always on top is off'
            if(!([DisplayProbe]::GetWindowLongW($handle,-20) -band 8)){throw 'Widget did not pin.'}
            Invoke-PulseTestButton $main $byId 'SettingsTab'
            $slider=Find-PulseTestElement $main $byName 'Widget opacity'
            $slider.GetCurrentPattern([System.Windows.Automation.RangeValuePattern]::Pattern).SetValue(70)
            Start-Sleep -Milliseconds 550
            Write-DisplayEvidence 'Verified pin, unpin and repin over own dashboard. Set widget opacity to 70%.'
            $x=$second.X+100; $y=$second.Y+80
            [DisplayProbe]::Move($handle,$child.Id,$x,$y,$r.W,$r.H)
            Start-Sleep -Milliseconds 800
            $newDpi=[DisplayProbe]::GetDpiForWindow($handle)
            $r=[DisplayProbe]::Bounds($handle)
            Write-DisplayEvidence "After moving $r DPI $newDpi."
            if($newDpi -eq $originDpi){throw 'Different display scaling required.'}
            [DisplayProbe]::Move($handle,$child.Id,$x,$y,[int](375*$newDpi/96),[int](480*$newDpi/96))
            Start-Sleep -Milliseconds 950
            $expected=[DisplayProbe]::Bounds($handle)
            Write-DisplayEvidence "After resize $expected."
            if($expected.X -ne $x -or $expected.Y -ne $y){throw 'Unexpected secondary position.'}
        } elseif($stage -eq 'restore') {
            if($dpi -ne $newDpi -or [math]::Abs($r.X-$expected.X) -gt 3 -or [math]::Abs($r.Y-$expected.Y) -gt 3 -or [math]::Abs($r.W-$expected.W) -gt 3 -or [math]::Abs($r.H-$expected.H) -gt 3){throw 'Restored bounds differ.'}
            Invoke-PulseTestButton $main $byId 'SettingsTab'
            $slider=Find-PulseTestElement $main $byName 'Widget opacity'
            if($slider.GetCurrentPattern([System.Windows.Automation.RangeValuePattern]::Pattern).Current.Value -ne 70){throw 'Opacity lost after relaunch.'}
            Write-DisplayEvidence 'Restored 70% opacity and expanded state.'
            Invoke-PulseTestButton $widget $byId 'CollapseWidget'
        } else {
            if($r.H -gt (106*$dpi/96)){throw 'Compact layout not restored.'}
            if(!($monitors | Where-Object {$r.X -ge $_.X -and $r.Y -ge $_.Y -and $r.Right -le $_.Right -and $r.Bottom -le $_.Bottom})){throw 'Offscreen widget after launch.'}
        }
    } finally {
        if(!$child.HasExited){
            $main=Find-PulseTestElement $desktop $byName 'Pulse' -Window
            Invoke-PulseTestButton $main $byId 'SettingsTab'
            Invoke-PulseTestButton $main $byName 'Exit Pulse'
            if(!$child.WaitForExit(7000) -or $child.ExitCode -ne 0){throw 'Test instance did not exit cleanly.'}
        }
        $child.Dispose()
    }
}
Write-DisplayEvidence 'PASS secondary display move, resize, topmost, relaunch and orphan recovery.'
