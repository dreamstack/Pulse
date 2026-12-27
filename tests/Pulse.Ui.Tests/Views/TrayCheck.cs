using Pulse.Core;
using Pulse.App;
using System.Windows;
using System.Windows.Threading;
using System.Diagnostics;
using System.Reflection;
using static Checks;

namespace Pulse.Ui.Tests;

public static class TrayCheck
{
    public static async Task Test_U03_TrayLifecycle()
    {
        var start=new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory,"Pulse.Ui.Tests.exe"))
            { UseShellExecute=false,CreateNoWindow=true };
        start.ArgumentList.Add("tray");
        using var child=Process.Start(start)!;
        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(25));
        await child.WaitForExitAsync(timeout.Token);
        Equal(0,child.ExitCode);
    }
    sealed class FakeSampler : IProcessSampler
    {
        public bool Closed;
        public int Samples;
        public void Dispose()=>Closed=true;
        public void Reset(){}
        public Snapshot Sample(CancellationToken token)
        {
            Interlocked.Increment(ref Samples);
            return Snapshot.Empty with { Time=DateTimeOffset.UtcNow };
        }
    }
    public static int Run(Application app)
    {
        var doubles=new Doubles();
        var counter=new FakeSampler();
        var root=Directory.CreateTempSubdirectory("Pulse-owned-");
        var profile=new Profile(root.FullName);
        var shell=new Shell(new Settings{TrayShortcut=true},profile,doubles,doubles,doubles,doubles,doubles,()=>[]);
        bool submitted=false;
        shell.CreateWindows();
        shell.Start(()=>counter);
        var watchdog=new DispatcherTimer {Interval=TimeSpan.FromSeconds(12)};
        watchdog.Tick+=(_,_)=>app.Shutdown(4);
        watchdog.Start();
        app.Dispatcher.InvokeAsync(async()=>
        {
            try
            {
                await Task.Delay(500);
                var tray=typeof(Shell).GetField("tray",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(shell)!;
                var menu=tray.GetType().GetProperty("ContextMenuStrip")!.GetValue(tray)!;
                var items=(System.Collections.IEnumerable)menu.GetType().GetProperty("Items")!.GetValue(menu)!;
                void Invoke(string title)
                {
                    var item=items.Cast<object>().Single(i=>i.GetType().GetProperty("Text")!.GetValue(i) as string==title);
                    item.GetType().GetMethod("PerformClick")!.Invoke(item,null);
                }
                shell.Main.Close();
                That(!shell.Main.IsVisible && !shell.Floating.IsVisible);
                // Raise only this test host's NotifyIcon event, leaving the user's pointer alone.
                var forms=tray.GetType().Assembly;
                var mouse=forms.GetType("System.Windows.Forms.MouseEventArgs",true)!;
                var left=Enum.Parse(forms.GetType("System.Windows.Forms.MouseButtons",true)!,"Left");
                var args=Activator.CreateInstance(mouse,left,1,0,0,0);
                tray.GetType().GetMethod("OnMouseClick",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(tray,[args]);
                await Task.Delay(300);
                That(shell.Floating.IsVisible && !shell.Main.IsVisible);
                shell.Floating.DismissFlyout();
                Invoke("Open widget");
                await Task.Delay(200);
                That(shell.Floating.IsVisible && !shell.Main.IsVisible);
                Invoke("Open dashboard");
                await Task.Delay(200);
                That(shell.Main.IsVisible && !shell.Floating.IsVisible && app.Windows.OfType<Pulse.App.Views.Widget>().Count()==1);
                Invoke("Floating widget");
                await Task.Delay(150);
                That(shell.Floating.IsVisible && shell.Settings.FloatingWidget);
                Invoke("Floating widget");
                await Task.Delay(150);
                That(!shell.Floating.IsVisible && !shell.Settings.FloatingWidget);
                Invoke("Exit Pulse");
                submitted=true;
            }
            catch (Exception e) {Console.WriteLine(e);app.Shutdown(3);}
        });
        int exit=app.Run();
        shell.Dispose();
        return submitted && exit==0 && counter.Closed && counter.Samples>0 ? 0 : 5;
    }
}
