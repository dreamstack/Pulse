using Microsoft.Win32.SafeHandles;
using Pulse.Core;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using static Pulse.Windows.Files.WindowsFileNative;

namespace Pulse.Windows.Files;

// The Shell resolves a name, whereas the user approved a particular file ID.
// Transfer that ID by handle to its own pinned, non-writable namespace before
// giving the Shell a name. An editor recreating the original never becomes a target.
internal static class RecycleGuard
{
    internal static Outcome Execute(WindowsFileSystem.FileLease source, Func<string,Outcome> recycle, CancellationToken token)
    {
        if (!source.CanRecycle || token.IsCancellationRequested) return new(State.Cancelled,"Review cancelled.");
        var original=source.Path;
        var parent=Path.GetDirectoryName(original)!;
        using var identity=WindowsIdentity.GetCurrent();
        if (identity.User is not { } owner || !source.Verify().Ok)
            return new(State.Changed,"The reviewed identity could not be pinned.");
        if (!new DriveInfo(original).DriveFormat.Equals("NTFS",StringComparison.OrdinalIgnoreCase))
            return new(State.Unsupported,"This action requires local NTFS access controls.");
        string name=".Pulse-review-"+Guid.NewGuid().ToString("N");
        var directory=new DirectoryInfo(Path.Combine(parent,name));
        var staged=Path.Combine(directory.FullName,Path.GetFileName(original));
        DirectorySecurity Protection(FileSystemRights rights)
        {
            var acl=new DirectorySecurity();
            acl.SetAccessRuleProtection(true,false);
            acl.AddAccessRule(new FileSystemAccessRule(owner,rights,AccessControlType.Allow));
            return acl;
        }
        // Create one fresh local folder. Its ACL never changes the parent, source file or machine policy.
        directory.Create(Protection(FileSystemRights.FullControl));
        using var pin=Open(directory.FullName,ReadAttributes|ReadData|Delete,3);
        if (pin.IsInvalid || !Describe(pin,true,out _).Ok || FinalPath(pin)!=directory.FullName)
            return new(State.Denied,"Cannot guard a temporary folder. The source was not moved.");
        bool moved=false;
        Outcome result=new(State.Unknown,"The operation was interrupted.");
        try
        {
            if (token.IsCancellationRequested) return new(State.Cancelled,"Review cancelled.");
            var ready=source.Verify();
            if (!ready.Ok) return ready;
            var rename=source.TransferReviewed(staged);
            if (!rename.Ok) return rename;
            moved=true;
            directory.SetAccessControl(Protection(FileSystemRights.ReadAndExecute | FileSystemRights.Delete));
            // Refuse if Windows did not actually remove the right to add or replace a name.
            using var probe=Open(directory.FullName,2,AllShares);
            if (!probe.IsInvalid || Marshal.GetLastWin32Error()!=5)
                result=new(State.Unsupported,"The temporary folder could not be protected.");
            else if (token.IsCancellationRequested) result=new(State.Cancelled,"Review cancelled.");
            else if (!source.VerifyAt(staged).Ok) result=new(State.Changed,"The staged file changed.");
            else result=recycle(staged);
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or COMException or System.Security.SecurityException)
        {
            result=new(State.Unknown,"Windows did not confirm the operation.");
        }
        finally
        {
            if (moved && !result.Ok && source.CurrentPath==staged)
            {
                var returned=source.TransferReviewed(original);
                if (!returned.Ok)
                    result=new(State.Unknown,$"Recovery required. Inspect {name} next to the original. No replacement was overwritten.");
            }
            // This handle identifies only our empty staging directory. Windows refuses nonempty folders.
            int emptyDirectoryDisposition=1;
            SetFileInformationByHandle(pin,4,ref emptyDirectoryDisposition,sizeof(int));
        }
        return result;
    }
    [DllImport("kernel32.dll", ExactSpelling=true)]
    [return:MarshalAs(UnmanagedType.Bool)]
    static extern bool SetFileInformationByHandle(SafeFileHandle directory,int type,ref int disposition,int bytes);
}
