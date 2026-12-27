using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Pulse.App.Controls;
using Pulse.Core;

namespace Pulse.App;

/// The notification icon is also the compact taskbar widget. Only redraw it when a
/// visible pixel changes. Keep the native icon alive while NotifyIcon is using it.
internal sealed class TrayMeter : IDisposable
{
    Icon? icon;
    (int Level, bool Warning)? rendered;

    internal static (int Level, bool Warning, string Text) Describe(IShell source)
    {
        var frame = source.Current;
        var adapter = frame.Adapters.FirstOrDefault(a => a.Key == source.DeviceKey);
        bool stale = Ui.IsStale(frame, source.Settings.IntervalMs);
        bool ready = !stale && frame.State is State.Success or State.Partial;
        int level = -1;
        if (ready && adapter?.Used is long used && adapter.Capacity is long total &&
            total > 0 && used >= 0 && used <= total)
            level = (int)Math.Round(24d * used / total);

        string? warning = source.TempWarning;
        var text = stale ? "Pulse · Readings stale" : !ready ? "Pulse · Waiting for readings" :
            $"Pulse · VRAM {Ui.Capacity(adapter?.Used, adapter?.Capacity)}   {Ui.Degrees(adapter?.Celsius)}\n" +
            $"CPU {Ui.Percent(frame.Cpu)}   RAM {Ui.Capacity(frame.RamUsed, frame.RamCapacity)}";
        text += warning is null ? "\nClick to expand" : "\n" + warning;
        return (level, warning != null, text.Length <= 127 ? text : text[..126] + "…");
    }

    public void Update(NotifyIcon tray, IShell source)
    {
        var (level, warning, text) = Describe(source);
        try
        {
            if (tray.Text != text) tray.Text = text;
            if (rendered == (level,warning)) return;
            var next = Draw(level,warning);
            try { tray.Icon = next; }
            catch { next.Dispose(); throw; }
            icon?.Dispose();
            icon = next;
            rendered = (level,warning);
        }
        catch (Exception ex) when (ex is ExternalException or ArgumentException or InvalidOperationException)
        {
            // Explorer can restart while a sample is being delivered. Keep the dashboard live.
            rendered = null;
        }
    }

    static Icon Draw(int level, bool warning)
    {
        using var bitmap = new Bitmap(32,32);
        using (var g = Graphics.FromImage(bitmap))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using var back = new SolidBrush(Color.FromArgb(19,30,33));
            using var face = new GraphicsPath();
            face.AddArc(0,0,14,14,180,90);
            face.AddArc(18,0,14,14,270,90);
            face.AddArc(18,18,14,14,0,90);
            face.AddArc(0,18,14,14,90,90);
            face.CloseFigure();
            g.FillPath(back,face);
            using var mint = new SolidBrush(Color.FromArgb(103,242,198));
            using var line = new Pen(mint,3.1f) { StartCap=LineCap.Round, EndCap=LineCap.Round, LineJoin=LineJoin.Round };
            int y = level < 0 ? 4 : 0;
            g.DrawLines(line,new PointF[] { new(4,14+y),new(8,14+y),new(11,8+y),new(15,20+y),
                new(19,5+y),new(23,14+y),new(28,14+y) });
            if (level >= 0)
            {
                g.SmoothingMode = SmoothingMode.None;
                using var track = new SolidBrush(Color.FromArgb(79,97,103));
                g.FillRectangle(track,4,24,24,4);
                if (level > 0) g.FillRectangle(mint,4,24,level,4);
            }
            if (warning)
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.FillEllipse(back,20,-2,14,14);
                using var alert = new SolidBrush(Color.FromArgb(255,99,105));
                g.FillEllipse(alert,22,0,10,10);
            }
        }
        var handle = bitmap.GetHicon();
        try
        {
            using var borrowed = Icon.FromHandle(handle);
            return (Icon)borrowed.Clone();
        }
        finally { DestroyIcon(handle); }
    }

    [DllImport("user32.dll")]
    static extern bool DestroyIcon(nint iconHandle);

    public void Dispose() => icon?.Dispose();
}
