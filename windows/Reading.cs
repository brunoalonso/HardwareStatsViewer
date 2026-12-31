namespace HardwareStatsViewer;

/// <summary>A program, with its processes added together.</summary>
readonly record struct ProgramUse(string Name, double Amount);

/// <summary>An engine of a GPU and its usage in percent.</summary>
readonly record struct EngineUse(string Name, double Used);

/// <summary>All engines of the GPUs, and the program that used one of them the most.</summary>
sealed record GpuReading(EngineUse[] Engines, ProgramUse Top)
{
    /// <summary>The usage of the busiest engine, as in Task Manager.</summary>
    public double Used { get; } = Engines.Max(e => e.Used);
}

/// <summary>
/// What the PC was doing during one second. CPU is in percent and memory in MB; the top
/// programs give their share of the total CPU and the memory they do not share. GpuShared is
/// the part of MemUsed that the GPUs use. The GPU values are null if Windows does not know them.
/// See docs/log-format.md.
/// </summary>
sealed record Reading(long T, double Cpu, double[] Cores, long MemUsed, long MemTotal, long? GpuShared,
    GpuReading? Gpu, ProgramUse TopCpu, ProgramUse TopMem)
{
    public double MemPercent => 100.0 * MemUsed / MemTotal;
    public double GpuSharedPercent => 100.0 * (GpuShared ?? 0) / MemTotal;
}

/// <summary>The part of a line in the log that the graphs need, in percent.</summary>
sealed class LoggedReading
{
    public long T;
    public double Cpu, Memory, GpuShared;
    public readonly List<EngineUse> Engines = [];
}
