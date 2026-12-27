using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Pulse.App.Controls;

internal static class BinIcon
{
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    private struct StockIcon
    {
        public uint Size;
        public nint Handle;
        public int Index,Resource;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=260)] public string Path;
    }
    [DllImport("shell32.dll",ExactSpelling=true)]
    private static extern int SHGetStockIconInfo(int id,uint flags,ref StockIcon result);
    [DllImport("user32.dll")] private static extern bool DestroyIcon(nint handle);

    private static readonly Lazy<ImageSource?> empty=new(()=>Load(31));
    private static readonly Lazy<ImageSource?> full=new(()=>Load(32));
    public static ImageSource? Get(bool occupied) => (occupied?full:empty).Value;
    private static ImageSource? Load(int id)
    {
        var result=new StockIcon{ Size=(uint)Marshal.SizeOf<StockIcon>(),Path="" };
        try
        {
            if(SHGetStockIconInfo(id,0x100,ref result)!=0 || result.Handle==0)return null;
            var icon=Imaging.CreateBitmapSourceFromHIcon(result.Handle,Int32Rect.Empty,BitmapSizeOptions.FromEmptyOptions());
            icon.Freeze();
            return icon;
        }
        catch(Exception ex) when(ex is COMException or ArgumentException or InvalidOperationException){return null;}
        finally{if(result.Handle!=0)DestroyIcon(result.Handle);}
    }
}
