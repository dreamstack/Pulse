using System.Threading.Channels;

namespace Pulse.Core;

public sealed class Sampling(IProcessSampler provider, Func<int> interval, TimeProvider? time = null)
{
    readonly TimeProvider clock = time ?? TimeProvider.System;
    readonly SemaphoreSlim wake = new(0,1);
    int reset;
    readonly Channel<Snapshot> frames = Channel.CreateBounded<Snapshot>(new BoundedChannelOptions(1)
        { SingleReader=true, SingleWriter=true, FullMode=BoundedChannelFullMode.DropOldest });
    public void Refresh(bool restart = false)
    {
        if (restart) Interlocked.Exchange(ref reset,1);
        try { wake.Release(); } catch(SemaphoreFullException) { }
    }
    public static bool Stale(Snapshot frame, DateTimeOffset now, int ms) =>
        now - frame.Time > TimeSpan.FromMilliseconds(ms * 3);
    public bool Read(out Snapshot? frame) => frames.Reader.TryRead(out frame);
    public async Task RunAsync(CancellationToken token)
    {
        try
        {
            var last = clock.GetUtcNow();
            while (!token.IsCancellationRequested)
            {
                var start = clock.GetTimestamp();
                try
                {
                    var now = clock.GetUtcNow();
                    if (Interlocked.Exchange(ref reset,0) == 1 || now - last > TimeSpan.FromMilliseconds(interval()*3))
                        provider.Reset();
                    last = now;
                    frames.Writer.TryWrite(provider.Sample(token));
                }
                catch(Exception ex) when (ex is not OperationCanceledException)
                {
                    frames.Writer.TryWrite(Snapshot.Empty with { Time=clock.GetUtcNow(), State=State.Failed, Diagnostics="Sample unavailable. Retrying." });
                    Interlocked.Exchange(ref reset,1);
                }
                await wake.WaitAsync(Math.Max(20, interval() - (int)clock.GetElapsedTime(start).TotalMilliseconds),token).ConfigureAwait(false);
            }
        }
        catch(OperationCanceledException) when (token.IsCancellationRequested) { }
        finally { frames.Writer.TryComplete(); provider.Dispose(); }
    }
}
