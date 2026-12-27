namespace Pulse.Core;

public static partial class Rows
{
    // A process can hold GPU allocations even between dispatches. Missing counters
    // and zero-valued contexts alone do not establish device use.
    public static bool UsesGpu(Usage? usage) =>
        ValidMemory(usage?.Dedicated) > 0 || ValidMemory(usage?.Shared) > 0 || ValidPercent(usage?.Percent) > 0;

    public static Snapshot OnDevice(Snapshot frame, string deviceKey, bool activeOnly = false) =>
        frame with
        {
            Processes = [..frame.Processes.Where(p => p.Gpus.TryGetValue(deviceKey, out var usage)
                && (activeOnly ? ValidPercent(usage.Percent) > 0 : UsesGpu(usage)))]
        };

    public static partial IReadOnlyList<AppRow> Query(Snapshot snapshot, string? deviceKey, string search,
        string? drive, long minBytes, Column sort, bool descending, bool group)
    {
        string Identity(ProcessReading p)
        {
            var id = p.Id;
            if (!group || id.CreatedFileTime <= 0 || string.IsNullOrEmpty(id.Sid) || string.IsNullOrEmpty(id.Image))
                return $"pid:{id.Pid}@{id.CreatedFileTime}";
            return $"{id.Session}|{id.Sid}|{id.Image}|{p.Host}";
        }
        var keys = deviceKey == null ? snapshot.Adapters.Select(a => a.Key).Distinct().ToArray() : [deviceKey];
        var rows = snapshot.Processes
            .Where(p => (string.IsNullOrWhiteSpace(drive) || p.Id.Image.StartsWith(drive, StringComparison.OrdinalIgnoreCase))
                && (p.DisplayName.Contains(search, StringComparison.OrdinalIgnoreCase) || p.Id.Pid.ToString().Contains(search)))
            .GroupBy(Identity, StringComparer.OrdinalIgnoreCase)
            .Select(g =>
            {
                var members = g.OrderBy(p => p.Id.Pid).ToArray();
                var observations = members.SelectMany(p => keys.Select(k => p.Gpus.GetValueOrDefault(k))).ToArray();
                var bytes = observations.Select(o => ValidMemory(o?.Dedicated)).ToArray();
                var disk = members.Select(p => p.Disk).Where(d => d != null).DistinctBy(d => d!.Root, StringComparer.OrdinalIgnoreCase);
                return new AppRow(g.Key, members[0].DisplayName, members, Total(bytes),
                    observations.Max(o => ValidPercent(o?.Percent)), Sum(members.Select(p => p.Cpu)),
                    Total(members.Select(p => p.WorkingSet)), Total(disk.Select(d => (long?)d!.Bytes)),
                    Sum(members.Select(p => p.ReadRate)), Sum(members.Select(p => p.WriteRate)),
                    bytes.Any(n => n is null) && bytes.Any(n => n.HasValue));
            }).Where(r => minBytes == 0 || r.Disk >= minBytes);
        static long? Total(IEnumerable<long?> values) => values.Any(x => x != null) ? values.Sum() : null;
        static double? Sum(IEnumerable<double?> values) => values.Any(x => x != null) ? values.Sum() : null;
        decimal? Number(AppRow r) => sort switch
        {
            Column.Vram => r.Vram, Column.Gpu => (decimal?)r.Gpu, Column.Cpu => (decimal?)r.Cpu,
            Column.Ram => r.Ram, Column.Disk => r.Disk, Column.Read => (decimal?)r.Read,
            Column.Write => (decimal?)r.Write, _ => 0
        };
        IOrderedEnumerable<AppRow> ordered = sort == Column.Name
            ? descending ? rows.OrderByDescending(r => r.Name, StringComparer.OrdinalIgnoreCase)
                         : rows.OrderBy(r => r.Name, StringComparer.OrdinalIgnoreCase)
            : rows.OrderBy(r => Number(r) == null).ThenBy(r => descending ? -Number(r) : Number(r));
        return ordered.ThenBy(r => r.Name, StringComparer.OrdinalIgnoreCase).ThenBy(r => r.Members[0].Id.Pid).ToArray();
    }
    public static long? ValidMemory(long? value) => value is >= 0 and < long.MaxValue ? value : null;
    public static double? ValidPercent(double? value) => value is >= 0 and <= 100 ? value : null;
}
