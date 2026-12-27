using Pulse.Core;
using Pulse.Windows.Gpu;
using Pulse.Windows.Telemetry;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Pulse.Windows.Tests.Telemetry;

public static class HardwareProbe
{
    private const long MiB = 1024L * 1024;

    // Run explicitly in a disposable test harness process on a Windows desktop with accessible PDH counters.
    public static async Task RunAsync()
    {
        var devices = DxgiAdapters.Enumerate().Where(device => device.Vendor == 0x10DE && device.Pci is not null).ToArray();
        Checks.That(devices.Length >= 2, "H02 requires two separately mapped physical NVIDIA cards for this probe.");
        using var sampler = new WindowsSampler();
        sampler.Sample(CancellationToken.None);
        await Task.Delay(700);

        foreach (var target in devices.Take(2))
        {
            var pci = target.Pci!.Value;
            Checks.Equal(1, devices.Count(device => device.Pci == pci));
            Console.WriteLine($"H01 H02 targeted {target.Name}, PCI {pci.Bus:x2}:{pci.Device:x2}.{pci.Function:x}, LUID {target.Key}. 64 MiB requested D3D11 texture.");
            var idle = sampler.Sample(CancellationToken.None);
            PrintPulse("before", idle, devices);
            PrintIndependent("before", pci);

            Snapshot during;
            using (var workload = new TextureWorkload(target.Luid))
            {
                for (int tick = 0; tick < 24; tick++)
                {
                    workload.Clear(tick);
                    await Task.Delay(40);
                }
                during = sampler.Sample(CancellationToken.None);
                PrintPulse("during", during, devices);
                PrintIndependent("during", pci);
            }

            await Task.Delay(750);
            var released = sampler.Sample(CancellationToken.None);
            PrintPulse("released", released, devices);
            PrintIndependent("released", pci);

            long? baseline = OwnUsage(idle, target.Key)?.Dedicated;
            long? loaded = OwnUsage(during, target.Key)?.Dedicated;
            long? after = OwnUsage(released, target.Key)?.Dedicated;
            Checks.That(loaded >= 32 * MiB && loaded < 256 * MiB, "PDH did not show the bounded texture allocation on the selected LUID.");
            if (baseline is { } before) Checks.That(loaded - before >= 32 * MiB, "The selected LUID did not increase under the texture workload.");
            if (after is { } retained) Checks.That(loaded - retained >= 32 * MiB, "The selected LUID did not decrease after releasing the texture.");
            foreach (var other in devices.Where(device => device.Key != target.Key))
            {
                long? otherIdle = OwnUsage(idle, other.Key)?.Dedicated;
                long? otherActive = OwnUsage(during, other.Key)?.Dedicated;
                // A newly attributable allocation must either match the intended GPU or stay below the workload size.
                Checks.That(otherActive is null || (otherIdle is null ? otherActive < 16 * MiB : otherActive - otherIdle < 16 * MiB),
                    "The workload also appeared on an unselected adapter.");
            }
        }
    }

    private static Usage? OwnUsage(Snapshot snapshot, string key)
    {
        var harness = snapshot.Processes.Single(row => row.Id.Pid == Environment.ProcessId);
        Checks.That(harness.Id.CreatedFileTime > 0);
        return harness.Gpus.GetValueOrDefault(key);
    }

    private static void PrintPulse(string phase, Snapshot snapshot, GpuDevice[] devices)
    {
        foreach (var device in devices)
        {
            var adapter = snapshot.Adapters.Single(card => card.Key == device.Key);
            var own = OwnUsage(snapshot, device.Key);
            Console.WriteLine($"H01 H02 Pulse {phase} {snapshot.Time:O} LUID {device.Key} own dedicated {Value(own?.Dedicated)} B, own engine {Value(own?.Percent)}%, device dedicated {Value(adapter.Used)} B, device engine {Value(adapter.Utilization)}%, temperature {Value(adapter.Celsius)} C. {adapter.Source}.");
        }
    }

    private static void PrintIndependent(string phase, PciAddress target)
    {
        string program = Path.Combine(Environment.SystemDirectory, "nvidia-smi.exe");
        Checks.That(File.Exists(program), "Independent NVIDIA validation requires the installed nvidia-smi tool.");
        var start = new ProcessStartInfo(program) { UseShellExecute = false, RedirectStandardOutput = true, CreateNoWindow = true };
        start.ArgumentList.Add("--query-gpu=pci.bus_id,driver_version,memory.total,memory.used,utilization.gpu,temperature.gpu");
        start.ArgumentList.Add("--format=csv,noheader");
        var timestamp = DateTimeOffset.UtcNow;
        using var command = Process.Start(start) ?? throw new InvalidOperationException("The independent device query did not start.");
        var output = command.StandardOutput.ReadToEndAsync();
        Checks.That(command.WaitForExit(3000) && command.ExitCode == 0 && output.Wait(1000), "The independent device query failed or timed out.");
        string address = $":{target.Bus:x2}:{target.Device:x2}.{target.Function:x},";
        var observed = output.Result.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(line => line.Contains(address, StringComparison.OrdinalIgnoreCase)).ToArray();
        Checks.Equal(1, observed.Length);
        Console.WriteLine($"H01 H02 nvidia-smi {phase} {timestamp:O} (PCI, driver, total, used, utilization, temperature C) {observed[0]}.");
    }

    private static string Value<T>(T? value) where T : struct => value?.ToString() ?? "unavailable";

    private sealed class TextureWorkload : IDisposable
    {
        private IntPtr device, context, target, texture;
        private ClearRenderTarget? clear;
        private ContextOperation? flush;
        private readonly float[] color = new float[4];

        public TextureWorkload(GpuLuid expected)
        {
            var iid = new Guid("770aae78-f26f-4dba-a829-253c83d1b387");
            Marshal.ThrowExceptionForHR(CreateDXGIFactory1(ref iid, out var factory));
            try
            {
                var enumerate = Method<EnumAdapters1>(factory, 12);
                for (uint index = 0; index < 128; index++)
                {
                    if (enumerate(factory, index, out var adapter) < 0) break;
                    try
                    {
                        if (Method<GetDesc1>(adapter, 10)(adapter, out var desc) < 0 ||
                            new GpuLuid(desc.LuidHigh, desc.LuidLow) != expected) continue;

                        // Pass the exact IDXGIAdapter and use D3D_DRIVER_TYPE_UNKNOWN for that explicit adapter.
                        Marshal.ThrowExceptionForHR(D3D11CreateDevice(adapter, 0, IntPtr.Zero, 0, IntPtr.Zero, 0, 7,
                            out device, out _, out context));
                        // 4096 x 4096 x four bytes, one array element and one mip.
                        var description = new TextureDescription { Width = 4096, Height = 4096, MipLevels = 1,
                            ArraySize = 1, Format = 28, SampleCount = 1, BindFlags = 0x20 };
                        Marshal.ThrowExceptionForHR(Method<CreateTexture2D>(device, 5)(device, ref description, IntPtr.Zero, out texture));
                        Marshal.ThrowExceptionForHR(Method<CreateView>(device, 9)(device, texture, IntPtr.Zero, out target));
                        clear = Method<ClearRenderTarget>(context, 50);
                        flush = Method<ContextOperation>(context, 111);
                        return;
                    }
                    finally { Marshal.Release(adapter); }
                }
                throw new InvalidOperationException("The selected DXGI adapter disappeared before the hardware test.");
            }
            catch { Dispose(); throw; }
            finally { Marshal.Release(factory); }
        }

        public void Clear(int tick)
        {
            color[0] = (tick + 1) / 32f;
            color[3] = 1f;
            clear!(context, target, color);
            flush!(context);
        }

        public void Dispose()
        {
            Release(ref target);
            Release(ref texture);
            if (context != IntPtr.Zero)
            {
                Method<ContextOperation>(context, 110)(context); // ClearState
                flush?.Invoke(context);
            }
            Release(ref context);
            Release(ref device);
        }

        private static void Release(ref IntPtr item)
        {
            if (item == IntPtr.Zero) return;
            Marshal.Release(item);
            item = IntPtr.Zero;
        }

        private static T Method<T>(IntPtr instance, int slot) where T : Delegate =>
            Marshal.GetDelegateForFunctionPointer<T>(Marshal.ReadIntPtr(Marshal.ReadIntPtr(instance), slot * IntPtr.Size));

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct AdapterDescription
        {
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Name;
            public uint Vendor, Device, Subsystem, Revision;
            public nuint DedicatedVideo, DedicatedSystem, SharedSystem;
            public uint LuidLow, LuidHigh, Flags;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct TextureDescription
        {
            public uint Width, Height, MipLevels, ArraySize, Format, SampleCount, SampleQuality, Usage, BindFlags, CpuAccess, Misc;
        }

        [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate int EnumAdapters1(IntPtr factory, uint index, out IntPtr adapter);
        [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate int GetDesc1(IntPtr adapter, out AdapterDescription description);
        [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate int CreateTexture2D(IntPtr device, ref TextureDescription description, IntPtr initial, out IntPtr texture);
        [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate int CreateView(IntPtr device, IntPtr resource, IntPtr description, out IntPtr view);
        [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate void ClearRenderTarget(IntPtr context, IntPtr view, [MarshalAs(UnmanagedType.LPArray, SizeConst = 4)] float[] color);
        [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate void ContextOperation(IntPtr context);

        [DllImport("dxgi.dll")]
        private static extern int CreateDXGIFactory1(ref Guid iid, out IntPtr factory);

        [DllImport("d3d11.dll")]
        private static extern int D3D11CreateDevice(IntPtr adapter, uint driverType, IntPtr software, uint flags, IntPtr levels,
            uint levelCount, uint sdkVersion, out IntPtr device, out uint selectedLevel, out IntPtr immediateContext);
    }
}
