using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace HardwareStatsViewer;

/// <summary>
/// Reads the GPUs from the performance counters of Windows, which work for any maker. A GPU has
/// several engines that work at the same time, such as 3D and video decode, and Windows gives
/// the usage of each engine by each process.
/// </summary>
sealed partial class Gpu : IDisposable
{
    const int MostInstances = 5000; // names kept before starting over, because processes come and go
    const int SoftwareGpu = -1;

    readonly record struct Engine(int Gpu, int Number);
    readonly record struct Instance(long Process, Engine Engine);

    readonly PdhCounter sharedUsage = new(@"\GPU Adapter Memory(*)\Shared Usage");
    readonly PdhCounter utilization = new(@"\GPU Engine(*)\Utilization Percentage");
    readonly Dictionary<string, Instance?> instances = [];
    readonly Dictionary<long, int> gpus = []; // number of each GPU by the ID that Windows gives it
    readonly SortedDictionary<Engine, string> types = new(Comparer<Engine>.Create(
        (a, b) => (a.Gpu, a.Number).CompareTo((b.Gpu, b.Number))));
    readonly Dictionary<Engine, string> names = [];

    /// <summary>System memory that all GPUs use in bytes, or null if Windows does not know.</summary>
    public long? ReadSharedMemory()
    {
        var values = sharedUsage.Read();
        return values.Count == 0 ? null : (long)values.Sum(v => v.Value);
    }

    /// <summary>Starts measuring from now, after a pause such as sleep.</summary>
    public void Skip() => utilization.Skip();

    /// <summary>The usage of every engine, or null if Windows does not know.</summary>
    public GpuReading? ReadEngines(Func<long, string?> programOf)
    {
        var engines = new Dictionary<Engine, double>();
        var programs = new Dictionary<(string, Engine), double>();
        if (instances.Count > MostInstances)
            instances.Clear();
        foreach (var (name, value) in utilization.Read())
        {
            if (!instances.TryGetValue(name, out var known))
                instances[name] = known = Parse(name);
            if (known is not { } instance)
                continue;
            engines[instance.Engine] = engines.GetValueOrDefault(instance.Engine) + value;
            if (value > 0 && programOf(instance.Process) is { } program)
                programs[(program, instance.Engine)] = programs.GetValueOrDefault((program, instance.Engine)) + value;
        }
        if (engines.Count == 0)
            return null;

        // Engines that no process has open right now are idle
        var all = types.Keys.Select(e => new EngineUse(names[e], Math.Clamp(engines.GetValueOrDefault(e), 0, 100))).ToArray();
        var top = programs.Count == 0 ? default : programs.MaxBy(p => p.Value);
        return new GpuReading(all, new ProgramUse(top.Key.Item1 ?? "", Math.Min(top.Value, 100)));
    }

    public void Dispose()
    {
        sharedUsage.Dispose();
        utilization.Dispose();
    }

    Instance? Parse(string name)
    {
        var match = InstanceName().Match(name);
        if (!match.Success)
            return null;
        static long Hex(Group group) => long.Parse(group.ValueSpan, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        static int Number(Group group) => int.Parse(group.ValueSpan, CultureInfo.InvariantCulture);

        int gpu = GpuNumber(Hex(match.Groups[2]) << 32 | Hex(match.Groups[3]));
        if (gpu == SoftwareGpu)
            return null;
        // Several cards can work as one GPU
        var engine = new Engine(gpu, Number(match.Groups[4]) * 1000 + Number(match.Groups[5]));
        if (types.TryAdd(engine, match.Groups[6].Value))
            NameEngines();
        return new Instance(long.Parse(match.Groups[1].ValueSpan, CultureInfo.InvariantCulture), engine);
    }

    /// <summary>
    /// Names the engines like Task Manager: "Video Decode", and "Video Decode 1" for a second one.
    /// Engines without a type get their number.
    /// </summary>
    void NameEngines()
    {
        var used = new Dictionary<string, int>();
        foreach (var (engine, type) in types)
        {
            string name = type.Length == 0 ? $"Engine {engine.Number}" : WordStart().Replace(type, " ").Replace('_', ' ');
            if (engine.Gpu > 0)
                name = $"GPU {engine.Gpu} {name}";
            int count = used[name] = used.GetValueOrDefault(name) + 1;
            names[engine] = count == 1 ? name : $"{name} {count - 1}";
        }
    }

    int GpuNumber(long id)
    {
        if (!gpus.TryGetValue(id, out int number))
        {
            foreach (var (found, isSoftware) in ListGpus())
                if (!gpus.ContainsKey(found))
                    gpus[found] = isSoftware ? SoftwareGpu : gpus.Values.Count(n => n != SoftwareGpu);
            if (!gpus.TryGetValue(id, out number))
                gpus[id] = number = SoftwareGpu; // not a GPU that programs can use
        }
        return number;
    }

    /// <summary>All GPUs in the order of Windows, including the one that it emulates in software.</summary>
    static List<(long Id, bool IsSoftware)> ListGpus()
    {
        var gpus = new List<(long, bool)>();
        var type = typeof(IFactory).GUID;
        if (CreateDXGIFactory1(ref type, out var factory) != 0)
            return gpus;
        for (uint i = 0; factory.EnumAdapters1(i, out var adapter) == 0; i++)
        {
            if (adapter.GetDesc1(out var description) == 0)
                gpus.Add((description.Id, (description.Flags & 2) != 0));
            Marshal.ReleaseComObject(adapter);
        }
        Marshal.ReleaseComObject(factory);
        return gpus;
    }

    [GeneratedRegex(@"^pid_(\d+)_luid_0x([0-9A-Fa-f]+)_0x([0-9A-Fa-f]+)_phys_(\d+)_eng_(\d+)_engtype_(.*)$")]
    private static partial Regex InstanceName();

    [GeneratedRegex("(?<=[a-z])(?=[A-Z])")]
    private static partial Regex WordStart();

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct AdapterDescription
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Name;
        public uint Vendor, Device, Subsystem, Revision;
        public nint DedicatedVideoMemory, DedicatedSystemMemory, SharedSystemMemory;
        public uint IdLow;
        public int IdHigh;
        public uint Flags;

        public readonly long Id => (long)IdHigh << 32 | IdLow;
    }

    // Only the last method of each is used; the others keep its place
    [ComImport, Guid("770aae78-f26f-4dba-a829-253c83d1b387"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IFactory
    {
        void SetPrivateData(); void SetPrivateDataInterface(); void GetPrivateData(); void GetParent();
        void EnumAdapters(); void MakeWindowAssociation(); void GetWindowAssociation(); void CreateSwapChain(); void CreateSoftwareAdapter();
        [PreserveSig] int EnumAdapters1(uint index, out IAdapter adapter);
    }

    [ComImport, Guid("29038f61-3839-4626-91fd-086879011a05"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAdapter
    {
        void SetPrivateData(); void SetPrivateDataInterface(); void GetPrivateData(); void GetParent();
        void EnumOutputs(); void GetDesc(); void CheckInterfaceSupport();
        [PreserveSig] int GetDesc1(out AdapterDescription description);
    }

    [DllImport("dxgi.dll")]
    static extern int CreateDXGIFactory1(ref Guid type, out IFactory factory);
}
