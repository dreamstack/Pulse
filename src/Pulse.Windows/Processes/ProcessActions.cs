using Microsoft.Win32.SafeHandles;
using Pulse.Core;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;

namespace Pulse.Windows.Processes;

public sealed class ProcessActions : IProcessActions
{
    private readonly IStopPlatform platform;

    public ProcessActions() : this(new WindowsStopPlatform()) { }

    internal ProcessActions(IStopPlatform platform) => this.platform = platform;

    public Task<Outcome> StopAsync(ProcessId target, bool graceful, CancellationToken token) =>
        Task.Run(() => Stop(target, graceful, token));

    private Outcome Stop(ProcessId target, bool graceful, CancellationToken token)
    {
        if (token.IsCancellationRequested) return new(State.Cancelled, "Process action cancelled.");
        if (platform.Actor.Reject(target) is { } refusal) return new(State.Denied, refusal);

        var (handle, error) = platform.Open(target.Pid, graceful);
        using (handle)
        {
            if (handle is null) return error ?? new(State.Denied, "Process could not be opened.");
            if (handle.ExitState() is { } exit) return exit;

            var observed = handle.Inspect();
            if (!StopActor.Known(observed.Id))
                return handle.ExitState() ?? new(State.Denied, "Current process identity could not be verified.");
            if (target != observed.Id)
                return new(State.Changed, "Process identity changed. Refresh before trying again.");
            if (platform.Actor.Reject(observed.Id, observed.Critical, observed.Protected) is { } changed)
                return new(State.Denied, changed);
            if (token.IsCancellationRequested) return new(State.Cancelled, "Process action cancelled.");
            if (handle.ExitState() is { } afterInspection) return afterInspection;
            if (handle.Request(graceful) is { } failed) return handle.ExitState() ?? failed;

            return handle.WaitForExit(graceful ? TimeSpan.FromSeconds(5) : TimeSpan.FromSeconds(3), token);
        }
    }
}

internal sealed record StopActor(int Pid, int Session, string Sid)
{
    public static StopActor Current()
    {
        using var identity = WindowsIdentity.GetCurrent();
        int pid = Environment.ProcessId;
        return new(pid, ProcessNative.ProcessIdToSessionId(pid, out var session) ? session : -1, identity.User?.Value ?? "");
    }

    public static bool Known(ProcessId id) => id.Pid > 0 && id.CreatedFileTime > 0 && id.Session >= 0 &&
        !string.IsNullOrEmpty(id.Sid) && Path.IsPathFullyQualified(id.Image);

    public string? Reject(ProcessId id, bool? critical = false, bool? protectedProcess = false)
    {
        if (id.Pid == Pid) return "Pulse cannot stop itself.";
        if (id.Pid <= 4 || id.Session == 0 || id.Sid is "S-1-5-18" or "S-1-5-19" or "S-1-5-20")
            return "System processes cannot be stopped.";
        if (!Known(id) || Session <= 0 || string.IsNullOrEmpty(Sid))
            return "Process identity or ownership is unavailable.";
        if (id.Session != Session) return "This process belongs to a different Windows session.";
        if (!StringComparer.Ordinal.Equals(id.Sid, Sid)) return "This process belongs to a different Windows user.";
        return ProtectedComponent.Reason(id.Image) ?? SafetyStatus(critical,protectedProcess);
    }

    internal static string? SafetyStatus(bool? critical,bool? protectedProcess)
    {
        if (critical == true) return "Windows marks this process as critical.";
        if (protectedProcess == true) return "Windows marks this process as protected.";
        if (critical is null || protectedProcess is null) return "Windows process safety checks were unavailable.";
        return null;
    }
}

internal readonly record struct StopInspection(ProcessId Id, bool? Critical, bool? Protected);

internal interface IStopPlatform
{
    StopActor Actor { get; }
    (IStopHandle? Handle, Outcome? Error) Open(int pid, bool graceful);
}

internal interface IStopHandle : IDisposable
{
    StopInspection Inspect();
    Outcome? ExitState();
    Outcome? Request(bool graceful);
    Outcome WaitForExit(TimeSpan timeout, CancellationToken token);
}

internal sealed class WindowsStopPlatform : IStopPlatform
{
    public StopActor Actor { get; } = StopActor.Current();

    public (IStopHandle?, Outcome?) Open(int pid, bool graceful)
    {
        uint rights = ProcessNative.QueryLimited | ProcessNative.Synchronize;
        if (!graceful) rights |= ProcessNative.Terminate;
        var handle = ProcessNative.OpenProcess(rights, false, pid);
        if (!handle.IsInvalid) return (new WindowsStopHandle(handle), null);

        int error = Marshal.GetLastPInvokeError();
        handle.Dispose();
        return (null, error switch
        {
            5 => new Outcome(State.Denied, "Windows denied the requested process access."),
            87 or 1168 => new Outcome(State.Gone, "The process already exited."),
            _ => new Outcome(State.Failed, "Windows could not open the process.")
        });
    }
}

internal sealed class WindowsStopHandle(SafeProcessHandle process) : IStopHandle
{
    private const uint WindowClose = 0x0010;
    private const uint GetOwner = 4;

    public StopInspection Inspect()
    {
        int pid = ProcessNative.GetProcessId(process);
        long created = ProcessNative.GetProcessTimes(process, out var start, out _, out _, out _) ? start.Value : 0;
        var id = ProcessNative.Identify(process, pid, created, new StringBuilder(512));
        // Compare the token session with the live Windows session while this process object is still held.
        if (!ProcessNative.ProcessIdToSessionId(pid, out var session) || id.Session != session)
            id = id with { Session = -1 };
        return new(id, ProcessNative.Critical(process), ProcessNative.Protected(process));
    }

    public Outcome? ExitState() => ProcessNative.WaitForSingleObject(process, 0) switch
    {
        ProcessNative.WaitTimeout => null,
        ProcessNative.WaitSignaled => new(State.Gone, "The process already exited."),
        _ => new(State.Denied, "Process liveness could not be verified.")
    };

    public Outcome? Request(bool graceful)
    {
        if (!graceful)
            return ProcessNative.TerminateProcess(process, 1) ? null : LastError("Windows rejected termination.");

        int pid = ProcessNative.GetProcessId(process);
        IntPtr window = IntPtr.Zero;
        EnumWindows((candidate, _) =>
        {
            if (GetWindowThreadProcessId(candidate, out int ownerPid) == 0 || ownerPid != pid ||
                !IsWindowVisible(candidate) || GetWindow(candidate, GetOwner) != IntPtr.Zero) return true;
            window = candidate;
            return false;
        }, IntPtr.Zero);

        if (window == IntPtr.Zero) return new(State.Unsupported, "No visible top-level window can be closed gracefully.");
        if (ExitState() is { } exit) return exit;
        if (GetWindowThreadProcessId(window, out int finalPid) == 0 || finalPid != pid)
            return new(State.Changed, "The window closed or changed before the request.");
        return PostMessage(window, WindowClose, UIntPtr.Zero, IntPtr.Zero) ? null : LastError("Windows rejected the close request.");
    }

    public Outcome WaitForExit(TimeSpan timeout, CancellationToken token)
    {
        long started = Stopwatch.GetTimestamp();
        do
        {
            uint wait = ProcessNative.WaitForSingleObject(process, 50);
            if (wait == ProcessNative.WaitSignaled) return new(State.Success, "Process exit observed.");
            if (wait != ProcessNative.WaitTimeout) return new(State.Failed, "The action was requested. Process exit could not be verified.");
            if (token.IsCancellationRequested) return new(State.Cancelled, "The action was requested. Waiting for exit was cancelled.");
        } while (Stopwatch.GetElapsedTime(started) < timeout);
        return new(State.Running, "The process was still running after the exit wait.");
    }

    private static Outcome LastError(string other) => Marshal.GetLastPInvokeError() == 5
        ? new(State.Denied, "Windows denied the process action.") : new(State.Failed, other);

    public void Dispose() => process.Dispose();

    private delegate bool EnumWindowCallback(IntPtr window, IntPtr userData);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowCallback callback, IntPtr userData);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr window, out int pid);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr window);

    [DllImport("user32.dll")]
    private static extern IntPtr GetWindow(IntPtr window, uint command);

    [DllImport("user32.dll", EntryPoint = "PostMessageW", SetLastError = true)]
    private static extern bool PostMessage(IntPtr window, uint message, UIntPtr wParam, IntPtr lParam);
}
