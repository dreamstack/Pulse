using Pulse.App.Controls;
using Pulse.Core;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shell;

namespace Pulse.App.Themes;

internal static class Backdrop
{
    private const int DarkMode = 20, SystemBackdrop = 38, None = 1, Acrylic = 3;

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(nint window, int attribute, ref int value, int size);

    internal static bool Apply(Window window, Settings settings)
    {
        if (PresentationSource.FromVisual(window) is not HwndSource source || source.CompositionTarget == null)
            return false;
        bool glass = settings.FrostedGlass && !settings.HighContrast && !SystemParameters.HighContrast;
        if (OperatingSystem.IsWindowsVersionAtLeast(10,0,22621))
        {
            int dark = 1, mode = glass ? Acrylic : None;
            DwmSetWindowAttribute(source.Handle,DarkMode,ref dark,sizeof(int));
            int status = DwmSetWindowAttribute(source.Handle,SystemBackdrop,ref mode,sizeof(int));
            glass &= status == 0;
        }
        else glass = false;
        var chrome = WindowChrome.GetWindowChrome(window);
        chrome.GlassFrameThickness = glass ? WindowChrome.GlassFrameCompleteThickness : new Thickness(0);
        source.CompositionTarget.BackgroundColor = glass ? Colors.Transparent : Colors.Black;
        Ui.Color(window, Window.BackgroundProperty, glass ? "WindowTint" : "Background");
        return glass;
    }
}
