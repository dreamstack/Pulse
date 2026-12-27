using System.Diagnostics;
using System.Windows.Automation;
using static Checks;

namespace Pulse.Ui.Tests;

public static class Live
{
    static AutomationElement? Window(int pid,string title) =>
        AutomationElement.RootElement.FindFirst(TreeScope.Children,new AndCondition(
            new PropertyCondition(AutomationElement.ProcessIdProperty,pid),new PropertyCondition(AutomationElement.NameProperty,title)));
    static AutomationElement WaitFor(Func<AutomationElement?> query)
    {
        var watch=Stopwatch.StartNew();
        while(watch.ElapsedMilliseconds<12000)
        {
            try { if(query() is { } found) return found; }
            catch(ElementNotAvailableException) { }
            Thread.Sleep(80);
        }
        throw new TimeoutException("Pulse window or control unavailable.");
    }
    static AutomationElement Element(AutomationElement parent,string label,bool byId=true)
        => WaitFor(()=>parent.FindFirst(TreeScope.Descendants,new PropertyCondition(
            byId?AutomationElement.AutomationIdProperty:AutomationElement.NameProperty,label)));
    static void Click(AutomationElement parent,string label,bool byId=true)
        => ((InvokePattern)Element(parent,label,byId).GetCurrentPattern(InvokePattern.Pattern)).Invoke();
    static AutomationElement Primary(int pid)=> WaitFor(()=>Window(pid,"Pulse"));
    public static int Run(string path,string output,bool measure,bool signIn=false)
    {
        var exe=Path.GetFullPath(path);
        That(Path.GetFileName(exe)=="Pulse.exe" && File.Exists(exe));
        string profile=Path.Combine(output,"isolated-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(profile);
        var info=new ProcessStartInfo(exe){UseShellExecute=false,WorkingDirectory=Path.GetDirectoryName(exe)!};
        info.Environment["LOCALAPPDATA"]=profile;
        info.Environment["TEMP"]=profile; info.Environment["TMP"]=profile;
        _ = AutomationElement.RootElement.Current.ProcessId;
        var timer=Stopwatch.StartNew();
        if(signIn) info.ArgumentList.Add("--startup");
        using var process=Process.Start(info)!;
        info.ArgumentList.Clear();
        File.WriteAllText(Path.Combine(profile,"owned.pid"),process.Id.ToString());
        var pid=process.Id;
        try
        {
            if(signIn)
            {
                var quietStrip=WaitFor(()=>Window(pid,"Pulse taskbar"));
                Element(quietStrip,"ExpandTaskbarPulse");
                That(Window(pid,"Pulse")==null && Window(pid,"Pulse widget")==null,
                    "Sign-in should start the taskbar meters without a dashboard or floating widget.");
                Console.WriteLine($"Sign-in taskbar visible after {timer.ElapsedMilliseconds} ms. Dashboard hidden.");
                using var manual=Process.Start(info)!;
                That(manual.WaitForExit(6000) && manual.ExitCode==0,"Manual launch did not activate the sign-in instance.");
                Element(Primary(pid),"OverviewTab");
            }
            var primary=WaitFor(()=>{process.Refresh(); return process.MainWindowHandle==IntPtr.Zero?null:AutomationElement.FromHandle(process.MainWindowHandle);});
            var main=primary.Current.Name=="Pulse"?primary:Primary(pid);
            Element(main,"OverviewTab");
            long startup=timer.ElapsedMilliseconds;
            Console.WriteLine($"First interactive UI Automation control at {startup} ms. PID {pid}.");
            var bounds=main.Current.BoundingRectangle;
            Console.WriteLine($"Restored dashboard {bounds.Width}×{bounds.Height} pixels.");
            That(bounds.Width is >=854 and <=1280 && bounds.Height is >=480 and <=1280,"Dashboard size outside the restored bounds.");
            That(Window(pid,"Pulse widget")==null,"Floating desktop widget on default launch");
            var strip=WaitFor(()=>Window(pid,"Pulse taskbar"));
            var button=Element(strip,"ExpandTaskbarPulse");
            var placement=Pulse.App.Controls.TaskbarSpace.Read();
            var actual=strip.Current.BoundingRectangle;
            var wanted=placement.Slot;
            Console.WriteLine($"Pulse strip {actual}, taskbar {placement.Bar}, open slot {wanted}, {placement.Controls} shell controls.");
            That(!wanted.IsEmpty && Math.Abs(actual.Left-wanted.Left)<=3 && Math.Abs(actual.Top-wanted.Top)<=3
                && Math.Abs(actual.Width-wanted.Width)<=3 && Math.Abs(actual.Height-wanted.Height)<=3,"Taskbar strip is outside its free slot.");
            Click(main,"Close Pulse dashboard",false);
            Thread.Sleep(250);
            That(Window(pid,"Pulse")==null);
            ((InvokePattern)button.GetCurrentPattern(InvokePattern.Pattern)).Invoke();
            var widget=WaitFor(()=>Window(pid,"Pulse widget"));
            Element(widget,"OpenDashboard");
            Thread.Sleep(250);
            var popup=widget.Current.BoundingRectangle;
            That(popup.Bottom<=placement.Bar.Top+2 && popup.Right>actual.Left && popup.Left<actual.Right);
            Console.WriteLine("Opened flyout above the taskbar meters with dashboard hidden. No floating widget at startup.");
            // Windows can take several seconds to establish PDH instances after a resume.
            // Wait for a genuine reading without logging process names or inventing values.
            var warmup=Stopwatch.StartNew();
            bool measured=false;
            while (warmup.ElapsedMilliseconds<12000 && !measured)
            {
                Thread.Sleep(160);
                That(Window(pid,"Pulse widget")!=null,"The flyout lost focus while awaiting a sample.");
                measured=widget.FindAll(TreeScope.Descendants,new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.Text))
                    .Cast<AutomationElement>().Any(e=>e.Current.Name.Contains("GiB"));
            }
            That(measured,"No live GiB readings after 12 seconds");
            Console.WriteLine($"Live GiB readings observed after {warmup.ElapsedMilliseconds} ms.");
            var meters=strip.FindAll(TreeScope.Descendants,new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.Text))
                .Cast<AutomationElement>().Select(e=>e.Current.Name).ToArray();
            var amounts=meters.Where(s=>System.Text.RegularExpressions.Regex.IsMatch(s,@"^\d+([.,]\d+)? [GM]iB$")).ToArray();
            That(amounts.Length>0,"Taskbar numeric meter unavailable");
            Console.WriteLine($"Taskbar memory readings {string.Join(", ",amounts)}.");
            Click(widget,"OpenDashboard");
            Thread.Sleep(250);
            That(Window(pid,"Pulse widget")==null,"Flyout still visible after opening dashboard");
            main=Primary(pid);
            if(!measure)
            {
                // Only log counts. Process names, executable paths and user data stay out of the log.
                // The first Windows process sample can arrive after the device meters.
                string[] evidence=[];
                int allocationLines=0;
                var rowsReady=Stopwatch.StartNew();
                do
                {
                    Thread.Sleep(250);
                    evidence=main.FindAll(TreeScope.Descendants,new PropertyCondition(
                        AutomationElement.AutomationIdProperty,"GpuEvidenceState")).Cast<AutomationElement>()
                        .Select(e=>e.Current.Name).ToArray();
                    allocationLines=main.FindAll(TreeScope.Descendants,new PropertyCondition(
                        AutomationElement.AutomationIdProperty,"GpuAllocationSplit")).Count;
                }while((evidence.Length==0 || allocationLines==0) && rowsReady.ElapsedMilliseconds<12000);
                Console.WriteLine($"GPU rows after {rowsReady.ElapsedMilliseconds} ms, {evidence.Length} states and {allocationLines} splits.");
                That(evidence.Length>0 && allocationLines>0,"Missing per-app GPU state or memory split.");
                Console.WriteLine($"Overview has {evidence.Length} visible GPU states, {evidence.Count(e=>e.StartsWith("Active"))} active and {allocationLines} separate allocation lines.");
                Click(main,"AImodelsTab");
                Thread.Sleep(1200);
                // Retain only the observed status and sizes. Do not export the UI tree or user process list.
                var lines=main.FindAll(TreeScope.Descendants,new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.Text))
                    .Cast<AutomationElement>().Select(e=>e.Current.Name).ToArray();
                var index=Array.FindIndex(lines,t=>t.StartsWith("OpenWhispr · llama-server",StringComparison.OrdinalIgnoreCase));
                if(index>=0)
                {
                    var row=lines.Skip(index+1).FirstOrDefault();
                    That(row!=null && row.StartsWith("VRAM"),"Missing process-specific device breakdown");
                    var sizes=System.Text.RegularExpressions.Regex.Matches(row!,@"\b\d+([.,]\d+)? [GMK]iB\b")
                        .Select(m=>m.Value);
                    Console.WriteLine($"OpenWhispr language runtime visible in AI models. Dedicated observations in display order {string.Join(", ",sizes)}.");
                }
                else Console.WriteLine("OpenWhispr language server not observed at view time.");
            }
            Click(main,"SettingsTab");
            That(Element(main,"BinTimerState").Current.Name=="Off","Recycle Bin timer must default to off.");
            var floating=Element(main,"Floating widget",false);
            ((TogglePattern)floating.GetCurrentPattern(TogglePattern.Pattern)).Toggle();
            widget=WaitFor(()=>Window(pid,"Pulse widget"));
            Click(widget,"ExpandWidget");
            Element(widget,"OpenDashboard");
            Console.WriteLine("Opened dashboard, dismissed flyout and enabled optional floating layout.");
            if (!measure)
            {
                Click(main,"GPUTab");
                Thread.Sleep(360);
                var adapters=main.FindAll(TreeScope.Descendants,new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.Button))
                    .Cast<AutomationElement>().Where(b=>b.Current.AutomationId.StartsWith("Adapter_")).ToArray();
                foreach(var card in adapters)
                {
                    var id=card.Current.AutomationId;
                    Click(main,id);Thread.Sleep(150);
                    That(Element(main,id).Current.Name.Contains("selected"));
                    var header=Element(main,"GpuProcessTitle").Current.Name;
                    var index=Array.IndexOf(adapters,card);
                    That(header.StartsWith($"GPU {index} ",StringComparison.Ordinal),"Unexpected device heading.");
                    var count=System.Text.RegularExpressions.Regex.Match(header, @"/\s+(\d+) process");
                    That(count.Success,"Missing per-device process count.");
                    if(count.Groups[1].Value!="0")
                    {
                        var app=main.FindAll(TreeScope.Descendants,new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.Text))
                            .Cast<AutomationElement>().Any(t=>t.Current.AutomationId.StartsWith("GpuProcess_",StringComparison.Ordinal));
                        That(app,"Selected GPU has no process rows.");
                    }
                    Console.WriteLine($"GPU {index} selected, {count.Groups[1].Value} process rows reported in the selected scope.");
                }
                Console.WriteLine($"Selected {adapters.Length} live adapter cards by ID.");
                Click(main,"StorageTab");
                var bin=Element(main,"OpenRecycleBin");
                WaitFor(()=>bin.Current.HelpText.Contains("bytes")?bin:null);
                That(bin.Current.IsEnabled && bin.Current.HelpText.Contains("All drives"));
                Console.WriteLine($"Windows Recycle Bin available. {bin.Current.HelpText}. Timer off.");
                That(Element(main,"Start scan",false).Current.IsEnabled,"Storage start action unavailable.");
                Console.WriteLine("Storage start command available on the default volume. No live volume scan requested.");
                Click(main,"OverviewTab");
            }
            Click(main,"Close Pulse dashboard",false);
            Thread.Sleep(250);
            That(Window(pid,"Pulse")==null);
            using(var second=Process.Start(info)!)
            {
                That(second.WaitForExit(6000)&&second.ExitCode==0);
                main=Primary(pid);
            }
            Console.WriteLine("Second instance restored same dashboard.");
            process.Refresh();int before=process.HandleCount;
            for(int i=0;i<(measure?30:1);i++)
            {
                Click(main,"Close Pulse dashboard",false);
                Thread.Sleep(100);
                Click(widget,"OpenDashboard");
                main=Primary(pid);
            }
            Click(widget,"CollapseWidget");
            Element(widget,"ExpandWidget");
            process.Refresh();
            Console.WriteLine($"Widget restored dashboard {(measure?30:1)} time(s), then collapsed. Handles {before} to {process.HandleCount}.");
            if(measure)
            {
                Click(main,"SettingsTab");
                var mode=Element(main,"Floating widget",false);
                ((TogglePattern)mode.GetCurrentPattern(TogglePattern.Pattern)).Toggle();
                Thread.Sleep(350);
                That(Window(pid,"Pulse widget")==null,"Floating widget remained on the desktop");
                Click(main,"Close Pulse dashboard",false);
                Thread.Sleep(350);
                That(Window(pid,"Pulse")==null);
                That(Window(pid,"Pulse taskbar")!=null);
                Console.WriteLine("Measuring taskbar strip only with dashboard and flyout hidden.");
                Thread.Sleep(12000);
                process.Refresh();
                var baseline=process.TotalProcessorTime;
                timer.Restart();
                for(int step=1;step<=30;step++)
                {
                    Thread.Sleep(10000);
                    process.Refresh();
                    double normalized=(process.TotalProcessorTime-baseline).TotalMilliseconds*100/timer.ElapsedMilliseconds/Environment.ProcessorCount;
                    Console.WriteLine($"P01 elapsed={timer.Elapsed.TotalSeconds:0.0} CPU={normalized:F3}% private={process.PrivateMemorySize64/1048576d:F1}MiB handles={process.HandleCount} cores={Environment.ProcessorCount}");
                }
            }
        }
        finally
        {
            if(!process.HasExited)
            {
                var main=Window(pid,"Pulse");
                if(main==null)
                {
                    using var restore=Process.Start(info)!;
                    restore.WaitForExit(6000);
                    main=Primary(pid);
                }
                Click(main,"SettingsTab");
                Click(main,"Exit Pulse",false);
                That(process.WaitForExit(8000) && process.ExitCode==0,"Pulse did not exit cleanly.");
                Console.WriteLine("PASS clean exit via Settings.");
            }
        }
        return 0;
    }
}

