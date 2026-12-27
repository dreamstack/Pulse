using System.Runtime.Versioning;
using Microsoft.Win32;
using Pulse.Core;

namespace Pulse.Integrations;

public record Installation(string Name, string? Publisher, string? Location, long? Estimate);
public static class Inventory
{
    [SupportedOSPlatform("windows")]
    public static Installation[] Read()
    {
        List<Installation> result = [];
        foreach (var hive in new[]{RegistryHive.LocalMachine, RegistryHive.CurrentUser})
        foreach (var view in new[]{RegistryView.Registry32,RegistryView.Registry64})
        try
        {
            using var root = RegistryKey.OpenBaseKey(hive, view);
            using var apps = root.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall");
            if (apps == null) continue;
            foreach (var sub in apps.GetSubKeyNames())
            try
            {
                using var key = apps.OpenSubKey(sub);
                if (key?.GetValue("DisplayName") is not string name || string.IsNullOrWhiteSpace(name)) continue;
                var location = (key.GetValue("InstallLocation") as string)?.Trim('"',' ');
                var kb = key.GetValue("EstimatedSize") as int?;
                result.Add(new(name, key.GetValue("Publisher") as string,
                    Profile.Local(location) ? location : null, kb > 0 ? kb * 1024L : null));
            }
            catch(Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
        }
        catch(Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
        return result.Distinct().OrderBy(i => i.Name).ToArray();
    }

    public static Footprint? Lookup(string image, IEnumerable<Installation> apps, DateTimeOffset when)
    {
        if (!Profile.Local(image)) return null;
        var matching = apps.Where(a => a.Location != null && a.Estimate > 0 &&
            image.StartsWith(a.Location.TrimEnd('\\')+"\\",StringComparison.OrdinalIgnoreCase) &&
            a.Location.TrimEnd('\\').Count(c => c == '\\') >= 2 &&
            !a.Location.Split('\\',StringSplitOptions.RemoveEmptyEntries).Last().Equals("Windows",StringComparison.OrdinalIgnoreCase) &&
            !a.Location.Contains("\\Windows\\",StringComparison.OrdinalIgnoreCase) &&
            !a.Location.Split('\\').Any(p => p.Equals("models",StringComparison.OrdinalIgnoreCase) || p.StartsWith("Python",StringComparison.OrdinalIgnoreCase)))
            .OrderByDescending(a => a.Location!.Length).ToArray();
        if (matching.Length > 0 && (matching.Length == 1 || matching[0].Location!.Length > matching[1].Location!.Length))
            return new(matching[0].Estimate!.Value,matching[0].Location!, "Registered estimate · shared install counted once",when);
        return null;
    }
}
public interface IDesktop
{
    bool Startup { get; }
    Outcome SetStartup(bool enabled);
    Outcome InstalledApps();
    Outcome Folder(string path);
}
public static class DesktopPolicy
{
    public static Outcome Startup(IDesktop desktop, bool desired) => desktop.SetStartup(desired);
    public static Outcome Apps(IDesktop desktop) => desktop.InstalledApps();
}
