using System.Text;
using System.Text.Json;

namespace ClipSprite.Spikes.M0.Trace;

/// <summary>
/// Append-only JSONL writer for one run file.
/// </summary>
/// <remarks>
/// One <see cref="TraceEvent"/> per line, UTF-8 without BOM, '\n' terminated.
/// The writer is locked because the clipboard/input callbacks and the scenario
/// thread both emit events; the lock is only ever taken off the callback path
/// for the events that are written there (none, in the current design - the
/// hook callback buffers into a preallocated array).
/// </remarks>
public sealed class JsonlTraceWriter : IDisposable
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        WriteIndented = false,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
    };

    private readonly object _gate = new();
    private readonly StreamWriter _writer;
    private long _sequence;
    private bool _disposed;

    public JsonlTraceWriter(string path)
    {
        var directory = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        _writer = new StreamWriter(new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.Read), new UTF8Encoding(false))
        {
            AutoFlush = false,
            NewLine = "\n",
        };

        FilePath = path;
    }

    /// <summary>Path this writer was opened on. Not named Path: that would shadow System.IO.Path.</summary>
    public string FilePath { get; }

    public long LastSequence => Interlocked.Read(ref _sequence);

    public void Write(TraceEvent traceEvent)
    {
        ArgumentNullException.ThrowIfNull(traceEvent);

        lock (_gate)
        {
            traceEvent.Timestamp ??= DateTimeOffset.UtcNow.ToString("O");
            traceEvent.Sequence ??= ++_sequence;

            if (traceEvent.Sequence > _sequence)
            {
                _sequence = traceEvent.Sequence.Value;
            }

            _writer.WriteLine(JsonSerializer.Serialize(traceEvent, SerializerOptions));
        }
    }

    public void Flush()
    {
        lock (_gate)
        {
            _writer.Flush();
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        lock (_gate)
        {
            _writer.Flush();
            _writer.Dispose();
        }
    }
}
