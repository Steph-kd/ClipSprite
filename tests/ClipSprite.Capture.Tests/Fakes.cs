using System.Collections.Concurrent;
using ClipSprite.Core.Clipboard;
using ClipSprite.Core.History;
using ClipSprite.Platform.Windows.Clipboard;
using ClipSprite.Storage;
using Xunit;

namespace ClipSprite.Capture.Tests;

internal sealed class FakeClipboardReader : IClipboardCaptureReader
{
    public Queue<ClipboardPayloadReadResult> Results { get; } = new();

    public ClipboardPayloadReadResult Fallback { get; set; } = Reads.Allow("fallback");

    public Func<ClipboardPayloadReadResult>? Handler { get; set; }

    public int Calls { get; private set; }

    public IntPtr LastWindow { get; private set; }

    public Task<ClipboardPayloadReadResult> ReadPayloadWithPrivacyAsync(IntPtr ownerWindow)
    {
        Calls++;
        LastWindow = ownerWindow;
        var result = Handler is not null
            ? Handler()
            : Results.Count > 0 ? Results.Dequeue() : Fallback;
        return Task.FromResult(result);
    }
}

internal sealed class FakeClipboardWriter : IClipboardCaptureWriter
{
    public Queue<ClipboardWriteResult> Results { get; } = new();

    public ClipboardWriteResult Fallback { get; set; } =
        new(true, 10, 11, 0, 0);

    public uint Sequence { get; set; } = 10;

    public uint OwnerProcessId { get; set; }

    public int Writes { get; private set; }

    /// <summary>How many of <see cref="Writes"/> were image writes.</summary>
    public int PngWrites { get; private set; }

    public string? LastText { get; private set; }

    public byte[]? LastPng { get; private set; }

    public IReadOnlyList<string>? LastPaths { get; private set; }

    public uint CurrentSequenceNumber => Sequence;

    public uint CurrentOwnerProcessId => OwnerProcessId;

    public (ClipboardWriteResult Result, int Attempts) WriteTextWithRetry(string text, IntPtr ownerWindow)
    {
        Writes++;
        LastText = text;
        return (Next(), 1);
    }

    public (ClipboardWriteResult Result, int Attempts) WritePngWithRetry(
        ReadOnlySpan<byte> png,
        IntPtr ownerWindow)
    {
        Writes++;
        PngWrites++;
        LastPng = png.ToArray();
        // An image write carries no summary text any more (§2.7).
        LastText = null;
        return (Next(), 1);
    }

    public (ClipboardWriteResult Result, int Attempts) WriteFileListWithRetry(
        IReadOnlyList<string> paths,
        string summaryText,
        IntPtr ownerWindow)
    {
        Writes++;
        LastPaths = paths.ToArray();
        LastText = summaryText;
        return (Next(), 1);
    }

    private ClipboardWriteResult Next()
    {
        var result = Results.Count > 0 ? Results.Dequeue() : Fallback;
        if (result.Success)
        {
            Sequence++;
        }

        return result;
    }
}

internal sealed class FixedTimeProvider : TimeProvider
{
    public DateTimeOffset Now { get; set; } = new(2026, 11, 11, 10, 0, 0, TimeSpan.FromHours(8));

    public override DateTimeOffset GetUtcNow() => Now.ToUniversalTime();
}

internal static class Reads
{
    public static readonly ClipboardPrivacySnapshot Clean = new(
        SensitivityMarker.Absent,
        SensitivityMarker.Absent,
        SensitivityMarker.Absent,
        0);

    public static ClipboardPayloadReadResult Allow(string? text)
    {
        var decided = new SensitivityDecision(true, SensitiveClipboardPolicy.ReasonAllow);
        return Text(text, Clean, decided);
    }

    /// <summary>A plain text payload, classified the way the platform would.</summary>
    public static ClipboardPayloadReadResult Text(
        string? text,
        ClipboardPrivacySnapshot? privacy = null,
        SensitivityDecision? decision = null)
    {
        var kind = ClipboardClassifier.Classify(new ClipboardClassificationInput(false, false, text));
        return new ClipboardPayloadReadResult(
            Completed: true,
            Kind: kind,
            Text: text,
            Content: text,
            Preview: kind == ClipItemKind.Link
                ? LinkDetector.FormatPreview(text!)
                : TextPreview.Truncate(text),
            ImagePng: null,
            ImageWidth: 0,
            ImageHeight: 0,
            FilePaths: null,
            Privacy: privacy ?? Clean,
            Decision: decision ?? new SensitivityDecision(true, SensitiveClipboardPolicy.ReasonAllow),
            BodyReadAttempted: text is not null,
            SkipReason: null,
            ElapsedMilliseconds: 1,
            Attempts: 1,
            WaitedMilliseconds: 0,
            LastError: 0);
    }

    /// <summary>An image payload with a tiny placeholder PNG.</summary>
    public static ClipboardPayloadReadResult AllowImage(byte[]? png = null, int width = 1920, int height = 1080)
    {
        png ??= [0x89, 0x50, 0x4E, 0x47];
        return new ClipboardPayloadReadResult(
            true,
            ClipItemKind.Image,
            null,
            null,
            "PNG · " + width.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "×" + height.ToString(System.Globalization.CultureInfo.InvariantCulture),
            png,
            width,
            height,
            null,
            Clean,
            new SensitivityDecision(true, SensitiveClipboardPolicy.ReasonAllow),
            true,
            null,
            1,
            1,
            0,
            0);
    }

    /// <summary>A file-list payload.</summary>
    public static ClipboardPayloadReadResult AllowFiles(params string[] paths) => new(
        true,
        ClipItemKind.FileList,
        null,
        FileListPayload.Serialize(paths),
        FileListPayload.BuildPreview(paths),
        null,
        0,
        0,
        paths,
        Clean,
        new SensitivityDecision(true, SensitiveClipboardPolicy.ReasonAllow),
        true,
        null,
        1,
        1,
        0,
        0);

    public static ClipboardPayloadReadResult Refused()
    {
        var snapshot = Clean with { ExcludeFromMonitor = SensitivityMarker.Present };
        return new ClipboardPayloadReadResult(
            true,
            ClipItemKind.Unknown,
            null,
            null,
            null,
            null,
            0,
            0,
            null,
            snapshot,
            new SensitivityDecision(false, SensitiveClipboardPolicy.ReasonExcludeFromMonitor),
            BodyReadAttempted: false,
            SkipReason: null,
            ElapsedMilliseconds: 1,
            Attempts: 1,
            WaitedMilliseconds: 0,
            LastError: 0);
    }

    public static ClipboardPayloadReadResult Unavailable(int error = 5) => new(
        false,
        ClipItemKind.Unknown,
        null,
        null,
        null,
        null,
        0,
        0,
        null,
        Clean,
        new SensitivityDecision(false, "clipboard-unavailable"),
        false,
        null,
        1,
        1,
        0,
        error);
}

/// <summary>
/// Unit-test harness: a real message window (never pumped, so no real
/// notifications reach it) plus fakes and a real history database under the
/// scratch root the test scripts name in <c>CLIPSPRITE_TEST_TMP</c>.
/// </summary>
internal sealed class CaptureHarness : IDisposable
{
    public static readonly string TempRoot = CaptureTempRoot.ResolveRequired(
        Environment.GetEnvironmentVariable(CaptureTempRoot.RequiredEnvironmentVariableName),
        ClipboardRestoreLog.RepositoryRoot());

    private readonly List<CaptureEvent> _events = [];
    private readonly object _eventGate = new();

    public CaptureHarness(
        CaptureOptions? options = null,
        FakeClipboardReader? reader = null,
        FakeClipboardWriter? writer = null,
        FixedTimeProvider? timeProvider = null,
        bool start = true,
        Func<int, CopyIntentObservation>? intentObserver = null,
        CopyIntentMode intentMode = CopyIntentMode.Strict,
        IClipboardOwnerProbe? ownerProbe = null,
        Action<string>? log = null)
    {
        Directory = Path.Combine(TempRoot, "capture-" + Guid.NewGuid().ToString("N"));
        System.IO.Directory.CreateDirectory(Directory);
        DatabasePath = Path.Combine(Directory, "history.db");

        Window = new ClipboardMessageWindow("ClipSprite M1-1 test");
        Reader = reader ?? new FakeClipboardReader();
        Writer = writer ?? new FakeClipboardWriter();
        TimeProvider = timeProvider ?? new FixedTimeProvider();
        Store = new HistoryStore(DatabasePath, new StorageOptions());
        Service = new ClipboardCaptureService(
            Window,
            Reader,
            Writer,
            Store,
            options ?? new CaptureOptions(TimeSpan.Zero),
            TimeProvider,
            OnEvent,
            log: log,
            intentObserver: intentObserver,
            intentMode: intentMode,
            ownerProbe: ownerProbe);

        if (start)
        {
            Service.Start();
        }
    }

    public string Directory { get; }

    public string DatabasePath { get; }

    public ClipboardMessageWindow Window { get; }

    public FakeClipboardReader Reader { get; }

    public FakeClipboardWriter Writer { get; }

    public FixedTimeProvider TimeProvider { get; }

    public HistoryStore Store { get; }

    public ClipboardCaptureService Service { get; }

    public IReadOnlyList<CaptureEvent> Events
    {
        get
        {
            lock (_eventGate)
            {
                return _events.ToArray();
            }
        }
    }

    public CaptureEvent SingleEvent()
    {
        lock (_eventGate)
        {
            Assert.Single(_events);
            return _events[0];
        }
    }

    public HistoryStore OpenReadStore() => new(DatabasePath, new StorageOptions());

    public void Dispose()
    {
        Service.Dispose();
        Window.Dispose();
        Store.Dispose();
        try
        {
            System.IO.Directory.Delete(Directory, recursive: true);
        }
        catch (IOException)
        {
            // A leftover test database is not worth failing the run over.
        }
    }

    private void OnEvent(CaptureEvent captured)
    {
        lock (_eventGate)
        {
            _events.Add(captured);
        }
    }
}

internal sealed class EventRecorder
{
    private readonly ConcurrentQueue<CaptureEvent> _events = new();

    public IReadOnlyCollection<CaptureEvent> Events => _events;

    public void Add(CaptureEvent captured) => _events.Enqueue(captured);

    public async Task<CaptureEvent> WaitAsync(Func<CaptureEvent, bool> predicate, TimeSpan timeout)
    {
        var stopwatch = System.Diagnostics.Stopwatch.StartNew();
        while (stopwatch.Elapsed < timeout)
        {
            while (_events.TryDequeue(out var captured))
            {
                if (predicate(captured))
                {
                    return captured;
                }
            }

            await Task.Delay(25).ConfigureAwait(false);
        }

        throw new TimeoutException("No matching capture event within " + timeout.TotalMilliseconds + " ms.");
    }
}
