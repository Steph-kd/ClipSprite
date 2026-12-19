using System.Buffers.Binary;
using System.Diagnostics;
using System.IO;
using System.Text;
using ClipSprite.Core.Clipboard;
using ClipSprite.Core.History;
using ClipSprite.Platform.Windows.Clipboard;
using ClipSprite.Sprites.Render;
using ClipSprite.Storage;
using System.Threading;

namespace ClipSprite.Capture;

/// <summary>
/// Turns clipboard notifications into history rows: self-write guard, pause,
/// debounce, privacy gate, full-text store, retention.
/// </summary>
/// <remarks>
/// The message window is owned by the caller and must run its message loop on
/// the thread that created it. The service never blocks that thread: the
/// notification handler records the sequence/owner, applies the cheap gates,
/// and schedules the read.
/// </remarks>
public sealed class ClipboardCaptureService : IDisposable
{
    private readonly ClipboardMessageWindow _window;
    private readonly IClipboardCaptureReader _reader;
    private readonly IClipboardCaptureWriter _writer;
    private readonly HistoryStore _history;
    private readonly BlobStore _blobs;
    private readonly string _dataRoot;
    private readonly CaptureOptions _options;
    private readonly TimeProvider _timeProvider;
    private readonly Action<CaptureEvent>? _onEvent;
    private readonly Action<string>? _log;
    private readonly SelfWriteGuard _guard;
    private readonly Func<int, CopyIntentObservation>? _intentObserver;
    private volatile CopyIntentMode _intentMode;
    private readonly IClipboardOwnerProbe? _ownerProbe;
    private readonly object _gate = new();

    private ClipboardWatcher? _watcher;
    private volatile bool _running;
    private volatile bool _paused;
    private int _generation;
    private int _inFlight;
    private TaskCompletionSource _idle = NewIdleSource();
    private bool _disposed;

    /// <param name="blobStore">
    /// Where image payloads and thumbnails go. Defaults to <c>&lt;dataRoot&gt;\blobs</c>,
    /// derived from the history database's folder, which is the data root.
    /// </param>
    /// <param name="dataRoot">
    /// Used to resolve the relative paths stored in history rows. Defaults to the
    /// history database's folder.
    /// </param>
    /// <param name="log">Receives one line per notable event (quota overflow, thumbnail failure).</param>
    /// <param name="intentObserver">
    /// Samples the copy-intent evidence for one notification (owner pid in, the
    /// hook's chord ages out). Null means "nothing can be observed", which the
    /// gate reads as no intent - the app installs a hook and passes its reader.
    /// </param>
    /// <param name="intentMode">Strict (default) or loose; see <see cref="CopyIntentPolicy"/>.</param>
    /// <param name="ownerProbe">
    /// When set, every notification writes one owner line (process, window class,
    /// format list, sequence, self, intent). Diagnostic only; it opens the
    /// clipboard, so it stays off unless trace is enabled.
    /// </param>
    public ClipboardCaptureService(
        ClipboardMessageWindow messageWindow,
        IClipboardCaptureReader reader,
        IClipboardCaptureWriter writer,
        HistoryStore history,
        CaptureOptions options,
        TimeProvider? timeProvider = null,
        Action<CaptureEvent>? onEvent = null,
        BlobStore? blobStore = null,
        string? dataRoot = null,
        Action<string>? log = null,
        Func<int, CopyIntentObservation>? intentObserver = null,
        CopyIntentMode intentMode = CopyIntentMode.Strict,
        IClipboardOwnerProbe? ownerProbe = null)
    {
        ArgumentNullException.ThrowIfNull(messageWindow);
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(writer);
        ArgumentNullException.ThrowIfNull(history);

        _window = messageWindow;
        _reader = reader;
        _writer = writer;
        _history = history;
        _options = (options ?? throw new ArgumentNullException(nameof(options))).Validate();
        _timeProvider = timeProvider ?? TimeProvider.System;
        _onEvent = onEvent;
        _log = log;
        _intentObserver = intentObserver;
        _intentMode = intentMode;
        _ownerProbe = ownerProbe;
        _guard = new SelfWriteGuard(_options.SelfWriteLifetime);

        _dataRoot = dataRoot
            ?? Path.GetDirectoryName(history.DatabasePath)
            ?? throw new ArgumentException("The history database has no containing folder.", nameof(history));
        _blobs = blobStore ?? new BlobStore(Path.Combine(_dataRoot, BlobStore.BlobsFolder));
    }

    /// <summary>True between <see cref="Start"/> and <see cref="Stop"/>.</summary>
    public bool IsRunning => _running;

    /// <summary>True while paused; notifications are still observed and reported.</summary>
    public bool IsPaused => _paused;

    /// <summary>The copy-intent gate in force; strict until changed.</summary>
    public CopyIntentMode IntentMode => _intentMode;

    /// <summary>
    /// Switches the copy-intent gate without restarting the service.
    /// </summary>
    /// <remarks>
    /// M2-4B §9.3: the settings page saves the mode and it takes effect at
    /// once, so the field is volatile rather than readonly. Nothing else on
    /// this path is stateful - <see cref="ResolveIntent"/> reads the field on
    /// every notification - so a live swap cannot leave a half-applied gate.
    /// </remarks>
    public void SetIntentMode(CopyIntentMode mode) => _intentMode = mode;

    /// <summary>Attaches the clipboard listener and starts observing.</summary>
    /// <exception cref="InvalidOperationException">The platform refused the listener; the error code is in the message.</exception>
    public void Start()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_running)
        {
            return;
        }

        var watcher = new ClipboardWatcher(_window);
        watcher.ClipboardUpdate += OnClipboardUpdate;
        try
        {
            watcher.Attach();
        }
        catch
        {
            watcher.ClipboardUpdate -= OnClipboardUpdate;
            watcher.Dispose();
            throw;
        }

        _watcher = watcher;
        _running = true;
    }

    /// <summary>Stops reading; in-flight reads finish but store nothing after this returns.</summary>
    public void Stop()
    {
        _running = false;
        var watcher = _watcher;
        _watcher = null;
        if (watcher is null)
        {
            return;
        }

        watcher.ClipboardUpdate -= OnClipboardUpdate;
        watcher.Dispose();
    }

    /// <summary>Pauses capture. The clipboard is not read while paused.</summary>
    public void Pause() => _paused = true;

    /// <summary>Resumes capture.</summary>
    public void Resume() => _paused = false;

    /// <summary>Writes text and arms the self-write guard first.</summary>
    public Task<ClipboardWriteResult> CopyTextAsync(string text, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(text);
        cancellationToken.ThrowIfCancellationRequested();

        _guard.Arm(_writer.CurrentSequenceNumber);
        var (result, _) = _writer.WriteTextWithRetry(text, _window.Handle);
        if (!result.Success)
        {
            _guard.Reset();
        }

        return Task.FromResult(result);
    }

    /// <summary>
    /// Re-sends a stored item to the clipboard (task book §5.7).
    /// </summary>
    /// <remarks>
    /// The self-write guard is armed for all three kinds before the clipboard is
    /// touched, so the notification this write causes is recognised as ours and
    /// does not create a second history row for the same content.
    /// </remarks>
    public Task<(ClipboardWriteResult Result, int Attempts)> CopyItemAsync(
        ClipItemKind kind,
        string? text,
        byte[]? png,
        IReadOnlyList<string>? paths,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        cancellationToken.ThrowIfCancellationRequested();

        _guard.Arm(_writer.CurrentSequenceNumber);

        (ClipboardWriteResult Result, int Attempts) outcome;
        try
        {
            outcome = kind switch
            {
                // No summary text goes with the image: an image paste must stay
                // an image in every consumer (task book §2.7).
                ClipItemKind.Image when png is { Length: > 0 } =>
                    _writer.WritePngWithRetry(png, _window.Handle),
                ClipItemKind.FileList when paths is { Count: > 0 } =>
                    _writer.WriteFileListWithRetry(paths, string.Join("\r\n", paths), _window.Handle),
                ClipItemKind.Text or ClipItemKind.Link when text is not null =>
                    _writer.WriteTextWithRetry(text, _window.Handle),
                _ => throw new ArgumentException(
                    "The item has no payload of its kind to copy (" + kind + ").",
                    nameof(kind)),
            };
        }
        catch
        {
            _guard.Reset();
            throw;
        }

        if (!outcome.Result.Success)
        {
            _guard.Reset();
        }

        return Task.FromResult(outcome);
    }

    /// <summary>
    /// Reads the IHDR width and height from a PNG header without decoding.
    /// </summary>
    internal static bool TryReadPngSize(ReadOnlySpan<byte> png, out int width, out int height)
    {
        width = 0;
        height = 0;

        // Signature (8) + length (4) + "IHDR" (4) + width (4) + height (4).
        ReadOnlySpan<byte> signature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
        if (png.Length < 24 || !png[..8].SequenceEqual(signature))
        {
            return false;
        }

        if (png[12] != (byte)'I' || png[13] != (byte)'H' || png[14] != (byte)'D' || png[15] != (byte)'R')
        {
            return false;
        }

        width = BinaryPrimitives.ReadInt32BigEndian(png.Slice(16, 4));
        height = BinaryPrimitives.ReadInt32BigEndian(png.Slice(20, 4));
        return width > 0 && height > 0;
    }

    /// <summary>Waits until no notification is being processed.</summary>
    public async Task WaitForIdleAsync(TimeSpan timeout, CancellationToken cancellationToken = default)
    {
        var stopwatch = Stopwatch.StartNew();
        while (true)
        {
            Task idle;
            lock (_gate)
            {
                if (_inFlight == 0)
                {
                    return;
                }

                idle = _idle.Task;
            }

            var remaining = timeout - stopwatch.Elapsed;
            if (remaining <= TimeSpan.Zero)
            {
                throw new TimeoutException(
                    "Clipboard capture did not become idle within " +
                    timeout.TotalMilliseconds.ToString(System.Globalization.CultureInfo.InvariantCulture) + " ms.");
            }

            await idle.WaitAsync(remaining, cancellationToken).ConfigureAwait(false);

            lock (_gate)
            {
                if (_inFlight == 0)
                {
                    return;
                }

                if (_idle.Task.IsCompleted)
                {
                    _idle = NewIdleSource();
                }
            }
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Stop();
    }

    /// <summary>
    /// One notification. Internal so unit tests can drive the sequence without
    /// a real clipboard; the watcher calls it on the message thread.
    /// </summary>
    internal void OnClipboardUpdate()
    {
        if (!_running)
        {
            return;
        }

        var sequence = _writer.CurrentSequenceNumber;
        var owner = _writer.CurrentOwnerProcessId;

        // Sampled first, while the chord is still as fresh as the notification:
        // a debounce delay must not age the evidence out from under the gate.
        var notification = Observe(owner, sequence);

        var decision = _guard.Evaluate(owner, (uint)Environment.ProcessId, sequence);
        if (decision.Suppress)
        {
            Emit(CaptureDisposition.SkippedSelfWrite, 0, null, decision.Reason, notification, feedback: false);
            return;
        }

        if (_paused)
        {
            Emit(CaptureDisposition.SkippedPaused, 0, null, "paused", notification, feedback: false);
            return;
        }

        var generation = Interlocked.Increment(ref _generation);
        BeginWork();
        _ = ProcessAsync(generation, notification);
    }

    /// <summary>
    /// Stamps one notification with its start time and its intent verdict, and
    /// (when tracing) writes the owner line.
    /// </summary>
    private Notification Observe(uint ownerProcessId, long sequence)
    {
        var started = Stopwatch.GetTimestamp();
        var intent = ResolveIntent(ownerProcessId);

        if (_ownerProbe is not null)
        {
            WriteOwnerLine(ownerProcessId, sequence, intent);
        }

        return new Notification(started, intent);
    }

    private CopyIntent ResolveIntent(uint ownerProcessId)
    {
        if (_intentObserver is null)
        {
            return new CopyIntent(false, "no-intent:no-observer", -1);
        }

        try
        {
            var observation = _intentObserver(unchecked((int)ownerProcessId));
            return new CopyIntent(
                CopyIntentPolicy.HasIntent(_intentMode, observation),
                CopyIntentPolicy.Describe(_intentMode, observation),
                CopyIntentPolicy.AgeMs(observation));
        }
        catch
        {
            // An observer that throws must read as "no evidence", never as
            // permission: the gate may not fail open.
            return new CopyIntent(false, "no-intent:observer-failed", -1);
        }
    }

    /// <summary>
    /// A0 evidence: one line per notification describing who wrote the
    /// clipboard. Deliberately carries no clipboard content - only the format
    /// names, the owner's identity and the gate's verdict.
    /// </summary>
    private void WriteOwnerLine(uint ownerProcessId, long sequence, CopyIntent intent)
    {
        ClipboardOwnerSnapshot snapshot;
        try
        {
            snapshot = _ownerProbe!.Inspect(unchecked((int)ownerProcessId));
        }
        catch
        {
            snapshot = ClipboardOwnerSnapshot.Unavailable;
        }

        _log?.Invoke(
            "owner pid=" + ownerProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture)
            + " name=" + snapshot.ProcessName
            + " class=" + snapshot.WindowClass
            + " formats=" + snapshot.Formats
            + " seq=" + sequence.ToString(System.Globalization.CultureInfo.InvariantCulture)
            + " self=" + (ownerProcessId == (uint)Environment.ProcessId ? "true" : "false")
            + " intent=" + intent.Reason
            + " age=" + intent.AgeMs.ToString(System.Globalization.CultureInfo.InvariantCulture) + "ms");
    }

    /// <summary>The gate's answer for one notification, carried to every event it produces.</summary>
    private readonly record struct CopyIntent(bool HasIntent, string Reason, long AgeMs);

    /// <summary>One notification's immutable context: when it started, and what the gate said.</summary>
    private readonly record struct Notification(long Started, CopyIntent Intent);

    private async Task ProcessAsync(int generation, Notification notification)
    {
        try
        {
            if (_options.DebounceDelay > TimeSpan.Zero)
            {
                await Task.Delay(_options.DebounceDelay).ConfigureAwait(false);
            }

            if (generation != Volatile.Read(ref _generation))
            {
                // A later notification superseded this one; only the last
                // generation reads, so a burst produces one event.
                return;
            }

            if (!_running)
            {
                return;
            }

            if (_paused)
            {
                Emit(CaptureDisposition.SkippedPaused, 0, null, "paused", notification, feedback: false);
                return;
            }

            ClipboardPayloadReadResult read;
            try
            {
                read = await _reader.ReadPayloadWithPrivacyAsync(_window.Handle).ConfigureAwait(false);
            }
            catch (Exception error)
            {
                Emit(CaptureDisposition.FailedRead, 0, null, "read-failed:" + error.GetType().Name, notification, feedback: false);
                return;
            }

            if (!read.Completed)
            {
                Emit(
                    CaptureDisposition.FailedUnavailable,
                    0,
                    null,
                    "unavailable:" + read.LastError.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    notification,
                    feedback: false);
                return;
            }

            if (!read.Decision.Allow)
            {
                // The reader did not touch the body; nothing is stored and no
                // feedback fires for a refused item.
                Emit(
                    CaptureDisposition.SkippedPrivacy,
                    0,
                    null,
                    "privacy:" + read.Decision.ReasonCode,
                    notification,
                    feedback: false);
                return;
            }

            if (read.SkipReason is "too-large" or "too-many-pixels")
            {
                // The format was there but the image cannot be stored; the row
                // is not created rather than created without its payload.
                Emit(
                    CaptureDisposition.SkippedTooLarge,
                    0,
                    null,
                    "image:" + read.SkipReason,
                    notification,
                    feedback: false);
                return;
            }

            var payload = PayloadFor(read);
            if (payload is null)
            {
                Emit(
                    CaptureDisposition.SkippedNoContent,
                    0,
                    null,
                    read.Kind == ClipItemKind.Image
                        ? "image:" + (read.SkipReason ?? "unavailable")
                        : "no-content",
                    notification,
                    feedback: false);
                return;
            }

            if (payload.Value.Bytes.Length > _options.MaxItemBytes)
            {
                Emit(
                    CaptureDisposition.SkippedTooLarge,
                    0,
                    null,
                    "item-too-large:" + payload.Value.Bytes.Length.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    notification,
                    feedback: false);
                return;
            }

            try
            {
                var bytes = payload.Value.Bytes;
                var hash = ClipboardFingerprint.Compute(payload.Value.Kind, bytes);
                var hex = hash[(hash.IndexOf(':') + 1)..];

                // The blob is written before the row, so a failed write leaves no
                // row pointing at a file that is not there.
                var blobPath = read.Kind == ClipItemKind.Image
                    ? _blobs.Write(bytes, hex, "png")
                    : null;

                if (read.Kind == ClipItemKind.Image)
                {
                    WriteThumbnail(bytes, hex);
                }

                var item = ClipItem.New(
                    read.Kind,
                    hash,
                    read.Preview ?? TextPreview.Truncate(read.Text),
                    bytes.Length,
                    blobPath,
                    _timeProvider.GetUtcNow(),
                    read.Kind == ClipItemKind.Image ? null : read.Content);

                var write = _history.Upsert(item);

                // Order matters (§5.10): retention first, then the disk quota,
                // then cleanup. Trimming after the quota would leave a row the
                // quota already accounted for deleted for the wrong reason.
                // TrimTo returns how many rows it deleted; those rows can own a
                // blob, so its count participates in the cleanup condition below.
                // Ignoring it left the picture of a trimmed-away image on disk.
                var trimmed = _history.TrimTo(_options.RetentionCount);
                var removed = _history.EnforceQuota(_options.DiskQuotaBytes, write.Id);
                if (_history.LastQuotaReason is { } quotaReason)
                {
                    _log?.Invoke("quota: " + quotaReason);
                }

                if (trimmed > 0 || removed > 0 || blobPath is not null)
                {
                    RemoveOrphanBlobs();
                }

                Emit(
                    write.Created ? CaptureDisposition.Captured : CaptureDisposition.DuplicateMovedToFront,
                    write.Id,
                    hash,
                    write.Created ? "captured" : "duplicate-moved-to-front",
                    notification,
                    feedback: true);
            }
            catch (Exception error)
            {
                Emit(CaptureDisposition.FailedStore, 0, null, "store-failed:" + error.GetType().Name, notification, feedback: false);
            }
        }
        finally
        {
            EndWork();
        }
    }

    private static (ClipboardPayloadKind Kind, byte[] Bytes)? PayloadFor(ClipboardPayloadReadResult read)
        => read.Kind switch
        {
            ClipItemKind.Text when read.Text is { Length: > 0 } =>
                (ClipboardPayloadKind.Text, Encoding.UTF8.GetBytes(read.Text)),
            ClipItemKind.Link when read.Text is { Length: > 0 } =>
                (ClipboardPayloadKind.Link, Encoding.UTF8.GetBytes(read.Text)),
            ClipItemKind.FileList when read.Content is { Length: > 0 } && read.FilePaths is { Count: > 0 } =>
                (ClipboardPayloadKind.Files, Encoding.UTF8.GetBytes(read.Content)),
            ClipItemKind.Image when read.ImagePng is { Length: > 0 } =>
                (ClipboardPayloadKind.Image, read.ImagePng),
            _ => null,
        };

    private void WriteThumbnail(byte[] png, string contentHash)
    {
        try
        {
            var thumbnail = ThumbnailFactory.Create(png);
            if (thumbnail is not null)
            {
                _blobs.WriteThumbnail(thumbnail, contentHash);
            }
        }
        catch (Exception error)
        {
            // A thumbnail that cannot be made costs the row its picture, not
            // the item: the UI falls back to the type glyph.
            _log?.Invoke("thumbnail-failed:" + error.GetType().Name);
        }
    }

    private void RemoveOrphanBlobs()
    {
        try
        {
            _ = _blobs.DeleteOrphans(_dataRoot, _history.GetReferencedBlobPaths());
        }
        catch (Exception error)
        {
            _log?.Invoke("blob-orphan-cleanup-failed:" + error.GetType().Name);
        }
    }

    private void Emit(
        CaptureDisposition disposition,
        long itemId,
        string? contentHash,
        string reason,
        in Notification notification,
        bool feedback)
    {
        var captured = new CaptureEvent(
            disposition,
            itemId,
            contentHash,
            reason,
            Stopwatch.GetElapsedTime(notification.Started).TotalMilliseconds,
            feedback,
            notification.Intent.HasIntent,
            notification.Intent.Reason);

        try
        {
            _onEvent?.Invoke(captured);
        }
        catch
        {
            // A broken subscriber must not take down the clipboard listener.
        }
    }

    private void BeginWork()
    {
        lock (_gate)
        {
            if (_inFlight == 0)
            {
                _idle = NewIdleSource();
            }

            _inFlight++;
        }
    }

    private void EndWork()
    {
        lock (_gate)
        {
            _inFlight--;
            if (_inFlight == 0)
            {
                _idle.TrySetResult();
            }
        }
    }

    private static TaskCompletionSource NewIdleSource() =>
        new(TaskCreationOptions.RunContinuationsAsynchronously);
}
