using Pulse.Core;
using Pulse.Windows.Processes;
using System.Diagnostics;
using System.Text;

namespace Pulse.Windows.Tests.Telemetry;

public static class ProcessChecks
{
    private static readonly StopActor Actor = new(601, 3, "S-1-5-21-100-200-300-400");
    private static readonly ProcessId Selected = new(910, 500, 3, @"C:\Synthetic\First.exe", Actor.Sid);
    private static readonly ProcessId Other = new(911, 510, 3, @"C:\Synthetic\Second.exe", Actor.Sid);

    public static async Task Test_A09_ProtectGraphicsAndWindows()
    {
        foreach(var file in new[]{"nvcontainer","NVDisplay.Container","NVIDIA Overlay","NvSpHelper64",
            "nvWmi64","AmdAppCompatSvc","amdfendrsr","AmdPpkgSvc","RadeonSoftware","igfxEM",
            "dwm","explorer","StartMenuExperienceHost","MsMpEng","SecurityHealthSystray"})
        {
            var target=Selected with { Image=$@"C:\Synthetic\{file}.exe" };
            Checks.That(Actor.Reject(target,false,false)!=null);
            await Reject(target,new(target,false,false),State.Denied,0);
        }
        foreach(var image in new[]{@"C:\Program Files\NVIDIA Corporation\New Tool\helper.exe",
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"System32","synthetic.exe")})
        {
            var target=Selected with {Image=image};
            await Reject(target,new(target,false,false),State.Denied,0);
        }
        foreach (var name in new[]{"blender","llama-server-vulkan","chrome","nvim","explorer-notes"})
            Checks.That(Actor.Reject(Selected with {Image=$@"D:\Apps\{name}.exe"},false,false)==null);
    }

    public static async Task Test_A09_ProcessActionIdentityAndProtection()
    {
        await Reject(Selected, new(Selected with { CreatedFileTime = 501 }, false, false), State.Changed);
        await Reject(Selected, new(Selected with { Image = Other.Image }, false, false), State.Changed);
        await Reject(Selected, new(Selected with { Sid = "" }, false, false), State.Denied);
        await Reject(Selected, new(Selected, true, false), State.Denied);
        await Reject(Selected, new(Selected, false, true), State.Denied);
        await Reject(Selected, new(Selected, false, null), State.Denied);
        await Reject(Selected with { Sid = Other.Sid + "1" }, new(Selected, false, false), State.Denied, 0);
        await Reject(Selected with { Session = 2 }, new(Selected, false, false), State.Denied, 0);
        await Reject(Selected with { Session = 0 }, new(Selected, false, false), State.Denied, 0);
        await Reject(Selected with { Pid = Actor.Pid }, new(Selected, false, false), State.Denied, 0);
        await Reject(Selected with { Sid = "S-1-5-18" }, new(Selected, false, false), State.Denied, 0);

        // Model pointer-down before a live sort. Only the captured identity crosses the action boundary.
        var displayed = new[] { Selected, Other };
        ProcessId captured = displayed[0];
        Array.Reverse(displayed);
        var first = new HandleDouble(new(captured, false, false));
        var second = new HandleDouble(new(Other, false, false));
        var platform = new PlatformDouble(new Dictionary<int, HandleDouble> { [captured.Pid] = first, [Other.Pid] = second });
        var service = new ProcessActions(platform);
        Checks.Equal(Other, displayed[0]);
        Checks.Equal(State.Success, (await service.StopAsync(captured, false, CancellationToken.None)).State);
        Checks.Equal(1, platform.OpenCount);
        Checks.Equal(1, first.Requests);
        Checks.Equal(1, first.WaitCount);
        Checks.That(first.Disposed && !second.Disposed && second.Requests == 0);
    }

    private static async Task Reject(ProcessId selected, StopInspection actual, State expected, int opens = 1)
    {
        foreach (bool graceful in new[] { false, true })
        {
            var handle = new HandleDouble(actual);
            var platform = new PlatformDouble(new Dictionary<int, HandleDouble> { [selected.Pid] = handle });
            var result = await new ProcessActions(platform).StopAsync(selected, graceful, CancellationToken.None);
            Checks.Equal(expected, result.State);
            Checks.Equal(opens, platform.OpenCount);
            Checks.Equal(0, handle.Requests);
            Checks.Equal(0, handle.WaitCount);
            Checks.Equal(opens > 0, handle.Disposed);
        }
    }

    public static async Task Test_W02_OwnedChildGracefulEndGoneAndDenied()
    {
        var service = new ProcessActions();
        using var current = Process.GetCurrentProcess();
        var handleCounts = new List<int>();
        foreach (bool graceful in new[] { true, false, true, false })
        {
            using var child = LaunchOwnedChild();
            var denied = new ProcessActions(new PlatformDouble(new Dictionary<int, HandleDouble>(), StopActor.Current()));
            Checks.Equal(State.Denied, (await denied.StopAsync(child.Id, graceful, CancellationToken.None)).State);
            Checks.That(!child.Process.HasExited, "Injected denial was followed by an unexpected child exit.");

            var result = await service.StopAsync(child.Id, graceful, CancellationToken.None);
            Checks.That(result.Ok, $"Owned child stop failed ({result.State}). {result.Message}");
            Checks.That(child.Process.HasExited, "The owned child did not exit.");
            Checks.Equal(graceful ? 0 : 1, child.Process.ExitCode);
            Checks.Equal(State.Gone, (await service.StopAsync(child.Id, graceful, CancellationToken.None)).State);
            current.Refresh();
            handleCounts.Add(current.HandleCount);
        }
        Checks.That(handleCounts[^1] <= handleCounts[0] + 6, "Process handles kept growing across disposable child exits.");
        Console.WriteLine($"W02 owned WPF children exited via two graceful requests and two explicit Ends. Per-round harness handles {string.Join(", ", handleCounts)}.");
    }

    internal static OwnedChild LaunchOwnedChild()
    {
        var suite = new DirectoryInfo(Path.GetDirectoryName(typeof(ProcessChecks).Assembly.Location)!);
        var configuration = suite.Parent?.Name ?? "Release";
        var tests = suite.Parent?.Parent?.Parent?.Parent ?? throw new InvalidOperationException("Test build layout is unavailable.");
        string host = Path.GetFullPath(Path.Combine(tests.FullName, "Pulse.TestHost", "bin", configuration, "net10.0-windows", "Pulse.TestHost.exe"));
        Checks.That(File.Exists(host), "Build Pulse.TestHost before running the Windows telemetry checks.");
        string eventName = @"Local\Pulse-test-child-" + Guid.NewGuid().ToString("N");
        using var ready = new EventWaitHandle(false, EventResetMode.ManualReset, eventName, out bool unique);
        Checks.That(unique);

        var start = new ProcessStartInfo(host) { UseShellExecute = false };
        start.ArgumentList.Add("--child");
        start.ArgumentList.Add(eventName);
        var process = Process.Start(start) ?? throw new InvalidOperationException("Owned test child could not be started.");
        try
        {
            Checks.That(ready.WaitOne(TimeSpan.FromSeconds(10)), "Owned test child did not confirm its window was ready.");
            var handle = process.SafeHandle;
            // Read the identity through the process handle returned by launching this exact child.
            bool hasTimes = ProcessNative.GetProcessTimes(handle, out var startTime, out _, out _, out _);
            Checks.That(!process.HasExited && hasTimes);
            var id = ProcessNative.Identify(handle, ProcessNative.GetProcessId(handle), startTime.Value, new StringBuilder(512));
            Checks.That(id.Pid == process.Id && id.CreatedFileTime > 0 &&
                string.Equals(host, id.Image, StringComparison.OrdinalIgnoreCase) && StopActor.Current().Reject(id) is null,
                "The owned test child identity could not be verified.");
            return new(process, id);
        }
        catch
        {
            process.Dispose(); // The child self-expires even when its identity or readiness could not be confirmed.
            throw;
        }
    }

    internal sealed record OwnedChild(Process Process, ProcessId Id) : IDisposable
    {
        public void Dispose() => Process.Dispose();
    }

    private sealed class HandleDouble(StopInspection inspection) : IStopHandle
    {
        private bool inspected;
        public int Requests { get; private set; }
        public int WaitCount { get; private set; }
        public bool Disposed { get; private set; }
        public StopInspection Inspect() { inspected = true; return inspection; }
        public Outcome? ExitState() => null;
        public Outcome? Request(bool graceful)
        {
            Checks.That(inspected && !Disposed, "The dispatched action must use the open handle that was inspected.");
            Requests++;
            return null;
        }
        public Outcome WaitForExit(TimeSpan timeout, CancellationToken token)
        {
            Checks.That(Requests == 1 && !Disposed);
            WaitCount++;
            return new(State.Success, "Synthetic child exited.");
        }
        public void Dispose() => Disposed = true;
    }

    private sealed class PlatformDouble(Dictionary<int, HandleDouble> handles, StopActor? actor = null) : IStopPlatform
    {
        public StopActor Actor { get; } = actor ?? ProcessChecks.Actor;
        public int OpenCount { get; private set; }
        public (IStopHandle?, Outcome?) Open(int pid, bool graceful)
        {
            OpenCount++;
            return handles.TryGetValue(pid, out var handle) ? (handle, null) : (null, new(State.Denied, "Injected access denial."));
        }
    }
}

