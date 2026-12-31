using System.ComponentModel;
using System.Runtime.InteropServices;

namespace HardwareStatsViewer;

/// <summary>
/// Reads CPU, memory and processes from Windows. Windows counts CPU time from the start of
/// each processor and process, so every reading compares the counts with the previous ones.
/// </summary>
sealed class Sampler : IDisposable
{
    const int ProcessInformation = 5, ProcessorPerformance = 8;
    const int LengthMismatch = unchecked((int)0xC0000004);
    const int ProcessorSize = 48;
    const int RecentSeconds = 5;
    const long Megabyte = 1024 * 1024;

    sealed class KnownProcess
    {
        public required string Name;
        public long Created, CpuTime;
        public int SeenIn;
    }

    readonly int processors = Environment.ProcessorCount;
    readonly long[] idleBefore, totalBefore;
    readonly Dictionary<long, KnownProcess> known = [];
    readonly Queue<Dictionary<string, long>> recent = new(); // CPU time per program in the last seconds
    readonly Queue<long> recentTotals = new();
    readonly Gpu gpu = new();
    int size = 1024 * 1024;
    nint buffer;
    int round;

    public Sampler()
    {
        idleBefore = new long[processors];
        totalBefore = new long[processors];
        buffer = Marshal.AllocHGlobal(size);
        Skip();
    }

    public void Dispose()
    {
        Marshal.FreeHGlobal(buffer);
        buffer = 0;
        gpu.Dispose();
    }

    /// <summary>The program that used the most CPU over the last few seconds.</summary>
    public ProgramUse Busiest { get; private set; }

    /// <summary>Starts counting from now, after a pause such as sleep.</summary>
    public void Skip()
    {
        ReadProcessors(new double[processors]);
        ReadProcesses(0, out _, out _);
        gpu.Skip();
        recent.Clear();
        recentTotals.Clear();
        Busiest = default;
    }

    public Reading Read(long time)
    {
        var cores = new double[processors];
        var (cpu, elapsed) = ReadProcessors(cores);
        ReadProcesses(elapsed, out var topCpu, out var topMem);

        var memory = new MemoryStatus { Length = (uint)Marshal.SizeOf<MemoryStatus>() };
        if (!GlobalMemoryStatusEx(ref memory))
            throw new Win32Exception();
        return new Reading(time, cpu, cores,
            (long)(memory.TotalPhysical - memory.AvailablePhysical) / Megabyte, (long)memory.TotalPhysical / Megabyte,
            gpu.ReadSharedMemory() / Megabyte, gpu.ReadEngines(id => known.GetValueOrDefault(id)?.Name), topCpu, topMem);
    }

    /// <summary>Fills in the usage of each processor. Returns the total, and the time that all of them had together.</summary>
    (double Cpu, long Elapsed) ReadProcessors(double[] cores)
    {
        // Windows only accepts the exact length here
        Check(NtQuerySystemInformation(ProcessorPerformance, buffer, processors * ProcessorSize, out _));
        long allIdle = 0, all = 0;
        for (int i = 0; i < processors; i++)
        {
            nint at = buffer + i * ProcessorSize;
            long idle = Marshal.ReadInt64(at);
            long total = Marshal.ReadInt64(at, 8) + Marshal.ReadInt64(at, 16); // kernel time includes idle time
            long idleNow = idle - idleBefore[i], totalNow = total - totalBefore[i];
            (idleBefore[i], totalBefore[i]) = (idle, total);
            cores[i] = Busy(idleNow, totalNow);
            allIdle += idleNow;
            all += totalNow;
        }
        return (Busy(allIdle, all), all);
    }

    static double Busy(long idle, long total) =>
        total <= 0 ? 0 : Math.Clamp(100.0 * (total - idle) / total, 0, 100);

    /// <summary>Finds the programs that use the most, given the CPU time that was available.</summary>
    void ReadProcesses(long elapsed, out ProgramUse topCpu, out ProgramUse topMem)
    {
        QueryProcesses();
        round++;
        var cpu = new Dictionary<string, long>();
        var memory = new Dictionary<string, long>();
        for (nint at = buffer; ;)
        {
            // Fields of SYSTEM_PROCESS_INFORMATION on 64-bit Windows
            int next = Marshal.ReadInt32(at);
            long memoryUsed = Marshal.ReadInt64(at, 8); // private working set, as in Task Manager
            long created = Marshal.ReadInt64(at, 32);
            long cpuTime = Marshal.ReadInt64(at, 40) + Marshal.ReadInt64(at, 48);
            long id = Marshal.ReadInt64(at, 80);

            if (id != 0) // the idle process
            {
                // A new process, or an old ID that was given to one
                if (!known.TryGetValue(id, out var process) || process.Created != created)
                    known[id] = process = new KnownProcess { Name = ReadName(at), Created = created };
                long used = cpuTime - process.CpuTime;
                process.CpuTime = cpuTime;
                process.SeenIn = round;
                if (used > 0)
                    cpu[process.Name] = cpu.GetValueOrDefault(process.Name) + used;
                memory[process.Name] = memory.GetValueOrDefault(process.Name) + memoryUsed;
            }
            if (next == 0)
                break;
            at += next;
        }
        foreach (var (id, process) in known)
            if (process.SeenIn != round)
                known.Remove(id);

        topCpu = Top(cpu, elapsed / 100.0);
        topMem = Top(memory, Megabyte);
        UpdateBusiest(cpu, elapsed);
    }

    void UpdateBusiest(Dictionary<string, long> cpu, long elapsed)
    {
        recent.Enqueue(cpu);
        recentTotals.Enqueue(elapsed);
        if (recent.Count > RecentSeconds)
        {
            recent.Dequeue();
            recentTotals.Dequeue();
        }
        var sums = new Dictionary<string, long>();
        foreach (var second in recent)
            foreach (var (name, used) in second)
                sums[name] = sums.GetValueOrDefault(name) + used;
        Busiest = Top(sums, recentTotals.Sum() / 100.0);
    }

    static ProgramUse Top(Dictionary<string, long> programs, double unit)
    {
        if (programs.Count == 0 || unit <= 0)
            return new ProgramUse("", 0);
        var (name, amount) = programs.MaxBy(p => p.Value);
        return new ProgramUse(name, amount / unit);
    }

    static string ReadName(nint process)
    {
        int length = (ushort)Marshal.ReadInt16(process, 56) / 2;
        string name = Marshal.PtrToStringUni(Marshal.ReadIntPtr(process, 64), length);
        return name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? name[..^4] : name;
    }

    void QueryProcesses()
    {
        int status;
        while ((status = NtQuerySystemInformation(ProcessInformation, buffer, size, out _)) == LengthMismatch)
        {
            size *= 2;
            buffer = Marshal.ReAllocHGlobal(buffer, size);
        }
        Check(status);
    }

    static void Check(int status)
    {
        if (status != 0)
            throw new InvalidOperationException($"Windows did not return the readings (0x{status:X8}).");
    }

    [StructLayout(LayoutKind.Sequential)]
    struct MemoryStatus
    {
        public uint Length, Load;
        public ulong TotalPhysical, AvailablePhysical, TotalPageFile, AvailablePageFile,
            TotalVirtual, AvailableVirtual, AvailableExtendedVirtual;
    }

    [DllImport("ntdll.dll")]
    static extern int NtQuerySystemInformation(int kind, nint buffer, int length, out int needed);

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);
}
