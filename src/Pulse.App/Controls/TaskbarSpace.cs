using System.Runtime.InteropServices;
using System.Windows.Automation;
using System.Drawing;

namespace Pulse.App.Controls;

// The Windows 11 shell has no public plug-in slot for a wide deskband. Only
// measure control bounds. Never subclass, reparent, inject into or resize Explorer.
internal static class TaskbarSpace
{
    internal readonly record struct Layout(Rectangle Bar, Rectangle Slot, int Dpi, int Controls);
    internal static Rectangle Choose(Rectangle bar, int dpi, IEnumerable<Rectangle> occupied)
    {
        int Scale(double n) => (int)Math.Ceiling(n*dpi/96d);
        int min=Scale(103), margin=Scale(6), full=Scale(338), height=Math.Min(Scale(41),bar.Height-Scale(4));
        if (height<Scale(26) || bar.Width<bar.Height) return Rectangle.Empty;
        var taken=occupied.Where(r=>r.IntersectsWith(bar)&&r.Width>0&&r.Height>0).OrderBy(r=>r.Left).ToArray();
        if (taken.Length==0) return Rectangle.Empty;
        int left=bar.Left+margin;
        Rectangle best=Rectangle.Empty;
        foreach (var r in taken.Append(new Rectangle(bar.Right,bar.Top,1,bar.Height)))
        {
            int width=Math.Min(full,r.Left-margin-left);
            if (width>=min && width>best.Width)
                best=new Rectangle(left,bar.Top+(bar.Height-height)/2,width,height);
            left=Math.Max(left,r.Right+margin);
        }
        return best;
    }

    public static Layout Read()
    {
        nint hwnd=FindWindow("Shell_TrayWnd",null);
        if (hwnd==0 || !GetWindowRect(hwnd,out var rc)) return default;
        var bar=Rectangle.FromLTRB(rc.Left,rc.Top,rc.Right,rc.Bottom);
        int dpi=(int)GetDpiForWindow(hwnd);
        if(dpi<=0) return default;
        List<Rectangle> used=[];
        var notify=FindWindowEx(hwnd,0,"TrayNotifyWnd",null);
        if (notify!=0 && GetWindowRect(notify,out var tray))
            used.Add(Rectangle.FromLTRB(tray.Left,tray.Top,tray.Right,tray.Bottom));
        int controls=0;
        try
        {
            var root=AutomationElement.FromHandle(hwnd);
            var request=new CacheRequest { AutomationElementMode=AutomationElementMode.None };
            request.Add(AutomationElement.BoundingRectangleProperty);
            request.Add(AutomationElement.ControlTypeProperty);
            using (request.Activate())
            {
                foreach(AutomationElement el in root.FindAll(TreeScope.Descendants,Condition.TrueCondition))
                {
                    var area=el.Cached.BoundingRectangle;
                    if (area.IsEmpty || area.Width<1 || area.Height<1 || area.Width>=bar.Width*.9) continue;
                    var type=el.Cached.ControlType;
                    if (type==ControlType.Pane || type==ControlType.ToolBar || type==ControlType.Group ||
                        type==ControlType.Window || type==ControlType.List) continue;
                    var box=Rectangle.FromLTRB((int)area.Left,(int)area.Top,(int)Math.Ceiling(area.Right),(int)Math.Ceiling(area.Bottom));
                    if(!bar.IntersectsWith(box)) continue;
                    used.Add(box);
                    if (type==ControlType.Button || type==ControlType.ListItem) controls++;
                }
            }
        }
        catch(Exception e) when(e is COMException or InvalidOperationException or ElementNotAvailableException or ArgumentException or UnauthorizedAccessException)
        { return new(bar,Rectangle.Empty,dpi,0); }
        return new(bar,controls>=2 ? Choose(bar,dpi,used) : Rectangle.Empty,dpi,controls);
    }

    public static bool Exposed(Layout layout)
    {
        if(layout.Slot.IsEmpty) return false;
        nint bar=FindWindow("Shell_TrayWnd",null);
        if (bar==0 || !IsWindowVisible(bar) || !GetWindowRect(bar,out var current) ||
            current.Top != layout.Bar.Top || current.Left != layout.Bar.Left) return false;
        var screen=System.Windows.Forms.Screen.FromRectangle(layout.Bar).Bounds;
        if(!screen.Contains(layout.Slot)) return false;
        var active=GetForegroundWindow();
        // Explorer's desktop can cover the whole monitor just after sign-in or unlock.
        return active==0 || active==bar || active==GetShellWindow() || !GetWindowRect(active,out var area) ||
            area.Left>screen.Left || area.Right<screen.Right || area.Top>screen.Top || area.Bottom<screen.Bottom;
    }

    [StructLayout(LayoutKind.Sequential)] private struct Rect { public int Left,Top,Right,Bottom; }
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern nint FindWindow(string cls,string? name);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern nint FindWindowEx(nint parent,nint after,string cls,string? name);
    [DllImport("user32.dll")] static extern bool GetWindowRect(nint window,out Rect rect);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(nint window);
    [DllImport("user32.dll")] static extern uint GetDpiForWindow(nint window);
    [DllImport("user32.dll")] static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] static extern nint GetShellWindow();
}
