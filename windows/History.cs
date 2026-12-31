namespace HardwareStatsViewer;

/// <summary>
/// The readings that the graphs need, in memory: every second of the last hour, and one value
/// per minute before that.
/// </summary>
sealed class History
{
    const int Hour = 3600;
    public const int MaxDays = 35;

    readonly Dictionary<string, Series> engines = [];
    readonly Lock access = new();

    public Series Cpu { get; } = new();
    public Series Memory { get; } = new();
    public Series GpuShared { get; } = new();
    public Series Gpu { get; } = new(); // the busiest engine

    public Reading? Latest { get; private set; }
    public ProgramUse Busiest { get; private set; }

    /// <summary>Whether this PC reports the usage of its GPU.</summary>
    public bool HasGpu { get; private set; }

    /// <summary>Adds a reading that was just taken.</summary>
    public void Add(Reading reading, ProgramUse busiest)
    {
        lock (access)
        {
            Latest = reading;
            Busiest = busiest;
            HasGpu |= reading.Gpu != null;
            Add(reading.T, reading.Cpu, reading.MemPercent, reading.GpuSharedPercent, reading.Gpu?.Engines ?? []);
        }
    }

    /// <summary>Adds an older reading from the log.</summary>
    public void Add(LoggedReading reading)
    {
        lock (access)
            Add(reading.T, reading.Cpu, reading.Memory, reading.GpuShared, reading.Engines);
    }

    void Add(long time, double cpu, double memory, double gpuShared, IReadOnlyList<EngineUse> used)
    {
        Cpu.Add(time, cpu);
        Memory.Add(time, memory);
        if (gpuShared > 0)
            GpuShared.Add(time, gpuShared);
        if (used.Count == 0)
            return;
        double busiest = 0;
        for (int i = 0; i < used.Count; i++)
        {
            if (!engines.TryGetValue(used[i].Name, out var series))
                engines[used[i].Name] = series = new Series();
            series.Add(time, used[i].Used);
            busiest = Math.Max(busiest, used[i].Used);
        }
        Gpu.Add(time, busiest);
    }

    /// <summary>The usage of a GPU engine, or null if there is no such engine.</summary>
    public Series? Engine(string name)
    {
        lock (access)
            return engines.GetValueOrDefault(name);
    }

    /// <summary>
    /// The highest second in each block of time, or null where nothing is known because the PC
    /// or this program was not running.
    /// </summary>
    public double?[] PeaksIn((long From, long To)[] blocks, Series series, long now)
    {
        lock (access)
            return blocks.Select(b => series.Between(b.From, b.To, b.From > now - Hour)?.Peak).ToArray();
    }

    /// <summary>The average of the last seconds, up to an hour.</summary>
    public double Average(Series series, int length, long now)
    {
        lock (access)
            return series.Between(now - length + 1, now + 1, true)?.Average ?? 0;
    }

    /// <summary>One value over time.</summary>
    public sealed class Series
    {
        readonly Buckets seconds = new(1, Hour + 60);
        readonly Buckets minutes = new(60, (MaxDays + 1) * 24 * 60);

        public void Add(long time, double value)
        {
            seconds.Add(time, value);
            minutes.Add(time, value);
        }

        public (double Average, double Peak)? Between(long from, long to, bool isRecent) =>
            (isRecent ? seconds : minutes).Between(from, to);
    }

    /// <summary>Values added together per stretch of time. New ones replace those that are too old.</summary>
    sealed class Buckets(int size, int count)
    {
        struct Bucket
        {
            public int Number, Values;
            public float Sum, Peak;
        }

        readonly Bucket[] buckets = new Bucket[count];

        public void Add(long time, double value)
        {
            int number = (int)(time / size);
            ref var bucket = ref buckets[number % count];
            if (bucket.Number > number)
                return; // older than what fits
            if (bucket.Number < number)
                bucket = new Bucket { Number = number };
            bucket.Values++;
            bucket.Sum += (float)value;
            bucket.Peak = Math.Max(bucket.Peak, (float)value);
        }

        public (double Average, double Peak)? Between(long from, long to)
        {
            long first = (from + size - 1) / size, last = (to + size - 1) / size - 1;
            if (Combine(first, last) is { } usage)
                return usage;
            // The span is shorter than a bucket, or a single reading is missing
            return Combine(first - 1, first - 1) ?? (size == 1 ? Combine(first - 2, first - 2) : null);
        }

        (double Average, double Peak)? Combine(long first, long last)
        {
            int values = 0;
            double sum = 0, peak = 0;
            for (long number = first; number <= last; number++)
            {
                ref var bucket = ref buckets[number % count];
                if (bucket.Number != number)
                    continue;
                values += bucket.Values;
                sum += bucket.Sum;
                peak = Math.Max(peak, bucket.Peak);
            }
            return values == 0 ? null : (sum / values, peak);
        }
    }
}
