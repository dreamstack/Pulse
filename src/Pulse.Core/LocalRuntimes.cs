using System.Collections.Immutable;

namespace Pulse.Core;

public static class LocalRuntimes
{
    // Executable identity is retained. A parent label is for discovery, never a stop target.
    public static string? Kind(string name)
    {
        if (name.Equals("llama-server", StringComparison.OrdinalIgnoreCase) ||
            name.StartsWith("llama-server-", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("llama_cpp_server", StringComparison.OrdinalIgnoreCase)) return "Language";
        if (name.StartsWith("sherpa-onnx-", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("whisper-server", StringComparison.OrdinalIgnoreCase) ||
            name.StartsWith("whisper-server-", StringComparison.OrdinalIgnoreCase)) return "Speech";
        return null;
    }

    public static ImmutableArray<ProcessReading> Link(ImmutableArray<ProcessReading> readings,
        IReadOnlyDictionary<int,int> parents)
    {
        var result = readings.ToBuilder();
        for (int i=0; i<readings.Length; i++)
        {
            var child = readings[i];
            if (Kind(child.Name) == null || !parents.TryGetValue(child.Id.Pid,out int pid)) continue;
            var parent = readings.FirstOrDefault(p => p.Id.Pid == pid);
            if (parent == null || pid == child.Id.Pid || parent.Id.CreatedFileTime <= 0 ||
                child.Id.CreatedFileTime <= parent.Id.CreatedFileTime || parent.Id.Session != child.Id.Session ||
                child.Id.Session <= 0 || string.IsNullOrEmpty(child.Id.Sid) || parent.Id.Sid != child.Id.Sid ||
                string.IsNullOrEmpty(parent.Id.Image) || string.IsNullOrEmpty(child.Id.Image)) continue;
            result[i] = child with { Host = parent.Name };
        }
        return result.MoveToImmutable();
    }

    public static IEnumerable<ProcessReading> Active(Snapshot frame) =>
        frame.Processes.Where(p => Kind(p.Name) != null)
            .OrderByDescending(p => p.Gpus.Values.Sum(g => Rows.ValidMemory(g.Dedicated) ?? 0))
            .ThenBy(p => p.Id.Pid);
}
