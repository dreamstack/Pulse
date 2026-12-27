using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using Rectangle = System.Drawing.Rectangle;

namespace Pulse.App.Controls;

internal static partial class WindowPlacement
{
    internal const int SmallWidth=854, SmallHeight=480, LargeWidth=1280, LargeHeight=1280;
    internal const int InitialHeight=720;

    // WindowChrome has no separate frame. Enforce the limits on the physical
    // window rectangle, independent of the DPI where the handle was created.
    internal static Rectangle FitDashboard(Rectangle requested, Rectangle work)
    {
        int w=Math.Min(work.Width,Math.Clamp(requested.Width,SmallWidth,LargeWidth));
        int h=Math.Min(work.Height,Math.Clamp(requested.Height,SmallHeight,LargeHeight));
        return new(Math.Clamp(requested.X,work.Left,work.Right-w),
            Math.Clamp(requested.Y,work.Top,work.Bottom-h),w,h);
    }

    internal static void TrackDashboard(Window window)
    {
        var handle=new WindowInteropHelper(window).Handle;
        var source=HwndSource.FromHwnd(handle);
        bool pending=false;
        source.AddHook(Constrain);
        window.Closed+=(_,_)=>{if(!source.IsDisposed)source.RemoveHook(Constrain);};
        void Recheck()
        {
            if(pending)return;
            pending=true;
            window.Dispatcher.BeginInvoke(()=>
            {
                pending=false;
                if(window.IsVisible && !source.IsDisposed)Place(false);
            },DispatcherPriority.Loaded);
        }
        window.StateChanged+=(_,_)=>Recheck();
        window.DpiChanged+=(_,_)=>Recheck();
        window.IsVisibleChanged+=(_,_)=>Recheck();
        Place(true);

        bool Restored()=>!IsIconic(handle) && !IsZoomed(handle);
        void Place(bool center)
        {
            if(!Restored() || !GetWindowRect(handle,out var r))return;
            var work=System.Windows.Forms.Screen.FromHandle(handle).WorkingArea;
            var current=Rectangle.FromLTRB(r.Left,r.Top,r.Right,r.Bottom);
            var target=center ? new Rectangle(work.Left+(work.Width-LargeWidth)/2,
                work.Top+(work.Height-InitialHeight)/2,LargeWidth,InitialHeight) : current;
            var fit=FitDashboard(target,work);
            if(current!=fit)SetWindowPos(handle,0,fit.X,fit.Y,fit.Width,fit.Height,NoZOrder|NoActivate);
        }

        nint Constrain(nint hwnd,int message,nint edge,nint data,ref bool handled)
        {
            const int sizing=0x0214,positionChanging=0x0046,exitSizeMove=0x0232,displayChanged=0x007e,settingsChanged=0x001a;
            if(message is exitSizeMove or displayChanged or settingsChanged)Recheck();
            if(message is not (sizing or positionChanging) || data==0 || !Restored())return 0;
            if(message==sizing)
            {
                // Keep the opposite side fixed when the user drags the top or left edge.
                var r=Marshal.PtrToStructure<NativeRect>(data);
                var fit=FitDashboard(Rectangle.FromLTRB(r.Left,r.Top,r.Right,r.Bottom),
                    System.Windows.Forms.Screen.FromHandle(handle).WorkingArea);
                if((int)edge is 1 or 4 or 7)r.Left=r.Right-fit.Width;
                else r.Right=r.Left+fit.Width;
                if((int)edge is 3 or 4 or 5)r.Top=r.Bottom-fit.Height;
                else r.Bottom=r.Top+fit.Height;
                Marshal.StructureToPtr(r,data,false);
                handled=true;
                return 1;
            }
            // Windows can also resize without an interactive sizing loop, for
            // example during Snap, restore or a change of display scale.
            var pos=Marshal.PtrToStructure<WindowPos>(data);
            const uint noSize=1,noMove=2;
            if((pos.Flags&noSize)!=0)return 0;
            var rect=new Rectangle(pos.X,pos.Y,pos.Width,pos.Height);
            var display=(pos.Flags&noMove)!=0 ? System.Windows.Forms.Screen.FromHandle(handle) :
                System.Windows.Forms.Screen.FromRectangle(rect);
            var size=FitDashboard(rect,display.WorkingArea);
            if(pos.Width!=size.Width || pos.Height!=size.Height)
            {
                pos.Width=size.Width;
                pos.Height=size.Height;
                Marshal.StructureToPtr(pos,data,false);
            }
            return 0;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowPos
    {
        public nint Handle,After;
        public int X,Y,Width,Height;
        public uint Flags;
    }
    [DllImport("user32.dll")] private static extern bool IsIconic(nint handle);
    [DllImport("user32.dll")] private static extern bool IsZoomed(nint handle);
}
