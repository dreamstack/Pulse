using System.Security.Principal;
using System.Windows;
using Pulse.App.Views;
using Pulse.Core;
using Pulse.Integrations;
using Pulse.Storage;
using Pulse.Windows.Files;
using Pulse.Windows.Processes;
using Pulse.Windows.Telemetry;

namespace Pulse.App;

public static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        var signIn = args is ["--startup"];
        var sid = WindowsIdentity.GetCurrent().User!.Value;
        using var mutex = new Mutex(true, @"Local\Pulse.Window." + sid, out var first);
        using var signal = new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\Pulse.Activate."+sid);
        if (!first) { if (!signIn) signal.Set(); return 0; }
        System.Windows.Media.RenderOptions.ProcessRenderMode=System.Windows.Interop.RenderMode.SoftwareOnly;
        var app = new Application { ShutdownMode=ShutdownMode.OnExplicitShutdown };
        var path = Path.Combine(Environment.GetEnvironmentVariable("LOCALAPPDATA")
            ?? Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Pulse");
        var profile = new Profile(path);
        var settings = profile.Load();
        Dashboard.InstallTheme();
        var filesystem = new WindowsFileSystem();
        using var ai = new Ollama();
        using var shell = new Shell(settings, profile, new StorageScanner(filesystem),
            new FileActions(filesystem,new WindowsRecycle()), ai, new Desktop(), new ProcessActions(),
            recycleBin:new WindowsBin());
        shell.CreateWindows(showDashboard: !signIn);
        var registration = ThreadPool.RegisterWaitForSingleObject(signal,
            (_,_)=>app.Dispatcher.InvokeAsync(shell.ShowDashboard), null, -1, false);
        app.SessionEnding += (_,_) => shell.Exit();
        shell.Start(() => new WindowsSampler());
        try { return app.Run(); }
        finally { registration.Unregister(null); mutex.ReleaseMutex(); }
    }
}

