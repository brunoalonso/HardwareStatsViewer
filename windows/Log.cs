using System.Buffers;
using System.Globalization;
using System.IO;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace HardwareStatsViewer;

/// <summary>
/// The log files: one per day, with one line of JSON per second. Only this class knows the
/// format, which is described in docs/log-format.md.
/// </summary>
sealed class Log(string folder)
{
    const int WriteEvery = 10; // lines
    const int MaxWaiting = 4 * 1024 * 1024; // bytes kept while the file cannot be written

    static readonly JsonWriterOptions Options = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    readonly ArrayBufferWriter<byte> waiting = new();
    int waitingLines;
    DateOnly waitingDay;

    public string Folder => folder;

    /// <summary>Size of all log files in bytes.</summary>
    public long Size
    {
        get
        {
            var directory = new DirectoryInfo(folder);
            return directory.Exists ? directory.EnumerateFiles("*.jsonl").Sum(f => f.Length) : 0;
        }
    }

    string PathOf(DateOnly day) => Path.Combine(folder, day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + ".jsonl");

    static DateOnly DayOf(long time) => DateOnly.FromDateTime(DateTimeOffset.FromUnixTimeSeconds(time).LocalDateTime);

    /// <summary>Adds a reading. It is written to disk together with the next ones.</summary>
    public void Add(Reading reading)
    {
        var day = DayOf(reading.T);
        if (day != waitingDay)
        {
            Flush();
            waitingDay = day;
        }

        using (var json = new Utf8JsonWriter(waiting, Options))
        {
            json.WriteStartObject();
            json.WriteNumber("t", reading.T);
            json.WriteNumber("cpu", Math.Round(reading.Cpu, 1));
            json.WriteStartArray("cores");
            foreach (double core in reading.Cores)
                json.WriteNumberValue(Math.Round(core, 1));
            json.WriteEndArray();
            json.WriteNumber("memUsed", reading.MemUsed);
            json.WriteNumber("memTotal", reading.MemTotal);
            if (reading.GpuShared is { } gpuShared)
                json.WriteNumber("gpuShared", gpuShared);
            WriteProgram("topCpu", reading.TopCpu, 1);
            WriteProgram("topMem", reading.TopMem, 0);
            if (reading.Gpu is { } gpu)
            {
                json.WriteStartObject("gpuEngines");
                foreach (var engine in gpu.Engines)
                    json.WriteNumber(engine.Name, Math.Round(engine.Used, 1));
                json.WriteEndObject();
                WriteProgram("topGpu", gpu.Top, 1);
            }
            json.WriteEndObject();

            void WriteProgram(string name, ProgramUse program, int decimals)
            {
                json.WriteStartArray(name);
                json.WriteStringValue(program.Name);
                json.WriteNumberValue(Math.Round(program.Amount, decimals));
                json.WriteEndArray();
            }
        }
        waiting.Write("\n"u8);

        if (++waitingLines >= WriteEvery)
            Flush();
    }

    /// <summary>Writes the readings that are still waiting.</summary>
    public void Flush()
    {
        waitingLines = 0;
        if (waiting.WrittenCount == 0)
            return;
        try
        {
            Directory.CreateDirectory(folder);
            using var file = new FileStream(PathOf(waitingDay), FileMode.OpenOrCreate, FileAccess.ReadWrite,
                FileShare.ReadWrite | FileShare.Delete);
            if (file.Length > 0)
            {
                // Finish a line that was cut off, for example by a power failure
                file.Seek(-1, SeekOrigin.End);
                if (file.ReadByte() != '\n')
                    file.WriteByte((byte)'\n');
            }
            file.Write(waiting.WrittenSpan);
            waiting.ResetWrittenCount();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Try again with the next readings
            if (waiting.WrittenCount > MaxWaiting)
                waiting.ResetWrittenCount();
        }
    }

    /// <summary>Reads what the graphs need from the file of one day. Every line uses the same object.</summary>
    public void Read(DateOnly day, Action<LoggedReading> add, CancellationToken stop)
    {
        try
        {
            using var file = new FileStream(PathOf(day), FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete, 1, FileOptions.SequentialScan);
            var buffer = new byte[1024 * 1024];
            var reading = new LoggedReading();
            var names = new List<string>();
            int kept = 0;
            while (!stop.IsCancellationRequested && file.Read(buffer, kept, buffer.Length - kept) is > 0 and var read)
            {
                var rest = buffer.AsSpan(0, kept + read);
                while (rest.IndexOf((byte)'\n') is >= 0 and var end)
                {
                    if (TryParse(rest[..end], reading, names))
                        add(reading);
                    rest = rest[(end + 1)..];
                }
                kept = rest.Length < buffer.Length ? rest.Length : 0; // no line is this long
                rest[..kept].CopyTo(buffer);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Nothing was recorded that day, or it cannot be read
        }
    }

    static bool TryParse(ReadOnlySpan<byte> line, LoggedReading reading, List<string> names)
    {
        reading.T = 0;
        reading.Cpu = -1;
        reading.Engines.Clear();
        double used = -1, total = 0, gpuShared = 0;
        try
        {
            var json = new Utf8JsonReader(line);
            json.Read();
            while (json.Read() && json.TokenType == JsonTokenType.PropertyName)
            {
                if (json.ValueTextEquals("t"u8) && json.Read())
                    reading.T = json.GetInt64();
                else if (json.ValueTextEquals("cpu"u8) && json.Read())
                    reading.Cpu = json.GetDouble();
                else if (json.ValueTextEquals("memUsed"u8) && json.Read())
                    used = json.GetDouble();
                else if (json.ValueTextEquals("memTotal"u8) && json.Read())
                    total = json.GetDouble();
                else if (json.ValueTextEquals("gpuShared"u8) && json.Read())
                    gpuShared = json.GetDouble();
                else if (json.ValueTextEquals("gpuEngines"u8) && json.Read())
                    ParseEngines(ref json, reading.Engines, names);
                else
                    json.Skip();
            }
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException)
        {
            return false; // cut-off or damaged line
        }
        if (reading.T <= 0 || reading.Cpu < 0 || used < 0 || total <= 0)
            return false;
        reading.Memory = 100 * used / total;
        reading.GpuShared = 100 * gpuShared / total;
        return true;
    }

    /// <summary>Reads the engines. Names are kept, because they are nearly always the same as in the line before.</summary>
    static void ParseEngines(ref Utf8JsonReader json, List<EngineUse> engines, List<string> names)
    {
        while (json.Read() && json.TokenType == JsonTokenType.PropertyName)
        {
            int i = engines.Count;
            if (i == names.Count)
                names.Add(json.GetString()!);
            else if (!json.ValueTextEquals(names[i]))
                names[i] = json.GetString()!;
            json.Read();
            engines.Add(new EngineUse(names[i], json.GetDouble()));
        }
    }
}
