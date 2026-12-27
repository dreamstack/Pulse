using System.Diagnostics;
using Microsoft.Win32;
using Pulse.Core;
using Pulse.Integrations;

namespace Pulse.App;

internal sealed class Desktop : IDesktop
{
    const string Key = @"Software\Microsoft\Windows\CurrentVersion\Run";
    static string Executable => $"\"{Environment.ProcessPath}\"";
    static string Entry => Executable + " --startup";
    internal static bool OwnsEntry(object? value) => value is string command &&
        (command.Equals(Entry,StringComparison.OrdinalIgnoreCase) ||
         command.Equals(Executable,StringComparison.OrdinalIgnoreCase));
    public bool Startup
    {
        get
        {
            try { using var key = Registry.CurrentUser.OpenSubKey(Key); return OwnsEntry(key?.GetValue("Pulse")); }
            catch { return false; }
        }
    }
    public Outcome SetStartup(bool enabled)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(Key);
            if (key.GetValue("Pulse") is { } current && !OwnsEntry(current))
                return new(State.Denied,"A different Pulse startup entry exists. Check Windows Startup apps.");
            if (enabled) key.SetValue("Pulse",Entry);
            else key.DeleteValue("Pulse", false);
            return Startup == enabled ? new(State.Success,"Sign-in setting saved.") : new(State.Denied,"Windows refused the change.");
        }
        catch { return new(State.Denied,"Startup registration denied."); }
    }
    static Outcome Open(string path)
    {
        try { Process.Start(new ProcessStartInfo(path){ UseShellExecute=true })?.Dispose(); return new(State.Success,"Opened in Windows."); }
        catch { return new(State.Denied,"Windows could not open that location."); }
    }
    public Outcome InstalledApps() => Open("ms-settings:appsfeatures");
    public Outcome Folder(string path)
    {
        try
        {
            var folder = Path.GetDirectoryName(path);
            if (Profile.Local(folder) && new DriveInfo(folder!).DriveType == DriveType.Fixed)
            {
                var result=new Pulse.Windows.Files.WindowsFileSystem().OpenDirectory(folder!,out var verified);
                using(verified) return result.Ok && verified!=null ? Open(verified.Path) : result;
            }
        }
        catch { }
        return new(State.Denied,"Local containing folder unavailable.");
    }
}

