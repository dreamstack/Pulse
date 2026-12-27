using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Pulse.App.Controls;
using static Checks;
using System.Windows.Controls;
using Rectangle=System.Drawing.Rectangle;

namespace Pulse.Ui.Tests;

public static partial class UiChecks
{
    [StructLayout(LayoutKind.Sequential)]
    struct Bounds {public int Left,Top,Right,Bottom;}
    [DllImport("user32.dll")] static extern bool GetWindowRect(nint hwnd,out Bounds rect);
    [DllImport("user32.dll")] static extern bool SetWindowPos(nint hwnd,nint after,int x,int y,int width,int height,int flags);
    [DllImport("user32.dll")] static extern nint SendMessageW(nint hwnd,int message,nint edge,ref Bounds rectangle);
    static nint Handle=>new WindowInteropHelper(Main).Handle;
    static async Task ScrollApps(bool last)
    {
        var list=Find<ListBox>(Main,"Running applications");
        list.ScrollIntoView(list.Items[last?list.Items.Count-1:0]);
        await Idle();
    }
    static Rectangle BoundsNow()
    {
        That(GetWindowRect(Handle,out var r));
        return Rectangle.FromLTRB(r.Left,r.Top,r.Right,r.Bottom);
    }
    static void CheckSize(int width,int height)
    {
        var r=BoundsNow();
        var scale=VisualTreeHelper.GetDpi(Main).DpiScaleX;
        Console.WriteLine($"Physical dashboard {r.Width}×{r.Height}, layout {Main.ActualWidth:F1}×{Main.ActualHeight:F1}, scale {scale}.");
        Equal(width,r.Width);
        Equal(height,r.Height);
        That(Math.Abs(Main.ActualWidth*scale-width)<1 && Math.Abs(Main.ActualHeight*scale-height)<1);
    }

    static async Task ResizeAndCheck(int width,int height)
    {
        That(SetWindowPos(Handle,0,0,0,width,height,0x16));
        await Idle();
        var area=System.Windows.Forms.Screen.FromHandle(Handle).WorkingArea;
        CheckSize(Math.Min(area.Width,Math.Clamp(width,854,1280)),Math.Min(area.Height,Math.Clamp(height,480,1280)));
    }

    public static async Task Test_U06_DashboardBounds()
    {
        var work=new Rectangle(-1366,40,1366,728);
        Equal(new Rectangle(-1366,40,1280,728),WindowPlacement.FitDashboard(new(-2190,-60,1900,1400),work));
        Equal(new Rectangle(80,20,1280,1280),WindowPlacement.FitDashboard(new(80,20,1700,1600),new(0,0,2560,1400)));
        Equal(new Rectangle(-854,288,854,480),WindowPlacement.FitDashboard(new(-40,580,300,10),work));
        var tiny=new Rectangle(0,0,800,420);
        Equal(tiny,WindowPlacement.FitDashboard(new(15,5,990,1000),tiny));
        // Exercise all eight drag directions against the fixture's own HWND.
        for(int edge=1;edge<=8;edge++)
        {
            foreach(int side in new[]{225,1700})
            {
                var rect=new Bounds{Left=20,Top=10,Right=20+side,Bottom=10+side};
                That(SendMessageW(Handle,0x0214,edge,ref rect)==1);
                Equal(Math.Clamp(side,854,1280),rect.Right-rect.Left);
                Equal(Math.Min(System.Windows.Forms.Screen.FromHandle(Handle).WorkingArea.Height,Math.Clamp(side,480,1280)),rect.Bottom-rect.Top);
                if(edge is 1 or 4 or 7)Equal(20+side,rect.Right);else Equal(20,rect.Left);
                if(edge is 3 or 4 or 5)Equal(10+side,rect.Bottom);else Equal(10,rect.Top);
            }
        }
        Console.WriteLine("All eight sizing edges preserve opposite bounds at the minimum and maximum.");
        await ResizeAndCheck(2700,1500);
        await ResizeAndCheck(400,250);
        foreach(var page in new[]{"Storage","GPU","Settings","AI models","Overview"})
        {
            shell.Main.Navigate(page);
            await Capture(Main,"minimum-"+page.Split(' ')[0]);
            var button=Find<Button>(Main,page=="Storage"?"OpenRecycleBin":"SettingsTab");
            var edge=button.TranslatePoint(new(button.ActualWidth,button.ActualHeight),Main);
            That(edge.X<=Main.ActualWidth+1 && edge.Y<=Main.ActualHeight+1,"Header out of view");
        }
        await ResizeAndCheck(1064,615);
        Main.WindowState=WindowState.Maximized;
        await Idle();
        var full=BoundsNow();
        Console.WriteLine($"Maximized {full.Width}×{full.Height}");
        var desktop=System.Windows.Forms.Screen.FromHandle(Handle).WorkingArea;
        That(full.Width>=desktop.Width && full.Height>=desktop.Height,"Maximize reduced the work area.");
        Main.WindowState=WindowState.Normal;
        await Idle();
        CheckSize(1064,615);
        Main.WindowState=WindowState.Minimized;
        await Idle();
        shell.ShowDashboard();
        await Idle();
        CheckSize(1064,615);
        await ResizeAndCheck(1280,720);
        var origin=BoundsNow();
        foreach(var monitor in System.Windows.Forms.Screen.AllScreens)
        {
            var area=monitor.WorkingArea;
            Console.WriteLine($"Monitor {area.Width}×{area.Height}");
            if(area.Width<1280 || area.Height<720)continue;
            That(SetWindowPos(Handle,0,area.Left+10,area.Top+10,1280,720,0x14));
            await Task.Delay(240);
            var size=BoundsNow();
            Console.WriteLine($"On monitor {size.Width}×{size.Height}, DPI {VisualTreeHelper.GetDpi(Main).PixelsPerInchX}.");
            That(area.Contains(size) && size.Width is >=854 and <=1280 && size.Height is >=480 and <=1280);
            That(SetWindowPos(Handle,0,area.Left,area.Top,1280,1280,0x14));
            await Idle();
            CheckSize(1280,Math.Min(area.Height,1280));
            That(area.Contains(BoundsNow()),"Tall dashboard exceeded the work area.");
            await ResizeAndCheck(1400,1600);
            if(area.Height>=1280)
            {
                await Capture(Main,"square-overview");
                Main.WindowState=WindowState.Maximized;
                await Idle();
                Main.WindowState=WindowState.Normal;
                await Idle();
                CheckSize(1280,1280);
                await ResizeAndCheck(900,1130);
            }
            await ResizeAndCheck(620,300);
            var canvas=(FrameworkElement)Main.Content;
            That(canvas.ActualWidth>=852 && canvas.ActualHeight>=478,"Readable layout lost after moving.");
            if(VisualTreeHelper.GetDpi(Main).DpiScaleX==1)await Capture(Main,"minimum-secondary");
        }
        That(SetWindowPos(Handle,0,origin.X,origin.Y,1280,720,0x14));
        await Task.Delay(240);
        await ResizeAndCheck(1280,720);
    }
}
