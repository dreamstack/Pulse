using System.Runtime.CompilerServices;
using Pulse.Core;

namespace Pulse.App.ViewModels;

internal sealed class TrendHistory
{
    private static readonly ConditionalWeakTable<IShell, TrendHistory> Histories = new();
    private readonly Queue<Frame> history = new();
    private readonly Dictionary<(ChartSource Source, string? Adapter, TimeSpan Duration), Series> series = new();
    private static readonly TimeSpan Limit = TimeSpan.FromMinutes(5);
    private DateTimeOffset lastTime;

    public static TrendHistory For(IShell shell) => Histories.GetValue(shell, _ => new());

    public void Record(Snapshot snapshot, int intervalMs)
    {
        if (snapshot.Time == DateTimeOffset.MinValue || snapshot.Time == lastTime || snapshot.State == State.Stale)
            return;
        if (lastTime > snapshot.Time)
            history.Clear();

        lastTime = snapshot.Time;
        series.Clear();
        history.Enqueue(new Frame(snapshot.Time, intervalMs, snapshot.Cpu, snapshot.RamUsed,
            snapshot.Adapters.ToDictionary(adapter => adapter.Key, adapter => (double?)adapter.Used, StringComparer.Ordinal)));
        while (history.Count > 601 || snapshot.Time - history.Peek().Time > Limit)
            history.Dequeue();
    }

    internal Series Read(ChartSource source, string? key, TimeSpan duration)
    {
        var cacheKey = (source, key, duration);
        if (series.TryGetValue(cacheKey, out var cached))
            return cached;

        if (history.Count == 0)
            return series[cacheKey] = new Series(DateTimeOffset.MinValue, duration, []);
        DateTimeOffset start = lastTime - duration;
        var points = new List<Point>(history.Count);
        Frame? previous = null;
        foreach (Frame frame in history)
        {
            if (frame.Time < start)
                continue;

            if (previous is not null &&
                frame.Time - previous.Time > TimeSpan.FromMilliseconds(1.75 * Math.Max(previous.IntervalMs, frame.IntervalMs)))
            {
                points.Add(new Point(previous.Time.AddMilliseconds(previous.IntervalMs), null));
            }

            double? value = source switch
            {
                ChartSource.Cpu => frame.Cpu,
                ChartSource.Ram => frame.Ram,
                _ => key is not null && frame.Gpus.TryGetValue(key, out double? used) ? used : null
            };
            points.Add(new Point(frame.Time, value is double reading && double.IsFinite(reading) && reading >= 0 ? reading : null));
            previous = frame;
        }
        return series[cacheKey] = new Series(lastTime, duration, points);
    }

    private sealed record Frame(DateTimeOffset Time, int IntervalMs, double? Cpu, long? Ram, Dictionary<string, double?> Gpus);
    internal readonly record struct Point(DateTimeOffset Time, double? Value);
    internal sealed record Series(DateTimeOffset End, TimeSpan Duration, IReadOnlyList<Point> Points);
}

internal enum ChartSource { Vram, Cpu, Ram }
