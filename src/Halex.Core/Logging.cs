using Serilog;
using Serilog.Core;
using Serilog.Events;

namespace Halex.Core;

/// <summary>Daily-rolling file sink that scrubs every rendered line (SECURITY §6: redact at the source, not only at export).</summary>
public sealed class RedactingFileSink(string dir, int retainDays) : ILogEventSink
{
    private readonly object _l = new();
    private string? _day;

    public void Emit(LogEvent e)
    {
        var line = Redactor.Scrub($"{e.Timestamp:yyyy-MM-dd HH:mm:ss.fff} [{e.Level.ToString()[..3].ToUpperInvariant()}] {e.RenderMessage()}" + (e.Exception is null ? "" : " | " + e.Exception.GetType().Name + ": " + e.Exception.Message));
        lock (_l)
        {
            try
            {
                Directory.CreateDirectory(dir);
                var day = DateTime.Now.ToString("yyyyMMdd");
                if (day != _day) { _day = day; Sweep(); }
                using var fs = new FileStream(Path.Combine(dir, $"halex-{day}.log"), FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
                using var w = new StreamWriter(fs, new System.Text.UTF8Encoding(false));
                w.WriteLine(line.Length > 4096 ? line[..4096] : line);
            }
            catch (IOException) { } // logging must never crash the launch
        }
    }

    private void Sweep()
    {
        foreach (var f in Directory.EnumerateFiles(dir, "halex-*.log"))
            if (File.GetLastWriteTimeUtc(f) < DateTime.UtcNow.AddDays(-retainDays)) try { File.Delete(f); } catch (IOException) { }
    }

    public static void Init(string dir, string level, int retainDays)
    {
        var min = Enum.TryParse<LogEventLevel>(level, true, out var l) ? l : LogEventLevel.Information;
        Log.Logger = new LoggerConfiguration().MinimumLevel.Is(min).WriteTo.Sink(new RedactingFileSink(dir, retainDays)).CreateLogger();
    }
}
