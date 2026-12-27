using System.Runtime.InteropServices;
using Pulse.Core;

[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("Pulse.Windows.Tests")]

namespace Pulse.Windows.Files;

public sealed class WindowsRecycle : IStorageRecycle
{
    private static readonly Guid TransferHandler = new("d5e346a1-f753-4932-b403-4574800e2498");
    private static readonly Guid RecycleFolder = new("b7534046-3ecb-4c18-be4e-64cd4cb7d6ac");

    public Task<Outcome> RecycleAsync(IStorageFile file, CancellationToken token) =>
        file is WindowsFileSystem.FileLease { CanRecycle: true } lease
            ? OnSta(() => Perform(lease, token), token)
            : Task.FromResult(new Outcome(State.Denied, "The verified Windows recycle lease is required."));

    // Resolve the documented Shell interfaces against a fixture without invoking a file operation.
    internal static Task<Outcome> ProbeBindingAsync(IStorageFile file) => OnSta(() =>
    {
        using var binding = new RecycleBinding();
        return binding.Open(file.Path);
    }, CancellationToken.None);

    private static Task<Outcome> OnSta(Func<Outcome> work, CancellationToken token)
    {
        if (token.IsCancellationRequested) return Task.FromResult(Cancelled());
        var completion = new TaskCompletionSource<Outcome>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            Outcome outcome;
            var initialized = OleInitialize(0);
            if (initialized < 0) outcome = new(State.Unsupported, "Windows Shell initialization failed.");
            else
            {
                try { outcome = work(); }
                catch (Exception error) when (error is COMException or IOException or InvalidCastException or UnauthorizedAccessException)
                {
                    outcome = Uncertain();
                }
                finally { OleUninitialize(); }
            }
            completion.SetResult(outcome);
        }) { IsBackground = true, Name = "Pulse recycle" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return completion.Task;
    }

    private static Outcome Perform(WindowsFileSystem.FileLease file, CancellationToken token)
    {
        if (token.IsCancellationRequested) return Cancelled();
        var drive = file.Path[..3];
        if (WindowsFileNative.GetDriveTypeW(drive) != 3) return Unavailable();
        var info = new RecycleBinInfo { Size = (uint)Marshal.SizeOf<RecycleBinInfo>() };
        if (SHQueryRecycleBinW(drive, ref info) < 0) return Unavailable();

        return RecycleGuard.Execute(file, staged => Transfer(file,staged,token),token);
    }
    private static Outcome Transfer(WindowsFileSystem.FileLease file,string staged,CancellationToken token)
    {
        using var binding = new RecycleBinding();
        var bound = binding.Open(staged);
        if (!bound.Ok) return bound;
        var verified = file.VerifyAt(staged);
        if (!verified.Ok) return verified;
        if (token.IsCancellationRequested) return Cancelled();

        // RecycleItem is a distinct Shell operation. The interface below deliberately exposes no delete operation.
        var result = binding.Transfer!.RecycleItem(binding.Item!, binding.Bin!, 0, out var destination);
        try
        {
            var verifiedDestination = result == 0 && destination is not null && ConfirmRecycled(file, ShellPath(destination));
            return Reconcile(result, result != 0 && file.VerifyAt(staged).Ok, verifiedDestination, token.IsCancellationRequested);
        }
        finally { Release(destination); }
    }

    internal static Outcome Reconcile(int result, bool sourceStillVerified, bool verifiedDestination, bool cancelled)
    {
        if (result == 0 && verifiedDestination) return new(State.Success, "Moved to the Recycle Bin.");
        if (result == 0 || !sourceStillVerified) return Uncertain();
        if (cancelled || result == unchecked((int)0x80270000) || result == unchecked((int)0x80270001)) return Cancelled();
        return result switch
        {
            unchecked((int)0x80270037) => new(State.Unsupported, "The file exceeds the Recycle Bin limit. The source was left in place."),
            unchecked((int)0x8027003A) => new(State.Unsupported, "The Recycle Bin is unavailable. The source was left in place."),
            _ => Unavailable()
        };
    }

    private static bool ConfirmRecycled(WindowsFileSystem.FileLease file, string? destination)
    {
        var prefix = file.Path[..3] + "$Recycle.Bin\\";
        if (file.CurrentPath is { } physical && physical.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return true;
        if (destination is null || !destination.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return false;
        using var recycled = WindowsFileNative.Open(destination, WindowsFileNative.ReadAttributes, WindowsFileNative.AllShares);
        return !recycled.IsInvalid && WindowsFileNative.Describe(recycled, false, out var metadata).Ok &&
            metadata?.Id == file.Metadata.Id;
    }

    private static Outcome Cancelled() => new(State.Cancelled, "The Recycle Bin action was cancelled.");
    private static Outcome Unavailable() => new(State.Unsupported,
        "Windows could not guarantee recycling this file. Use Open folder to inspect it.");
    private static Outcome Uncertain() => new(State.Unknown,
        "The Recycle Bin outcome could not be verified. Rescan before proceeding.");

    private sealed class RecycleBinding : IDisposable
    {
        internal IShellItem? Item;
        internal IShellItem? Bin;
        internal ITransferSource? Transfer;
        private IShellItem? _parent;

        internal Outcome Open(string path)
        {
            var shellId = typeof(IShellItem).GUID;
            if (SHCreateItemFromParsingName(path, 0, in shellId, out Item) < 0 || Item is null)
                return new(State.Denied, "Windows Shell could not bind the reviewed path.");
            if (!string.Equals(ShellPath(Item), path, StringComparison.Ordinal))
                return new(State.Changed, "The Shell item does not match the reviewed path.");
            if (Item.GetParent(out _parent) < 0 || _parent is null) return Unavailable();
            var transferId = typeof(ITransferSource).GUID;
            if (_parent.BindToHandler(0, in TransferHandler, in transferId, out Transfer) < 0 || Transfer is null)
                return Unavailable();
            if (SHGetKnownFolderItem(in RecycleFolder, 0, 0, in shellId, out Bin) < 0 || Bin is null)
                return Unavailable();
            return new(State.Success, "Windows Shell recycle interfaces are available.");
        }

        public void Dispose()
        {
            Release(Bin);
            Release(Transfer);
            Release(_parent);
            Release(Item);
        }
    }

    private static string? ShellPath(IShellItem item)
    {
        if (item.GetDisplayName(0x80058000, out var name) < 0 || name == 0) return null;
        try { return Marshal.PtrToStringUni(name); }
        finally { Marshal.FreeCoTaskMem(name); }
    }

    private static void Release(object? instance)
    {
        if (instance is not null) Marshal.ReleaseComObject(instance);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RecycleBinInfo { internal uint Size; internal long Bytes, Items; }

    internal static BinTotals? QueryAll()
    {
        var info = new RecycleBinInfo { Size=(uint)Marshal.SizeOf<RecycleBinInfo>() };
        return SHQueryRecycleBinW(null,ref info)==0 && info.Bytes>=0 && info.Items>=0
            ? new(info.Bytes,info.Items) : null;
    }

    [ComImport, Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItem
    {
        [PreserveSig] int BindToHandler(nint context, in Guid handler, in Guid id, out ITransferSource? result);
        [PreserveSig] int GetParent(out IShellItem? parent);
        [PreserveSig] int GetDisplayName(uint displayName, out nint name);
    }

    [ComImport, Guid("00adb003-bde9-45c6-8e29-d09f9353e108"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ITransferSource
    {
        [PreserveSig] int Advise(nint sink, out uint cookie);
        [PreserveSig] int Unadvise(uint cookie);
        [PreserveSig] int SetProperties(nint properties);
        [PreserveSig] int OpenItem(nint item, uint flags, in Guid id, out nint result);
        [PreserveSig] int MoveItem(nint item, nint destination, nint name, uint flags, out nint result);
        [PreserveSig] int RecycleItem(IShellItem item, IShellItem bin, uint flags, out IShellItem? destination);
    }

    [DllImport("shell32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern int SHQueryRecycleBinW(string? root, ref RecycleBinInfo info);

    [DllImport("shell32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern int SHCreateItemFromParsingName(string path, nint context, in Guid id, out IShellItem? item);

    [DllImport("shell32.dll", ExactSpelling = true)]
    private static extern int SHGetKnownFolderItem(in Guid folder, uint flags, nint token, in Guid id, out IShellItem? item);

    [DllImport("ole32.dll", ExactSpelling = true)]
    private static extern int OleInitialize(nint reserved);

    [DllImport("ole32.dll", ExactSpelling = true)]
    private static extern void OleUninitialize();
}

