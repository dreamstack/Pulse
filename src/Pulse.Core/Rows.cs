namespace Pulse.Core;

public enum Column { Name, Vram, Gpu, Cpu, Ram, Disk, Read, Write }
public sealed record AppRow(string Key, string Name, IReadOnlyList<ProcessReading> Members, long? Vram,
    double? Gpu, double? Cpu, long? Ram, long? Disk, double? Read, double? Write, bool Partial);
public static partial class Rows
{
    // null deviceKey means all GPUs. minBytes applies to footprint. group=false yields PID rows.
    public static partial IReadOnlyList<AppRow> Query(Snapshot snapshot, string? deviceKey = null, string search = "",
        string? drive = null, long minBytes = 0, Column sort = Column.Vram, bool descending = true, bool group = true);
}
