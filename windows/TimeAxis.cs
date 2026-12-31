namespace HardwareStatsViewer;

/// <summary>
/// Divides the time of the graph into columns, counted from now. The last minute is linear.
/// Before that columns cover more and more time, close to a logarithmic scale.
///
/// Every column covers a block of time that is fixed on the clock, such as 12:00:08 to
/// 12:00:16. So a value stays the same while it moves through the graph; with columns
/// measured from now, readings would change column every second and the graph would wobble.
/// </summary>
sealed class TimeAxis
{
    const int Minute = 60;

    // From one minute on they are whole minutes, like the older readings in memory
    static readonly int[] BlockSizes =
        [1, 2, 4, 8, 15, 30, .. Enumerable.Range(0, 14).Select(i => Minute << i)];

    readonly int[] sizes; // seconds per column
    readonly double[] ages; // where each column ends, in seconds before now

    public TimeAxis(int columns, int secondsPerColumn, long range)
    {
        // Slower growth covers less time, so look for the slowest one that covers the range
        double low = 0.1, high = 1000;
        for (int i = 0; i < 40; i++)
        {
            double middle = (low + high) / 2;
            if (Ages(Sizes(columns, secondsPerColumn, middle))[^1] >= range)
                low = middle;
            else
                high = middle;
        }
        sizes = Sizes(columns, secondsPerColumn, low);
        ages = Ages(sizes);
    }

    static int[] Sizes(int columns, int first, double growth)
    {
        int linear = Minute / first;
        return Enumerable.Range(0, columns)
            .Select(i => i < linear ? first : Nearest(first * Math.Exp(Math.Min((i - linear + 0.5) / growth, 50))))
            .ToArray();
    }

    /// <summary>
    /// Where blocks get larger, the first one starts at its own fixed time and overlaps the
    /// column before it, by half of the difference on average.
    /// </summary>
    static double[] Ages(int[] sizes)
    {
        var ages = new double[sizes.Length];
        double age = 0;
        for (int i = 0; i < sizes.Length; i++)
        {
            age += i == 0 ? sizes[i] : sizes[i] - (sizes[i] - sizes[i - 1]) / 2.0;
            ages[i] = age;
        }
        return ages;
    }

    static int Nearest(double seconds) => BlockSizes.MinBy(size => Math.Abs(Math.Log(size / seconds)));

    /// <summary>The column that shows a reading of this age in seconds, counted from now.</summary>
    public int ColumnAt(long age)
    {
        int column = Array.FindIndex(ages, end => end >= age);
        return column < 0 ? ages.Length - 1 : column;
    }

    /// <summary>The time that each column covers, newest first, without the end itself.</summary>
    public (long From, long To)[] Blocks(long now)
    {
        var blocks = new (long, long)[sizes.Length];
        long to = now + 1;
        for (int i = 0; i < sizes.Length; i++)
        {
            int size = sizes[i];
            to = (to + size - 1) / size * size;
            blocks[i] = (to - size, to);
            to -= size;
        }
        return blocks;
    }
}
