using System.Collections.Immutable;
using System.Text.Json;

namespace Pulse.Core;

public static class Units
{
    public const long GB = 1_000_000_000;
    public static string Size(long? value) => value switch
    {
        null or < 0 => "Unavailable",
        >= GB * 1000 => $"{value / (double)(1000 * GB):0.##} TB",
        >= GB => $"{value / (double)GB:0.##} GB",
        >= 1_000_000 => $"{value / 1e6:0.##} MB",
        >= 1000 => $"{value / 1e3:0.##} KB",
        _ => $"{value} B"
    };
}
public sealed class TempState
{
    public ScanResult Scan { get; private set; } = new([], 0, State.Unknown, "Waiting for a scan");
    public long Tracked { get; private set; }
    public long Eligible { get; private set; }
    public long? LastConfirmed { get; private set; }
    public HashSet<FileEntry> Selection { get; } = [];
    public long Selected => Selection.Sum(f => f.Length);
    public long Excess(Settings s) => Math.Max(0, Tracked - s.TempGB * Units.GB);
    public string? Warning(Settings s)
    {
        if (!s.Alerts) return null;
        if (Excess(s) > 0)
            return $"Temp {(Scan.Complete ? "" : "≥ ")}{Units.Size(Tracked)}";
        return !Scan.Complete && LastConfirmed > s.TempGB * Units.GB ? "Temp · stale" : null;
    }
    public void Update(ScanResult result)
    {
        Scan = result;
        Selection.Clear();
        Tracked = result.Files.DistinctBy(f => f.FileId).Sum(f => f.Length);
        Eligible = result.Files.Where(f => f.Eligible).DistinctBy(f => f.FileId).Sum(f => f.Length);
        if (result.Complete || Tracked > (LastConfirmed ?? 0)) LastConfirmed = Tracked;
    }
}
public sealed class Review(IEnumerable<FileEntry> files)
{
    public ImmutableArray<FileEntry> Files { get; } = [..files.Where(f => f.Eligible).DistinctBy(f => f.FileId)];
    private int submitted;
    public bool TrySubmit() => !Files.IsEmpty && Interlocked.Exchange(ref submitted, 1) == 0;
}
public sealed class Thresholds
{
    readonly HashSet<string> active = [];
    public bool Crossed(Adapter a, Settings s)
    {
        var id = a.StableId ?? a.Key;
        if (!s.VramAlerts.TryGetValue(id, out var threshold)) { active.Remove(id); return false; }
        if (a.Capacity is not > 0 || a.Used is not >= 0 || a.Used > a.Capacity) return false;
        var percent = 100m * a.Used.Value / a.Capacity.Value;
        if (percent <= threshold - 5) active.Remove(id);
        return percent >= threshold && active.Add(id);
    }
}
public static class FileQuery
{
    public static long Allocated(IEnumerable<FileEntry> files) =>
        files.DistinctBy(f => f.FileId).Sum(f => f.Allocated ?? 0);
    public static FileEntry[] Filter(IEnumerable<FileEntry> files, string search, string? folder,
        string? category, long min, Func<FileEntry, IComparable>? key = null, bool descending = true)
    {
        var matches = files.Where(f => (min == 0 || f.Length > min)
            && (string.IsNullOrEmpty(category) || f.Category == category)
            && (string.IsNullOrEmpty(folder) || f.Path.StartsWith(folder.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase))
            && (string.IsNullOrEmpty(search) || f.Path.Contains(search, StringComparison.OrdinalIgnoreCase)));
        key ??= f => f.Length;
        return (descending ? matches.OrderByDescending(key) : matches.OrderBy(key)).ThenBy(f => f.Path).ToArray();
    }
}
public sealed class Profile(string directory)
{
    public string FileName => Path.Combine(directory, "settings.json");
    public bool Recovered { get; private set; }
    public Settings Load()
    {
        if (!File.Exists(FileName)) return new();
        try
        {
            var s = JsonSerializer.Deserialize<Settings>(File.ReadAllText(FileName));
            if (s is { Version: 1, TempGB: >= 1 and <= 10000, TempMinutes: >= 1 and <= 1440,
                AgeHours: >= 1 and <= 8760, IntervalMs: 500 or 1000 or 2000 or 5000,
                Opacity: >= .5 and <= 1, Sources: not null, ModelRoots: not null,
                Exclusions: not null, VramAlerts: not null }
                && s.VramAlerts.Values.All(v => v is >= 5 and <= 100)
                && s.Sources.All(x => x is not null && Enum.IsDefined(x.Source) && x.Source is not (Source.Storage or Source.Model) && Local(x.Path))
                && s.Exclusions.All(Local) && s.ModelRoots.Values.All(Local)
                && s.CompactWidth is > 0 and < 10000 && s.WideWidth is > 0 and < 10000
                && s.CompactHeight is > 0 and < 10000 && s.WideHeight is > 0 and < 10000) return s;
        }
        catch(Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { }
        Recovered = true;
        return new();
    }
    public static bool Local(string? path) => path is { Length: > 2 } && char.IsAsciiLetter(path[0])
        && path[1] == ':' && path[2] == '\\' && !path.Contains('\0') && !path.AsSpan(2).Contains(':');
    public void Write(string json)
    {
        Directory.CreateDirectory(directory);
        var pending = Path.Combine(directory, Guid.NewGuid().ToString("N") + ".tmp");
        File.WriteAllText(pending, json);
        File.Move(pending, FileName, true);
    }
}
