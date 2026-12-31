namespace HardwareStatsViewer;

/// <summary>
/// Takes a reading every second, and gives it to the history in memory and to the log. Also
/// fills the history from the log in the background.
/// </summary>
sealed class Recorder : IDisposable
{
    const int LongestPause = 5; // seconds; after a longer one, such as sleep, counting starts again

    readonly Log log;
    readonly History history;
    readonly long started = CurrentTime();
    readonly CancellationTokenSource stop = new();
    readonly Thread thread;
    readonly HashSet<DateOnly> loaded = [];
    Task loading = Task.CompletedTask;

    public Recorder(Log log, History history)
    {
        this.log = log;
        this.history = history;
        thread = new Thread(Record) { IsBackground = true, Name = "Recorder", Priority = ThreadPriority.AboveNormal };
        thread.Start();
    }

    /// <summary>Raised after each reading and each day loaded, on another thread.</summary>
    public event Action? Changed;

    public static long CurrentTime() => DateTimeOffset.UtcNow.ToUnixTimeSeconds();

    /// <summary>Stops, and writes the last readings to the log.</summary>
    public void Dispose()
    {
        stop.Cancel();
        thread.Join();
    }

    /// <summary>Loads the days that are not in memory yet, newest first.</summary>
    public void Load(int hours)
    {
        var today = DateOnly.FromDateTime(DateTime.Now);
        var first = DateOnly.FromDateTime(DateTime.Now.AddHours(-hours));
        loading = loading.ContinueWith(_ =>
        {
            for (var day = today; day >= first && !stop.IsCancellationRequested; day = day.AddDays(-1))
            {
                if (!loaded.Add(day))
                    continue;
                log.Read(day, reading =>
                {
                    if (reading.T < started) // later ones are in memory already
                        history.Add(reading);
                }, stop.Token);
                Changed?.Invoke();
            }
        }, TaskScheduler.Default);
    }

    void Record()
    {
        using var sampler = new Sampler();
        long last = CurrentTime();
        while (!WaitForNextSecond())
        {
            long now = CurrentTime();
            if (now == last)
                continue; // woke up slightly early
            if (now - last > LongestPause || now < last)
            {
                sampler.Skip();
            }
            else
            {
                var reading = sampler.Read(now);
                history.Add(reading, sampler.Busiest);
                log.Add(reading);
                Changed?.Invoke();
            }
            last = now;
        }
        log.Flush();
    }

    /// <summary>Returns true when it is time to stop.</summary>
    bool WaitForNextSecond() =>
        stop.Token.WaitHandle.WaitOne(1000 - DateTime.UtcNow.Millisecond);
}
