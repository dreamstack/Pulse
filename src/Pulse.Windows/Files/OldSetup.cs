using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;

namespace Pulse.Windows.Files;

// Support only a superseded NVIDIA extraction layout. Neither installed driver
// directories nor the Windows package cache can enter through this classifier.
internal static partial class OldSetup
{
    public static string? Refusal(string root,string path)
    {
        var basePath=Path.Combine(Path.GetPathRoot(Environment.SystemDirectory)!,@"NVIDIA\DisplayDriver");
        if(!root.Equals(basePath,StringComparison.OrdinalIgnoreCase) && !root.StartsWith(basePath+"\\",StringComparison.OrdinalIgnoreCase))
            return "Only NVIDIA DisplayDriver extractions on the Windows drive can be verified.";
        if(path.Equals(basePath,StringComparison.OrdinalIgnoreCase))return null;
        if(!path.StartsWith(basePath+"\\",StringComparison.OrdinalIgnoreCase))return "Outside the extraction folder.";
        var parts=path[(basePath.Length+1)..].Split('\\');
        if (!VersionName().IsMatch(parts[0]) || !decimal.TryParse(parts[0], NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out var version))
            return "No verified driver version.";
        if(parts.Length<=4)
        {
            if(parts.Length>1 && !Platform().IsMatch(parts[1]))return "Unexpected driver platform.";
            if(parts.Length>2 && parts[2] is not ("International" or "English"))return "Unknown installer layout.";
            if(parts.Length>3 && !parts[3].Equals("Display.Driver",StringComparison.OrdinalIgnoreCase))return "Unknown component.";
            return null;
        }
        if(parts.Length!=5 || !Platform().IsMatch(parts[1]) || parts[2] is not ("International" or "English") ||
            !parts[3].Equals("Display.Driver",StringComparison.OrdinalIgnoreCase) || !PackedDriver().IsMatch(parts[4]))
            return "Unverified installer component.";
        try
        {
            var info=FileVersionInfo.GetVersionInfo(Path.Combine(Environment.SystemDirectory,"nvml.dll"));
            if(info.CompanyName=="NVIDIA Corporation" && info.FilePrivatePart is >=0 and <10000 &&
               version < (info.FileBuildPart%10)*100+info.FilePrivatePart/100m) return null;
        }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception){ }
        return "Superseded driver could not be confirmed.";
    }
    internal static bool IsPayload(string path)=>PackedDriver().IsMatch(Path.GetFileName(path));
    [GeneratedRegex(@"^[0-9]{3}\.[0-9]{2}$")] private static partial Regex VersionName();
    [GeneratedRegex(@"^Win(?:10|11)(?:_Win11)?_64(?:_DCH)?$",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant)]private static partial Regex Platform();
    [GeneratedRegex(@"^nv[A-Za-z0-9_]{2,48}\.(?:dl_|sy_|ex_)$",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant)]private static partial Regex PackedDriver();
}

