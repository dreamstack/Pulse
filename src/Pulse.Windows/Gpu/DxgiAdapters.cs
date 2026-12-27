using System.Runtime.InteropServices;

namespace Pulse.Windows.Gpu;

internal readonly record struct GpuLuid(uint High, uint Low)
{
    public override string ToString() => $"0x{High:x8}_0x{Low:x8}";
}

[StructLayout(LayoutKind.Sequential)]
internal readonly record struct PciAddress(uint Bus, uint Device, uint Function);

internal sealed record GpuDevice(GpuLuid Luid, string Name, long? Capacity, uint PhysicalCount,
    uint Vendor, uint Device, uint Subsystem, PciAddress? Pci)
{
    public string Key => Luid.ToString();
    public string? HardwareKey => Pci is { } pci
        ? $"pci:{Vendor:x4}:{Device:x4}:{Subsystem:x8}:{pci.Bus:x2}:{pci.Device:x2}:{pci.Function:x}" : null;
}

internal static class DxgiAdapters
{
    private const int NotFound = unchecked((int)0x887A0002);
    private const int EnumAdapters1Slot = 12;
    private const int GetDesc1Slot = 10;

    internal static List<GpuDevice> Enumerate()
    {
        var devices = new List<GpuDevice>();
        // IID_IDXGIFactory1. Enumerate independently of display attachment or preferred rendering order.
        var iid = new Guid("770aae78-f26f-4dba-a829-253c83d1b387");
        if (CreateDXGIFactory1(ref iid, out var factory) < 0 || factory == IntPtr.Zero) return devices;
        try
        {
            var enumerate = Method<EnumAdapters1>(factory, EnumAdapters1Slot);
            for (uint index = 0; index < 128; index++)
            {
                int status = enumerate(factory, index, out var adapter);
                if (status == NotFound) break;
                if (status < 0 || adapter == IntPtr.Zero) continue;
                try
                {
                    if (Method<GetDesc1>(adapter, GetDesc1Slot)(adapter, out var desc) < 0) continue;
                    if ((desc.Flags & 3) != 0) continue; // DXGI_ADAPTER_FLAG_REMOTE or SOFTWARE.

                    var luid = new GpuLuid(desc.Luid.High, desc.Luid.Low);
                    var (count, pci) = Topology(desc.Luid);
                    // A linked adapter's DXGI capacity does not establish each constituent node's dedicated capacity.
                    long? capacity = count <= 1 && desc.DedicatedVideoMemory <= long.MaxValue
                        ? (long)desc.DedicatedVideoMemory : null;
                    devices.Add(new(luid, desc.Description.Trim(), capacity, count, desc.Vendor, desc.Device, desc.Subsystem, pci));
                }
                finally { Marshal.Release(adapter); }
            }
        }
        finally { Marshal.Release(factory); }
        return devices;
    }

    private static T Method<T>(IntPtr instance, int slot) where T : Delegate =>
        Marshal.GetDelegateForFunctionPointer<T>(Marshal.ReadIntPtr(Marshal.ReadIntPtr(instance), slot * IntPtr.Size));

    private static (uint Count, PciAddress? Pci) Topology(NativeLuid luid)
    {
        var open = new OpenFromLuid { Luid = luid };
        if (D3DKMTOpenAdapterFromLuid(ref open) != 0) return default;
        try
        {
            uint count = Query<uint>(open.Handle, 30) ?? 0; // KMTQAITYPE_PHYSICALADAPTERCOUNT
            if (count > 64) count = 0;
            PciAddress? pci = count == 1 ? Query<PciAddress>(open.Handle, 6) : null; // KMTQAITYPE_ADAPTERADDRESS
            if (pci is { Bus: > 255 } or { Device: > 31 } or { Function: > 7 }) pci = null;
            return (count, pci);
        }
        finally { D3DKMTCloseAdapter(ref open.Handle); }
    }

    private static T? Query<T>(uint handle, int type) where T : struct
    {
        int size = Marshal.SizeOf<T>();
        IntPtr buffer = Marshal.AllocHGlobal(size);
        try
        {
            var query = new AdapterQuery { Handle = handle, Type = type, Data = buffer, Size = (uint)size };
            return D3DKMTQueryAdapterInfo(ref query) == 0 ? Marshal.PtrToStructure<T>(buffer) : null;
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeLuid { public uint Low, High; }

    [StructLayout(LayoutKind.Sequential)]
    private struct OpenFromLuid { public NativeLuid Luid; public uint Handle; }

    [StructLayout(LayoutKind.Sequential)]
    private struct AdapterQuery { public uint Handle; public int Type; public IntPtr Data; public uint Size; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct AdapterDesc1
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Description;
        public uint Vendor, Device, Subsystem, Revision;
        public nuint DedicatedVideoMemory, DedicatedSystemMemory, SharedSystemMemory;
        public NativeLuid Luid;
        public uint Flags;
    }

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate int EnumAdapters1(IntPtr factory, uint index, out IntPtr adapter);

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate int GetDesc1(IntPtr adapter, out AdapterDesc1 desc);

    [DllImport("dxgi.dll")]
    private static extern int CreateDXGIFactory1(ref Guid iid, out IntPtr factory);

    [DllImport("gdi32.dll")]
    private static extern int D3DKMTOpenAdapterFromLuid(ref OpenFromLuid open);

    [DllImport("gdi32.dll")]
    private static extern int D3DKMTQueryAdapterInfo(ref AdapterQuery query);

    [DllImport("gdi32.dll")]
    private static extern int D3DKMTCloseAdapter(ref uint handle);
}
