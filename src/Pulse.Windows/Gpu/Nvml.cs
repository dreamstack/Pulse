using System.Globalization;
using System.Runtime.InteropServices;

namespace Pulse.Windows.Gpu;

internal readonly record struct NvidiaReading(long? Capacity, long? Used, double? Utilization, double? Celsius, double? Watts);

internal sealed class Nvml : IDisposable
{
    private readonly IntPtr library;
    private readonly NoArguments shutdown;
    private readonly DeviceMemory? memory;
    private readonly DeviceUtilization? utilization;
    private readonly DeviceTemperature? temperature;
    private readonly DevicePower? power;
    private readonly Dictionary<GpuLuid, Device> devices = [];

    private Nvml(IntPtr library, NoArguments shutdown)
    {
        this.library = library;
        this.shutdown = shutdown;
        memory = Export<DeviceMemory>(library, "nvmlDeviceGetMemoryInfo");
        utilization = Export<DeviceUtilization>(library, "nvmlDeviceGetUtilizationRates");
        temperature = Export<DeviceTemperature>(library, "nvmlDeviceGetTemperature");
        power = Export<DevicePower>(library, "nvmlDeviceGetPowerUsage");
    }

    internal static Nvml? Open(IReadOnlyCollection<GpuDevice> adapters)
    {
        if (!adapters.Any(adapter => adapter.Vendor == 0x10DE && adapter.Pci is not null)) return null;

        // The supported Windows DCH install publishes NVML in System32. Never probe PATH or the application directory.
        const uint LoadLibrarySearchSystem32 = 0x800;
        IntPtr library = LoadLibraryEx(Path.Combine(Environment.SystemDirectory, "nvml.dll"), IntPtr.Zero, LoadLibrarySearchSystem32);
        if (library == IntPtr.Zero) return null;
        var initialize = Export<NoArguments>(library, "nvmlInit_v2");
        var shutdown = Export<NoArguments>(library, "nvmlShutdown");
        if (initialize is null || shutdown is null || initialize() != 0)
        {
            NativeLibrary.Free(library);
            return null;
        }

        var reader = new Nvml(library, shutdown);
        try
        {
            reader.Match(adapters);
            if (reader.devices.Count > 0) return reader;
        }
        catch { reader.Dispose(); throw; }
        reader.Dispose();
        return null;
    }

    private void Match(IReadOnlyCollection<GpuDevice> adapters)
    {
        var count = Export<DeviceCount>(library, "nvmlDeviceGetCount_v2");
        var deviceAt = Export<DeviceAt>(library, "nvmlDeviceGetHandleByIndex_v2");
        var pci = Export<DevicePci>(library, "nvmlDeviceGetPciInfo_v3");
        var uuid = Export<DeviceUuid>(library, "nvmlDeviceGetUUID");
        if (count is null || deviceAt is null || pci is null || count(out var total) != 0 || total > 128) return;

        var inventory = new List<Device>();
        for (uint index = 0; index < total; index++)
        {
            // If a card is inaccessible, we cannot rule out a duplicate PCI tuple on another domain.
            if (deviceAt(index, out var handle) != 0 || pci(handle, out var info) != 0) return;
            var functionText = info.BusId.AsSpan();
            int dot = functionText.LastIndexOf('.');
            if (dot < 0 || !uint.TryParse(functionText[(dot + 1)..], NumberStyles.AllowHexSpecifier,
                CultureInfo.InvariantCulture, out uint function) || function > 7) return;

            string? stableId = null;
            if (uuid is not null)
            {
                var bytes = new byte[96];
                if (uuid(handle, bytes, (uint)bytes.Length) == 0)
                {
                    string value = System.Text.Encoding.ASCII.GetString(bytes).TrimEnd('\0');
                    if (value.StartsWith("GPU-", StringComparison.Ordinal) && Guid.TryParse(value.AsSpan(4), out var guid))
                        stableId = $"nvidia:{guid:D}";
                }
            }
            inventory.Add(new(handle, new(info.Bus, info.Device, function), info.DeviceId, stableId));
        }

        foreach (var adapter in adapters)
        {
            if (adapter.Vendor != 0x10DE || adapter.Pci is not { } address || adapter.HardwareKey is not { } key ||
                adapters.Count(other => other.HardwareKey == key) != 1) continue;
            var candidates = inventory.Where(item => item.Pci == address && item.DeviceId == (adapter.Device << 16 | adapter.Vendor)).Take(2).ToArray();
            if (candidates.Length == 1) devices[adapter.Luid] = candidates[0];
        }
    }

    internal string? StableId(GpuLuid luid) => devices.TryGetValue(luid, out var device) ? device.StableId : null;

    internal NvidiaReading Read(GpuLuid luid)
    {
        if (!devices.TryGetValue(luid, out var device)) return default;
        long? total = null, used = null;
        if (memory is not null && memory(device.Handle, out var bytes) == 0 &&
            bytes.Total is > 0 and <= long.MaxValue && bytes.Used <= bytes.Total)
        {
            total = (long)bytes.Total;
            used = (long)bytes.Used;
        }
        double? activity = utilization is not null && utilization(device.Handle, out var rates) == 0 && rates.Gpu <= 100 ? rates.Gpu : null;
        double? celsius = temperature is not null && temperature(device.Handle, 0, out uint degrees) == 0 && degrees <= 150 ? degrees : null;
        double? watts = power is not null && power(device.Handle, out uint milliwatts) == 0 && milliwatts != uint.MaxValue ? milliwatts / 1000d : null;
        return new(total, used, activity, celsius, watts);
    }

    public void Dispose()
    {
        shutdown();
        NativeLibrary.Free(library);
    }

    private static T? Export<T>(IntPtr library, string name) where T : Delegate =>
        NativeLibrary.TryGetExport(library, name, out var entry) ? Marshal.GetDelegateForFunctionPointer<T>(entry) : null;

    private sealed record Device(IntPtr Handle, PciAddress Pci, uint DeviceId, string? StableId);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Ansi)]
    private struct PciInfo
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 16)] public string LegacyBusId;
        public uint Domain, Bus, Device, DeviceId, SubsystemId;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string BusId;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryInfo { public ulong Total, Free, Used; }

    [StructLayout(LayoutKind.Sequential)]
    private struct UtilizationInfo { public uint Gpu, Memory; }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int NoArguments();
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int DeviceCount(out uint count);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int DeviceAt(uint index, out IntPtr device);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int DevicePci(IntPtr device, out PciInfo value);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int DeviceUuid(IntPtr device, [Out] byte[] value, uint size);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int DeviceMemory(IntPtr device, out MemoryInfo value);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int DeviceUtilization(IntPtr device, out UtilizationInfo value);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int DeviceTemperature(IntPtr device, uint sensor, out uint value);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int DevicePower(IntPtr device, out uint milliwatts);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr LoadLibraryEx(string fileName, IntPtr reserved, uint flags);
}
