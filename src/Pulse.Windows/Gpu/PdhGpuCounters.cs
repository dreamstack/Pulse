using System.Runtime.InteropServices;

namespace Pulse.Windows.Gpu;

internal enum GpuCounter { AdapterDedicated, AdapterShared, ProcessDedicated, ProcessShared, Engine }

internal readonly record struct CounterObservation(GpuCounter Counter, string Instance, long? Bytes, double? Percent);

internal sealed class PdhGpuCounters : IDisposable
{
    private const uint MoreData = 0x800007D2;
    private const uint FormatDouble = 0x00000200;
    private const uint FormatLarge = 0x00000400;
    private const uint NoCap100 = 0x00008000;
    private const uint MaximumBufferBytes = 16 * 1024 * 1024;

    private static readonly (GpuCounter Kind, string Path)[] Paths =
    [
        (GpuCounter.AdapterDedicated, @"\GPU Adapter Memory(*)\Dedicated Usage"),
        (GpuCounter.AdapterShared, @"\GPU Adapter Memory(*)\Shared Usage"),
        (GpuCounter.ProcessDedicated, @"\GPU Process Memory(*)\Dedicated Usage"),
        (GpuCounter.ProcessShared, @"\GPU Process Memory(*)\Shared Usage"),
        (GpuCounter.Engine, @"\GPU Engine(*)\Utilization Percentage")
    ];

    private IntPtr query;
    private readonly List<(GpuCounter Kind, IntPtr Handle)> counters = [];
    private IntPtr buffer;
    private uint allocated;

    internal PdhGpuCounters()
    {
        if (PdhOpenQuery(null, UIntPtr.Zero, out query) != 0)
        {
            query = IntPtr.Zero;
            return;
        }
        foreach (var (kind, path) in Paths)
            if (PdhAddEnglishCounter(query, path, UIntPtr.Zero, out var counter) == 0) counters.Add((kind, counter));
    }

    internal void Collect(List<CounterObservation> observations, CancellationToken token)
    {
        if (query == IntPtr.Zero || counters.Count == 0 || PdhCollectQueryData(query) != 0) return;
        foreach (var (kind, counter) in counters)
        {
            token.ThrowIfCancellationRequested();
            bool engine = kind == GpuCounter.Engine;
            uint format = engine ? FormatDouble | NoCap100 : FormatLarge;
            uint size = allocated;
            uint status = PdhGetFormattedCounterArray(counter, format, ref size, out uint count, buffer);
            if (status == MoreData && size <= MaximumBufferBytes)
            {
                buffer = buffer == IntPtr.Zero ? Marshal.AllocHGlobal((int)size) : Marshal.ReAllocHGlobal(buffer, (IntPtr)size);
                allocated = size;
                status = PdhGetFormattedCounterArray(counter, format, ref size, out count, buffer);
            }

            int stride = Marshal.SizeOf<CounterItem>();
            if (status != 0 || count > allocated / stride) continue;
            for (int index = 0; index < count; index++)
            {
                var item = Marshal.PtrToStructure<CounterItem>(IntPtr.Add(buffer, index * stride));
                if (item.Name == IntPtr.Zero || item.Status > 1) continue;
                string? instance = Marshal.PtrToStringUni(item.Name);
                if (string.IsNullOrEmpty(instance)) continue;
                observations.Add(engine ? new(kind, instance, null, item.Double) : new(kind, instance, item.Large, null));
            }
        }
    }

    public void Dispose()
    {
        if (query != IntPtr.Zero) PdhCloseQuery(query);
        query = IntPtr.Zero;
        if (buffer != IntPtr.Zero) Marshal.FreeHGlobal(buffer);
        buffer = IntPtr.Zero;
        allocated = 0;
    }

    [StructLayout(LayoutKind.Explicit, Size = 24)]
    private struct CounterItem
    {
        [FieldOffset(0)] public IntPtr Name;
        [FieldOffset(8)] public uint Status;
        [FieldOffset(16)] public long Large;
        [FieldOffset(16)] public double Double;
    }

    [DllImport("pdh.dll", EntryPoint = "PdhOpenQueryW", CharSet = CharSet.Unicode)]
    private static extern uint PdhOpenQuery(string? source, UIntPtr userData, out IntPtr query);

    [DllImport("pdh.dll", EntryPoint = "PdhAddEnglishCounterW", CharSet = CharSet.Unicode)]
    private static extern uint PdhAddEnglishCounter(IntPtr query, string path, UIntPtr userData, out IntPtr counter);

    [DllImport("pdh.dll")]
    private static extern uint PdhCollectQueryData(IntPtr query);

    [DllImport("pdh.dll", EntryPoint = "PdhGetFormattedCounterArrayW")]
    private static extern uint PdhGetFormattedCounterArray(IntPtr counter, uint format, ref uint size, out uint count, IntPtr items);

    [DllImport("pdh.dll")]
    private static extern uint PdhCloseQuery(IntPtr query);
}
