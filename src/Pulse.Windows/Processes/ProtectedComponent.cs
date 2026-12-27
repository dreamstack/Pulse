namespace Pulse.Windows.Processes;

// Supplement the live token, session, protection-level and critical-process checks.
// Only the executable identity is consulted. Using a GPU does not make an app a driver.
internal static class ProtectedComponent
{
    private static readonly string WindowsRoot = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
    private static readonly HashSet<string> WindowsNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "System", "Registry", "Memory Compression", "Secure System", "smss", "csrss", "wininit",
        "winlogon", "logonui", "services", "lsass", "lsaiso", "svchost", "dwm", "fontdrvhost",
        "sihost", "explorer", "ShellExperienceHost", "ShellHost", "StartMenuExperienceHost",
        "SearchHost", "SearchApp", "TextInputHost", "ctfmon", "RuntimeBroker", "ApplicationFrameHost",
        "taskhostw", "audiodg", "WmiPrvSE", "WUDFHost", "dllhost", "spoolsv", "taskmgr",
        "MsMpEng", "NisSrv", "MsSense", "SecurityHealthService", "SecurityHealthSystray", "SecHealthUI"
    };
    private static readonly HashSet<string> GraphicsNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "nvcontainer", "NVDisplay.Container", "nvsphelper", "nvsphelper64", "nvWmi", "nvWmi64",
        "nvbackend", "nvcplui", "nvtray", "nvxdsync", "nvsvc", "nvstreamsvc", "nvstreamer",
        "nvnode", "nvtelemetrycontainer", "nvfvsdksvc_x64", "nvwirelesscontroller", "nvlauncher",
        "nvwebhelper", "nvshare", "GeForce Experience", "FrameViewSDK", "RTXVoice",
        "RadeonSoftware", "RadeonSettings", "AMDRSServ", "AMDRSSrcExt", "AMDSoftware",
        "amdfendrsr", "AmdAppCompatSvc", "AmdPpkgSvc", "atieclxx", "atiesrxx", "atiecl64",
        "AMDRyzenMasterDriver", "cncmd", "IGCC", "igfxEM", "igfxHK",
        "igfxCUIService", "igfxTray", "igfxext", "IntelGraphicsSoftware", "PresentMonService"
    };

    public static string? Reason(string image)
    {
        var file = Path.GetFileNameWithoutExtension(image);
        if (file.StartsWith("NVIDIA", StringComparison.OrdinalIgnoreCase) ||
            GraphicsNames.Contains(file) ||
            InFolder(image, "NVIDIA Corporation") || InFolder(image, "NVIDIA") ||
            InFolder(image, @"AMD\CNext") || InFolder(image, @"AMD\Chipset_IODrivers") ||
            InFolder(image, @"Intel\Intel Graphics Software"))
            return "Protected graphics or hardware component. Pulse cannot close it.";

        if (WindowsNames.Contains(file) || InFolder(image, "Windows Defender") ||
            InFolder(image, "Windows Defender Advanced Threat Protection") ||
            (!string.IsNullOrEmpty(WindowsRoot) && image.StartsWith(WindowsRoot + @"\", StringComparison.OrdinalIgnoreCase)))
            return "Protected Windows or security component. Pulse cannot close it.";

        return null;
    }

    private static bool InFolder(string image, string name) =>
        image.Contains(@"\" + name + @"\", StringComparison.OrdinalIgnoreCase);
}
