using System.Globalization;
using System.IO;
using System.Text;

namespace ClipSprite.App.Services;

/// <summary>
/// Appends one line per event to <c>&lt;dataRoot&gt;\logs\shell-&lt;date&gt;.log</c>.
/// </summary>
/// <remarks>
/// Every line is flushed immediately: the interesting lines are the ones written
/// just before a crash or an exit, so buffering them would defeat the purpose.
/// A log failure never propagates - losing a log line must not lose the app.
/// Until a data root exists (first run) lines go nowhere but the console.
/// The file is shared with other ClipSprite processes (a second instance logs one
/// line before exiting), so each write first seeks to the current end: an append
/// handle caches its position at open time, and a writer that keeps using that
/// cached offset silently overwrites whatever another process appended after it.
/// </remarks>
public sealed class FileLogger : IDisposable
{
    private readonly object _gate = new();
    private FileStream? _stream;
    private StreamWriter? _writer;
    private bool _disposed;

    /// <summary>Creates a logger for a logs directory, or for nowhere when null.</summary>
    public FileLogger(string? logsDirectory)
    {
        if (string.IsNullOrWhiteSpace(logsDirectory))
        {
            return;
        }

        try
        {
            Directory.CreateDirectory(logsDirectory);
            var name = "shell-" + DateTime.Now.ToString("yyyyMMdd", CultureInfo.InvariantCulture) + ".log";
            var path = Path.Combine(logsDirectory, name);
            var stream = new FileStream(path, FileMode.OpenOrCreate, FileAccess.Write, FileShare.ReadWrite);
            _stream = stream;
            _writer = new StreamWriter(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false))
            {
                AutoFlush = true,
            };

            Path_ = path;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            _writer = null;
        }
    }

    /// <summary>The file being appended to, when there is one.</summary>
    public string? Path_ { get; }

    /// <summary>Writes one line, prefixed with the local time.</summary>
    public void Write(string message)
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            var line = DateTime.Now.ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture) + " " + message;
            try
            {
                var writer = _writer;
                var stream = _stream;
                if (writer is null || stream is null)
                {
                    return;
                }

                // Go to the real end of the file first; see the type remarks.
                stream.Seek(0, SeekOrigin.End);
                writer.WriteLine(line);
            }
            catch (Exception error) when (error is IOException or ObjectDisposedException or NotSupportedException)
            {
                _writer = null;
                _stream = null;
            }
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            try
            {
                _writer?.Dispose();
            }
            catch (IOException)
            {
                // Nothing useful to do while shutting down.
            }

            _writer = null;
            _stream = null;
        }
    }
}
