using System.Runtime.InteropServices;

namespace Pulse.Windows.Files;

// The only root of this namespace is FOLDERID_RecycleBinFolder. No path-to-item
// factory is exposed here. The scan and move-to-bin services never use this API.
internal static class BinShell
{
    internal static readonly Guid Folder = new("b7534046-3ecb-4c18-be4e-64cd4cb7d6ac");
    internal static readonly Guid EnumHandler = new("94f60519-2850-4924-aa5a-d15e84868039");
    internal static readonly Guid TransferHandler = new("d5e346a1-f753-4932-b403-4574800e2498");
    internal static readonly Key DateDeleted = new(new("9b174b33-40ff-11d2-a27e-00c04fc30871"),3);
    [StructLayout(LayoutKind.Sequential,Pack=4)]
    internal readonly struct Key(Guid format,uint id)
    {
        internal readonly Guid Format=format;
        internal readonly uint Id=id;
    }

    [ComImport,Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IItem
    {
        [PreserveSig] int BindToHandler(nint context,in Guid handler,in Guid iid,[MarshalAs(UnmanagedType.Interface)] out object? result);
        [PreserveSig] int GetParent(out IItem? parent);
        [PreserveSig] int GetDisplayName(uint kind,out nint value);
        [PreserveSig] int GetAttributes(uint mask,out uint attributes);
        [PreserveSig] int Compare(IItem other,uint hints,out int order);
    }
    [ComImport,Guid("7e9fb0d3-919f-4307-ab2e-9b1860310c93"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IItem2
    {
        // IShellItem and unused IShellItem2 slots preceding GetFileTime.
        void BindToHandler(); void GetParent(); void GetDisplayName(); void GetAttributes(); void Compare();
        void GetPropertyStore(); void GetPropertyStoreWithCreateObject(); void GetPropertyStoreForKeys();
        void GetPropertyDescriptionList(); void Update(); void GetProperty(); void GetCLSID();
        [PreserveSig] int GetFileTime(in Key key,out long value);
    }
    [ComImport,Guid("70629033-e363-4a28-a567-0db78006e6d7"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IItems
    {
        [PreserveSig] int Next(uint count,out IItem? item,out uint fetched);
    }
    [ComImport,Guid("00adb003-bde9-45c6-8e29-d09f9353e108"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IBinTransfer
    {
        void Advise(); void Unadvise(); void SetProperties(); void OpenItem(); void MoveItem(); void RecycleItem();
        [PreserveSig] int RemoveItem(IItem item,uint flags);
    }
    [DllImport("shell32.dll",ExactSpelling=true)]
    internal static extern int SHGetKnownFolderItem(in Guid folder,uint flags,nint token,in Guid id,out IItem? item);
    [DllImport("ole32.dll")] internal static extern int OleInitialize(nint reserved);
    [DllImport("ole32.dll")] internal static extern void OleUninitialize();
    internal static void Release(object? value)
    {
        if(value!=null && Marshal.IsComObject(value))Marshal.ReleaseComObject(value);
    }
}
