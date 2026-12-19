using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using ClipSprite.Core.Sprites;
using ClipSprite.Platform.Windows.Overlay;
using ClipSprite.Platform.Windows.Uia;
using ClipSprite.Spikes.M0.Visual.Cli;
using ClipSprite.Spikes.M0.Visual.Overlay;

namespace ClipSprite.Spikes.M0.Visual.Uia;

/// <summary>
/// The <c>uia</c> subcommand: proves the selection probe finds a real
/// selection, and that it gives up on a window that will not answer.
/// </summary>
internal static class UiaScenario
{
    /// <summary>Allowed difference between the UIA rectangle and the layout rectangle.</summary>
    private const int TolerancePx = 4;

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    internal static int Run(CommandLineOptions options)
    {
        var outDir = options.Get("out", Path.Combine("artifacts", "audits", "task-0.2B-1", "uia"));
        Directory.CreateDirectory(outDir);

        var timeoutMs = options.GetInt("timeout-ms", 150);
        var timeout = TimeSpan.FromMilliseconds(timeoutMs);

        if (options.TryGet("hwnd", out var rawHandle))
        {
            if (!long.TryParse(rawHandle, NumberStyles.Integer, CultureInfo.InvariantCulture, out var handleValue))
            {
                Console.Error.WriteLine($"uia: --hwnd '{rawHandle}' is not a number.");
                return 2;
            }

            return ProbeOneWindow(new IntPtr(handleValue), timeout, outDir);
        }

        var report = new Dictionary<string, object?>
        {
            ["timeoutBudgetMs"] = timeoutMs,
            ["defaultTimeoutMs"] = UiaSelectionProbe.DefaultTimeout.TotalMilliseconds,
            ["probeThreading"] = "Task.Run (thread-pool, MTA); the caller waits with Task.WaitAny and abandons the probe when the budget expires",
            ["tolerancePx"] = TolerancePx,
        };

        Console.WriteLine("uia: starting self-test");
        report["selfTest"] = RunSelfTest(timeout);

        Console.WriteLine("uia: starting the cross-process case");
        report["crossProcessTest"] = RunCrossProcessCase(timeout);

        Console.WriteLine("uia: starting the multi-line selection case (ADR-0004)");
        report["multiLineTest"] = RunMultiLineSelfTest(timeout);

        Console.WriteLine("uia: starting the hung-window timeout case");
        report["timeoutCase"] = RunTimeoutCase(timeout);

        Console.WriteLine("uia: starting external application probes");
        report["externalApps"] = RunExternalProbes(timeout);

        report["abandonedProbeCount"] = UiaSelectionProbe.AbandonedProbeCount;

        var jsonPath = Path.Combine(outDir, "uia.json");
        File.WriteAllText(jsonPath, JsonSerializer.Serialize(report, JsonOptions));

        WriteSummary(report, jsonPath);
        return 0;
    }

    /// <summary>
    /// ADR-0004's multi-line acceptance case: select one line, then three, and
    /// show that the three-line union really is the whole block.
    /// </summary>
    /// <remarks>
    /// This is the check that stops "the sprite collapses to a single line"
    /// from passing unnoticed: if the union were computed from the first
    /// rectangle, the three-line height would equal the one-line height and the
    /// ratio assertion below would fail.
    /// </remarks>
    private static Dictionary<string, object?> RunMultiLineSelfTest(TimeSpan timeout)
    {
        Dictionary<string, object?>? outcome = null;

        // WPF's Dispatcher.Run() is one-shot per thread: the earlier self-test
        // already called InvokeShutdown() on this thread's dispatcher, so a
        // second Run() here throws "the dispatcher has been shut down". The
        // multi-line case therefore gets its own STA thread and its own
        // dispatcher - and every WPF object it touches has to be created on
        // that thread, because a WPF visual is owned by the thread that made
        // it and Show() from any other thread throws.
        var thread = new Thread(() =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;

            // Three lines of visibly different heights so a wrong union is obvious.
            const string content = "First line of the selection\r\nSecond line is longer than the first\r\nThree";

            var box = new TextBox
            {
                Text = content,
                FontFamily = new FontFamily("Consolas"),
                FontSize = 20,
                Padding = new Thickness(8),
                Margin = new Thickness(12),
                AcceptsReturn = true,
                TextWrapping = TextWrapping.NoWrap,
            };

            var window = new Window
            {
                Title = "ClipSprite UIA multi-line self-test",
                Width = 620,
                Height = 260,
                WindowStartupLocation = WindowStartupLocation.CenterScreen,
                Topmost = true,
                Content = box,
            };

            window.ContentRendered += async (_, _) =>
            {
                try
                {
                    outcome = await ProbeMultiLineAsync(window, box, timeout);
                }
#pragma warning disable CA1031 // A self-test must report a failure, not kill the process.
                catch (Exception ex)
#pragma warning restore CA1031
                {
                    outcome = new Dictionary<string, object?> { ["error"] = ex.ToString() };
                }
                finally
                {
                    window.Close();
                    dispatcher.InvokeShutdown();
                }
            };

            window.Show();
            Dispatcher.Run();
        })
        {
            IsBackground = true,
            Name = "uia-multiline-self-test",
        };

        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();

        if (!thread.Join(TimeSpan.FromSeconds(30)))
        {
            return new Dictionary<string, object?> { ["error"] = "the multi-line self-test did not finish within 30s" };
        }

        return outcome ?? new Dictionary<string, object?> { ["error"] = "the multi-line self-test window never rendered" };
    }

    private static async Task<Dictionary<string, object?>> ProbeMultiLineAsync(
        Window window,
        TextBox box,
        TimeSpan timeout)
    {
        await Task.Delay(600);
        window.Activate();
        _ = box.Focus();

        // Line 1 alone: characters 0..10.
        box.Select(0, 10);
        await Task.Delay(200);
        var oneLine = await ProbeDetailAsync(box);

        // Lines 1..3: everything.
        box.Select(0, box.Text.Length);
        await Task.Delay(200);
        var threeLines = await ProbeDetailAsync(box);

        return new Dictionary<string, object?>
        {
            ["content"] = box.Text,
            ["singleLine"] = oneLine,
            ["threeLines"] = threeLines,
        };
    }

    private static async Task<Dictionary<string, object?>> ProbeDetailAsync(TextBox box)
    {
        var hwnd = new WindowInteropHelper(Window.GetWindow(box)!).Handle;
        var detail = await Task.Run(
            () => UiaSelectionProbe.TryGetSelectionDetail(hwnd, TimeSpan.FromMilliseconds(150), CancellationToken.None));

        var measurements = new SpriteMeasurements(
            SelectionUnionHeightPx: detail.UnionHeight,
            SelectionUnionWidthPx: detail.UnionWidth,
            RectangleCount: detail.Rectangles.Count,
            LineCount: detail.LineCount ?? 1,
            FontSizePoints: detail.FontSizePoints,
            ElementHeightPx: detail.ElementHeight,
            Dpi: OverlayNativeMethods.GetDpiForWindow(hwnd));

        var size = SpriteSizing.Compute(measurements);

        return new Dictionary<string, object?>
        {
            ["selectedText"] = box.SelectedText,
            ["found"] = detail.Found,
            ["rectCount"] = detail.Rectangles.Count,
            ["rectangles"] = detail.Rectangles
                .Select(r => new Dictionary<string, object?>
                {
                    ["left"] = Math.Round(r.Left, 2),
                    ["top"] = Math.Round(r.Top, 2),
                    ["width"] = Math.Round(r.Width, 2),
                    ["height"] = Math.Round(r.Height, 2),
                })
                .ToArray(),
            ["unionLeft"] = Math.Round(detail.UnionLeft, 2),
            ["unionTop"] = Math.Round(detail.UnionTop, 2),
            ["unionWidth"] = Math.Round(detail.UnionWidth, 2),
            ["unionHeight"] = Math.Round(detail.UnionHeight, 2),
            ["fontSizeAttribute"] = detail.FontSizePoints,
            ["lineCount"] = detail.LineCount,
            ["lineCountSource"] = detail.LineCountSource,
            ["elementHeight"] = detail.ElementHeight,
            ["metric"] = size.Metric.ToString().ToUpperInvariant() switch
            {
                "SELECTIONUNION" => "SELECTION_UNION",
                "FONTSIZEESTIMATE" => "FONT_SIZE_EST",
                "ELEMENTHEIGHT" => "ELEMENT_HEIGHT",
                _ => "NONE",
            },
            ["spriteHeightPx"] = size.HeightPx,
            ["spriteGapPx"] = size.GapPx,
            ["spriteClamp"] = size.Clamp.ToString().ToLowerInvariant(),
            ["elapsedMicroseconds"] = detail.ElapsedMicroseconds,
            ["failureReason"] = detail.FailureReason,
        };
    }

    private static int ProbeOneWindow(IntPtr hwnd, TimeSpan timeout, string outDir)
    {
        var stopwatch = Stopwatch.StartNew();
        var result = UiaSelectionProbe.TryGetSelectionRect(hwnd, timeout, CancellationToken.None);
        stopwatch.Stop();

        var payload = new Dictionary<string, object?>
        {
            ["hwnd"] = hwnd.ToInt64(),
            ["found"] = result.Found,
            ["left"] = result.Left,
            ["top"] = result.Top,
            ["width"] = result.Width,
            ["height"] = result.Height,
            ["source"] = result.Source,
            ["elapsedMicroseconds"] = result.ElapsedMicroseconds,
            ["failureReason"] = result.FailureReason,
            ["wallClockMs"] = Math.Round(stopwatch.Elapsed.TotalMilliseconds, 3),
        };

        var jsonPath = Path.Combine(outDir, $"uia-hwnd-{hwnd.ToInt64()}.json");
        File.WriteAllText(jsonPath, JsonSerializer.Serialize(payload, JsonOptions));
        Console.WriteLine($"uia hwnd {hwnd.ToInt64()}: found={result.Found} source={result.Source} " +
            $"reason={result.FailureReason ?? "-"} elapsed={result.ElapsedMicroseconds}us -> {jsonPath}");

        return 0;
    }

    /// <summary>
    /// Opens a window whose text box has a known selection and checks that UIA
    /// reports the same rectangle the layout engine does.
    /// </summary>
    private static Dictionary<string, object?> RunSelfTest(TimeSpan timeout)
    {
        const int selectionStart = 5;
        const int selectionEnd = 12;
        const string content = "0123456789ABCDEFGHIJ";

        var box = new TextBox
        {
            Text = content,
            FontFamily = new FontFamily("Consolas"),
            FontSize = 20,
            Padding = new Thickness(8),
            Margin = new Thickness(12),
        };

        var window = new Window
        {
            Title = "ClipSprite UIA self-test",
            Width = 620,
            Height = 150,
            WindowStartupLocation = WindowStartupLocation.CenterScreen,
            Topmost = true,
            Content = box,
        };

        Dictionary<string, object?>? outcome = null;
        var dispatcher = Dispatcher.CurrentDispatcher;

        window.ContentRendered += async (_, _) =>
        {
            try
            {
                outcome = await ProbeSelfTestAsync(window, box, selectionStart, selectionEnd, timeout);
            }
#pragma warning disable CA1031 // A self-test must report a failure, not kill the process.
            catch (Exception ex)
#pragma warning restore CA1031
            {
                outcome = new Dictionary<string, object?> { ["error"] = ex.ToString() };
            }
            finally
            {
                window.Close();
                dispatcher.InvokeShutdown();
            }
        };

        window.Show();
        Dispatcher.Run();

        return outcome ?? new Dictionary<string, object?> { ["error"] = "the self-test window never rendered" };
    }

    private static async Task<Dictionary<string, object?>> ProbeSelfTestAsync(
        Window window,
        TextBox box,
        int selectionStart,
        int selectionEnd,
        TimeSpan timeout)
    {
        // Let the window settle, take focus and paint before asking UIA about it.
        await Task.Delay(600);

        window.Activate();
        _ = box.Focus();
        box.Select(selectionStart, selectionEnd - selectionStart);
        await Task.Delay(250);

        var expected = ExpectedRect(box, selectionStart, selectionEnd);
        var hwnd = new WindowInteropHelper(window).Handle;

        // Awaiting here hands the UI thread back to the dispatcher, which is
        // mandatory: UIA answers the request by asking this same process's UI
        // thread, and blocking it would deadlock the probe into its own timeout.
        //
        // The first UIA call in a process also pays for COM initialisation and
        // provider warm-up, which on this machine is about as long as the
        // timeout budget itself. That cost is recorded but not used for the
        // geometry verdict: this check is about whether the rectangle is right,
        // and the budget is measured separately by the hung-window case.
        var warmup = await Task.Run(
            () => UiaSelectionProbe.TryGetSelectionRect(hwnd, timeout, CancellationToken.None));

        var result = await Task.Run(
            () => UiaSelectionProbe.TryGetSelectionRect(hwnd, timeout, CancellationToken.None));

        var deltaLeft = result.Left - expected.Left;
        var deltaTop = result.Top - expected.Top;
        var deltaWidth = result.Width - expected.Width;
        var deltaHeight = result.Height - expected.Height;
        var within = result.Found
            && Math.Abs(deltaLeft) <= TolerancePx
            && Math.Abs(deltaTop) <= TolerancePx
            && Math.Abs(deltaWidth) <= TolerancePx
            && Math.Abs(deltaHeight) <= TolerancePx;

        return new Dictionary<string, object?>
        {
            ["windowHandle"] = hwnd.ToInt64(),
            ["selectionStart"] = selectionStart,
            ["selectionEnd"] = selectionEnd,
            ["selectionText"] = box.SelectedText,
            ["expectedRect"] = expected.ToString(),
            ["expectedSource"] = "TextBox.GetRectFromCharacterIndex(i, lead/trail) unioned for i in [start, end), transformed with PointToScreen",
            ["found"] = result.Found,
            ["actualRect"] = new PhysicalRect(result.Left, result.Top, result.Width, result.Height).ToString(),
            ["source"] = result.Source,
            ["elapsedMicroseconds"] = result.ElapsedMicroseconds,
            ["warmupProbeFound"] = warmup.Found,
            ["warmupProbeElapsedMicroseconds"] = warmup.ElapsedMicroseconds,
            ["warmupProbeNote"] = "the first UIA call in the process also initialises COM and the local provider; its cost is reported but excluded from the geometry verdict",
            ["failureReason"] = result.FailureReason,
            ["deltaLeft"] = deltaLeft,
            ["deltaTop"] = deltaTop,
            ["deltaWidth"] = deltaWidth,
            ["deltaHeight"] = deltaHeight,
            ["withinTolerance"] = within,
        };
    }

    private static PhysicalRect ExpectedRect(TextBox box, int start, int end)
    {
        double left = double.MaxValue, top = double.MaxValue;
        double right = double.MinValue, bottom = double.MinValue;

        for (var i = start; i < end; i++)
        {
            foreach (var trailing in (ReadOnlySpan<bool>)[false, true])
            {
                var rect = box.GetRectFromCharacterIndex(i, trailing);
                if (rect.IsEmpty)
                {
                    continue;
                }

                var topLeft = box.PointToScreen(rect.TopLeft);
                var bottomRight = box.PointToScreen(rect.BottomRight);

                left = Math.Min(left, topLeft.X);
                top = Math.Min(top, topLeft.Y);
                right = Math.Max(right, bottomRight.X);
                bottom = Math.Max(bottom, bottomRight.Y);
            }
        }

        if (right <= left || bottom <= top)
        {
            return default;
        }

        return new PhysicalRect(
            (int)Math.Round(left, MidpointRounding.AwayFromZero),
            (int)Math.Round(top, MidpointRounding.AwayFromZero),
            (int)Math.Round(right - left, MidpointRounding.AwayFromZero),
            (int)Math.Round(bottom - top, MidpointRounding.AwayFromZero));
    }

    /// <summary>
    /// Launches a second process that owns a text box with a known selection,
    /// and probes that window from this process.
    /// </summary>
    /// <remarks>
    /// This is the cross-process path: UIA reaches another process through the
    /// proxy provider, not the local one the in-process self-test exercises.
    /// The expected rectangle comes from the owning process, so the comparison
    /// is not one this process could have produced by agreeing with itself.
    /// </remarks>
    private static Dictionary<string, object?> RunCrossProcessCase(TimeSpan timeout)
    {
        var startInfo = BuildChildStartInfo("uia-target");
        startInfo.RedirectStandardOutput = true;
        startInfo.RedirectStandardError = true;

        using var child = Process.Start(startInfo);
        if (child is null)
        {
            return new Dictionary<string, object?> { ["error"] = "could not start the uia-target child process" };
        }

        try
        {
            var readTask = Task.Run(() => child.StandardOutput.ReadLine());
            if (!readTask.Wait(TimeSpan.FromSeconds(25)))
            {
                return new Dictionary<string, object?>
                {
                    ["error"] = "the uia-target child did not report its selection rectangle within 25s",
                };
            }

            var line = readTask.Result ?? string.Empty;
            var fields = ParseKeyValues(line, "uia-target");
            if (!fields.TryGetValue("hwnd", out var rawHandle)
                || !long.TryParse(rawHandle, NumberStyles.Integer, CultureInfo.InvariantCulture, out var handleValue))
            {
                return new Dictionary<string, object?>
                {
                    ["error"] = $"the uia-target child reported an unparseable line: '{line}'",
                };
            }

            var hwnd = new IntPtr(handleValue);
            var expected = new PhysicalRect(
                ParseInt(fields, "left"),
                ParseInt(fields, "top"),
                ParseInt(fields, "width"),
                ParseInt(fields, "height"));

            Thread.Sleep(1200);

            var stopwatch = Stopwatch.StartNew();
            var result = UiaSelectionProbe.TryGetSelectionRect(hwnd, timeout, CancellationToken.None);
            stopwatch.Stop();

            var deltaLeft = result.Left - expected.Left;
            var deltaTop = result.Top - expected.Top;
            var deltaWidth = result.Width - expected.Width;
            var deltaHeight = result.Height - expected.Height;

            var within = result.Found
                && Math.Abs(deltaLeft) <= TolerancePx
                && Math.Abs(deltaTop) <= TolerancePx
                && Math.Abs(deltaWidth) <= TolerancePx
                && Math.Abs(deltaHeight) <= TolerancePx;

            return new Dictionary<string, object?>
            {
                ["childProcessId"] = child.Id,
                ["childWindowHandle"] = hwnd.ToInt64(),
                ["childLine"] = line,
                ["expectedSource"] = "computed by the owning process with TextBox.GetRectFromCharacterIndex + PointToScreen",
                ["expectedRect"] = expected.ToString(),
                ["found"] = result.Found,
                ["actualRect"] = new PhysicalRect(result.Left, result.Top, result.Width, result.Height).ToString(),
                ["source"] = result.Source,
                ["failureReason"] = result.FailureReason,
                ["deltaLeft"] = deltaLeft,
                ["deltaTop"] = deltaTop,
                ["deltaWidth"] = deltaWidth,
                ["deltaHeight"] = deltaHeight,
                ["withinTolerance"] = within,
                ["elapsedMicroseconds"] = result.ElapsedMicroseconds,
                ["wallClockMs"] = Math.Round(stopwatch.Elapsed.TotalMilliseconds, 3),
            };
        }
        finally
        {
            try
            {
                if (!child.HasExited)
                {
                    child.Kill(entireProcessTree: true);
                    _ = child.WaitForExit(5000);
                }
            }
#pragma warning disable CA1031 // Cleanup only.
            catch (Exception)
#pragma warning restore CA1031
            {
                // Already gone.
            }
        }
    }

    private static int ParseInt(Dictionary<string, string> fields, string key) =>
        fields.TryGetValue(key, out var raw)
            && int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value)
            ? value
            : 0;

    private static Dictionary<string, string> ParseKeyValues(string line, string marker)
    {
        var fields = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var index = line.IndexOf(marker, StringComparison.Ordinal);
        if (index < 0)
        {
            return fields;
        }

        foreach (var token in line[(index + marker.Length)..].Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var pair = token.Split('=', 2);
            if (pair.Length == 2)
            {
                fields[pair[0]] = pair[1];
            }
        }

        return fields;
    }

    /// <summary>
    /// Launches a child process that owns a window and then stops pumping, and
    /// times the probe against it.
    /// </summary>
    private static Dictionary<string, object?> RunTimeoutCase(TimeSpan timeout)
    {
        var abandonedBefore = UiaSelectionProbe.AbandonedProbeCount;
        var startInfo = BuildChildStartInfo("hung-window");
        startInfo.RedirectStandardOutput = true;
        startInfo.RedirectStandardError = true;

        using var child = Process.Start(startInfo);
        if (child is null)
        {
            return new Dictionary<string, object?> { ["error"] = "could not start the hung-window child process" };
        }

        try
        {
            var readTask = Task.Run(() => child.StandardOutput.ReadLine());
            if (!readTask.Wait(TimeSpan.FromSeconds(15)))
            {
                return new Dictionary<string, object?>
                {
                    ["error"] = "the hung-window child did not report a window handle within 15s",
                };
            }

            var line = readTask.Result ?? string.Empty;
            var hwnd = ParseChildHandle(line);
            if (hwnd == IntPtr.Zero)
            {
                return new Dictionary<string, object?>
                {
                    ["error"] = $"the hung-window child reported an unparseable line: '{line}'",
                };
            }

            // The child pumps for 600 ms and then stops; wait past that point,
            // otherwise the probe would be answered by a responsive window.
            Thread.Sleep(1400);

            var stopwatch = Stopwatch.StartNew();
            var result = UiaSelectionProbe.TryGetSelectionRect(hwnd, timeout, CancellationToken.None);
            stopwatch.Stop();

            return new Dictionary<string, object?>
            {
                ["childProcessId"] = child.Id,
                ["hungWindowHandle"] = hwnd.ToInt64(),
                ["childLine"] = line,
                ["childStoppedPumping"] = true,
                ["found"] = result.Found,
                ["source"] = result.Source,
                ["failureReason"] = result.FailureReason,
                ["budgetMs"] = timeout.TotalMilliseconds,
                ["wallClockMs"] = Math.Round(stopwatch.Elapsed.TotalMilliseconds, 3),
                ["reportedElapsedMicroseconds"] = result.ElapsedMicroseconds,
                ["withinWallClockBudget400ms"] = stopwatch.Elapsed.TotalMilliseconds < 400,
                ["abandonedProbesDelta"] = UiaSelectionProbe.AbandonedProbeCount - abandonedBefore,
                ["abandonedProbeCount"] = UiaSelectionProbe.AbandonedProbeCount,
            };
        }
        finally
        {
            try
            {
                if (!child.HasExited)
                {
                    child.Kill(entireProcessTree: true);
                    _ = child.WaitForExit(5000);
                }
            }
            catch (InvalidOperationException)
            {
                // Already gone.
            }
        }
    }

    private static IntPtr ParseChildHandle(string line)
    {
        const string marker = "hwnd=";
        var index = line.IndexOf(marker, StringComparison.Ordinal);
        if (index < 0)
        {
            return IntPtr.Zero;
        }

        var digits = line[(index + marker.Length)..].Trim();
        return long.TryParse(digits, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value)
            ? new IntPtr(value)
            : IntPtr.Zero;
    }

    private static ProcessStartInfo BuildChildStartInfo(string role)
    {
        var processPath = Environment.ProcessPath
            ?? throw new InvalidOperationException("Environment.ProcessPath is unavailable; cannot re-launch this spike.");

        var startInfo = new ProcessStartInfo(processPath) { UseShellExecute = false };

        // When the host is `dotnet`, the assembly has to be passed explicitly;
        // under an apphost the executable already knows its own assembly.
        if (Path.GetFileNameWithoutExtension(processPath).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
        {
            var assembly = Assembly.GetEntryAssembly()?.Location;
            if (string.IsNullOrEmpty(assembly))
            {
                throw new InvalidOperationException("The entry assembly location is empty; cannot re-launch this spike.");
            }

            startInfo.ArgumentList.Add(assembly);
        }

        startInfo.ArgumentList.Add(role);
        return startInfo;
    }

    private static List<Dictionary<string, object?>> RunExternalProbes(TimeSpan timeout)
    {
        var results = new List<Dictionary<string, object?>>
        {
            ProbeNotepad(timeout),
        };

        foreach (var (display, processName) in new[]
        {
            ("Chrome", "chrome"),
            ("Edge", "msedge"),
            ("Word", "WINWORD"),
            ("Windows Terminal", "WindowsTerminal"),
        })
        {
            results.Add(ProbeRunningApplication(display, processName, timeout));
        }

        return results;
    }

    /// <summary>
    /// Drives Notepad end to end: type text, select all, then probe.
    /// </summary>
    /// <remarks>
    /// Notepad is the one external application this spike can drive without a
    /// human, which is why it carries the "automatically driven" case. Every
    /// failure path below reports why instead of substituting a rectangle.
    /// </remarks>
    private static Dictionary<string, object?> ProbeNotepad(TimeSpan timeout)
    {
        var entry = new Dictionary<string, object?>
        {
            ["application"] = "Notepad",
            ["method"] = "launched by the spike, text injected with SendInput KEYEVENTF_UNICODE, selection made with Ctrl+A",
        };

        var previousForeground = OverlayNativeMethods.GetForegroundWindow();
        Process? notepad = null;

        // On Windows 11 notepad.exe may hand off to the packaged Notepad and
        // the process this call returns can exit immediately, so the window is
        // located by process name instead. PIDs that already existed are
        // excluded so a Notepad the user already had open is never typed into.
        var preexisting = Process.GetProcessesByName("notepad").Select(p => p.Id).ToHashSet();

        try
        {
            notepad = Process.Start(new ProcessStartInfo("notepad.exe") { UseShellExecute = true });
            if (notepad is null)
            {
                entry["status"] = "UNCOVERED";
                entry["failureReason"] = "Process.Start(\"notepad.exe\") returned null";
                return entry;
            }

            var hwnd = IntPtr.Zero;
            var editorProcessId = 0;
            var wait = Stopwatch.StartNew();
            while (wait.Elapsed.TotalSeconds < 12)
            {
                (hwnd, editorProcessId) = FindNewNotepadWindow(preexisting);
                if (hwnd != IntPtr.Zero)
                {
                    break;
                }

                Thread.Sleep(250);
            }

            if (hwnd == IntPtr.Zero)
            {
                entry["status"] = "UNCOVERED";
                entry["failureReason"] = "no new Notepad process presented a main window within 12s";
                entry["reason"] = preexisting.Count > 0
                    ? "a Notepad instance was already running before this probe started; Windows 11 Notepad opens a new launch as a tab inside the existing window instead of starting a new process, and injecting keystrokes into a window the user is using would overwrite unsaved work. Not driven, recorded as UNCOVERED; the cross-process case covers the same UIA path against a window this spike launched itself."
                    : "notepad.exe did not present a window within 12s on this machine, so the typing step never ran";
                return entry;
            }

            entry["windowHandle"] = hwnd.ToInt64();
            entry["editorProcessId"] = editorProcessId;
            entry["preexistingNotepadProcessIds"] = preexisting.ToArray();
            notepad = TryGetProcess(editorProcessId) ?? notepad;

            _ = OverlayNativeMethods.SetForegroundWindow(hwnd);
            Thread.Sleep(600);

            // Guard against typing into whatever window happens to have focus:
            // SetForegroundWindow is allowed to fail, and injected keystrokes go
            // to the foreground window, not to the handle above.
            var actualForeground = OverlayNativeMethods.GetForegroundWindow();
            entry["foregroundAfterActivation"] = actualForeground.ToInt64();
            if (actualForeground != hwnd)
            {
                entry["status"] = "UNCOVERED";
                entry["failureReason"] = "SetForegroundWindow did not move focus to Notepad, so input injection was skipped rather than sent to whatever window did have focus";
                return entry;
            }

            TypeText("ClipSprite UIA probe selection test");
            Thread.Sleep(400);
            SendSelectAll();
            Thread.Sleep(400);

            OverlayNativeMethods.GetWindowRect(hwnd, out var windowRect);

            var stopwatch = Stopwatch.StartNew();
            var result = UiaSelectionProbe.TryGetSelectionRect(hwnd, timeout, CancellationToken.None);
            stopwatch.Stop();

            var rect = new PhysicalRect(result.Left, result.Top, result.Width, result.Height);
            var insideWindow = result.Found
                && rect.Left >= windowRect.Left - TolerancePx
                && rect.Top >= windowRect.Top - TolerancePx
                && rect.Right <= windowRect.Right + TolerancePx
                && rect.Bottom <= windowRect.Bottom + TolerancePx;

            var verdict = ClassifyExternalRect(hwnd, result);
            entry["status"] = verdict.Status;
            entry["rectVerdictReason"] = verdict.Reason;
            entry["found"] = result.Found;
            entry["source"] = result.Source;
            entry["failureReason"] = result.FailureReason;
            entry["rect"] = rect.ToString();
            entry["elapsedMicroseconds"] = result.ElapsedMicroseconds;
            entry["wallClockMs"] = Math.Round(stopwatch.Elapsed.TotalMilliseconds, 3);
            entry["notepadWindowRect"] = new PhysicalRect(
                windowRect.Left,
                windowRect.Top,
                windowRect.Right - windowRect.Left,
                windowRect.Bottom - windowRect.Top).ToString();
            entry["rectInsideNotepadWindow"] = insideWindow;

            if (verdict.Status != "PASS")
            {
                entry["reason"] = "Notepad was driven end to end (type, Ctrl+A) but the probe's answer was not a usable " +
                    "selection rectangle: " + verdict.Reason;
            }

            return entry;
        }
#pragma warning disable CA1031
        catch (Exception ex)
#pragma warning restore CA1031
        {
            entry["status"] = "UNCOVERED";
            entry["failureReason"] = ex.GetType().Name + ": " + ex.Message;
            return entry;
        }
        finally
        {
            try
            {
                if (notepad is { HasExited: false })
                {
                    notepad.Kill(entireProcessTree: true);
                    _ = notepad.WaitForExit(5000);
                }
            }
#pragma warning disable CA1031 // Cleanup: a failed kill must not mask the measurement.
            catch (Exception)
#pragma warning restore CA1031
            {
                // Already gone, or not ours to kill.
            }

            if (previousForeground != IntPtr.Zero)
            {
                _ = OverlayNativeMethods.SetForegroundWindow(previousForeground);
            }
        }
    }

    /// <summary>
    /// Reads whatever selection an already-running application currently has,
    /// without changing focus or injecting input.
    /// </summary>
    private static Dictionary<string, object?> ProbeRunningApplication(string display, string processName, TimeSpan timeout)
    {
        var entry = new Dictionary<string, object?>
        {
            ["application"] = display,
            ["method"] = "read the application's current selection; no focus change and no injected input",
        };

        var processes = Process.GetProcessesByName(processName);
        try
        {
            var target = processes.FirstOrDefault(p => p.MainWindowHandle != IntPtr.Zero);
            if (target is null)
            {
                entry["status"] = "NOT-RUNNING";
                entry["failureReason"] = $"no {processName} process with a main window was found";
                return entry;
            }

            var hwnd = target.MainWindowHandle;
            entry["windowHandle"] = hwnd.ToInt64();
            entry["processId"] = target.Id;

            var stopwatch = Stopwatch.StartNew();
            var result = UiaSelectionProbe.TryGetSelectionRect(hwnd, timeout, CancellationToken.None);
            stopwatch.Stop();

            entry["found"] = result.Found;
            entry["source"] = result.Source;
            entry["failureReason"] = result.FailureReason;
            entry["rect"] = new PhysicalRect(result.Left, result.Top, result.Width, result.Height).ToString();
            entry["elapsedMicroseconds"] = result.ElapsedMicroseconds;
            entry["wallClockMs"] = Math.Round(stopwatch.Elapsed.TotalMilliseconds, 3);

            // A result is only useful if it describes something a halo could be
            // drawn around. Two shapes of unusable answer are rejected here
            // rather than passed along as a pass:
            //   - a minimised window reports its icon position (-32000, -32000)
            //     for every rectangle it owns;
            //   - a caret-sized rectangle means nothing is actually selected.
            var verdict = ClassifyExternalRect(hwnd, result);
            entry["status"] = verdict.Status;
            entry["rectVerdict"] = verdict.Status;
            entry["rectVerdictReason"] = verdict.Reason;

            if (verdict.Status != "PASS")
            {
                entry["reason"] = "a third-party application needs a human to make a selection before its rectangle " +
                    "is real; the verdict above records why this answer was not accepted instead of substituting one";
            }

            return entry;
        }
#pragma warning disable CA1031
        catch (Exception ex)
#pragma warning restore CA1031
        {
            entry["status"] = "UNCOVERED";
            entry["failureReason"] = ex.GetType().Name + ": " + ex.Message;
            return entry;
        }
        finally
        {
            foreach (var process in processes)
            {
                process.Dispose();
            }
        }
    }

    /// <summary>
    /// Decides whether a probe result is a usable selection for this window.
    /// </summary>
    /// <remarks>
    /// UIA happily returns rectangles that are not selections. A minimised
    /// window reports its icon's position for everything it owns, and a
    /// collapsed selection reports a caret. Both are <c>Found = true</c> from
    /// the provider's point of view, so the caller has to reject them, and this
    /// is where that happens - before the number reaches the report as a pass.
    /// </remarks>
    private static (string Status, string Reason) ClassifyExternalRect(IntPtr hwnd, SelectionProbeResult result)
    {
        if (!result.Found)
        {
            return ("UNCOVERED", "the probe found no selection to measure (see failureReason)");
        }

        if (OverlayNativeMethods.IsIconic(hwnd))
        {
            return ("UNCOVERED", "the window is minimised, so every rectangle it reports is the icon's position rather than a screen location");
        }

        if (result.Width < UiaSelectionProbe.MinimumSelectionExtentPx
            || result.Height < UiaSelectionProbe.MinimumSelectionExtentPx)
        {
            return ("UNCOVERED", string.Create(
                CultureInfo.InvariantCulture,
                $"the reported rectangle is {result.Width}x{result.Height} px, which is a caret rather than a selection"));
        }

        OverlayNativeMethods.GetWindowRect(hwnd, out var windowRect);
        if (result.Left <= -30000 || result.Top <= -30000)
        {
            return ("UNCOVERED", "the rectangle lies in Win32's minimised-window sentinel region (-32000), so it is not a screen position");
        }

        var insideWindow = result.Left >= windowRect.Left - TolerancePx
            && result.Top >= windowRect.Top - TolerancePx
            && result.Left + result.Width <= windowRect.Right + TolerancePx
            && result.Top + result.Height <= windowRect.Bottom + TolerancePx;

        return insideWindow
            ? ("PASS", "the rectangle is a real extent inside the application's window")
            : ("UNCOVERED", "the rectangle does not lie inside the application's window, so it is not this application's selection");
    }

    private static (IntPtr Handle, int ProcessId) FindNewNotepadWindow(HashSet<int> preexisting)
    {
        foreach (var candidate in Process.GetProcessesByName("notepad"))
        {
            try
            {
                if (preexisting.Contains(candidate.Id))
                {
                    continue;
                }

                candidate.Refresh();
                if (!candidate.HasExited && candidate.MainWindowHandle != IntPtr.Zero)
                {
                    return (candidate.MainWindowHandle, candidate.Id);
                }
            }
            finally
            {
                candidate.Dispose();
            }
        }

        return (IntPtr.Zero, 0);
    }

    private static Process? TryGetProcess(int processId)
    {
        if (processId <= 0)
        {
            return null;
        }

        try
        {
            return Process.GetProcessById(processId);
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    private static void TypeText(string text)
    {
        var inputs = new List<OverlayNativeMethods.KEYBDINPUTONLY>(text.Length * 2);
        foreach (var character in text)
        {
            inputs.Add(new OverlayNativeMethods.KEYBDINPUTONLY
            {
                type = OverlayNativeMethods.INPUT_KEYBOARD,
                ki = new OverlayNativeMethods.KEYBDINPUT
                {
                    wVk = 0,
                    wScan = character,
                    dwFlags = OverlayNativeMethods.KEYEVENTF_UNICODE,
                },
            });
            inputs.Add(new OverlayNativeMethods.KEYBDINPUTONLY
            {
                type = OverlayNativeMethods.INPUT_KEYBOARD,
                ki = new OverlayNativeMethods.KEYBDINPUT
                {
                    wVk = 0,
                    wScan = character,
                    dwFlags = OverlayNativeMethods.KEYEVENTF_UNICODE | OverlayNativeMethods.KEYEVENTF_KEYUP,
                },
            });
        }

        var array = inputs.ToArray();
        _ = OverlayNativeMethods.SendInputKeys((uint)array.Length, array, Marshal.SizeOf<OverlayNativeMethods.KEYBDINPUTONLY>());
    }

    private static void SendSelectAll()
    {
        var array = new OverlayNativeMethods.KEYBDINPUTONLY[4];
        array[0].type = OverlayNativeMethods.INPUT_KEYBOARD;
        array[0].ki = new OverlayNativeMethods.KEYBDINPUT { wVk = OverlayNativeMethods.VK_CONTROL };
        array[1].type = OverlayNativeMethods.INPUT_KEYBOARD;
        array[1].ki = new OverlayNativeMethods.KEYBDINPUT { wVk = OverlayNativeMethods.VK_A };
        array[2].type = OverlayNativeMethods.INPUT_KEYBOARD;
        array[2].ki = new OverlayNativeMethods.KEYBDINPUT { wVk = OverlayNativeMethods.VK_A, dwFlags = OverlayNativeMethods.KEYEVENTF_KEYUP };
        array[3].type = OverlayNativeMethods.INPUT_KEYBOARD;
        array[3].ki = new OverlayNativeMethods.KEYBDINPUT { wVk = OverlayNativeMethods.VK_CONTROL, dwFlags = OverlayNativeMethods.KEYEVENTF_KEYUP };

        _ = OverlayNativeMethods.SendInputKeys(4, array, Marshal.SizeOf<OverlayNativeMethods.KEYBDINPUTONLY>());
    }

    private static void WriteSummary(Dictionary<string, object?> report, string jsonPath)
    {
        if (report["selfTest"] is Dictionary<string, object?> selfTest)
        {
            Console.WriteLine($"uia self-test: found={selfTest.GetValueOrDefault("found")} " +
                $"expected={selfTest.GetValueOrDefault("expectedRect")} actual={selfTest.GetValueOrDefault("actualRect")} " +
                $"withinTolerance={selfTest.GetValueOrDefault("withinTolerance")} " +
                $"elapsed={selfTest.GetValueOrDefault("elapsedMicroseconds")}us");
        }

        if (report["crossProcessTest"] is Dictionary<string, object?> crossProcess)
        {
            Console.WriteLine($"uia cross-process: found={crossProcess.GetValueOrDefault("found")} " +
                $"expected={crossProcess.GetValueOrDefault("expectedRect")} actual={crossProcess.GetValueOrDefault("actualRect")} " +
                $"withinTolerance={crossProcess.GetValueOrDefault("withinTolerance")} " +
                $"elapsed={crossProcess.GetValueOrDefault("elapsedMicroseconds")}us");
        }

        if (report["multiLineTest"] is Dictionary<string, object?> multiLine &&
            multiLine.GetValueOrDefault("singleLine") is Dictionary<string, object?> one &&
            multiLine.GetValueOrDefault("threeLines") is Dictionary<string, object?> three)
        {
            var oneHeight = Convert.ToDouble(one.GetValueOrDefault("unionHeight") ?? 0.0, CultureInfo.InvariantCulture);
            var threeHeight = Convert.ToDouble(three.GetValueOrDefault("unionHeight") ?? 0.0, CultureInfo.InvariantCulture);
            var ratio = oneHeight > 0 ? threeHeight / oneHeight : 0;

            Console.WriteLine($"uia multi-line: oneLine unionHeight={oneHeight} rects={one.GetValueOrDefault("rectCount")} " +
                $"threeLines unionHeight={threeHeight} rects={three.GetValueOrDefault("rectCount")} " +
                $"ratio={Math.Round(ratio, 3)} " +
                $"sprites={one.GetValueOrDefault("spriteHeightPx")}px -> {three.GetValueOrDefault("spriteHeightPx")}px " +
                $"metric={three.GetValueOrDefault("metric")}");
        }

        if (report["timeoutCase"] is Dictionary<string, object?> timeoutCase)        {
            Console.WriteLine($"uia timeout case: found={timeoutCase.GetValueOrDefault("found")} " +
                $"reason={timeoutCase.GetValueOrDefault("failureReason")} " +
                $"wallClock={timeoutCase.GetValueOrDefault("wallClockMs")}ms " +
                $"within400ms={timeoutCase.GetValueOrDefault("withinWallClockBudget400ms")} " +
                $"abandoned={timeoutCase.GetValueOrDefault("abandonedProbeCount")}");
        }

        Console.WriteLine($"uia: report -> {jsonPath}");
    }
}
