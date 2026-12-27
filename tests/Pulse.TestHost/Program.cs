using System.Windows;
using System.Windows.Threading;

namespace Pulse.TestHost;

public static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        if (args.Length != 2 || args[0] != "--child") return 2;
        using var ready = EventWaitHandle.OpenExisting(args[1]);
        var app = new Application();
        var child = new Window { Title="Pulse • disposable test child", Content="Owned by the Pulse test harness", Width=240, Height=100, ShowActivated=false, ShowInTaskbar=true };
        var expire = new DispatcherTimer { Interval=TimeSpan.FromSeconds(25) };
        expire.Tick += (_,_) => child.Close();
        expire.Start();
        child.Loaded += (_,_) => ready.Set();
        return app.Run(child);
    }
}


