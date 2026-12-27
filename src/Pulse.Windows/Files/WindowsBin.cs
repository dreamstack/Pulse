using Pulse.Core;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Principal;
using static Pulse.Windows.Files.BinShell;
using static Pulse.Windows.Files.WindowsFileNative;

namespace Pulse.Windows.Files;

public sealed class WindowsBin : IRecycleBin
{
    public Task<BinTotals?> ReadAsync() => Task.Run(WindowsRecycle.QueryAll);

    public Outcome Open()
    {
        try
        {
            var explorer=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe");
            using var client=Process.Start(new ProcessStartInfo(explorer,"shell:RecycleBinFolder"){UseShellExecute=true});
            return new(State.Success,"Opened Recycle Bin.");
        }
        catch(Exception ex) when(ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        { return new(State.Unsupported,"Windows could not open the Recycle Bin."); }
    }

    public Task<BinCheck> ExpireAsync(BinRetention rule,CancellationToken token) =>
        Run(rule,token);

    // A null policy makes the integration probe read-only, including in a nonempty live bin.
    internal static Task<BinCheck> ProbeAsync() => Run(null,CancellationToken.None);

    private static Task<BinCheck> Run(BinRetention? rule,CancellationToken token)
    {
        var done=new TaskCompletionSource<BinCheck>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread=new Thread(()=>
        {
            var result=new BinCheck(0,0,0,false);
            try
            {
                if(OleInitialize(0)>=0)
                {
                    try { result=InspectBin(rule,token); }
                    finally { OleUninitialize(); }
                }
                done.TrySetResult(result);
            }
            catch(Exception ex){done.TrySetException(ex);}
        }){IsBackground=true,Name="Pulse bin review"};
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return done.Task;
    }

    private static BinCheck InspectBin(BinRetention? rule,CancellationToken token)
    {
        using var user=WindowsIdentity.GetCurrent();
        var now=DateTimeOffset.UtcNow;
        IItem? bin=null;
        object? enumeration=null,transfer=null;
        int reviewed=0,removed=0,skipped=0;
        BinCheck Finish(bool complete=false)=>new(reviewed,removed,skipped,complete);
        try
        {
            if(token.IsCancellationRequested || user.User?.Value is not string sid || rule?.Valid(now)==false ||
                SHGetKnownFolderItem(Folder,0,0,typeof(IItem).GUID,out bin)!=0 || bin==null ||
                bin.BindToHandler(0,EnumHandler,typeof(IItems).GUID,out enumeration)!=0 || enumeration is not IItems items ||
                bin.BindToHandler(0,TransferHandler,typeof(IBinTransfer).GUID,out transfer)!=0 || transfer is not IBinTransfer handler)
                return Finish();
            while(!token.IsCancellationRequested)
            {
                var hr=items.Next(1,out var item,out var fetched);
                try
                {
                    if(hr==1 && fetched==0)return Finish(true);
                    if(hr!=0 || item==null || fetched!=1)return Finish();
                    reviewed++;
                    if(!TryRead(item,bin,sid,out var path,out var time)){skipped++;continue;}
                    if(rule==null || !rule.Eligible(time,now))continue;
                    if(RemoveVerified(handler,bin,item,sid,path,time,rule,now,token))removed++;
                    else skipped++;
                }
                catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or COMException or
                    ArgumentException or InvalidCastException or NotSupportedException){skipped++;}
                finally{Release(item);}
            }
            return Finish();
        }
        finally{Release(transfer);Release(enumeration);Release(bin);}
    }

    internal static bool OwnedPath(string path,string sid)
    {
        if(!Profile.Local(path) || path[2]!='\\' || !sid.StartsWith("S-1-",StringComparison.Ordinal) ||
            sid.Contains('\\') || path.Contains('/') || path.EndsWith('.') || path.EndsWith(' '))return false;
        string prefix=path[..3]+@"$Recycle.Bin\"+sid+@"\";
        return path.StartsWith(prefix+"$R",StringComparison.OrdinalIgnoreCase) &&
            path.Length>prefix.Length+2 && !path.AsSpan(prefix.Length).Contains('\\');
    }

    private static bool TryRead(IItem item,IItem bin,string sid,out string path,out DateTimeOffset time)
    {
        path="";time=default;
        if(item.GetParent(out var parent)!=0 || parent==null)return false;
        try
        {
            if(parent.Compare(bin,0x10000000,out var order)!=0 || order!=0)return false;
        }
        finally{Release(parent);}
        if(item is not IItem2 props || props.GetFileTime(DateDeleted,out var date)!=0 || date<=0)return false;
        time=DateTimeOffset.FromFileTime(date).ToUniversalTime();
        if(item.GetDisplayName(0x80058000,out var name)!=0 || name==0)return false;
        try {path=Marshal.PtrToStringUni(name)??"";}
        finally{Marshal.FreeCoTaskMem(name);}
        return OwnedPath(path,sid);
    }

    // Hold the directory chain and the observed file open. The only deletion primitive
    // accepts the original Shell child, never an arbitrary name or restored location.
    private static bool RemoveVerified(IBinTransfer handler,IItem bin,IItem item,string sid,string path,
        DateTimeOffset time,BinRetention rule,DateTimeOffset now,CancellationToken token)
    {
        if(GetDriveTypeW(path[..3])!=3)return false;
        var folder=Path.GetDirectoryName(path)!;
        using var root=WindowsFileNative.Open(Path.GetDirectoryName(folder)!,ReadAttributes,3);
        using var parent=WindowsFileNative.Open(folder,ReadAttributes,3);
        if(root.IsInvalid || parent.IsInvalid || !Describe(root,true,out _).Ok || !Describe(parent,true,out _).Ok ||
           !folder.Equals(FinalPath(parent),StringComparison.OrdinalIgnoreCase))return false;
        using var pin=WindowsFileNative.Open(path,ReadAttributes,5);
        if(pin.IsInvalid || !Describe(pin,false,out var metadata).Ok || metadata is not {Links:1} ||
            !path.Equals(FinalPath(pin),StringComparison.OrdinalIgnoreCase))return false;
        using var current=WindowsFileNative.Open(path,ReadAttributes,5);
        if(current.IsInvalid || !Describe(current,false,out var fresh).Ok || metadata!=fresh ||
           !TryRead(item,bin,sid,out var verified,out var timestamp) || path!=verified ||
           !path.Equals(FinalPath(pin),StringComparison.OrdinalIgnoreCase))return false;
        return Commit(rule,now,time,timestamp,token,()=>handler.RemoveItem(item,0)==0);
    }

    internal static bool Commit(BinRetention rule, DateTimeOffset now,DateTimeOffset original,
        DateTimeOffset verified,CancellationToken token,Func<bool> remove) =>
        verified==original && rule.Eligible(verified,now) && !token.IsCancellationRequested && remove();
}
