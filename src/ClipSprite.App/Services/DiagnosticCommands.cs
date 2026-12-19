using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using ClipSprite.App.ViewModels;
using ClipSprite.App.Views;
using ClipSprite.Core.Colors;
using ClipSprite.Core.Diagnostics;
using ClipSprite.Core.Halo;
using ClipSprite.Core.History;
using ClipSprite.Core.Runtime;
using ClipSprite.Core.Sprites;
using ClipSprite.Platform.Windows.Overlay;
using ClipSprite.Shell.Bootstrap;
using ClipSprite.Shell.Feedback;
using ClipSprite.Shell.Popup;
using ClipSprite.Shell.Settings;
using ClipSprite.Shell.Tray;
using ClipSprite.Sprites.Render;
using ClipSprite.Storage;

namespace ClipSprite.App.Services;

/// <summary>
/// The three measurements <c>--diagnose</c> can run (task book §5.15).
/// </summary>
/// <remarks>
/// Each one builds its own scratch database next to the output file, runs
/// against real product code, writes one JSON object and deletes the scratch
/// tree. Nothing here touches the user's data root, the registry or the
/// clipboard: a diagnostic that could change state would not be repeatable.
/// </remarks>
public static class DiagnosticCommands
{
    /// <summary>Popup geometry at one, two and three preview lines.</summary>
    public const string PopupMetrics = "popup-metrics";

    /// <summary>Trim and quota behaviour over 100 synthetic rows.</summary>
    public const string QuotaSelfTest = "quota-selftest";

    /// <summary>Orphan blob sweep over three image rows.</summary>
    public const string BlobOrphans = "blob-orphans";

    /// <summary>Halo colour history as the five-slot palette would show it.</summary>
    public const string HaloPalette = "halo-palette";

    /// <summary>The three halo styles rendered by the real renderer, as a window.</summary>
    public const string HaloDemo = "halo-demo";

    /// <summary>One style only: a window whose size never changes between styles.</summary>
    public const string HaloDemoSoft = "halo-demo-soft";

    /// <summary>One style only (see <see cref="HaloDemoSoft"/>).</summary>
    public const string HaloDemoInner = "halo-demo-inner";

    /// <summary>One style only (see <see cref="HaloDemoSoft"/>).</summary>
    public const string HaloDemoSolid = "halo-demo-solid";

    /// <summary>Window-edge bands rendered by the product renderer, as profiles.</summary>
    public const string HaloWindowScan = "halo-window-scan";

    /// <summary>The inner style's pixels just inside the content edge.</summary>
    public const string HaloInnerProfile = "halo-inner-profile";

    /// <summary>The settings window, opened with the configured halo settings.</summary>
    public const string SettingsWindow = "settings-window";

    /// <summary>First-frame timing, working-set delta and foreground rejection.</summary>
    public const string FeedbackMetrics = "feedback-metrics";

    /// <summary>
    /// The overlay measured on every screen: target rectangle against the
    /// window rectangle the compositor actually got, plus one cross-screen move.
    /// </summary>
    public const string OverlayDpi = "overlay-dpi";

    /// <summary>
    /// The history popup opened over seeded rows, one per detail kind, so a
    /// screenshot probe can capture the real detail pane.
    /// </summary>
    public const string PopupWindow = "popup-window";

    /// <summary>
    /// Deliberately blocks the UI thread for N ms to exercise the watchdog end
    /// to end (task M2-4C, P0-D3; task M2-4H H-1 replaced the self-dump with a
    /// plain-text stall record): log warning, <c>stall-*.txt</c>, tray warning
    /// state, recovery log.
    /// </summary>
    public const string UiStall = "ui-stall";

    /// <summary>
    /// The diagnostics-retention dry run (task M2-4D §3): prints the cleanup
    /// plan for the given data root as JSON and deletes nothing.
    /// </summary>
    public const string DiagnosticsRetention = "diagnostics-retention";

    /// <summary>
    /// S1: the feedback overlay's requested/clamped bounds for the four
    /// placement shapes, measured against the real taskbar and work area.
    /// </summary>
    public const string OverlayBounds = "overlay-bounds";

    /// <summary>
    /// S2: cross-process query of the running instance's tray icon via
    /// Shell_NotifyIconGetRect — registered(bool) / rect / hresult.
    /// </summary>
    public const string TrayIcon = "tray-icon";

    /// <summary>S3: the configured global hot key and its parse/registration state.</summary>
    public const string HotKey = "hotkey";

    /// <summary>
    /// S5: render one preview frame to PNG and assert the edge pixels.
    /// Argument encodes "anchorMode|edges" (e.g. "window|top,left").
    /// </summary>
    public const string PreviewHalo = "preview-halo";

    /// <summary>S6: every row's id / title / help length / help text.</summary>
    public const string SettingsHelp = "settings-help";

    /// <summary>S8: render the start-up animation's five frames deterministically.</summary>
    public const string StartupAnimation = "startup-animation";

    /// <summary>S7: generate the four tray-highlight PNGs (and the .ico) from Assets/icon-256.png.</summary>
    public const string TrayHighlight = "tray-highlight";

    /// <summary>S9 (R2 B-05): the read-only merge plan between two data roots.</summary>
    public const string MergePlan = "merge-plan";

    /// <summary>
    /// H-5: the settings sample's halo profile against the real overlay's, one
    /// alpha reading per pixel of distance from the anchor edge, with the
    /// per-pixel difference and the task book's 2/255 verdict.
    /// </summary>
    public const string PreviewParity = "preview-parity";

    /// <summary>
    /// Task M2-4I: drives the settings sample through real drag-and-release
    /// gestures and reports one gesture = one play, the release-to-first-frame
    /// latency, compose times, custom-sprite decodes and the hidden page's
    /// render count.
    /// </summary>
    public const string PreviewTiming = "preview-timing";

    /// <summary>
    /// Task M2-4I J-5: the transparency question for one image, answered by the
    /// shipping inspector and the shipping import path.
    /// </summary>
    public const string AlphaProbe = "alpha-probe";

    /// <summary>
    /// Task M2-4J: band width in pixels and peak alpha for four parameter
    /// sets, measured on frames the product renderer composed.
    /// </summary>
    public const string HaloMetrics = "halo-metrics";

    /// <summary>
    /// Task M2-4J: the sprite-gap percent-to-pixel mapping at 0/10/50/100,
    /// read from the shipping range and the shipping solver.
    /// </summary>
    public const string GapMapping = "gap-mapping";

    /// <summary>ui-stall's default blocking duration (task book D3).</summary>
    public const int UiStallDefaultMs = 10_000;

    /// <summary>ui-stall's minimum blocking duration.</summary>
    public const int UiStallMinMs = 1_000;

    /// <summary>ui-stall's maximum blocking duration.</summary>
    public const int UiStallMaxMs = 60_000;

    /// <summary>Every diagnostic name, in the order <c>--help</c> prints them.</summary>
    public static readonly string[] All =
    [
        PopupMetrics, QuotaSelfTest, BlobOrphans, HaloPalette,
        HaloDemo, HaloDemoSoft, HaloDemoInner, HaloDemoSolid,
        HaloWindowScan, HaloInnerProfile, SettingsWindow, FeedbackMetrics,
        OverlayDpi, PopupWindow, UiStall, DiagnosticsRetention,
        OverlayBounds, TrayIcon, HotKey, PreviewHalo, SettingsHelp, StartupAnimation, TrayHighlight,
        MergePlan, PreviewParity, PreviewTiming, AlphaProbe,
        HaloMetrics, GapMapping,
    ];

    /// <summary>Clamps a requested ui-stall duration into the task-book range.</summary>
    public static int ClampUiStallMs(string? requested)
        => requested is null || !int.TryParse(requested, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value)
            ? UiStallDefaultMs
            : Math.Clamp(value, UiStallMinMs, UiStallMaxMs);

    private const int OneMebibyte = 1024 * 1024;

    private const int DpiProbeWidth = 320;
    private const int DpiProbeHeight = 200;
    private const int DpiProbeInsetPx = 120;
    private const int DpiProbeHoldMs = 2500;

    /// <summary>True when <paramref name="name"/> is one of <see cref="All"/>.</summary>
    public static bool IsKnown(string? name)
        => name is not null && All.Contains(name, StringComparer.OrdinalIgnoreCase);

    /// <summary>Runs one diagnostic and writes its JSON. Returns the process exit code.</summary>
    /// <param name="argument">
    /// Optional diagnostic-specific argument; ui-stall takes the blocking
    /// duration in ms.
    /// </param>
    /// <param name="extraArguments">
    /// The up-to-three values after the output path (R2 B-05). merge-plan needs
    /// the source and target data roots; other diagnostics ignore them.
    /// </param>
    public static int Run(
        string name,
        string outputPath,
        string? argument = null,
        IReadOnlyList<string>? extraArguments = null)
    {
        if (!IsKnown(name))
        {
            ConsoleBridge.EnsureConsole();
            Console.Error.WriteLine("unknown diagnostic '" + name + "'; known: " + string.Join(", ", All));
            return 2;
        }

        if (string.IsNullOrWhiteSpace(outputPath))
        {
            ConsoleBridge.EnsureConsole();
            Console.Error.WriteLine("diagnose: an output path is required");
            return 2;
        }

        var fullOutput = Path.GetFullPath(outputPath);
        var outputDirectory = Path.GetDirectoryName(fullOutput);
        if (string.IsNullOrEmpty(outputDirectory))
        {
            Console.Error.WriteLine("output path has no directory: " + outputPath);
            return 2;
        }

        Directory.CreateDirectory(outputDirectory);
        var scratch = Path.Combine(outputDirectory, "diagnose-" + name);
        if (Directory.Exists(scratch))
        {
            Directory.Delete(scratch, recursive: true);
        }

        Directory.CreateDirectory(scratch);

        // R2 B-05: merge-plan takes two data roots. A missing one is a usage
        // error (2), not a measurement failure: it touches nothing.
        if (string.Equals(name, MergePlan, StringComparison.OrdinalIgnoreCase) &&
            (extraArguments is null || extraArguments.Count < 2))
        {
            ConsoleBridge.EnsureConsole();
            Console.Error.WriteLine("diagnose merge-plan: requires <sourceDataRoot> <targetDataRoot>");
            return 2;
        }

        // Amendment 1: both renderer diagnostics take an optional #RRGGBB so a
        // second accent can be rendered without touching settings.
        var (accentValue, accentFrom) = ResolveAccent(extraArguments, 0);

        try
        {
            object result = name.ToLowerInvariant() switch
            {
                PopupMetrics => RunPopupMetrics(scratch),
                QuotaSelfTest => RunQuotaSelfTest(scratch),
                HaloPalette => RunHaloPalette(),
                HaloDemo => RunHaloDemo(
                    [HaloStyleKind.Soft, HaloStyleKind.Inner, HaloStyleKind.Solid]),
                HaloDemoSoft => RunHaloDemo([HaloStyleKind.Soft]),
                HaloDemoInner => RunHaloDemo([HaloStyleKind.Inner]),
                HaloDemoSolid => RunHaloDemo([HaloStyleKind.Solid]),
                HaloWindowScan => RunHaloWindowScan(),
                HaloInnerProfile => RunHaloInnerProfile(),
                SettingsWindow => RunSettingsWindow(scratch, argument),
                FeedbackMetrics => RunFeedbackMetrics(),
                OverlayDpi => RunOverlayDpi(),
                PopupWindow => RunPopupWindow(scratch),
                DiagnosticsRetention => RunDiagnosticsRetention(argument),
                OverlayBounds => RunOverlayBounds(argument),
                TrayIcon => RunTrayIcon(),
                HotKey => RunHotKeyDiagnostic(argument),
                PreviewHalo => RunPreviewHalo(fullOutput, argument),
                PreviewParity => RunPreviewParity(),
                PreviewTiming => RunPreviewTiming(fullOutput, scratch, argument),
                AlphaProbe => RunAlphaProbe(scratch, argument),
                SettingsHelp => RunSettingsHelp(),
                StartupAnimation => RunStartupAnimation(fullOutput, argument, extraArguments),
                TrayHighlight => RunTrayHighlight(fullOutput, accentValue, accentFrom),
                HaloMetrics => RunHaloMetrics(),
                GapMapping => RunGapMapping(),
                MergePlan => ClipSprite.Shell.App.MergeDataRootCommand.BuildPlanReport(
                    extraArguments![0],
                    extraArguments[1]),
                _ => RunBlobOrphans(scratch),
            };

            var json = JsonSerializer.Serialize(
                result,
                new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(fullOutput, json + Environment.NewLine);
            ConsoleBridge.EnsureConsole();
            Console.Out.WriteLine("diagnose: " + name + " -> " + fullOutput);
            Console.Out.Flush();
            return 0;
        }
        catch (DataRootRequiredException)
        {
            // Task M2-4D-R2 §4: a missing data root is a usage error, not a
            // diagnostic failure — exit code 2, and no error.txt next to the
            // output (there is no measurement to debug).
            return 2;
        }
        catch (Exception error)
        {
            ConsoleBridge.EnsureConsole();
            Console.Error.WriteLine("diagnose: " + name + " failed: " + error.GetType().Name + ": " + error.Message);
            try
            {
                // A windowed exe has no visible stderr when launched by a script;
                // leave the stack next to the requested output so a failure is
                // diagnosable instead of an unexplained exit code.
                File.WriteAllText(fullOutput + ".error.txt", error.ToString());
            }
            catch (IOException)
            {
            }

            return 1;
        }
        finally
        {
            try
            {
                Directory.Delete(scratch, recursive: true);
            }
            catch (IOException)
            {
                // A leftover scratch file must not turn a measurement into a failure.
            }
        }
    }

    /// <summary>
    /// D3 (task M2-4C): blocks the UI thread for <paramref name="holdMs"/> while
    /// a live heartbeat/watchdog/tray assembly watches, then waits for the
    /// recovery log and reports the observed sequence.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Runs synchronously ON the UI thread from <c>App.OnStartup</c> - the
    /// diagnostic process has no message pump, so the heartbeat holder is
    /// driven by hand: it is constructed with the pre-block clock (a fresh
    /// pulse) and pulsed again after the block (the recovery). The watchdog
    /// thread is real production code and runs unobstructed while the UI
    /// thread sleeps, which is exactly the machinery under test.
    /// </para>
    /// <para>
    /// The blocking <c>Thread.Sleep</c> is the diagnostic's purpose - the task
    /// book's D3 acceptance requires the stalled window to be observable
    /// (log, dump, tray screenshot) - and is the one C3-gate exception that is
    /// not a UI thread waiting on anything: it waits on nothing, on purpose.
    /// </para>
    /// </remarks>
    /// <param name="heartbeat">The heartbeat the watchdog watches.</param>
    /// <param name="watchdog">Started before the block, disposed after.</param>
    /// <param name="holdMs">Blocking duration, already clamped.</param>
    public static object RunUiStallWithWatchdog(
        ClipSprite.Shell.App.UiHeartbeat heartbeat,
        ClipSprite.Shell.App.UiStallWatchdog watchdog,
        int holdMs,
        Action? onStallStart = null)
    {
        var startedAt = Environment.TickCount64;
        watchdog.Start();

        // The deliberate stall. Nothing waits on any async work here: the UI
        // thread parks itself so the watchdog can observe a stalled heartbeat.
        // onStallStart runs on the way in so the supervisor's heartbeat stops
        // advancing exactly when the UI thread stops: a session that kept
        // pulsing from a timer thread would look alive to the supervisor and
        // the 20 s threshold would be measured against the wrong zero.
        onStallStart?.Invoke();
        BlockUiThreadForDiagnostics(holdMs);

        var stalledForMs = Environment.TickCount64 - startedAt;

        // Recovery: pulse like the UI thread would after its stall ends, then
        // give the watchdog two ticks to log ui-thread-recovered and clear the
        // tray warning before the process exits.
        heartbeat.Pulse();
        BlockUiThreadForDiagnostics(2_500);

        return new
        {
            diagnostic = UiStall,
            holdMs,
            stalledForMs,
            clampedRange = UiStallMinMs + "-" + UiStallMaxMs,
            events = new[]
            {
                "watchdog: started (before the block)",
                "WARN ui-thread-stalled elapsedMs>=5000 (expected during the block)",
                "watchdog: stall report written path=<dataRoot>/diagnostics/stall-*.txt (expected once)",
                "tray-warning: 界面线程无响应 N 秒 (expected during the block)",
                "INFO ui-thread-recovered (expected after the pulse)",
                "tray-warning-clear (expected after the recovery)",
            },
        };
    }

    /// <summary>
    /// The D3 tray-warning snapshot: mid-stall the tray must be IN its warning
    /// state (balloon text set), after recovery it must be out of it. Read from
    /// the real <see cref="ShellNotifyIconTray.IsWarning"/> so the JSON report
    /// carries machine-checkable tray evidence (the balloon itself is gone by
    /// the time the process exits - the task book's screenshot covers the
    /// visual).
    /// </summary>
    public static object TrayWarningEvidence(bool warningDuringStall, string? balloonDuringStall, bool warningAfterRecovery) => new
    {
        warningDuringStall,
        balloonDuringStall,
        warningAfterRecovery,
    };

    /// <summary>
    /// The diagnostic's deliberate UI-thread block, behind one named marker so
    /// the C3 gate's exception list can point at exactly these call sites and
    /// nowhere else. The UI thread waits on nothing here - it parks itself so
    /// the watchdog can observe a stalled heartbeat (task M2-4C, D3), or holds
    /// a measured overlay window on screen for the driver's screenshot.
    /// </summary>
    private static void BlockUiThreadForDiagnostics(int holdMs)
    {
        // This body is the one deliberate Thread.Sleep in App code; the C3
        // gate's AllowedExceptions covers it and the two call sites above.
        Thread.Sleep(holdMs); // BlockUiThreadForDiagnostics - task-book D3 fault injector
    }

    private static object RunPopupMetrics(string scratch)
    {
        var databasePath = Path.Combine(scratch, "history.db");
        using var store = new HistoryStore(databasePath, new StorageOptions());
        Seed(store, 12);

        var rows = new List<object>();
        foreach (var previewLines in new[] { 1, 2, 3 })
        {
            var settings = new HistorySettings(10, previewLines, 80);
            var model = new HistoryPopupViewModel(
                store,
                _ => Task.FromResult(true),
                settings,
                _ => { },
                dataRoot: scratch);
            var window = new HistoryPopupWindow(model);

            try
            {
                window.ShowForTray();
                window.UpdateLayout();

                var handle = new WindowInteropHelper(window).Handle;
                var measured = GetWindowRect(handle, out var rect);
                var width = measured ? rect.Right - rect.Left : 0;
                var height = measured ? rect.Bottom - rect.Top : 0;

                rows.Add(new
                {
                    previewLines,
                    width,
                    height,
                    visibleRows = HistoryPopupMetrics.Compute(previewLines, 12).VisibleRows,
                    actualWidthDip = window.ActualWidth,
                    actualHeightDip = window.ActualHeight,
                });
            }
            finally
            {
                window.Hide();
                window.Close();
            }
        }

        return new
        {
            itemCount = 12,
            measuredAt = DateTimeOffset.Now.ToString("O", CultureInfo.InvariantCulture),
            metrics = rows,
        };
    }

    /// <summary>
    /// Opens the real history popup over seeded rows, one per detail kind, and
    /// holds it on screen so a screenshot probe can capture each detail pane.
    /// </summary>
    /// <remarks>
    /// The popup lists newest first, so the five sample rows take the newest
    /// timestamps: a row's seed index is also its position in the list - 0 text,
    /// 1 image, 2 files, 3 link, 4 over-long text - followed by five filler rows.
    /// </remarks>
    private static object RunPopupWindow(string scratch)
    {
        var databasePath = Path.Combine(scratch, "history.db");
        using var store = new HistoryStore(databasePath, new StorageOptions());

        var blobPath = WriteSampleBlob(scratch, out var blobByteSize);
        var baseTime = DateTimeOffset.UtcNow;

        // Fillers first, and older than every sample row: GetRecent returns the
        // oldest rows up to its limit and the popup reverses them, so the newest
        // rows must be the sample ones for them to land at the top.
        Seed(store, 10, baseTime.AddMinutes(-60));

        var rows = new (ClipItemKind Kind, string Hash, string Preview, long ByteSize, string? Blob, string? Content)[]
        {
            (ClipItemKind.Text, "popup-text", "会议纪要：设置页改成草稿 + 显式保存", 96, null,
                "会议纪要\n\n1. 设置改成草稿 + 显式保存，取消后 config.json 必须字节不变。\n2. 底栏四态：已保存 / 有未保存的更改 / 保存中 / 保存失败。\n3. 关闭窗口时询问保存、不保存、取消。"),
            (ClipItemKind.Image, "popup-image", "PNG · 240×140", blobByteSize, blobPath, null),
            (ClipItemKind.FileList, "popup-files", "10 个文件", 480, null,
                ClipSprite.Core.Clipboard.FileListPayload.Serialize(
                    Enumerable.Range(1, 10).Select(i => @"D:\ClipSprite\sample\files\样例文件-" + i.ToString(CultureInfo.InvariantCulture) + ".png").ToArray())),
            (ClipItemKind.Link, "popup-link", "https://example.com/clipsprite/history", 41, null,
                "https://example.com/clipsprite/history"),
            (ClipItemKind.Text, "popup-text-long", "超长文本（已截断）", 63_000, null,
                string.Join("\n", Enumerable.Range(1, 1_400).Select(i => "第 " + i.ToString(CultureInfo.InvariantCulture) + " 行：这是一段用于验证两万字上限的历史文本。"))),
        };

        for (var index = 0; index < rows.Length; index++)
        {
            var row = rows[index];
            store.Upsert(new ClipItem(
                0,
                row.Kind,
                row.Hash,
                row.Preview,
                row.ByteSize,
                row.Blob,
                baseTime.AddMinutes(-index),
                row.Content));
        }

        var logPath = Path.Combine(scratch, "popup-log.txt");
        var outputDirectory = Path.GetDirectoryName(scratch) ?? scratch;
        var settings = new HistorySettings(10, 1, 80);
        var model = new HistoryPopupViewModel(
            store,
            _ => Task.FromResult(true),
            settings,
            _ => { },
            dataRoot: scratch);

        var window = new HistoryPopupWindow(model)
        {
            Log = line => AppendLine(logPath, line),
        };

        var detailRows = new List<object>();
        try
        {
            window.ShowForTray();
            window.UpdateLayout();
            model.SelectedIndex = 0;

            var handle = new WindowInteropHelper(window).Handle;
            var measured = GetWindowRect(handle, out var rect);

            for (var index = 0; index < rows.Length; index++)
            {
                model.SelectedIndex = index;
                var detail = model.Detail;
                detailRows.Add(new
                {
                    index,
                    kind = rows[index].Kind.ToString(),
                    detailKind = detail.Kind.ToString(),
                    detailLength = detail.Text.Length,
                    isTruncated = detail.IsTruncated,
                    hiddenFiles = detail.HiddenFileCount,
                    imageMeta = detail.ImageMeta,
                });
            }

            model.SelectedIndex = 0;

            AppendLine(logPath, "popup-window: shown for capture at "
                + (measured ? rect.Left.ToString(CultureInfo.InvariantCulture) : "?") + ","
                + (measured ? rect.Top.ToString(CultureInfo.InvariantCulture) : "?"));

            // The popup is borderless and transparent, so a UI Automation probe
            // cannot reach its rows on a locked desktop. The capture script
            // drives it through two small files instead: `select` names the row
            // and the pin state, `stop` ends the run.
            var selectPath = Path.Combine(outputDirectory, "popup-select.txt");
            var stopPath = Path.Combine(outputDirectory, "popup-stop.txt");
            var actionPath = Path.Combine(outputDirectory, "popup-action.txt");
            var reportPath = Path.Combine(outputDirectory, "popup-report.txt");
            foreach (var stale in new[] { selectPath, stopPath, actionPath, reportPath })
            {
                if (File.Exists(stale))
                {
                    File.Delete(stale);
                }
            }

            var frame = new System.Windows.Threading.DispatcherFrame();
            var timer = new System.Windows.Threading.DispatcherTimer(
                TimeSpan.FromMilliseconds(100),
                System.Windows.Threading.DispatcherPriority.Background,
                (_, _) =>
                {
                    try
                    {
                        if (File.Exists(stopPath))
                        {
                            frame.Continue = false;
                            return;
                        }

                        if (File.Exists(actionPath))
                        {
                            // Task M2-4J F-1/F-2: copy / close / report through
                            // the window's own handlers, with the state written
                            // back so the probe can assert it.
                            var action = File.ReadAllText(actionPath).Trim();
                            File.Delete(actionPath);
                            var state = window.ActForDiagnostic(action);
                            AppendLine(logPath, "popup-window: action " + action + " -> " + state);
                            File.AppendAllText(reportPath, state + Environment.NewLine);
                            return;
                        }

                        if (!File.Exists(selectPath))
                        {
                            return;
                        }

                        var text = File.ReadAllText(selectPath).Trim();
                        File.Delete(selectPath);
                        AppendLine(logPath, "popup-window: select " + text);

                        var parts = text.Split(',', StringSplitOptions.TrimEntries);
                        if (parts.Length > 0
                            && int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var index)
                            && index >= 0
                            && index < model.Items.Count)
                        {
                            model.SelectedIndex = index;
                        }

                        if (parts.Length > 1 && bool.TryParse(parts[1], out var pinned))
                        {
                            window.ApplyPinForDiagnostic(pinned);
                        }
                    }
                    catch (IOException)
                    {
                        // A half-written control file is retried on the next tick.
                    }
                },
                System.Windows.Threading.Dispatcher.CurrentDispatcher);

            timer.Start();

            // A capture script that dies must not leave this process holding a
            // window (and the build output) open forever.
            var deadline = new System.Windows.Threading.DispatcherTimer
            {
                Interval = TimeSpan.FromSeconds(180),
            };
            deadline.Tick += (_, _) =>
            {
                deadline.Stop();
                AppendLine(logPath, "popup-window: capture deadline reached");
                frame.Continue = false;
            };
            deadline.Start();

            System.Windows.Threading.Dispatcher.PushFrame(frame);
            timer.Stop();
            deadline.Stop();

            return new
            {
                shown = true,
                logPath,
                blobPath,
                rows = detailRows,
            };
        }
        finally
        {
            window.Hide();
            window.Close();
        }
    }

    /// <summary>Writes a 240×140 PNG blob and returns its path relative to the data root.</summary>
    private static string WriteSampleBlob(string scratch, out long byteSize)
    {
        const int width = 240;
        const int height = 140;

        var pixels = new byte[width * height * 4];
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var offset = ((y * width) + x) * 4;
                var dx = x - (width / 2);
                var dy = y - (height / 2);
                var inside = ((dx * dx) + (dy * dy)) < 2_500;
                pixels[offset] = (byte)(inside ? 178 : 0x60);       // B
                pixels[offset + 1] = (byte)(inside ? 138 : 0x8A);   // G
                pixels[offset + 2] = (byte)(inside ? 17 : 0x11);    // R
                pixels[offset + 3] = 255;
            }
        }

        var bitmap = new System.Windows.Media.Imaging.WriteableBitmap(
            width,
            height,
            96,
            96,
            System.Windows.Media.PixelFormats.Bgra32,
            null);
        bitmap.WritePixels(new Int32Rect(0, 0, width, height), pixels, width * 4, 0);

        var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
        encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));

        var directory = Path.Combine(scratch, "blobs");
        Directory.CreateDirectory(directory);
        var fullPath = Path.Combine(directory, "popup-sample.png");
        using (var stream = File.Create(fullPath))
        {
            encoder.Save(stream);
        }

        byteSize = new FileInfo(fullPath).Length;
        return Path.Combine("blobs", "popup-sample.png");
    }

    private static void AppendLine(string path, string line)
    {
        try
        {
            File.AppendAllText(path, line + Environment.NewLine);
        }
        catch (IOException)
        {
            // Diagnostics logging must not fail a capture.
        }
    }

    private static object RunQuotaSelfTest(string scratch)
    {
        var databasePath = Path.Combine(scratch, "history.db");
        using var store = new HistoryStore(databasePath, new StorageOptions());

        const long quota = 5L * OneMebibyte;

        // Ten 1 MiB image placeholders and ninety 10 KiB text rows: a hundred
        // rows whose total is well over the 5 MiB quota.
        for (var index = 0; index < 10; index++)
        {
            store.Upsert(new ClipItem(
                0,
                ClipItemKind.Image,
                "image-" + index.ToString(CultureInfo.InvariantCulture),
                "PNG · 1920×1080",
                OneMebibyte,
                null,
                DateTimeOffset.UtcNow.AddMinutes(-100 + index),
                null));
        }

        for (var index = 0; index < 90; index++)
        {
            var body = new string('t', 10 * 1024);
            store.Upsert(new ClipItem(
                0,
                ClipItemKind.Text,
                "text-" + index.ToString(CultureInfo.InvariantCulture),
                "text row " + index.ToString(CultureInfo.InvariantCulture),
                10 * 1024,
                null,
                DateTimeOffset.UtcNow.AddMinutes(-90 + index),
                body));
        }

        var beforeRows = store.GetDiagnostics().ItemCount;
        var beforeBytes = store.GetTotalByteSize();

        var trimmed = store.TrimTo(100);
        var deleted = store.EnforceQuota(quota, keepItemId: 0);

        return new
        {
            quotaBytes = quota,
            before = new { rows = beforeRows, bytes = beforeBytes },
            after = new { rows = store.GetDiagnostics().ItemCount, bytes = store.GetTotalByteSize() },
            trimmed,
            deleted,
            overQuota = store.LastQuotaReason,
        };
    }

    private static object RunHaloPalette()
    {
        var settings = LoadHaloSettings();
        var history = HaloColorHistory.Parse(settings.Feedback.HaloColorHistory);
        var slots = ClipSprite.Core.Colors.HaloPalette.Parse(settings.Feedback.HaloPalette);
        var defaultSlots = ClipSprite.Core.Colors.HaloPalette.Parse(
            ClipSprite.Core.Colors.HaloPalette.DefaultPalette);
        var setOnlyTarget = ClipSprite.Core.Colors.HaloPalette.Set(
            ClipSprite.Core.Colors.HaloPalette.DefaultPalette,
            2,
            "#123456");

        return new
        {
            currentColor = HexColor.ToHex(settings.Feedback.HaloColorArgb),
            history = history.Select(HexColor.ToHex).ToArray(),
            palette = slots.ToArray(),
            slotCount = ClipSprite.Core.Colors.HaloPalette.SlotCount,
            wheelButtonSeparate = true,
            styleId = settings.Feedback.HaloStyleId,
            spreadPx = settings.Feedback.HaloSpreadPx,
            intensityPercent = settings.Feedback.HaloIntensityPercent,
            gradientMode = settings.Feedback.HaloGradientMode,
            parseCases = new
            {
                empty = ClipSprite.Core.Colors.HaloPalette.Parse(string.Empty).ToArray(),
                bars = ClipSprite.Core.Colors.HaloPalette.Parse("||||").ToArray(),
                defaultText = ClipSprite.Core.Colors.HaloPalette.Parse(
                    ClipSprite.Core.Colors.HaloPalette.DefaultPalette).ToArray(),
            },
            setOnlyTarget = new
            {
                index = 2,
                color = "#123456",
                before = defaultSlots.ToArray(),
                after = ClipSprite.Core.Colors.HaloPalette.Parse(setOnlyTarget).ToArray(),
            },
        };
    }

    /// <summary>Width of one demo frame, matching a real overlay window.</summary>
    private const int DemoWidth = 200;

    /// <summary>Height of one demo frame.</summary>
    private const int DemoHeight = 120;

    /// <summary>Halo thickness the demo frames use.</summary>
    private const int DemoThickness = 24;

    /// <summary>
    /// Fill of the content card the halo is drawn around, so the band has a hard
    /// edge to fall away from. Reported in the JSON so the probe can find it.
    /// </summary>
    private const string DemoContentFill = "#2B2D31";

    /// <summary>
    /// Gap between the halo's content rect and the demo card, so the card's
    /// antialiased edge cannot darken the band's first row in a capture.
    /// </summary>
    private const int DemoCardInsetPx = 1;

    /// <summary>
    /// Renders the three halo styles with the product renderer, shows the frames
    /// in a window so a screen capture shows real pixels, and reports the band
    /// profile the §10 check measures.
    /// </summary>
    /// <remarks>
    /// The window stays open until it is closed (or two and a half minutes pass)
    /// so the capture script can find and shoot it. Nothing is written outside
    /// the requested output file.
    /// </remarks>
    private static object RunHaloDemo(IReadOnlyList<HaloStyleKind> styles)
    {
        var renderer = new SkiaSpriteRenderer();
        var frames = new List<(HaloStyleKind Style, RenderResult Result, double FirstFrameMs)>();
        var measurements = new List<object>();

        foreach (var style in styles)
        {
            var stopwatch = System.Diagnostics.Stopwatch.StartNew();
            var result = renderer.ComposeOverlayFrame(DemoRequest(style));
            stopwatch.Stop();

            frames.Add((style, result, stopwatch.Elapsed.TotalMilliseconds));
            measurements.Add(MeasureStyle(style, result, stopwatch.Elapsed.TotalMilliseconds));
        }

        var window = BuildDemoWindow(frames);
        window.Show();
        PumpUntilClosed(window, TimeSpan.FromSeconds(150));

        return new
        {
            window = new { width = (int)window.Width, height = (int)window.Height },
            dpi = window is Visual visual ? VisualTreeHelper.GetDpi(visual).PixelsPerInchX : 0,
            frame = new
            {
                width = DemoWidth,
                height = DemoHeight,
                thicknessPx = DemoThickness,
                // The content rect the renderer used, relative to the frame's
                // top-left corner; the screenshot probe reads the band against it.
                contentInsetPx = DemoThickness,
                contentWidth = DemoWidth - (2 * DemoThickness),
                contentHeight = DemoHeight - (2 * DemoThickness),
            },
            contentFill = DemoContentFill,
            cardInsetPx = DemoCardInsetPx,
            styles = measurements,
        };
    }

    private static OverlayFrameRequest DemoRequest(HaloStyleKind style)
        => new(
            DemoWidth,
            DemoHeight,
            new SkiaSharp.SKRectI(
                DemoThickness,
                DemoThickness,
                DemoWidth - DemoThickness,
                DemoHeight - DemoThickness),
            new HaloOptions(
                true,
                AccentPalette.Default,
                DemoThickness,
                12,
                Opacity: 1.0,
                style,
                SpreadPx: 12,
                IntensityPercent: 55,
                Gradient: HaloGradient.Build(AccentPalette.Default, HaloGradientMode.Auto, 0, outerLight: true)),
            Sprite: null,
            new SpriteRenderOptions(48, 1.0, PreserveAspectRatio: true),
            ElapsedMs: 0,
            Opacity: 1.0,
            Scale: 1.0,
            OffsetYPx: 0.0);

    private static object MeasureStyle(HaloStyleKind style, RenderResult result, double firstFrameMs)
    {
        // Horizontal scan through the band, from the window edge to the content
        // edge - the same line the screenshot probe reads.
        var scan = new int[DemoThickness];
        for (var x = 0; x < DemoThickness; x++)
        {
            scan[x] = result.BgraPremultiplied[((DemoHeight / 2) * result.Width * 4) + (x * 4) + 3];
        }

        var outward = scan.Reverse().ToArray(); // content edge first
        var monotone = true;
        for (var index = 1; index < outward.Length; index++)
        {
            if (outward[index] > outward[index - 1] + 2)
            {
                monotone = false;
                break;
            }
        }

        return new
        {
            style = style.ToString().ToLowerInvariant(),
            firstFrameMs = Math.Round(firstFrameMs, 3),
            bandScanEdgeToContent = scan,
            bandScanContentToEdge = outward,
            distinctLevels = scan.Distinct().Count(),
            peakAlpha = scan.Max(),
            outerAlpha = scan[0],
            monotoneFromContentEdge = monotone,
        };
    }

    private const int WindowScanWidth = 320;
    private const int WindowScanHeight = 220;
    private const int WindowScanDepth = 12;
    private static readonly PixelRect WindowScanBounds = new(50, 40, 200, 120);

    /// <summary>
    /// Renders the window-scope bands for All, Top-only and Right-only and
    /// reports the inward alpha profiles §10 measures.
    /// </summary>
    private static object RunHaloWindowScan()
    {
        var renderer = new SkiaSpriteRenderer();
        var scans = new List<object>();

        foreach (var (name, edges) in new (string Name, HaloEdgeMask Edges)[]
                 {
                     ("all", HaloEdgeMask.All),
                     ("top", HaloEdgeMask.Top),
                     ("right", HaloEdgeMask.Right),
                 })
        {
            var bands = HaloBandGeometry.Build(WindowScanBounds, edges, WindowScanDepth)
                .Select(rect => new HaloBandRect(rect, EdgeOf(rect, edges)))
                .ToArray();

            var request = new OverlayFrameRequest(
                WindowScanWidth,
                WindowScanHeight,
                new SkiaSharp.SKRectI(140, 90, 160, 110),
                new HaloOptions(
                    true,
                    AccentPalette.Default,
                    WindowScanDepth,
                    12,
                    Opacity: 1.0,
                    HaloStyleKind.Soft,
                    SpreadPx: 12,
                    IntensityPercent: 55,
                    Gradient: null),
                Sprite: null,
                new SpriteRenderOptions(48, 1.0, PreserveAspectRatio: true),
                ElapsedMs: 0,
                Opacity: 1.0,
                Scale: 1.0,
                OffsetYPx: 0.0,
                HaloBands: bands);

            var result = renderer.ComposeOverlayFrame(request);
            var top = Profile(result, WindowScanBounds.Left + (WindowScanBounds.Width / 2), WindowScanBounds.Top, 0, 1);
            var bottom = Profile(
                result,
                WindowScanBounds.Left + (WindowScanBounds.Width / 2),
                WindowScanBounds.Bottom - 1,
                0,
                -1);
            var left = Profile(
                result,
                WindowScanBounds.Left,
                WindowScanBounds.Top + (WindowScanBounds.Height / 2),
                1,
                0);
            var right = Profile(
                result,
                WindowScanBounds.Right - 1,
                WindowScanBounds.Top + (WindowScanBounds.Height / 2),
                -1,
                0);

            scans.Add(new
            {
                selection = name,
                edges = HaloEdgeText.Format(edges),
                top,
                bottom,
                left,
                right,
                selectedEdgeMonotone = Monotone(top)
                    && Monotone(bottom)
                    && Monotone(left)
                    && Monotone(right),
                unselectedEdgesZero =
                    (edges.HasFlag(HaloEdgeMask.Top) || top[0] <= 2)
                    && (edges.HasFlag(HaloEdgeMask.Bottom) || bottom[0] <= 2)
                    && (edges.HasFlag(HaloEdgeMask.Left) || left[0] <= 2)
                    && (edges.HasFlag(HaloEdgeMask.Right) || right[0] <= 2),
            });
        }

        return new
        {
            frame = new { width = WindowScanWidth, height = WindowScanHeight },
            window = new
            {
                left = WindowScanBounds.Left,
                top = WindowScanBounds.Top,
                width = WindowScanBounds.Width,
                height = WindowScanBounds.Height,
                depthPx = WindowScanDepth,
            },
            scans,
        };
    }

    private static HaloEdgeMask EdgeOf(PixelRect rect, HaloEdgeMask requested) =>
        (requested & HaloEdgeMask.Top) != 0 && rect.Top == WindowScanBounds.Top ? HaloEdgeMask.Top
        : (requested & HaloEdgeMask.Bottom) != 0 && rect.Bottom == WindowScanBounds.Bottom ? HaloEdgeMask.Bottom
        : (requested & HaloEdgeMask.Left) != 0 && rect.Left == WindowScanBounds.Left ? HaloEdgeMask.Left
        : HaloEdgeMask.Right;

    private static int[] Profile(RenderResult result, int x, int y, int dx, int dy)
    {
        var values = new int[WindowScanDepth];
        for (var index = 0; index < values.Length; index++)
        {
            var sampleX = x + (dx * index);
            var sampleY = y + (dy * index);
            values[index] = result.BgraPremultiplied[((sampleY * result.Width) + sampleX) * 4 + 3];
        }

        return values;
    }

    private static bool Monotone(IReadOnlyList<int> values)
    {
        for (var index = 1; index < values.Count; index++)
        {
            if (values[index] > values[index - 1] + 2)
            {
                return false;
            }
        }

        return true;
    }

    private const int HaloMetricsWidth = 960;
    private const int HaloMetricsHeight = 720;
    private static readonly PixelRect HaloMetricsBounds = new(80, 60, 800, 600);

    /// <summary>
    /// Task M2-4J F-3/F-4/F-5: renders the window band for four parameter sets
    /// and reports, per set, the band depth the product computed, the width the
    /// renderer actually painted, and the peak alpha.
    /// </summary>
    /// <remarks>
    /// The two questions the task book asks of these numbers are answered here
    /// rather than by eye: the spread pair (F-3) says a wider spread must paint
    /// a band at least three times as wide, and the intensity pair (F-4) says
    /// half intensity must reach 0.45-0.55 of the full peak. Both are measured
    /// on frames <see cref="SkiaSpriteRenderer"/> composed, so they describe the
    /// product, not a formula copied out of the task book.
    /// </remarks>
    private static object RunHaloMetrics()
    {
        var renderer = new SkiaSpriteRenderer();
        var sets = new (string Name, int Thickness, int Spread, int Intensity)[]
        {
            ("thin-band", 14, 2, 55),
            ("wide-band", 14, 62, 55),
            ("half-intensity", 24, 12, 50),
            ("full-intensity", 24, 12, 100),
        };

        var rows = new List<object>();
        var widths = new int[sets.Length];
        var peaks = new int[sets.Length];
        for (var setIndex = 0; setIndex < sets.Length; setIndex++)
        {
            var (name, thickness, spread, intensity) = sets[setIndex];
            var depth = HaloProfile.BandDepth(thickness, spread, HaloMetricsBounds.Width, HaloMetricsBounds.Height);
            var bands = HaloBandGeometry.Build(HaloMetricsBounds, HaloEdgeMask.Top, depth)
                .Select(rect => new HaloBandRect(rect, HaloEdgeMask.Top))
                .ToArray();

            var request = new OverlayFrameRequest(
                HaloMetricsWidth,
                HaloMetricsHeight,
                new SkiaSharp.SKRectI(
                    HaloMetricsBounds.Left + 300,
                    HaloMetricsBounds.Top + 250,
                    HaloMetricsBounds.Left + 500,
                    HaloMetricsBounds.Top + 350),
                new HaloOptions(
                    true,
                    AccentPalette.Default,
                    thickness,
                    HaloProfile.CornerRadiusPx(wholeWindow: true),
                    Opacity: 1.0,
                    HaloStyleKind.Soft,
                    SpreadPx: spread,
                    IntensityPercent: intensity,
                    Gradient: null),
                Sprite: null,
                new SpriteRenderOptions(48, 1.0, PreserveAspectRatio: true),
                ElapsedMs: 0,
                Opacity: 1.0,
                Scale: 1.0,
                OffsetYPx: 0.0,
                HaloBands: bands);

            var result = renderer.ComposeOverlayFrame(request);
            var x = HaloMetricsBounds.Left + (HaloMetricsBounds.Width / 2);
            var scan = new int[depth];
            for (var index = 0; index < scan.Length; index++)
            {
                scan[index] = result.BgraPremultiplied[
                    (((HaloMetricsBounds.Top + index) * result.Width) + x) * 4 + 3];
            }

            // The painted width is the last sample the ramp still lights; the
            // soft profile is exponential and never reaches exactly zero, so
            // this is the table's reach, which F-3 requires to equal the depth.
            var painted = 0;
            for (var index = 0; index < scan.Length; index++)
            {
                if (scan[index] > 0)
                {
                    painted = index + 1;
                }
            }

            rows.Add(new
            {
                set = name,
                thicknessPx = thickness,
                spreadPx = spread,
                intensityPercent = intensity,
                bandDepthPx = depth,
                paintedBandWidthPx = painted,
                peakAlpha = scan.Max(),
                edgeAlpha = scan[0],
                peakDistancePx = Array.IndexOf(scan, scan.Max()),
            });
            widths[setIndex] = painted;
            peaks[setIndex] = scan.Max();
        }

        return new
        {
            frame = new { width = HaloMetricsWidth, height = HaloMetricsHeight },
            window = new
            {
                left = HaloMetricsBounds.Left,
                top = HaloMetricsBounds.Top,
                width = HaloMetricsBounds.Width,
                height = HaloMetricsBounds.Height,
            },
            sets = rows,
            comparisons = new
            {
                spreadToWidthRatio = (double)widths[1] / Math.Max(1, widths[0]),
                halfToFullPeakRatio = (double)peaks[2] / Math.Max(1, peaks[3]),
            },
        };
    }

    /// <summary>
    /// Task M2-4J F-10: the sprite-gap percent-to-pixel mapping at the four
    /// percentages the task book names, read from the shipping range, plus the
    /// gap the shipping solver ends up using in a real placement.
    /// </summary>
    private static object RunGapMapping()
    {
        var anchor = new SpriteAnchorRect(700, 455, 400, 90);
        var screen = new ScreenRect(0, 0, 1920, 1080);
        var rows = new List<object>();
        foreach (var percent in new[] { 0, 10, 50, 100 })
        {
            var gap = FeedbackParameterRanges.SpriteGapPx(percent);
            var solved = SpriteAnchorSolver.Solve(SpriteDirection.Down, 80, 80, gap, anchor, screen);
            rows.Add(new
            {
                percent,
                gapPx = gap,
                effectiveGapPx = solved.EffectiveGapPx,
                gapCompressed = solved.GapCompressed,
                usedDirection = solved.UsedDirection.ToString().ToLowerInvariant(),
                spriteTop = solved.Box.Top,
            });
        }

        return new
        {
            minPercent = 0,
            maxPercent = 100,
            minGapPx = FeedbackParameterRanges.SpriteGap.MinPx,
            maxGapPx = FeedbackParameterRanges.SpriteGap.MaxPx,
            exponent = FeedbackParameterRanges.SpriteGap.Exponent,
            floorPx = FeedbackParameterRanges.SpriteGap.FloorPx,
            schemaVersion = SettingsDefaults.CurrentSchemaVersion,
            mapping = rows,
        };
    }

    /// <summary>
    /// R3-3 option A: samples the pixels just inside the content edge for the
    /// inner style, so the visible inner rim is a measured value rather than a
    /// visual impression.
    /// </summary>
    private static object RunHaloInnerProfile()
    {
        const int width = 200;
        const int height = 120;
        const int inset = 24;
        var renderer = new SkiaSpriteRenderer();
        var request = new OverlayFrameRequest(
            width,
            height,
            new SkiaSharp.SKRectI(inset, inset, width - inset, height - inset),
            new HaloOptions(
                true,
                AccentPalette.Default,
                24,
                HaloGeometry.DefaultCornerRadiusPx,
                Opacity: 1.0,
                HaloStyleKind.Inner,
                SpreadPx: 12,
                IntensityPercent: 55,
                Gradient: null),
            Sprite: null,
            new SpriteRenderOptions(48, 1.0, PreserveAspectRatio: true),
            ElapsedMs: 0,
            Opacity: 1.0,
            Scale: 1.0,
            OffsetYPx: 0.0);

        var result = renderer.ComposeOverlayFrame(request);
        var profile = Enumerable.Range(inset, 8)
            .Select(x => (int)result.BgraPremultiplied[(((height / 2) * result.Width) + x) * 4 + 3])
            .ToArray();

        return new
        {
            style = "inner",
            frame = new { width, height },
            content = new { left = inset, top = inset, right = width - inset, bottom = height - inset },
            scan = "x = content.left .. content.left + 7 at y = height / 2, BGRA alpha",
            profile,
            brightPixels = profile.Count(alpha => alpha > 60),
            visibleInnerRim = profile.Count(alpha => alpha > 60) >= 2,
            fadedInsideContent = (int)result.BgraPremultiplied[(((height / 2) * result.Width) + (inset + 40)) * 4 + 3] == 0,
        };
    }

    /// <summary>
    /// Measures the renderer's first-frame cost, the process working-set delta
    /// over repeated frames, and why the current foreground window would be
    /// rejected for a window halo.
    /// </summary>
    private static object RunFeedbackMetrics()
    {
        var renderer = new SkiaSpriteRenderer();
        var bands = HaloBandGeometry.Build(WindowScanBounds, HaloEdgeMask.All, WindowScanDepth)
            .Select(rect => new HaloBandRect(rect, EdgeOf(rect, HaloEdgeMask.All)))
            .ToArray();

        var request = new OverlayFrameRequest(
            WindowScanWidth,
            WindowScanHeight,
            new SkiaSharp.SKRectI(140, 90, 160, 110),
            new HaloOptions(
                true,
                AccentPalette.Default,
                WindowScanDepth,
                12,
                Opacity: 1.0,
                HaloStyleKind.Soft,
                SpreadPx: 12,
                IntensityPercent: 55,
                Gradient: null),
            Sprite: null,
            new SpriteRenderOptions(48, 1.0, PreserveAspectRatio: true),
            ElapsedMs: 0,
            Opacity: 1.0,
            Scale: 1.0,
            OffsetYPx: 0.0,
            HaloBands: bands);

        using var process = System.Diagnostics.Process.GetCurrentProcess();
        var timings = new List<double>(40);

        for (var index = 0; index < 40; index++)
        {
            var stopwatch = System.Diagnostics.Stopwatch.StartNew();
            _ = renderer.ComposeOverlayFrame(request);
            stopwatch.Stop();
            timings.Add(stopwatch.Elapsed.TotalMilliseconds);
        }

        var before = process.WorkingSet64;
        for (var index = 0; index < 60; index++)
        {
            _ = renderer.ComposeOverlayFrame(request);
        }

        process.Refresh();
        var after = process.WorkingSet64;
        var ordered = timings.OrderBy(value => value).ToArray();
        var p95 = ordered[(int)Math.Ceiling(ordered.Length * 0.95) - 1];

        var foreground = ForegroundWindowProbe.Describe();
        var reason = WindowBoundsPolicy.RejectionReason(
            foreground.Bounds,
            foreground.IsMinimized,
            foreground.IsVisible,
            foreground.IsSameProcess,
            foreground.ClassName);

        return new
        {
            firstFrameMsP95 = Math.Round(p95, 3),
            firstFrameMsMax = Math.Round(ordered[^1], 3),
            samples = ordered.Length,
            workingSetDeltaBytes = after - before,
            workingSetDeltaMb = Math.Round((after - before) / 1048576.0, 3),
            pid = process.Id,
            foreground = new
            {
                source = foreground.Source,
                className = foreground.ClassName,
                bounds = new
                {
                    left = foreground.Bounds.Left,
                    top = foreground.Bounds.Top,
                    width = foreground.Bounds.Width,
                    height = foreground.Bounds.Height,
                },
                rejectedReason = reason,
                haloShown = reason is null,
            },
            rejectionCases = new[]
            {
                new { caseName = "minimized", reason = WindowBoundsPolicy.RejectionReason(new PixelRect(0, 0, 800, 600), true, true, false, "Notepad") },
                new { caseName = "invisible", reason = WindowBoundsPolicy.RejectionReason(new PixelRect(0, 0, 800, 600), false, false, false, "Notepad") },
                new { caseName = "same-process", reason = WindowBoundsPolicy.RejectionReason(new PixelRect(0, 0, 800, 600), false, true, true, "HwndWrapper") },
                new { caseName = "shell", reason = WindowBoundsPolicy.RejectionReason(new PixelRect(0, 0, 1920, 1080), false, true, false, "Progman") },
                new { caseName = "too-small", reason = WindowBoundsPolicy.RejectionReason(new PixelRect(0, 0, 80, 60), false, true, false, "Notepad") },
            },
        };
    }

    private static object RunSettingsWindow(string scratch, string? argument = null)
    {
        // Task M2-4D-R2 §4: no default data root. A missing argument used to
        // fall back to Temp (C-drive when run bare); the audit and the worker
        // each nearly wrote there once. Fail loudly instead.
        if (string.IsNullOrWhiteSpace(argument))
        {
            ConsoleBridge.EnsureConsole();
            Console.Error.WriteLine("diagnostics: data-root-required — pass the data root explicitly (--diagnose settings-window <output> <dataRoot>)");
            throw new DataRootRequiredException();
        }

        var settings = LoadHaloSettings();
        var window = new MainWindow();
        // The screenshot probe passes an isolated data root so the data
        // page's diagnostics group reads the fake dumps/logs prepared under
        // artifacts\tmp, never the user's real data\user.
        var dataRoot = Path.GetFullPath(argument);

        // H-8: the settings page hosts the same panel the popup does, so the
        // probe seeds a history database under that isolated root and hands the
        // page a real view model. Without it the embedded panel is Collapsed and
        // there is nothing to photograph; with it the rows, the search box, the
        // hover-delete and the detail pane are the shipping ones.
        var historyStore = new HistoryStore(Path.Combine(dataRoot, "history.db"), new StorageOptions());
        var historyModel = SeedEmbeddedHistory(historyStore, dataRoot);

        // M2-4I: the host now behaves like the real app on the three channels
        // the evidence sessions drive - import (real store, isolated root),
        // save (real JsonSettingsStore, isolated root) and the popup-copy
        // feedback (real host, real overlay) - while still touching nothing
        // outside its data root.
        var saveStore = new JsonSettingsStore(Path.Combine(dataRoot, "config.json"));
        var feedbackHost = new ClipSprite.App.Feedback.FeedbackHost(
            () => settings,
            () => false,
            dataRoot,
            null);
        historyModel.CopySucceeded += request => feedbackHost.PresentUserCopy(request.Anchor, request.Source);

        // M2-4J F-12: the host saves through the same startup sync the shipping
        // shell uses, so the autostart screenshots show the real Run key being
        // written rather than a host that only pretends to.
        var startupRegistration = new ClipSprite.Shell.Startup.RunKeyStartupRegistration();

        window.Bind(
            settings,
            dataRoot,
            settings2 =>
            {
                var startup = ClipSprite.Shell.Startup.StartupSettingSync.Apply(
                    startupRegistration,
                    settings2.App.RunAtStartup);
                if (!startup.Succeeded)
                {
                    window.ShowStartupState(startup.Applied);
                    return startup.Error;
                }

                saveStore.Save(settings2 with
                {
                    App = settings2.App with { RunAtStartup = startup.Applied },
                });
                return null;
            },
            () => { },
            path => new ClipSprite.Sprites.CustomSpriteStore().Import(path, dataRoot),
            (_, _) => new ClipSprite.Sprites.SpriteDeleteResult(false, "not-found", false),
            clearHistory: () => { },
            historyPanel: historyModel);

        window.Show();
        window.Activate();

        // S4: capture the real window style while the HWND is alive. The
        // borderless settings window must still carry WS_MINIMIZEBOX so its
        // taskbar button can minimise it.
        var settingsHwnd = new WindowInteropHelper(window).Handle;
        const long WsMinimizeBox = 0x00020000L;
        var styleHasMinimizeBox = settingsHwnd != IntPtr.Zero
            && (NativeMethods64.GetWindowLongPtr64(settingsHwnd, -16).ToInt64() & WsMinimizeBox) != 0;
        var showInTaskbar = window.ShowInTaskbar;

        // S4 evidence: write the style probe to a side file immediately, so a
        // locked desktop that cannot close the window still leaves the reading.
        var probeDir = Path.GetDirectoryName(scratch) ?? scratch;
        File.WriteAllText(
            Path.Combine(probeDir, "settings-style-probe.json"),
            JsonSerializer.Serialize(new
            {
                styleHasMinimizeBox,
                showInTaskbar,
                hwnd = settingsHwnd.ToInt64(),
                sampledAt = DateTime.Now.ToString("o", CultureInfo.InvariantCulture),
            }, new JsonSerializerOptions { WriteIndented = true }) + Environment.NewLine);

        // A locked desktop cannot synthesise the hover that reveals the sprite
        // row's delete button, so the probe asks for it through a control file.
        var outputDirectory = Path.GetDirectoryName(scratch) ?? scratch;
        var controlPath = Path.Combine(outputDirectory, "settings-control.txt");
        if (File.Exists(controlPath))
        {
            File.Delete(controlPath);
        }

        var controlTimer = new System.Windows.Threading.DispatcherTimer(
            TimeSpan.FromMilliseconds(150),
            System.Windows.Threading.DispatcherPriority.Background,
            (_, _) =>
            {
                if (!File.Exists(controlPath))
                {
                    return;
                }

                try
                {
                    var command = File.ReadAllText(controlPath).Trim();
                    File.Delete(controlPath);
                    if (command.Equals("reveal-delete", StringComparison.OrdinalIgnoreCase))
                    {
                        window.RevealSpriteDeleteForDiagnostic();
                    }
                    else if (command.StartsWith("accent ", StringComparison.OrdinalIgnoreCase))
                    {
                        var hex = command.Substring("accent ".Length).Trim();
                        var report = window.ApplyAccentForDiagnostic(hex);
                        File.AppendAllText(
                            Path.Combine(outputDirectory, "settings-accent-probe.txt"),
                            report + Environment.NewLine);
                    }
                    else if (command.StartsWith("section ", StringComparison.OrdinalIgnoreCase))
                    {
                        // Task M2-4D: the screenshot probe cannot click the nav
                        // radio buttons on a locked desktop, so it asks for the
                        // section by tag. The data page's list reads the roots
                        // derived from the dataRoot Bind received.
                        window.ShowSectionForDiagnostic(command.Substring("section ".Length).Trim());
                        File.AppendAllText(
                            Path.Combine(outputDirectory, "settings-section-probe.txt"),
                            command.Substring("section ".Length).Trim() + " shown" + Environment.NewLine);
                    }
                    else if (command.StartsWith("upload ", StringComparison.OrdinalIgnoreCase))
                    {
                        // Task M2-4I J-5: drives the real upload handler with a
                        // seam path - the status bar receives the import result
                        // including the no-alpha warning - so the probe can
                        // photograph it without a file dialog.
                        var uploadPath = command.Substring("upload ".Length).Trim();
                        window.TriggerSpriteUploadForDiagnostic(uploadPath);
                        File.AppendAllText(
                            Path.Combine(outputDirectory, "settings-upload-probe.txt"),
                            window.StatusTextForDiagnostic + Environment.NewLine);
                    }
                    else if (command.Equals("refresh-diagnostics", StringComparison.OrdinalIgnoreCase))
                    {
                        window.RefreshDiagnosticsList();
                    }
                    else if (command.Equals("show-retention", StringComparison.OrdinalIgnoreCase))
                    {
                        // Task M2-4D: bring the retention row into view for the
                        // screenshot probe and write its machine-checkable
                        // state (toggle, four numbers, input enablement).
                        var state = window.ScrollDiagnosticsRetentionForDiagnostic();
                        File.AppendAllText(
                            Path.Combine(outputDirectory, "settings-retention-probe.txt"),
                            state + Environment.NewLine);
                    }
                    else if (command.Equals("history-panel", StringComparison.OrdinalIgnoreCase))
                    {
                        File.AppendAllText(
                            Path.Combine(outputDirectory, "settings-history-probe.txt"),
                            window.BringHistoryPanelIntoViewForDiagnostic() + Environment.NewLine);
                    }
                    else if (command.Equals("history-layout-report", StringComparison.OrdinalIgnoreCase))
                    {
                        File.AppendAllText(
                            Path.Combine(outputDirectory, "settings-history-probe.txt"),
                            window.DescribeHistoryLayoutForDiagnostic() + Environment.NewLine);
                    }
                    else if (command.Equals("history-detail-report", StringComparison.OrdinalIgnoreCase))
                    {
                        File.AppendAllText(
                            Path.Combine(outputDirectory, "settings-history-probe.txt"),
                            window.DescribeHistoryDetailForDiagnostic() + Environment.NewLine);
                    }
                    else if (command.StartsWith("history-row ", StringComparison.OrdinalIgnoreCase))
                    {
                        var text = command.Substring("history-row ".Length).Trim();
                        var state = int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var index)
                            ? window.SelectHistoryRowForDiagnostic(index)
                            : "error=not-a-number:" + text;
                        File.AppendAllText(
                            Path.Combine(outputDirectory, "settings-history-probe.txt"),
                            state + Environment.NewLine);
                    }
                    else if (command.StartsWith("scroll ", StringComparison.OrdinalIgnoreCase))
                    {
                        var text = command.Substring("scroll ".Length).Trim();
                        var state = double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var offset)
                            ? window.ScrollPageForDiagnostic(offset)
                            : "error=not-a-number:" + text;
                        File.AppendAllText(
                            Path.Combine(outputDirectory, "settings-scroll-probe.txt"),
                            state + Environment.NewLine);
                    }
                    else if (command.Equals("accent-pencil-report", StringComparison.OrdinalIgnoreCase))
                    {
                        File.AppendAllText(
                            Path.Combine(outputDirectory, "settings-pencil-probe.txt"),
                            window.ReportAccentPencilForDiagnostic() + Environment.NewLine);
                    }
                    else if (command.StartsWith("accent-pencil ", StringComparison.OrdinalIgnoreCase))
                    {
                        var text = command.Substring("accent-pencil ".Length).Trim();
                        var state = window.RevealAccentPencilForDiagnostic(
                            text.Equals("on", StringComparison.OrdinalIgnoreCase));
                        File.AppendAllText(
                            Path.Combine(outputDirectory, "settings-pencil-probe.txt"),
                            state + Environment.NewLine);
                    }
                    else if (command.StartsWith("slider ", StringComparison.OrdinalIgnoreCase))
                    {
                        // Task M2-4J: drives one of the four feedback sliders -
                        // the values F-3/F-5/F-10/F-11 are judged on - through
                        // the slider's own Value, so the range conversion and the
                        // sample redraw are the shipping ones.
                        var parts = command.Split(
                            ' ',
                            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                        var state = parts.Length == 3
                            && double.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out var percent)
                            ? window.SetSliderForDiagnostic(parts[1], percent)
                            : "error=expected:slider <name> <percent>";
                        File.AppendAllText(
                            Path.Combine(outputDirectory, "settings-feedback-probe.txt"),
                            state + Environment.NewLine);
                    }
                    else if (command.StartsWith("switch ", StringComparison.OrdinalIgnoreCase))
                    {
                        var parts = command.Split(
                            ' ',
                            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                        var state = parts.Length == 3
                            ? window.SetSwitchForDiagnostic(parts[1], parts[2].Equals("on", StringComparison.OrdinalIgnoreCase))
                            : "error=expected:switch <name> on|off";
                        File.AppendAllText(
                            Path.Combine(outputDirectory, "settings-feedback-probe.txt"),
                            state + Environment.NewLine);
                    }
                    else if (command.StartsWith("direction ", StringComparison.OrdinalIgnoreCase))
                    {
                        File.AppendAllText(
                            Path.Combine(outputDirectory, "settings-feedback-probe.txt"),
                            window.SetDirectionForDiagnostic(
                                command.Substring("direction ".Length).Trim()) + Environment.NewLine);
                    }
                    else if (command.StartsWith("halo-scope ", StringComparison.OrdinalIgnoreCase))
                    {
                        File.AppendAllText(
                            Path.Combine(outputDirectory, "settings-feedback-probe.txt"),
                            window.SetHaloScopeForDiagnostic(
                                command.Substring("halo-scope ".Length).Trim()
                                    .Equals("window", StringComparison.OrdinalIgnoreCase)) + Environment.NewLine);
                    }
                    else if (command.StartsWith("halo-style ", StringComparison.OrdinalIgnoreCase))
                    {
                        File.AppendAllText(
                            Path.Combine(outputDirectory, "settings-feedback-probe.txt"),
                            window.SetHaloStyleForDiagnostic(
                                command.Substring("halo-style ".Length).Trim()) + Environment.NewLine);
                    }
                    else if (command.Equals("preview-report", StringComparison.OrdinalIgnoreCase))
                    {
                        File.AppendAllText(
                            Path.Combine(outputDirectory, "settings-preview-probe.txt"),
                            window.DescribePreviewForDiagnostic() + Environment.NewLine);
                    }
                    else if (command.Equals("preview-bounds", StringComparison.OrdinalIgnoreCase))
                    {
                        File.AppendAllText(
                            Path.Combine(outputDirectory, "settings-preview-bounds-probe.txt"),
                            window.DescribePreviewBoundsForDiagnostic() + Environment.NewLine);
                    }
                    else if (command.Equals("startup-row", StringComparison.OrdinalIgnoreCase))
                    {
                        File.AppendAllText(
                            Path.Combine(outputDirectory, "settings-startup-row-probe.txt"),
                            window.ShowStartupRowForDiagnostic() + Environment.NewLine);
                    }
                    else if (command.StartsWith("startup ", StringComparison.OrdinalIgnoreCase))
                    {
                        // Task M2-4J F-12: flips the 开机启动 switch and presses
                        // 保存 through the real handlers. The save goes through
                        // StartupSettingSync, so the Run key is written by the
                        // same code the shipped tray path uses.
                        var wanted = command.Substring("startup ".Length).Trim()
                            .Equals("on", StringComparison.OrdinalIgnoreCase);
                        var switched = window.SetStartupSwitchForDiagnostic(wanted);
                        var saved = window.SaveForDiagnostic();
                        File.AppendAllText(
                            Path.Combine(outputDirectory, "settings-startup-probe.txt"),
                            switched + " " + saved + Environment.NewLine);
                    }
                    else if (command.Equals("save", StringComparison.OrdinalIgnoreCase))
                    {
                        File.AppendAllText(
                            Path.Combine(outputDirectory, "settings-feedback-probe.txt"),
                            window.SaveForDiagnostic() + Environment.NewLine);
                    }
                    else if (command.Equals("show-delete-confirm", StringComparison.OrdinalIgnoreCase))
                    {
                        // Task M2-4D: open the delete-all confirmation dialog.
                        // The probe line is written BEFORE the dialog opens
                        // (the dialog blocks its dispatcher frame until it is
                        // closed, and a locked desktop cannot click, so the
                        // dialog simply stays up for the screenshot and closes
                        // with the diagnostic's shutdown).
                        try
                        {
                            var question = window.BuildDiagnosticsDeleteAllQuestionForDiagnostic();
                            File.AppendAllText(
                                Path.Combine(outputDirectory, "settings-delete-confirm-probe.txt"),
                                "question=" + question + Environment.NewLine);
                            window.ShowDiagnosticsConfirmForDiagnostic(question);
                        }
                        catch (Exception error)
                        {
                            File.AppendAllText(
                                Path.Combine(outputDirectory, "settings-delete-confirm-probe.txt"),
                                "error=" + error.GetType().Name + ":" + error.Message + Environment.NewLine);
                        }
                    }
                }
                catch (IOException)
                {
                    // A half-written control file is retried on the next tick.
                }
            },
            System.Windows.Threading.Dispatcher.CurrentDispatcher);

        controlTimer.Start();
        PumpUntilClosed(window, TimeSpan.FromSeconds(180));
        controlTimer.Stop();
        historyStore.Dispose();
        feedbackHost.Dispose();

        return new
        {
            shown = true,
            styleHasMinimizeBox,
            showInTaskbar,
            haloAnchor = settings.Feedback.HaloAnchor,
            haloEdges = settings.Feedback.HaloEdges,
            haloWindowDepthPx = settings.Feedback.HaloWindowDepthPx,
            haloPalette = settings.Feedback.HaloPalette,
        };
    }

    /// <summary>
    /// H-8: fills the isolated data root with one row per detail kind so the
    /// embedded panel can be photographed showing text, an image, a file list
    /// and a link. Row 0 is text, 1 is the image, 2 the file list, 3 the link;
    /// everything the panel shows comes from the real store and the real view
    /// model.
    /// </summary>
    private static HistoryPopupViewModel SeedEmbeddedHistory(HistoryStore store, string dataRoot)
    {
        store.Clear();

        // WriteSampleBlob writes under <root>\blobs and returns the path
        // relative to that root, which is what the store keeps.
        var blobPath = WriteSampleBlob(dataRoot, out var blobByteSize);

        var now = DateTimeOffset.UtcNow;
        var rows = new (ClipItemKind Kind, string Hash, string Preview, long ByteSize, string? Blob, string? Content)[]
        {
            (ClipItemKind.Text, "embedded-text", "会议纪要：设置页改成草稿 + 显式保存", 96, null,
                "会议纪要\n\n1. 设置改成草稿 + 显式保存，取消后 config.json 必须字节不变。\n2. 底栏四态：已保存 / 有未保存的更改 / 保存中 / 保存失败。\n3. 关闭窗口时询问保存、不保存、取消。"),
            (ClipItemKind.Image, "embedded-image", "PNG · 240×140", blobByteSize, blobPath, null),
            (ClipItemKind.FileList, "embedded-files", "10 个文件", 480, null,
                ClipSprite.Core.Clipboard.FileListPayload.Serialize(
                    Enumerable.Range(1, 10).Select(i => @"D:\ClipSprite\sample\files\样例文件-" + i.ToString(CultureInfo.InvariantCulture) + ".png").ToArray())),
            (ClipItemKind.Link, "embedded-link", "https://example.com/clipsprite/history", 41, null,
                "https://example.com/clipsprite/history"),
        };

        for (var index = 0; index < rows.Length; index++)
        {
            var row = rows[index];
            store.Upsert(new ClipItem(
                0,
                row.Kind,
                row.Hash,
                row.Preview,
                row.ByteSize,
                row.Blob,
                now.AddMinutes(-index),
                row.Content));
        }

        // Fillers last and older, so the four sample rows sit at the top of the
        // list (GetRecent returns the oldest rows up to its limit and the panel
        // reverses them).
        Seed(store, 8, now.AddMinutes(-60));

        // The two callbacks are deliberately inert: this host exists so the
        // settings window can be screenshotted with real rows in the embedded
        // panel, and a diagnostic must not put anything on the clipboard or
        // delete a row. Consequence: this host cannot be used to verify the
        // copy or delete semantics - those are covered by the panel's own
        // tests, which drive a real view model.
        return new HistoryPopupViewModel(
            store,
            _ => Task.FromResult(true),
            new HistorySettings(10, 1, 80),
            _ => { },
            dataRoot: dataRoot);
    }

    /// <summary>
    /// Task M2-4I: drives the settings sample through real drag-and-release
    /// gestures - drag steps, one release per gesture - and reports the play
    /// accounting, the release-to-first-frame latency, the compose cost, the
    /// custom-sprite decode count and the hidden page's render count. The
    /// optional argument imports a sprite image so the custom decode path is
    /// measured too.
    /// </summary>
    private static object RunPreviewTiming(string outputPath, string scratch, string? argument)
    {
        var tracePath = Path.Combine(
            "E:", "ClipSprite", "artifacts", "tmp", "task-m2-4i", "temp", "preview-timing-trace.log");

        // Best effort only: the trace is a working aid, never a reason for the
        // measurement to fail (the path may not exist on another machine).
        void Mark(string point)
        {
            try
            {
                File.AppendAllText(
                    tracePath,
                    DateTime.Now.ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture) + " " + point + Environment.NewLine);
            }
            catch (IOException)
            {
            }
        }

        Mark("enter");
        string? importedId = null;
        if (!string.IsNullOrWhiteSpace(argument) && File.Exists(Path.GetFullPath(argument)))
        {
            var result = new ClipSprite.Sprites.CustomSpriteStore().Import(Path.GetFullPath(argument), scratch);
            if (result.IsAccepted)
            {
                importedId = result.Sprite?.Id;
            }
        }

        var window = new MainWindow();
        window.Bind(
            LoadHaloSettings(),
            scratch,
            _ => null,
            () => { },
            path => new ClipSprite.Sprites.CustomSpriteStore().Import(path, scratch),
            (_, _) => new ClipSprite.Sprites.SpriteDeleteResult(false, "not-found", false));
        window.Show();
        window.Activate();
        window.ShowSectionForDiagnostic("sprite");
        Mark("window-shown");

        var halo = (FeedbackPreview)window.FindName("HaloPreview")!;
        var sprite = (FeedbackPreview)window.FindName("SpritePreview")!;
        var slider = (System.Windows.Controls.Slider)window.FindName("SpriteHeightSlider")!;

        if (importedId is not null && window.FindName("SpriteChoice") is System.Windows.Controls.ComboBox choice)
        {
            choice.SelectedValue = importedId;
        }
        Mark("sprite-ready gestures start");

        var haloStart = halo.RenderCount;
        var composeTimes = new List<double>();
        var releaseToFirstFrame = new List<double>();
        const int gestures = 5;

        // The page switch itself schedules one play; only the gestures count.
        Pump(TimeSpan.FromMilliseconds(300));
        var playsBeforeGestures = sprite.PlayStartCount;

        for (var gesture = 0; gesture < gestures; gesture++)
        {
            // Settle at the start value: the debounced Update composes one
            // settled frame - its cost is a compose sample.
            Mark("gesture " + gesture + " settle");
            slider.Value = 20 + (2 * gesture);
            Pump(TimeSpan.FromMilliseconds(300));
            Mark("gesture " + gesture + " settled compose=" + sprite.LastComposeMs.ToString("0.###", CultureInfo.InvariantCulture));
            composeTimes.Add(sprite.LastComposeMs);

            // The drag: eight more steps, each one resetting the debounce; none
            // of them may start a play.
            for (var step = 1; step <= 8; step++)
            {
                slider.Value = 21 + (2 * gesture) + step;
                Pump(TimeSpan.FromMilliseconds(25));
            }

            var dragPlayStarts = sprite.PlayStartCount;

            // The release: the same preview-tunneling mouse-up the real slider
            // raises, then the play debounce and the first animated frame.
            Mark("gesture " + gesture + " release");
            var releaseTick = Environment.TickCount64;
            var rendersBefore = sprite.RenderCount;
            slider.RaiseEvent(new System.Windows.Input.MouseButtonEventArgs(
                System.Windows.Input.Mouse.PrimaryDevice,
                Environment.TickCount,
                System.Windows.Input.MouseButton.Left)
            {
                RoutedEvent = UIElement.PreviewMouseLeftButtonUpEvent,
            });

            while (Environment.TickCount64 - releaseTick < 900)
            {
                Pump(TimeSpan.FromMilliseconds(16));
                if (sprite.PlayStartCount > dragPlayStarts
                    && sprite.RenderCount > rendersBefore
                    && sprite.LastRenderTickMs >= releaseTick)
                {
                    break;
                }
            }

            Mark("gesture " + gesture + " after-wait plays=" + sprite.PlayStartCount + " renders=" + sprite.RenderCount + " lrt=" + sprite.LastRenderTickMs);
            // The first frame that landed after the release, relative to it.
            releaseToFirstFrame.Add(
                sprite.PlayStartCount > dragPlayStarts && sprite.LastRenderTickMs >= releaseTick
                    ? sprite.LastRenderTickMs - releaseTick
                    : -1);

            // Compose cost of the animated frames while the play runs.
            Mark("gesture " + gesture + " sampling");
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var samplingTicks = 0;
            while (sprite.IsPlaying && watch.Elapsed < TimeSpan.FromSeconds(6))
            {
                Pump(TimeSpan.FromMilliseconds(16));
                composeTimes.Add(sprite.LastComposeMs);
                samplingTicks++;
            }

            Mark("gesture " + gesture + " sampled ticks=" + samplingTicks + " playing=" + sprite.IsPlaying);

            Pump(TimeSpan.FromMilliseconds(120));
        }

        Mark("gestures done");
        // No window.Close() here: the gestures left the draft dirty, and either
        // close path would trip the unsaved-changes prompt and block forever.
        // Reverting the draft leaves the window clean; the JSON below goes out
        // and the process exits at once, which takes the window with it.
        window.RefreshFrom(SettingsDefaults.Current);
        Mark("refreshed");

        var ordered = releaseToFirstFrame.Where(value => value >= 0).OrderBy(value => value).ToArray();
        var composeOrdered = composeTimes.OrderBy(value => value).ToArray();

        static double Percentile(double[] values, double fraction) =>
            values.Length == 0 ? -1 : values[Math.Min(values.Length - 1, (int)Math.Ceiling(values.Length * fraction) - 1)];

        var report = new
        {
            gestures,
            playStarts = sprite.PlayStartCount - playsBeforeGestures,
            releaseToFirstFrameMs = releaseToFirstFrame.ToArray(),
            releaseToFirstFrameP50Ms = Math.Round(Percentile(ordered, 0.5), 2),
            releaseToFirstFrameP95Ms = Math.Round(Percentile(ordered, 0.95), 2),
            composeP95Ms = Math.Round(Percentile(composeOrdered, 0.95), 3),
            composeMaxMs = composeOrdered.Length == 0 ? 0 : Math.Round(composeOrdered[^1], 3),
            composeSamples = composeTimes.Count,
            decodeCalls = sprite.RendererDecodeCount,
            hiddenPreviewRenders = halo.RenderCount - haloStart,
            importedSpriteId = importedId,
            sampledAt = DateTime.Now.ToString("o", CultureInfo.InvariantCulture),
        };

        var json = JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(outputPath, json + Environment.NewLine);
        ConsoleBridge.EnsureConsole();
        Console.Out.WriteLine("diagnose: preview-timing -> " + outputPath);
        Console.Out.Flush();
        Mark("written");
        Environment.Exit(0);
        return report;
    }

    /// <summary>
    /// Task M2-4I J-5: runs the shipping transparency inspector and the
    /// shipping import against one image file, in an isolated scratch root.
    /// </summary>
    private static object RunAlphaProbe(string scratch, string? argument)
    {
        if (string.IsNullOrWhiteSpace(argument) || !File.Exists(Path.GetFullPath(argument)))
        {
            throw new FileNotFoundException("alpha-probe needs an existing image path as its argument");
        }

        var source = Path.GetFullPath(argument);
        var bytes = File.ReadAllBytes(source);
        var hasAlpha = ClipSprite.Sprites.SpriteAlphaInspector.HasAnyTransparency(bytes);
        var import = new ClipSprite.Sprites.CustomSpriteStore().Import(source, scratch);

        return new
        {
            file = Path.GetFileName(source),
            bytes = bytes.Length,
            hasAnyTransparency = hasAlpha,
            alphaThreshold = ClipSprite.Sprites.SpriteAlphaInspector.AlphaThreshold,
            importAccepted = import.IsAccepted,
            importReused = import.Reused,
            warning = import.Warning,
            sampledAt = DateTime.Now.ToString("o", CultureInfo.InvariantCulture),
        };
    }

    /// <summary>Pumps the dispatcher for <paramref name="time"/> - timers, rendering and posted continuations included.</summary>
    private static void Pump(TimeSpan time)
    {
        var frame = new System.Windows.Threading.DispatcherFrame();
        var timer = new System.Windows.Threading.DispatcherTimer { Interval = time };
        timer.Tick += (_, _) => frame.Continue = false;
        timer.Start();
        System.Windows.Threading.Dispatcher.PushFrame(frame);
        timer.Stop();
        frame.Continue = false;
    }

    private static Window BuildDemoWindow(
        List<(HaloStyleKind Style, RenderResult Result, double FirstFrameMs)> frames)
    {
        var columns = new System.Windows.Controls.StackPanel
        {
            Orientation = System.Windows.Controls.Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };

        foreach (var (style, result, _) in frames)
        {
            var bitmap = new System.Windows.Media.Imaging.WriteableBitmap(
                result.Width,
                result.Height,
                96,
                96,
                System.Windows.Media.PixelFormats.Pbgra32,
                null);

            bitmap.WritePixels(
                new Int32Rect(0, 0, result.Width, result.Height),
                result.BgraPremultiplied,
                result.Width * 4,
                0);

            // The frame is transparent in the middle, so the content the halo is
            // drawn around has to exist underneath it: a card with one line of
            // text stands in for the selected text a user would see, and gives
            // the probe a hard content edge to measure the band against.
            // Inset by one pixel: the card's own antialiased edge would otherwise
            // share a pixel row with the band's first row and pull it darker than
            // the row outside it, which is a compositing seam rather than a band
            // the renderer produced. One pixel of gap keeps the capture measuring
            // the band; it is invisible at 96 DPI and reported as cardInsetPx.
            var content = new System.Windows.Controls.Border
            {
                Margin = new Thickness(DemoThickness + DemoCardInsetPx),
                Background = new System.Windows.Media.SolidColorBrush(
                    (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(DemoContentFill)),
                Child = new System.Windows.Controls.TextBlock
                {
                    Text = "选中的文字：这段文本被光晕包住",
                    Margin = new Thickness(10, 0, 10, 0),
                    VerticalAlignment = VerticalAlignment.Center,
                    TextWrapping = TextWrapping.Wrap,
                    Foreground = System.Windows.Media.Brushes.White,
                    FontSize = 13,
                },
            };

            var cell = new System.Windows.Controls.StackPanel
            {
                Margin = new Thickness(12, 0, 12, 0),
                HorizontalAlignment = HorizontalAlignment.Center,
            };

            var stage = new System.Windows.Controls.Grid
            {
                Width = result.Width,
                Height = result.Height,
            };

            stage.Children.Add(content);
            stage.Children.Add(new System.Windows.Controls.Image
            {
                Source = bitmap,
                Width = result.Width,
                Height = result.Height,
            });
            cell.Children.Add(stage);

            cell.Children.Add(new System.Windows.Controls.TextBlock
            {
                Text = style.ToString().ToLowerInvariant(),
                Margin = new Thickness(0, 8, 0, 0),
                HorizontalAlignment = HorizontalAlignment.Center,
                Foreground = System.Windows.Media.Brushes.White,
                FontSize = 12,
            });

            columns.Children.Add(cell);
        }

        var width = frames.Count switch
        {
            1 => DemoWidth + 48,
            _ => (DemoWidth * frames.Count) + (24 * frames.Count) + 48,
        };

        var title = frames.Count == 1
            ? "ClipSprite halo demo - " + frames[0].Style.ToString().ToLowerInvariant()
            : "ClipSprite halo demo";

        return new Window
        {
            Title = title,
            Width = width,
            Height = DemoHeight + 96,
            WindowStartupLocation = WindowStartupLocation.CenterScreen,
            ResizeMode = ResizeMode.NoResize,
            // Pixel snapping matters here: without it the 200x120 frame lands on
            // half pixels and every band row is spread over two screen rows, so
            // the row touching the content reads darker than the row outside it.
            UseLayoutRounding = true,
            SnapsToDevicePixels = true,
            Background = new System.Windows.Media.SolidColorBrush(
                System.Windows.Media.Color.FromRgb(0x1E, 0x1F, 0x22)),
            Content = columns,
        };
    }

    private static object RunOverlayDpi()
    {
        var monitors = Monitors.All();
        var rows = new List<object>();
        var crosses = new List<object>();

        foreach (var monitor in monitors)
        {
            var target = InsetTarget(monitor.Bounds);
            using var window = new LayeredOverlayWindow("clipsprite-dpi-probe");
            try
            {
                rows.Add(MeasureOverlay(window, monitor, target, DpiProbeHoldMs));

                // The same window, moved onto another screen: this is the case
                // the defect was reported for - a rectangle measured on one
                // screen and drawn on the other.
                if (monitors.Count > 1)
                {
                    var other = monitors.First(candidate => candidate.Bounds != monitor.Bounds);
                    var movedTarget = InsetTarget(other.Bounds);
                    crosses.Add(new
                    {
                        fromDevice = monitor.DeviceName,
                        toDevice = other.DeviceName,
                        measurement = MeasureOverlay(window, other, movedTarget, DpiProbeHoldMs),
                    });
                }
            }
            finally
            {
                window.Hide();
            }
        }

        return new
        {
            monitorCount = monitors.Count,
            probe = new { width = DpiProbeWidth, height = DpiProbeHeight, insetPx = DpiProbeInsetPx },
            monitors = monitors.Select(monitor => new
            {
                device = monitor.DeviceName,
                left = monitor.Bounds.Left,
                top = monitor.Bounds.Top,
                width = monitor.Bounds.Width,
                height = monitor.Bounds.Height,
                workArea = new
                {
                    left = monitor.WorkArea.Left,
                    top = monitor.WorkArea.Top,
                    width = monitor.WorkArea.Width,
                    height = monitor.WorkArea.Height,
                },
                dpi = monitor.Dpi,
                isPrimary = monitor.IsPrimary,
            }),
            measurements = rows,
            crossScreen = crosses,
        };
    }

    /// <summary>
    /// Shows <paramref name="window"/> at <paramref name="target"/> and reports
    /// the rectangle the window system actually kept.
    /// </summary>
    private static object MeasureOverlay(
        LayeredOverlayWindow window,
        MonitorDescription monitor,
        PhysicalRect target,
        int holdMs)
    {
        var frame = new byte[DpiProbeWidth * DpiProbeHeight * 4];
        for (var index = 0; index < frame.Length; index += 4)
        {
            // Premultiplied BGRA: a solid, fully opaque blue-white card, so a
            // screenshot of the screen shows exactly the rectangle measured here.
            frame[index] = 0xC0;
            frame[index + 1] = 0x90;
            frame[index + 2] = 0xFF;
            frame[index + 3] = 0xFF;
        }

        window.Show(target, frame, DpiProbeWidth, DpiProbeHeight);

        var measured = GetWindowRect(window.Handle, out var rect);
        var actual = measured
            ? new PhysicalRect(rect.Left, rect.Top, rect.Right - rect.Left, rect.Bottom - rect.Top)
            : default;

        // Leave it on screen long enough for the driver script to take a
        // screenshot; the layered window is composited without a message pump.
        // (Named marker: the C3 gate's exception list points at exactly these
        // call sites.)
        BlockUiThreadForDiagnostics(holdMs);

        return new
        {
            screen = monitor.DeviceName,
            screenDpi = monitor.Dpi,
            windowDpi = OverlayTargets.WindowDpi(window.Handle),
            targetDpi = window.TargetDpi,
            target = RectOf(target),
            actual = RectOf(actual),
            measured,
            deltas = measured
                ? new
                {
                    left = actual.Left - target.Left,
                    top = actual.Top - target.Top,
                    right = (actual.Left + actual.Width) - (target.Left + target.Width),
                    bottom = (actual.Top + actual.Height) - (target.Top + target.Height),
                }
                : null,
            maxDeltaPx = measured
                ? Math.Max(
                    Math.Max(Math.Abs(actual.Left - target.Left), Math.Abs(actual.Top - target.Top)),
                    Math.Max(
                        Math.Abs((actual.Left + actual.Width) - (target.Left + target.Width)),
                        Math.Abs((actual.Top + actual.Height) - (target.Top + target.Height))))
                : -1,
        };
    }

    private static PhysicalRect InsetTarget(PhysicalRect bounds)
        => new(
            bounds.Left + DpiProbeInsetPx,
            bounds.Top + DpiProbeInsetPx,
            DpiProbeWidth,
            DpiProbeHeight);

    private static object RectOf(PhysicalRect rect)
        => new { left = rect.Left, top = rect.Top, width = rect.Width, height = rect.Height };

    private static void PumpUntilClosed(Window window, TimeSpan timeout)
    {
        var frame = new System.Windows.Threading.DispatcherFrame();
        var timer = new System.Windows.Threading.DispatcherTimer
        {
            Interval = timeout,
        };

        timer.Tick += (_, _) =>
        {
            timer.Stop();
            frame.Continue = false;
        };

        window.Closed += (_, _) =>
        {
            timer.Stop();
            frame.Continue = false;
        };

        timer.Start();
        System.Windows.Threading.Dispatcher.PushFrame(frame);
    }

    /// <summary>
    /// Loads the settings a real start would see, so an old <c>config.json</c>
    /// without <c>haloColorHistory</c> is exercised through the same
    /// normalization the app uses. Never invents a data root: an unreadable
    /// candidate is skipped rather than created.
    /// </summary>
    private static ClipSpriteSettings LoadHaloSettings()
    {
        foreach (var candidate in HaloConfigCandidates())
        {
            try
            {
                if (File.Exists(candidate))
                {
                    return new JsonSettingsStore(candidate).Load();
                }
            }
            catch (IOException)
            {
                // Try the next candidate; a diagnostic must not fail on a lock.
            }
            catch (UnauthorizedAccessException)
            {
            }
        }

        return SettingsDefaults.Current;
    }

    private static IEnumerable<string> HaloConfigCandidates()
    {
        var environment = Environment.GetEnvironmentVariable(BootstrapResolver.EnvironmentVariable);
        if (!string.IsNullOrWhiteSpace(environment))
        {
            var root = DataRootPolicy.Validate(environment);
            if (root.IsValid)
            {
                yield return RuntimePaths.Create(root.NormalizedPath).ConfigPath;
            }
        }

        yield return Path.Combine(AppContext.BaseDirectory, "config.json");
        yield return Path.Combine(Environment.CurrentDirectory, "config.json");
    }

    private static object RunBlobOrphans(string scratch)
    {
        var databasePath = Path.Combine(scratch, "history.db");
        var blobsDirectory = Path.Combine(scratch, "blobs");
        var blobs = new BlobStore(blobsDirectory);
        using var store = new HistoryStore(databasePath, new StorageOptions());

        var written = new List<(long Id, string Relative)>();
        for (var index = 0; index < 3; index++)
        {
            var payload = new byte[] { 0x89, 0x50, 0x4E, 0x47, (byte)index };
            var hash = "orphan" + index.ToString(CultureInfo.InvariantCulture);
            var relative = blobs.Write(payload, hash, "png");
            var id = store.Upsert(new ClipItem(
                0,
                ClipItemKind.Image,
                hash,
                "PNG · 1×1",
                payload.Length,
                relative,
                DateTimeOffset.UtcNow.AddMinutes(index),
                null)).Id;
            written.Add((id, relative));
        }

        var before = CountFiles(blobsDirectory);
        store.Delete(written[0].Id);
        var deleted = blobs.DeleteOrphans(scratch, store.GetReferencedBlobPaths());
        var after = CountFiles(blobsDirectory);

        return new
        {
            before,
            after,
            deleted,
            referenced = store.GetReferencedBlobPaths().Count,
        };
    }

    private static void Seed(HistoryStore store, int count)
        => Seed(store, count, DateTimeOffset.UtcNow);

    /// <summary>Seeds <paramref name="count"/> text rows, one per minute before <paramref name="newest"/>.</summary>
    private static void Seed(HistoryStore store, int count, DateTimeOffset newest)
    {
        for (var index = 0; index < count; index++)
        {
            store.Upsert(new ClipItem(
                0,
                ClipItemKind.Text,
                "seed-" + index.ToString(CultureInfo.InvariantCulture),
                "seed row " + index.ToString(CultureInfo.InvariantCulture),
                12,
                null,
                newest.AddMinutes(-index),
                "seed row " + index.ToString(CultureInfo.InvariantCulture)));
        }
    }

    private static int CountFiles(string directory)
        => Directory.Exists(directory)
            ? Directory.GetFiles(directory, "*", SearchOption.AllDirectories).Length
            : 0;

    /// <summary>
    /// The retention dry run (task M2-4D §3): scans the two roots of the given
    /// data root, computes the plan with the default options and prints it as
    /// JSON. Nothing is deleted: Plan is a pure computation.
    /// </summary>
    /// <param name="argument">The data root to inspect (required).</param>
    private static object RunDiagnosticsRetention(string? argument)
    {
        if (string.IsNullOrWhiteSpace(argument))
        {
            // Task M2-4D-R2 §4: fail closed — no default data root.
            ConsoleBridge.EnsureConsole();
            Console.Error.WriteLine("diagnostics: data-root-required — pass the data root explicitly (--diagnose diagnostics-retention <output> <dataRoot>)");
            throw new DataRootRequiredException();
        }

        var dataRoot = Path.GetFullPath(argument);
        if (!Directory.Exists(dataRoot))
        {
            throw new DirectoryNotFoundException("data root does not exist: " + dataRoot);
        }

        var diagnosticsDirectory = Path.Combine(dataRoot, "diagnostics");
        var logsDirectory = Path.Combine(dataRoot, "logs");
        var options = new DiagnosticsRetentionOptions();
        var inventory = DiagnosticsInventory.Scan(diagnosticsDirectory, logsDirectory);
        var nowUtc = DateTimeOffset.UtcNow;
        var plan = DiagnosticsRetentionPolicy.Plan(inventory, nowUtc, options);

        return new
        {
            dataRoot,
            options = new
            {
                options.Enabled,
                options.DumpMaxAgeDays,
                options.DumpMaxCount,
                options.LogMaxAgeDays,
                options.LogMaxCount,
            },
            scannedAtUtc = nowUtc.ToString("O", CultureInfo.InvariantCulture),
            counts = new
            {
                dumps = inventory.Count(i => i.Kind == DiagnosticsFileKind.CrashDump),
                logs = inventory.Count(i => i.Kind == DiagnosticsFileKind.Log),
                other = inventory.Count(i => i.Kind == DiagnosticsFileKind.Other),
            },
            plan = plan.Select(d => new
            {
                d.FullPath,
                kind = d.Kind.ToString(),
                reason = d.Reason.ToString(),
                bytes = inventory.FirstOrDefault(i => string.Equals(
                    i.FullPath, d.FullPath, StringComparison.OrdinalIgnoreCase)).Bytes,
            }),
            planCount = plan.Count,
            wouldDeleteNothing = true,
        };
    }

    // ---------------------------------------------------------------------
    // S1 overlay-bounds diagnostic
    // ---------------------------------------------------------------------

    [DllImport("user32.dll", EntryPoint = "FindWindowW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr FindWindowTray(string className, string? windowName);

    /// <summary>
    /// S1: measure the requested (padded) overlay against the real work area
    /// and taskbar for the four placement shapes. Pure measurement: reads the
    /// config for the real halo pad but writes nothing to the data root.
    /// </summary>
    private static object RunOverlayBounds(string? argument)
    {
        if (string.IsNullOrWhiteSpace(argument))
        {
            ConsoleBridge.EnsureConsole();
            Console.Error.WriteLine("diagnose: data-root-required — pass the data root explicitly (--diagnose overlay-bounds <output> <dataRoot>)");
            throw new DataRootRequiredException();
        }

        var dataRoot = Path.GetFullPath(argument);
        var spread = 28;
        var thickness = 14;
        var configPath = Path.Combine(dataRoot, "config.json");
        if (File.Exists(configPath))
        {
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(configPath));
                if (doc.RootElement.TryGetProperty("feedback", out var fb))
                {
                    if (fb.TryGetProperty("haloSpreadPx", out var s) && s.TryGetInt32(out var sv)) spread = sv;
                    if (fb.TryGetProperty("haloThicknessPx", out var t) && t.TryGetInt32(out var tv)) thickness = tv;
                }
            }
            catch (JsonException)
            {
                // A malformed config must not fail the measurement; use defaults.
            }
        }

        var pad = HaloProfile.Pad(spread, thickness);

        // The owner's maximized-window shape from §2 of the task book.
        var windowRect = new PhysicalRect(-8, -8, 1928, 1040);
        var monitor = Monitors.At(0, 0);
        var workArea = monitor.WorkArea.IsEmpty ? new PhysicalRect(0, 0, 1920, 1032) : monitor.WorkArea;
        var monitorBounds = monitor.Bounds.IsEmpty ? new PhysicalRect(0, 0, 1920, 1080) : monitor.Bounds;

        // Taskbar rectangle from the real desktop; "unknown" must never become false.
        var tray = FindWindowTray("Shell_TrayWnd", null);
        string taskbarState;
        Rect trayRect = default;
        if (tray == IntPtr.Zero || !GetWindowRect(tray, out trayRect))
        {
            taskbarState = "taskbar-unknown";
        }
        else
        {
            taskbarState = "known";
        }
        var taskbar = new PhysicalRect(
            trayRect.Left, trayRect.Top,
            trayRect.Right - trayRect.Left, trayRect.Bottom - trayRect.Top);

        var cases = new List<object>();
        void Add(string name, PhysicalRect requested)
        {
            var clamped = FeedbackWindowBoundsPolicy.Clamp(requested, workArea);
            var bounds = clamped.IsClampedAway ? new PhysicalRect(0, 0, 0, 0) : clamped.Bounds;
            cases.Add(new
            {
                name,
                requested,
                clamped = bounds,
                clampedAway = clamped.IsClampedAway,
                intersectsTaskbar = string.Equals(taskbarState, "known", StringComparison.Ordinal)
                    ? FeedbackWindowBoundsPolicy.Intersects(bounds, taskbar)
                    : (object)"taskbar-unknown",
                coversMonitor = bounds.Left <= monitorBounds.Left
                    && bounds.Top <= monitorBounds.Top
                    && bounds.Right >= monitorBounds.Right
                    && bounds.Bottom >= monitorBounds.Bottom,
                withinWorkArea = FeedbackWindowBoundsPolicy.IsWithin(bounds, workArea),
            });
        }

        var fullRequested = new PhysicalRect(
            windowRect.Left - pad, windowRect.Top - pad,
            windowRect.Width + (2 * pad), windowRect.Height + (2 * pad));

        // Four shapes: selection (a small rect inside the work area), window
        // with all four edges, window with top+left only, and the maximized
        // window that originally overflowed the monitor.
        Add("selection", new PhysicalRect(300, 200, 240, 360));
        Add("window-all", fullRequested);
        Add("window-top-left", new PhysicalRect(
            windowRect.Left - pad, windowRect.Top - pad,
            windowRect.Width + pad, windowRect.Height + pad));
        Add("window-maximized-overflow", fullRequested);

        return new
        {
            dataRoot,
            haloPadPx = pad,
            spread,
            thickness,
            taskbarState,
            taskbar = string.Equals(taskbarState, "known", StringComparison.Ordinal) ? taskbar : (object?)null,
            monitor = monitorBounds,
            workArea,
            cases,
        };
    }

    // ---------------------------------------------------------------------
    // S7 tray-highlight generator
    // ---------------------------------------------------------------------

    private static readonly int[] HighlightSizes = [16, 20, 24, 32];

    /// <summary>
    /// S7 / R2 B-02 / amendment 1: builds the tray highlight icon from the
    /// embedded logo in the requested accent colour. The drawing lives in
    /// <see cref="ClipSprite.Sprites.Render.TrayHighlightIcon"/> so the
    /// run-time cache and this diagnostic cannot drift apart.
    /// </summary>
    private static object RunTrayHighlight(string outputPath, uint accentArgb, string accentSource)
    {
        var directory = Path.GetDirectoryName(Path.GetFullPath(outputPath))
            ?? AppContext.BaseDirectory;
        Directory.CreateDirectory(directory);
        var prefix = Path.GetFileNameWithoutExtension(outputPath);

        var logo = Feedback.StartupAnimationPlayer.LoadLogoPng();
        var icoBytes = ClipSprite.Sprites.Render.TrayHighlightIcon.Create(logo, accentArgb, HighlightSizes);
        if (icoBytes.Length == 0)
        {
            throw new InvalidOperationException("tray-highlight: the icon generator produced no bytes");
        }

        var icoPath = Path.Combine(directory, prefix + ".ico");
        File.WriteAllBytes(icoPath, icoBytes);

        return new
        {
            accentArgb = "#" + (accentArgb & 0xFFFFFF).ToString("X6", CultureInfo.InvariantCulture),
            accentSource,
            sizes = HighlightSizes,
            logoByteSize = logo.Length,
            ico = new
            {
                path = icoPath,
                byteSize = icoBytes.Length,
                sha256 = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(icoBytes)).ToLowerInvariant(),
                entryCount = HighlightSizes.Length,
            },
        };
    }

    // ---------------------------------------------------------------------
    // S8 startup-animation diagnostic
    // ---------------------------------------------------------------------

    private static object RunStartupAnimation(string outputPath, string? argument, IReadOnlyList<string>? extraArguments)
    {
        // Arguments: [particles|fade] [#RRGGBB]. ExtraArguments[0] is the same
        // first value the parser already put in `argument`.
        var kind = argument;
        string? accentHex = null;
        if (extraArguments is { Count: > 1 })
        {
            accentHex = extraArguments[1];
        }

        var plan = string.Equals(kind, "fade", StringComparison.OrdinalIgnoreCase)
            ? ClipSprite.Sprites.Motion.StartupAnimationPlan.Fade
            : ClipSprite.Sprites.Motion.StartupAnimationPlan.Particles;

        var accentSource = "default";
        var accent = ClipSprite.Sprites.Render.StartupParticleRenderer.DefaultAccentArgb;
        if (!string.IsNullOrWhiteSpace(accentHex) && TryParseAccent(accentHex, out var parsed))
        {
            accent = parsed;
            accentSource = "argument";
        }

        const int width = 240;
        const int height = 240;
        var logo = Feedback.StartupAnimationPlayer.LoadLogoPng();

        // Landing target: the live tray icon when the shell knows it, else the
        // work-area corner. Same helper the run-time player uses.
        PhysicalRect? trayTarget = null;
        if (ClipSprite.Shell.Tray.ShellNotifyIconTray.TryGetIconRectFromShell(out var trayRect))
        {
            trayTarget = trayRect;
        }

        var hasBounds = Feedback.StartupAnimationPlayer.TryResolveBounds(out var bounds, out var monitor);
        var (exitX, exitY) = Feedback.StartupAnimationPlayer.ExitOffset(
            bounds,
            trayTarget,
            Feedback.StartupAnimationPlayer.WorkArea());

        var seconds = plan.DurationMs / 1000.0;
        var frames = new List<object>();
        var shas = new List<string>();
        var index = 0;

        foreach (var tSec in plan.FrameTimesSeconds)
        {
            var normalized = tSec <= 0 ? 0.0 : tSec >= seconds ? 1.0 : tSec / seconds;
            var particles = ClipSprite.Sprites.Motion.StartupParticleSampler.Sample(plan.Seed, normalized, plan.ReduceMotion);
            var travel = ClipSprite.Sprites.Render.StartupFrameComposer.StateAt(normalized, exitX, exitY);
            var (pixels, stats) = ClipSprite.Sprites.Render.StartupFrameComposer.ComposeDetailed(
                logo, particles, width, height, accent, normalized);
            var png = outputPath + "." + index.ToString(CultureInfo.InvariantCulture) + ".png";
            WriteBgraPng(png, width, height, pixels);
            var bytes = File.ReadAllBytes(png);
            var sha = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes)).ToLowerInvariant();
            shas.Add(sha);
            frames.Add(new
            {
                tSec,
                png,
                byteSize = bytes.Length,
                sha256 = sha,
                hasInk = ClipSprite.Sprites.Motion.StartupParticleSampler.HasInk(particles)
                         || stats.LogoPixels > 0 || stats.RingPixels > 0,
                logoPixels = stats.LogoPixels,
                particlePixels = stats.ParticlePixels,
                ringPixels = stats.RingPixels,
                logoBoundingBox = new
                {
                    left = stats.LogoLeft,
                    top = stats.LogoTop,
                    width = stats.LogoWidth,
                    height = stats.LogoHeight,
                },
                travelX = (int)Math.Round(travel.OffsetX, MidpointRounding.AwayFromZero),
                travelY = (int)Math.Round(travel.OffsetY, MidpointRounding.AwayFromZero),
            });
            index++;
        }

        // Amendment 1 §2.6 acceptance samples at normalised times that are not
        // on the plan's frame grid; they are reported separately so the five
        // documented frames keep their meaning.
        var acceptanceFrames = new List<object>();
        foreach (var normalized in new[] { 0.30, 0.50, 0.70, 0.95 })
        {
            var particles = ClipSprite.Sprites.Motion.StartupParticleSampler.Sample(plan.Seed, normalized, plan.ReduceMotion);
            var travel = ClipSprite.Sprites.Render.StartupFrameComposer.StateAt(normalized, exitX, exitY);
            var (pixels, stats) = ClipSprite.Sprites.Render.StartupFrameComposer.ComposeDetailed(
                logo, particles, width, height, accent, normalized);
            var png = outputPath + ".acc." + normalized.ToString("0.00", CultureInfo.InvariantCulture) + ".png";
            WriteBgraPng(png, width, height, pixels);
            acceptanceFrames.Add(new
            {
                t = normalized,
                png,
                sha256 = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(png))).ToLowerInvariant(),
                hasInk = stats.LogoPixels > 0 || stats.ParticlePixels > 0 || stats.RingPixels > 0,
                logoPixels = stats.LogoPixels,
                particlePixels = stats.ParticlePixels,
                ringPixels = stats.RingPixels,
                logoBoundingBox = new
                {
                    left = stats.LogoLeft,
                    top = stats.LogoTop,
                    width = stats.LogoWidth,
                    height = stats.LogoHeight,
                },
                travelX = (int)Math.Round(travel.OffsetX, MidpointRounding.AwayFromZero),
                travelY = (int)Math.Round(travel.OffsetY, MidpointRounding.AwayFromZero),
            });
        }

        var combinedSha = Convert.ToHexString(
            System.Security.Cryptography.SHA256.HashData(
                System.Text.Encoding.UTF8.GetBytes(string.Concat(shas)))).ToLowerInvariant();

        // R2 B-01: the run-time geometry has to be in the report, not just the
        // pixels — the audit compares these numbers with the code's clamp.
        return new
        {
            plan = plan.ReduceMotion ? "fade" : "particles",
            accentArgb = "#" + (accent & 0xFFFFFF).ToString("X6", CultureInfo.InvariantCulture),
            accentSource,
            totalDurationMs = plan.DurationMs,
            seed = plan.Seed,
            particleCount = plan.ParticleCount,
            frameCount = frames.Count,
            activatedForeground = plan.ActivatesForeground,
            activatesForeground = plan.ActivatesForeground,
            windowRect = hasBounds
                ? new { left = bounds.Left, top = bounds.Top, width = bounds.Width, height = bounds.Height }
                : null,
            monitor = hasBounds ? monitor.DeviceName : null,
            dpi = hasBounds ? (uint?)monitor.Dpi : null,
            trayTarget = new
            {
                source = Feedback.StartupAnimationPlayer.ExitTargetSource(trayTarget),
                rect = trayTarget is { } rect
                    ? new { left = rect.Left, top = rect.Top, width = rect.Width, height = rect.Height }
                    : (object?)null,
            },
            // The travel is applied by moving the overlay window, so the frames
            // below stay centred in the 240x240 canvas and this pair says how
            // far the window itself goes by t = 1.00.
            exitOffset = new { x = (int)Math.Round(exitX, MidpointRounding.AwayFromZero), y = (int)Math.Round(exitY, MidpointRounding.AwayFromZero) },
            frames,
            acceptanceFrames,
            combinedSha256 = combinedSha,
        };
    }

    /// <summary>The accent an argument names, or the shared default.</summary>
    private static (uint Accent, string Source) ResolveAccent(IReadOnlyList<string>? extraArguments, int index)
    {
        if (extraArguments is not null && extraArguments.Count > index &&
            TryParseAccent(extraArguments[index], out var parsed))
        {
            return (parsed, "argument");
        }

        return (ClipSprite.Sprites.Render.StartupParticleRenderer.DefaultAccentArgb, "default");
    }

    /// <summary>Parses "#RRGGBB" (a leading '#' is optional) into 0xAARRGGBB.</summary>
    private static bool TryParseAccent(string text, out uint argb)
    {
        var hex = text.Trim();
        if (hex.StartsWith('#'))
        {
            hex = hex[1..];
        }

        if (hex.Length == 6 && uint.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var rgb))
        {
            argb = 0xFF000000u | rgb;
            return true;
        }

        argb = 0;
        return false;
    }

    private static void WriteBgraPng(string path, int width, int height, byte[] pixels)
    {
        var bitmap = new System.Windows.Media.Imaging.WriteableBitmap(
            width, height, 96, 96, System.Windows.Media.PixelFormats.Bgra32, null);
        bitmap.WritePixels(new Int32Rect(0, 0, width, height), pixels, width * 4, 0);
        var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
        encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
        using var stream = File.Create(path);
        encoder.Save(stream);
    }

    // ---------------------------------------------------------------------
    // S6 settings-help diagnostic
    // ---------------------------------------------------------------------

    private static object RunSettingsHelp()
    {
        var rows = SettingsHelpCatalog.Rows
            .Select(row => new
            {
                id = row.Id,
                title = row.Title,
                helpLength = row.Help.Length,
                helpText = row.Help,
            })
            .ToList();

        return new
        {
            rowCount = rows.Count,
            minimumHelpLength = SettingsHelpCatalog.MinimumHelpLength,
            shortestHelpLength = rows.Count == 0 ? 0 : rows.Min(r => r.helpLength),
            allMeetMinimum = rows.All(r => r.helpLength >= SettingsHelpCatalog.MinimumHelpLength),
            distinctIds = rows.Select(r => r.id).Distinct(StringComparer.Ordinal).Count(),
            pages = SettingsHelpCatalog.PageNotes
                .Select(kv => new { title = kv.Key, note = kv.Value, noteLength = kv.Value.Length })
                .ToList(),
            rows,
        };
    }

    // ---------------------------------------------------------------------
    // S5 preview-halo diagnostic
    // ---------------------------------------------------------------------

    private const int PreviewCanvasWidth = 420;
    private const int PreviewCanvasHeight = 300;
    private const int PreviewAnchorX = 80;
    private const int PreviewAnchorY = 80;
    private const int PreviewAnchorWidth = 260;
    private const int PreviewAnchorHeight = 140;
    private const int PreviewAnchorDepthPx = 14;

    /// <summary>
    /// S5: render one preview halo frame, write a PNG next to the JSON output,
    /// and report edge-pixel assertions. Argument = "anchorMode|edges".
    /// </summary>
    private static object RunPreviewHalo(string outputPath, string? argument)
    {
        if (string.IsNullOrWhiteSpace(argument))
        {
            ConsoleBridge.EnsureConsole();
            Console.Error.WriteLine("diagnose: preview-halo needs an argument 'window|top,left' or 'selection|all'");
            throw new DataRootRequiredException();
        }

        var parts = argument.Split('|', 2);
        var anchorMode = parts[0].Trim();
        var edgesText = parts.Length > 1 ? parts[1].Trim() : "all";
        var isWindow = string.Equals(anchorMode, "window", StringComparison.OrdinalIgnoreCase);
        var edges = HaloEdgeText.Parse(edgesText);

        // Preview anchor: the real 260x140 window-shaped rectangle, centred in
        // the diagnostic canvas so the outward bands are all inside the frame.
        var anchor = new PixelRect(
            PreviewAnchorX, PreviewAnchorY, PreviewAnchorWidth, PreviewAnchorHeight);

        // Window-scoped previews draw the same bands the product draws: inside
        // the window rectangle, one per selected edge, each the full length of
        // its edge (task M2-4H H-5). The old outward geometry is gone.
        List<HaloBandRect>? bands = isWindow
            ? new[]
                {
                    HaloEdgeMask.Top, HaloEdgeMask.Bottom, HaloEdgeMask.Left, HaloEdgeMask.Right,
                }
                .Where(edge => HaloBandGeometry.Normalize(edges).HasFlag(edge))
                .SelectMany(edge => HaloBandGeometry.Build(anchor, edge, PreviewAnchorDepthPx)
                    .Select(rect => new HaloBandRect(rect, edge)))
                .ToList()
            : null;

        var request = new OverlayFrameRequest(
            PreviewCanvasWidth,
            PreviewCanvasHeight,
            new SkiaSharp.SKRectI(anchor.Left, anchor.Top, anchor.Right, anchor.Bottom),
            new HaloOptions(
                true,
                AccentPalette.Default,
                PreviewAnchorDepthPx,
                12,
                Opacity: 1.0,
                HaloStyleKind.Soft,
                SpreadPx: 12,
                IntensityPercent: 55,
                Gradient: null),
            Sprite: null,
            new SpriteRenderOptions(48, 1.0, PreserveAspectRatio: true),
            ElapsedMs: 0,
            Opacity: 1.0,
            Scale: 1.0,
            OffsetYPx: 0.0,
            HaloBands: bands);

        var result = new SkiaSpriteRenderer().ComposeOverlayFrame(request);
        var pixels = result.BgraPremultiplied;
        var w = result.Width;

        int AlphaAt(int x, int y) => pixels[((y * w) + x) * 4 + 3];
        bool HasInkInStrip(int x0, int y0, int xCount, int yCount)
        {
            for (var yy = y0; yy < y0 + yCount; yy++)
            {
                for (var xx = x0; xx < x0 + xCount; xx++)
                {
                    if (AlphaAt(xx, yy) > 0) return true;
                }
            }

            return false;
        }

        // Anchor occupies x 80..340, y 80..220. Window bands sit just OUTSIDE
        // it, one band-depth thick; no fill is painted inside the rectangle.
        bool topInk, bottomInk, leftInk, rightInk;
        if (isWindow)
        {
            topInk = HasInkInStrip(80, 66, 260, 14);
            bottomInk = HasInkInStrip(80, 220, 260, 14);
            leftInk = HasInkInStrip(66, 94, 14, 112);
            rightInk = HasInkInStrip(340, 94, 14, 112);
        }
        else
        {
            topInk = HasInkInStrip(80, 72, 260, 6);
            bottomInk = HasInkInStrip(80, 222, 260, 6);
            leftInk = HasInkInStrip(72, 80, 6, 140);
            rightInk = HasInkInStrip(342, 80, 6, 140);
        }

        var pngPath = outputPath + ".png";
        var bitmap = new System.Windows.Media.Imaging.WriteableBitmap(
            w, result.Height, 96, 96, System.Windows.Media.PixelFormats.Bgra32, null);
        bitmap.WritePixels(new Int32Rect(0, 0, w, result.Height), pixels, w * 4, 0);
        var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
        encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
        using (var stream = File.Create(pngPath))
        {
            encoder.Save(stream);
        }

        var assertionPassed = isWindow
            ? edges switch
            {
                HaloEdgeMask.Top | HaloEdgeMask.Left => topInk && leftInk && !bottomInk && !rightInk,
                HaloEdgeMask.All => topInk && leftInk && bottomInk && rightInk,
                _ => topInk || leftInk || bottomInk || rightInk,
            }
            : topInk && bottomInk && leftInk && rightInk;
        var assertions = new
        {
            topHasInk = topInk,
            bottomHasInk = bottomInk,
            leftHasInk = leftInk,
            rightHasInk = rightInk,
            bottomOuter8Zero = isWindow && !bottomInk,
            rightOuter8Zero = isWindow && !rightInk,
            passed = assertionPassed,
        };

        return new
        {
            anchorMode,
            edges = HaloEdgeText.Format(edges),
            png = pngPath,
            pngBytes = new FileInfo(pngPath).Length,
            assertions,
        };
    }

    // ---------------------------------------------------------------------
    // H-5 preview parity
    // ---------------------------------------------------------------------

    /// <summary>
    /// H-5: one alpha reading per pixel of distance, for the settings sample and
    /// for the frame the real overlay composes from the same settings.
    /// </summary>
    /// <remarks>
    /// The two frames cannot be overlaid directly — the sample draws around the
    /// 136x18 line in a 360x200 canvas, the real overlay around a 180x24
    /// selection in a work-area-sized one — so the comparison walks outward from
    /// each anchor's left edge at the anchor's vertical midpoint. Every reading
    /// is recorded, not just the verdict: a failure has to say which pixel and by
    /// how much.
    /// </remarks>
    private static object RunPreviewParity()
    {
        var styleIds = new[] { "soft", "inner", "solid" };
        var renderer = new SkiaSpriteRenderer();
        var styles = new List<object>();
        var worst = 0;
        var allPassed = true;

        foreach (var styleId in styleIds)
        {
            var feedback = new FeedbackSettings(
                HaloAnchor: "selection",
                HaloEnabled: true,
                SpriteEnabled: false,
                HaloStyleId: styleId,
                HaloIntensityPercent: 55,
                HaloSpreadPx: 24,
                HaloThicknessPx: 24,
                TotalDurationMs: 1200,
                HaloColorArgb: 0xFFFF7A59);

            var preview = new FeedbackPreview { Mode = FeedbackPreviewMode.Halo };
            preview.Update(feedback);
            if (!preview.TryGetFrame(out var sample, out var sampleWidth, out var sampleHeight))
            {
                styles.Add(new { style = styleId, error = preview.LastFrameError ?? "no-frame", passed = false });
                allPassed = false;
                continue;
            }

            var placement = ClipSprite.App.Feedback.FeedbackHost.ResolveRealPlacement(
                feedback,
                new ClipSprite.Platform.Windows.Uia.SelectionProbeResult(
                    true, 300, 400, 180, 24, "uia-textpattern", 0, null),
                new PhysicalRect(900, 600, 16, 16),
                new PhysicalRect(0, 0, 1920, 1080),
                new PhysicalRect(0, 0, 1920, 1032),
                null,
                null);

            var request = ClipSprite.App.Feedback.FeedbackFrameComposer.ComposeHalo(
                new ClipSprite.App.Feedback.FeedbackFrameComposer.HaloInput(
                    feedback,
                    placement,
                    placement.ContentAnchor,
                    placement.Bounds,
                    ElapsedMs: 0,
                    DurationMs: feedback.TotalDurationMs,
                    ShowHalo: true,
                    new ClipSprite.Sprites.Motion.MotionFrame(1.0, 1.0, 0.0)));

            var real = renderer.ComposeOverlayFrame(request!);
            var realAnchor = ClipSprite.App.Feedback.FeedbackFrameComposer.ToLocal(
                placement.ContentAnchor, placement.Bounds);
            var sampleAnchor = FeedbackPreview.HaloSelection;

            var readings = new List<object>();
            var maxDiff = 0;
            for (var distance = 0; distance < 24; distance++)
            {
                var sampleX = sampleAnchor.Left - 1 - distance;
                var sampleY = sampleAnchor.Top + (sampleAnchor.Height / 2);
                var realX = realAnchor.Left - 1 - distance;
                var realY = realAnchor.Top + (realAnchor.Height / 2);

                var sampleAlpha = sample[(((sampleY * sampleWidth) + sampleX) * 4) + 3];
                var realAlpha = real.Height > realY && real.Width > realX
                    ? real.BgraPremultiplied[(((realY * real.Width) + realX) * 4) + 3]
                    : 0;
                var diff = Math.Abs(sampleAlpha - realAlpha);
                if (diff > maxDiff) { maxDiff = diff; }

                readings.Add(new { distance, sample = (int)sampleAlpha, real = (int)realAlpha, diff });
            }

            if (maxDiff > worst) { worst = maxDiff; }
            var passed = maxDiff <= 2;
            allPassed &= passed;

            styles.Add(new
            {
                style = styleId,
                sampleSize = new { width = sampleWidth, height = sampleHeight },
                realSize = new { width = real.Width, height = real.Height },
                sampleAnchor = new { left = sampleAnchor.Left, top = sampleAnchor.Top, width = sampleAnchor.Width, height = sampleAnchor.Height },
                realAnchor = new { left = realAnchor.Left, top = realAnchor.Top, width = realAnchor.Width, height = realAnchor.Height },
                maxDiff,
                passed,
                readings,
            });
        }

        return new
        {
            tolerance = 2,
            worstDiff = worst,
            passed = allPassed,
            sampledAt = DateTime.Now.ToString("o", CultureInfo.InvariantCulture),
            styles,
        };
    }

    // ---------------------------------------------------------------------
    // S3 hotkey diagnostic
    // ---------------------------------------------------------------------

    /// <summary>
    /// S3: report the configured hot-key combination and whether it parses to
    /// a registerable spec. Reads config from the given data root (read-only).
    /// Live registration state is owned by the tray thread and not queryable
    /// cross-process, so "registered" here means "enabled and valid in config".
    /// </summary>
    private static object RunHotKeyDiagnostic(string? argument)
    {
        if (string.IsNullOrWhiteSpace(argument))
        {
            ConsoleBridge.EnsureConsole();
            Console.Error.WriteLine("diagnose: data-root-required — pass the data root explicitly (--diagnose hotkey <output> <dataRoot>)");
            throw new DataRootRequiredException();
        }

        var dataRoot = Path.GetFullPath(argument);
        var combination = SettingsDefaults.DefaultHotKey;
        var configPath = Path.Combine(dataRoot, "config.json");
        if (File.Exists(configPath))
        {
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(configPath));
                if (doc.RootElement.TryGetProperty("app", out var app)
                    && app.TryGetProperty("hotKey", out var hk)
                    && hk.ValueKind == JsonValueKind.String)
                {
                    combination = hk.GetString() ?? combination;
                }
            }
            catch (JsonException)
            {
                // malformed config -> report the default, do not fail the probe
            }
        }

        var (ok, spec, reason) = ClipSprite.Shell.Settings.HotKeyText.Parse(combination);
        var enabled = !string.IsNullOrWhiteSpace(combination);
        return new
        {
            registered = enabled && ok,
            combination,
            combinationCanonical = ok ? ClipSprite.Shell.Settings.HotKeyText.Format(spec) : string.Empty,
            enabled,
            valid = ok,
            errorCode = ok ? 0 : 1,
            reason,
            dataRoot,
        };
    }

    // ---------------------------------------------------------------------
    // S2 tray-icon diagnostic
    // ---------------------------------------------------------------------

    [DllImport("shell32.dll", EntryPoint = "Shell_NotifyIconGetRect")]
    private static extern int Shell_NotifyIconGetRect(ref NotifyIconIdentifier identifier, out Rect rect);

    [StructLayout(LayoutKind.Sequential)]
    private struct NotifyIconIdentifier
    {
        public nuint cbSize;
        public IntPtr hWnd;
        public uint uID;
        public Guid guidItem;
    }

    /// <summary>
    /// S2: query the running instance's tray icon from this separate diagnostic
    /// process. Finds the tray window by its public class name, then asks the
    /// shell for the icon rectangle. Never creates or mutates an icon here.
    /// </summary>
    private static object RunTrayIcon()
    {
        var trayHwnd = FindWindowTray(ShellNotifyIconTray.WindowClassName, null);
        var windowFound = trayHwnd != IntPtr.Zero;
        int hresult;
        Rect rect = default;
        if (!windowFound)
        {
            hresult = unchecked((int)0x80004005); // E_FAIL — no tray window
        }
        else
        {
            var id = new NotifyIconIdentifier
            {
                cbSize = (nuint)Marshal.SizeOf<NotifyIconIdentifier>(),
                hWnd = trayHwnd,
                uID = ShellNotifyIconTray.IconId,
                guidItem = Guid.Empty,
            };
            hresult = Shell_NotifyIconGetRect(ref id, out rect);
        }

        var registered = windowFound && hresult >= 0;
        return new
        {
            registered,
            windowFound,
            hresult,
            hresultHex = "0x" + hresult.ToString("X8", CultureInfo.InvariantCulture),
            rect = registered
                ? new { left = rect.Left, top = rect.Top, width = rect.Right - rect.Left, height = rect.Bottom - rect.Top }
                : (object?)null,
            sampledAt = DateTime.Now.ToString("o", CultureInfo.InvariantCulture),
        };
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(IntPtr hWnd, out Rect rect);
}

/// <summary>
/// Task M2-4D-R2 §4: a diagnostic that needs a data root got none. A usage
/// error (exit code 2), not a measurement failure — the old fallback pointed
/// a bare run's writes at the C-drive Temp directory.
/// </summary>
public sealed class DataRootRequiredException : Exception
{
    public DataRootRequiredException()
        : base("data-root-required: pass the data root explicitly as the diagnostic's argument")
    {
    }
}
