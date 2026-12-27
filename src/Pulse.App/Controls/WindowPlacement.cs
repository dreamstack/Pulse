using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace Pulse.App.Controls;

internal static partial class WindowPlacement
{
    private const uint NoZOrder = 0x0004;
    private const uint NoActivate = 0x0010;

    // Shell clicks and monitor work areas are in physical pixels. Resolve the destination
    // before placing the window so a mixed-DPI transition cannot push it over the taskbar.
    internal static System.Drawing.Rectangle FlyoutBounds(System.Drawing.Rectangle work,
        int anchorX, int width, int height, int gap)
    {
        int w = Math.Min(width, Math.Max(1, work.Width - 2 * gap));
        int h = Math.Min(height, Math.Max(1, work.Height - 2 * gap));
        int x = Math.Clamp(anchorX - w / 2, work.Left + gap, Math.Max(work.Left + gap, work.Right - w - gap));
        return new(x, work.Bottom - h - gap, w, h);
    }

    public static void PlaceFlyout(Window window, System.Drawing.Point? anchor)
    {
        var handle = new WindowInteropHelper(window).EnsureHandle();
        var point = anchor ?? System.Drawing.Point.Empty;
        var monitor = MonitorFromPoint(new NativePoint { X=point.X, Y=point.Y }, 1);
        var info = new MonitorInfo { Size=Marshal.SizeOf<MonitorInfo>() };
        if (monitor == 0 || !GetMonitorInfo(monitor, ref info)) return;
        var work = System.Drawing.Rectangle.FromLTRB(info.Work.Left, info.Work.Top, info.Work.Right, info.Work.Bottom);
        double scale = GetDpiForMonitor(monitor, 0, out uint dpi, out _) == 0 && dpi > 0
            ? dpi / 96d : Math.Max(1, GetDpiForWindow(handle) / 96d);
        var bounds = FlyoutBounds(work, anchor?.X ?? work.Right, (int)Math.Round(window.Width * scale),
            (int)Math.Round(window.Height * scale), (int)Math.Round(10 * scale));
        SetWindowPos(handle, 0, bounds.X, bounds.Y, bounds.Width, bounds.Height, NoZOrder | NoActivate);
    }

    public static void KeepOnScreen(Window window, bool snap, bool reset = false)
    {
        var handle = new WindowInteropHelper(window).Handle;
        if (handle == 0 || !GetWindowRect(handle, out var bounds))
            return;

        nint monitor = reset ? MonitorFromPoint(default, 1) : MonitorFromWindow(handle, 2);
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (monitor == 0 || !GetMonitorInfo(monitor, ref info))
            return;

        var work = info.Work;
        double scale = Math.Max(1, GetDpiForWindow(handle) / 96d);
        int margin = (int)Math.Round(12 * scale);
        int width = Math.Min(bounds.Right - bounds.Left, work.Right - work.Left);
        int height = Math.Min(bounds.Bottom - bounds.Top, work.Bottom - work.Top);
        int left = reset ? work.Right - width - margin : bounds.Left;
        int top = reset ? work.Top + margin : bounds.Top;

        left = Math.Clamp(left, work.Left, work.Right - width);
        top = Math.Clamp(top, work.Top, work.Bottom - height);
        if (snap && !reset)
        {
            left = Snap(left, work.Left, work.Right - width, margin);
            top = Snap(top, work.Top, work.Bottom - height, margin);
        }
        if (left != bounds.Left || top != bounds.Top || width != bounds.Right - bounds.Left || height != bounds.Bottom - bounds.Top)
            SetWindowPos(handle, 0, left, top, width, height, NoZOrder | NoActivate);
    }

    private static int Snap(int value, int minimum, int maximum, int distance)
    {
        if (value - minimum <= distance)
            return minimum;
        return maximum - value <= distance ? maximum : value;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left, Top, Right, Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint
    {
        public int X, Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public int Size;
        public NativeRect Monitor, Work;
        public int Flags;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(nint window, out NativeRect bounds);

    [DllImport("user32.dll")]
    private static extern nint MonitorFromWindow(nint window, uint flags);

    [DllImport("user32.dll")]
    private static extern nint MonitorFromPoint(NativePoint point, uint flags);

    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfo(nint monitor, ref MonitorInfo info);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(nint window);

    [DllImport("Shcore.dll")]
    private static extern int GetDpiForMonitor(nint monitor, int type, out uint x, out uint y);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(nint window, nint insertAfter, int x, int y, int width, int height, uint flags);
}
