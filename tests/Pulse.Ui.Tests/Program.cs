using System.Windows;
using Pulse.App.Views;
namespace Pulse.Ui.Tests;
static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        if(args is ["assistant-probe"] or ["assistant-probe","chatgpt"])
            return AssistantProbe.Run(args.Length==2).GetAwaiter().GetResult();
        if(args is ["taskbar"])return Task.Run(()=> {
            var result=Pulse.App.Controls.TaskbarSpace.Read();
            Console.WriteLine($"Taskbar {result.Bar}, DPI {result.Dpi}, controls {result.Controls}, gap {result.Slot}, visible {Pulse.App.Controls.TaskbarSpace.Exposed(result)}.");
            return result.Slot.IsEmpty ? 2 : 0;
        }).GetAwaiter().GetResult();
        if(args.Length==3 && args[0] is "live" or "sign-in")
            return Task.Run(()=>Live.Run(args[1],args[2],Environment.GetEnvironmentVariable("PULSE_MEASURE")=="1",args[0]=="sign-in")).GetAwaiter().GetResult();
        var app=new Application {ShutdownMode=ShutdownMode.OnExplicitShutdown};
        Dashboard.InstallTheme();
        if(args is ["tray"])return TrayCheck.Run(app);
        if(args is ["gallery"])
        {
            app.Dispatcher.InvokeAsync(async()=>app.Shutdown(await UiChecks.CaptureGallery()));
            return app.Run();
        }
        app.Dispatcher.InvokeAsync(async()=>app.Shutdown(await Checks.RunAsync(typeof(Program).Assembly)));
        return app.Run();
    }
}

