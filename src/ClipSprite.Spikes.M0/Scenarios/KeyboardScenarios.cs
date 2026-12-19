using System.Diagnostics;
using ClipSprite.Platform.Windows.Clipboard;
using ClipSprite.Platform.Windows.Input;
using ClipSprite.Spikes.M0.Cli;
using ClipSprite.Spikes.M0.Trace;

namespace ClipSprite.Spikes.M0.Scenarios;

/// <summary>
/// The keyboard half of the spike: S7 (low-level hook cost) and S8 (Raw Input
/// fallback).
/// </summary>
/// <remarks>
/// Both scenarios inject their own keystrokes, because waiting for a human to
/// type is not evidence. The injections are marked by the OS with
/// <c>LLKHF_INJECTED</c>, so the hook counts real and injected keys separately -
/// which is the only way "the hook saw every key" can be asserted without
/// confusing the user's own typing with the test's.
///
/// Destructive chords are only ever sent to ClipSprite's own edit window. When
/// the foreground window is something else, the scenario sends F24 instead: it
/// produces the same key-down events for the hook and does nothing in any
/// application.
/// </remarks>
public static class KeyboardScenarios
{
    private const ushort VkF24 = 0x87;

    // s7 - hook callback cost -------------------------------------------------
    public static int Hook(CommandLineOptions options)
    {
        var rounds = Math.Max(1, options.GetInt("rounds", 3));
        var seconds = Math.Max(1, options.GetInt("seconds", 60));
        // The task target is 100 keys/s; the old default of 40 only existed because
        // Thread.Sleep(interval) could not hold a faster cadence anyway.
        var perSecond = Math.Max(1, options.GetInt("keys-per-second", 100));
        var forceFailure = options.Has("force-hook-failure");

        using var trace = OpenTrace(options, "s7");
        var selfProcessId = (uint)Environment.ProcessId;
        var failures = 0;

        for (var round = 1; round <= rounds; round++)
        {
            using var hook = new KeyboardHook();

            // SetWindowsHookEx has to run on the thread that pumps messages, so the
            // install happens inside the loop thread. Installing from the caller and
            // pumping elsewhere looks the same in code but leaves the hook undelivered.
            var installedSignal = new ManualResetEventSlim(false);
            var installed = false;
            var loopThread = new Thread(
                () =>
                {
                    installed = hook.TryInstall(forceFailure);
                    installedSignal.Set();
                    hook.RunMessageLoop();
                },
                512 * 1024)
            {
                IsBackground = true,
                Name = $"hook-loop-{round}",
            };

            loopThread.Start();
            _ = installedSignal.Wait(TimeSpan.FromSeconds(15));

            trace.Write(new TraceEvent
            {
                Run = "s7",
                Event = "hook-install",
                Round = round,
                SelfPid = selfProcessId,
                Code = hook.InstallError,
                Detail = $"installed={(installed ? "yes" : "no")};forcedFailure={(forceFailure ? "yes" : "no")}",
            });

            if (!installed)
            {
                hook.RequestStop();
                loopThread.Join(5000);
                failures++;
                continue;
            }

            var injected = InjectFor(hook, seconds, perSecond, trace, round);

            hook.Uninstall();
            hook.RequestStop();
            loopThread.Join(5000);

            WriteCallbackSamples(hook, trace, round);

            var p50 = hook.PercentileMicroseconds(50);
            var p95 = hook.PercentileMicroseconds(95);
            var p99 = hook.PercentileMicroseconds(99);
            var max = hook.PercentileMicroseconds(100);
            var dispatch = hook.CopyDispatchMicroseconds();
            var dispatchP50 = dispatch.Length > 0 ? dispatch[dispatch.Length / 2] : 0;
            var dispatchP99 = dispatch.Length > 0 ? dispatch[(int)Math.Min(dispatch.Length - 1, Math.Ceiling(0.99 * dispatch.Length) - 1)] : 0;

            // Consistency is asserted per key we sent. Another injector on this
            // machine can add injected key-downs of its own (the trace shows them as
            // an unexpected virtual-key code), and a plain total comparison would
            // read that as a lost key.
            var expectedCtrlC = (injected.Chords + 1) / 2;
            var expectedCtrlX = injected.Chords / 2;
            var missing = Math.Max(0, expectedCtrlC - hook.InjectedKeyDownsFor(0x43))
                + Math.Max(0, expectedCtrlX - hook.InjectedKeyDownsFor(0x58))
                + Math.Max(0, injected.SafeKeys - hook.InjectedKeyDownsFor(VkF24));
            var ours = hook.InjectedKeyDownsFor(0x43) + hook.InjectedKeyDownsFor(0x58)
                + hook.InjectedKeyDownsFor(VkF24) + hook.InjectedKeyDownsFor(0xA2);
            var foreignInjected = hook.InjectedKeyDowns - ours;
            var consistent = missing == 0;

            // Report the ACHIEVED rate, not the target: the task book voids any
            // round whose achievement ratio is below 0.95, so both numbers have to
            // be in the summary for the auditor to check.
            var elapsedSeconds = injected.ElapsedSeconds;
            var achievedPerSecond = elapsedSeconds > 0 ? injected.Iterations / elapsedSeconds : 0.0;
            var achievementRatio = perSecond > 0 ? achievedPerSecond / perSecond : 0.0;
            var rateOk = achievementRatio >= 0.95;

            trace.Write(new TraceEvent
            {
                Run = "s7",
                Event = "run-summary",
                Round = round,
                SelfPid = selfProcessId,
                Detail =
                    $"installed=yes;samples={hook.SampleCount};dropped={hook.DroppedSamples};" +
                    $"p50Us={p50};p95Us={p95};p99Us={p99};maxUs={max};" +
                    $"allocViolations={hook.AllocationViolations};maxAllocBytes={hook.MaxCallbackAllocatedBytes()};" +
                    $"targetKeysPerSecond={perSecond};iterations={injected.Iterations};" +
                    $"elapsedSeconds={elapsedSeconds:F2};achievedPerSecond={achievedPerSecond:F2};" +
                    $"achievementRatio={achievementRatio:F4};acceptedKeyDowns={injected.KeyDowns};" +
                    $"rateOk={(rateOk ? "yes" : "no")};reason={(rateOk ? "" : "under-target-rate")};" +
                    $"injectedKeyDowns={hook.InjectedKeyDowns};expectedKeyDowns={injected.KeyDowns};" +
                    $"injectedCountMatches={(consistent ? "yes" : "no")};missingInjectedKeyDowns={missing};" +
                    $"foreignInjectedKeyDowns={foreignInjected};" +
                    $"realKeyDowns={hook.RealKeyDowns};ctrlC={hook.CtrlCCount};ctrlX={hook.CtrlXCount};" +
                    $"injectedByVk={hook.DescribeInjectedKeyDowns()};" +
                    $"chordsToOwnWindow={injected.Chords};safeKeys={injected.SafeKeys};" +
                    $"dispatchSamples={hook.DispatchSampleCount};dispatchP50Us={dispatchP50};dispatchP99Us={dispatchP99};" +
                    $"threadAlive={(loopThread.IsAlive ? "yes" : "no")}",
            });

            if (!consistent || hook.AllocationViolations != 0 || p99 >= 500 || max >= 10_000 || !rateOk)
            {
                failures++;
            }
        }

        return failures == 0 ? 0 : 3;
    }

    // s8 - raw input channel -------------------------------------------------
    public static int RawInput(CommandLineOptions options)
    {
        var seconds = Math.Max(1, options.GetInt("seconds", 60));
        var perSecond = Math.Max(1, options.GetInt("keys-per-second", 40));

        // The first stretch deliberately leaves the foreground to whatever the user
        // has in front: RIDEV_INPUTSINK is only worth anything if WM_INPUT still
        // arrives while our process has no foreground window.
        var backgroundSeconds = Math.Max(0, options.GetInt("background-seconds", 20));

        using var trace = OpenTrace(options, "s8");
        var selfProcessId = (uint)Environment.ProcessId;

        // Start with the clean shape (message-only). If it receives nothing, the
        // window is rebuilt as a hidden top-level window and the switch is
        // reported: "RIDEV_INPUTSINK needs a real top-level hwndTarget" is one of
        // the questions this spike is meant to answer, not a workaround to hide.
        var result = RunRawInputPass(RawInputWindowKind.MessageOnly, seconds, perSecond, backgroundSeconds, trace);
        var kindUsed = "message-only";

        if (result.WmInput == 0)
        {
            trace.Write(new TraceEvent
            {
                Run = "s8",
                Event = "rawinput",
                SelfPid = selfProcessId,
                Reason = "message-only-received-nothing",
                Detail = "rebuilding as hidden top-level WS_EX_TOOLWINDOW window",
            });

            result = RunRawInputPass(RawInputWindowKind.HiddenTopLevel, seconds, perSecond, backgroundSeconds, trace);
            kindUsed = "hidden-top-level";
        }

        trace.Write(new TraceEvent
        {
            Run = "s8",
            Event = "run-summary",
            SelfPid = selfProcessId,
            Detail =
                $"windowKind={kindUsed};registrationError={result.RegistrationError};" +
                $"wmInput={result.WmInput};keyDowns={result.KeyDowns};keyUps={result.KeyUps};" +
                $"ctrlC={result.CtrlC};ctrlX={result.CtrlX};injectedSends={result.Sends};" +
                $"foregroundWasOwnWindow={result.ForegroundWasOwnWindow};" +
                $"activationAccepted={(result.Activated ? "yes" : "no")};" +
                $"injectedWhileForegroundOurs={result.KeyDownsWhileForegroundOurs};" +
                $"injectedWhileForegroundOther={result.KeyDownsWhileForegroundOther};" +
                $"secondsForegroundOurs={result.SecondsForegroundOurs:F1};" +
                $"secondsForegroundOther={result.SecondsForegroundOther:F1};" +
                $"countMatches={(result.CtrlC == result.Chords ? "yes" : "no")}",
        });

        var ok = result.WmInput > 0 && result.CtrlC == result.Chords && result.Chords > 0;
        return ok ? 0 : 3;
    }

    // s8 - forced hook failure, then degrade ---------------------------------
    public static int Fallback(CommandLineOptions options)
    {
        var seconds = Math.Max(1, options.GetInt("seconds", 10));
        var perSecond = Math.Max(1, options.GetInt("keys-per-second", 40));

        using var trace = OpenTrace(options, "s8-fallback");
        var selfProcessId = (uint)Environment.ProcessId;

        using var hook = new KeyboardHook();
        var installedSignal = new ManualResetEventSlim(false);
        var installed = true;
        var hookThread = new Thread(
            () =>
            {
                installed = hook.TryInstall(forceFailure: true);
                installedSignal.Set();
                hook.RunMessageLoop();
            },
            512 * 1024)
        {
            IsBackground = true,
            Name = "hook-loop",
        };

        hookThread.Start();
        var stopwatch = Stopwatch.StartNew();
        _ = installedSignal.Wait(TimeSpan.FromSeconds(5));
        var failedAt = stopwatch.Elapsed.TotalMilliseconds;
        hook.RequestStop();
        hookThread.Join(2000);

        trace.Write(new TraceEvent
        {
            Run = "s8-fallback",
            Event = "hook-install",
            SelfPid = selfProcessId,
            Code = hook.InstallError,
            Detail = $"installed={(installed ? "yes" : "no")};injectedFailure=yes;failedAtMs={failedAt:F3}",
        });

        if (installed)
        {
            // The forced-failure branch is not wired correctly; fail loudly rather
            // than pretend a degraded path was exercised.
            return 3;
        }

        var switchWatch = Stopwatch.StartNew();
        var raw = new RawInputSource(RawInputWindowKind.MessageOnly);
        var loopThread = new Thread(raw.RunMessageLoop, 512 * 1024) { IsBackground = true, Name = "rawinput-loop" };
        loopThread.Start();
        _ = raw.WaitUntilReady(TimeSpan.FromSeconds(10));

        var switchMilliseconds = switchWatch.Elapsed.TotalMilliseconds;

        trace.Write(new TraceEvent
        {
            Run = "s8-fallback",
            Event = "rawinput",
            SelfPid = selfProcessId,
            Code = raw.RegistrationError,
            Reason = "degraded",
            Detail =
                $"degraded=yes;switchMs={switchMilliseconds:F3};target=200;kind=message-only;" +
                $"registered={(raw.IsRegistered ? "yes" : "no")}",
        });

        var injected = InjectForRaw(raw, seconds, perSecond, 0);

        raw.RequestStop();
        loopThread.Join(5000);

        trace.Write(new TraceEvent
        {
            Run = "s8-fallback",
            Event = "run-summary",
            SelfPid = selfProcessId,
            Detail =
                $"degraded=yes;switchMs={switchMilliseconds:F3};targetMs=200;" +
                $"switchWithinTarget={(switchMilliseconds < 200 ? "yes" : "no")};" +
                $"wmInput={raw.WmInputCount};keyDowns={raw.KeyDownCount};ctrlC={raw.CtrlCCount};" +
                $"ctrlX={raw.CtrlXCount};injectedKeyDowns={injected.KeyDowns};" +
                $"keysWhileForegroundOurs={injected.KeyDownsWhileForegroundOurs};" +
                $"keysWhileForegroundOther={injected.KeyDownsWhileForegroundOther}",
        });

        raw.Dispose();
        return switchMilliseconds < 200 && raw.WmInputCount > 0 ? 0 : 3;
    }

    // shared ---------------------------------------------------------------
    private sealed record InjectionResult(
        int KeyDowns, int Chords, int SafeKeys, bool ForegroundWasOwnWindow, int RejectedSends,
        int Iterations, double ElapsedSeconds);

    private static InjectionResult InjectFor(KeyboardHook hook, int seconds, int perSecond, JsonlTraceWriter trace, int round)
    {
        using var editor = new EditTextWindow();
        editor.SetText("clipsprite keyboard sample");
        editor.SelectAll();
        var activated = editor.TryActivate();

        // Deadline scheduling instead of Thread.Sleep(interval): the old loop slept
        // a whole interval after every send, and at the default 15.6 ms timer
        // resolution a 10 ms sleep becomes ~15.6 ms - which is exactly how 100
        // keys/s degraded to ~63. Each send is now anchored to start + i * period,
        // so per-iteration work does not accumulate into drift.
        var periodMs = 1000.0 / perSecond;
        var stopwatch = Stopwatch.StartNew();
        var startTicks = stopwatch.ElapsedTicks;
        var ticksPerMs = Stopwatch.Frequency / 1000.0;
        var deadlineTicks = startTicks + (long)(seconds * 1000 * ticksPerMs);

        var keyDowns = 0;
        var chords = 0;
        var safeKeys = 0;
        var rejectedSends = 0;
        var ownWindow = false;
        var iterations = 0;

        while (true)
        {
            var nextDueTicks = startTicks + (long)(iterations * periodMs * ticksPerMs);
            if (nextDueTicks >= deadlineTicks)
            {
                break;
            }

            // Wait for this iteration's due point: sleep while there is real slack,
            // spin for the last stretch so the cadence is not rounded up to the
            // scheduler's timer granularity.
            var remainingMs = (nextDueTicks - stopwatch.ElapsedTicks) / ticksPerMs;
            if (remainingMs > 2)
            {
                Thread.Sleep(1);
                continue;
            }

            SpinWait.SpinUntil(() => stopwatch.ElapsedTicks >= nextDueTicks);

            var foreground = KeyInjector.GetForegroundWindowHandle();
            var foregroundIsOurs = foreground == editor.Handle;
            ownWindow |= foregroundIsOurs;

            if (foregroundIsOurs)
            {
                editor.SetText("clipsprite keyboard sample");
                editor.SelectAll();
            }

            // The pending-injection entry is keyed by the key that actually arrives
            // in the callback: SendInput translates the generic Ctrl into LCONTROL,
            // so pairing on the letter (or on F24) is what matches.
            hook.NoteInjection(foregroundIsOurs ? (chords % 2 == 0 ? (ushort)0x43 : (ushort)0x58) : VkF24);

            // SendInput reports how many events it accepted; anything else is a
            // silent drop (UIPI, blocked input desktop). Counting attempts instead of
            // accepted events makes the hook look like it lost keys that never left
            // this process.
            uint accepted;
            var sent = foregroundIsOurs
                ? (chords % 2 == 0 ? KeyInjector.SendCtrlC(out accepted) : KeyInjector.SendCtrlX(out accepted))
                : KeyInjector.SendKey(VkF24, out accepted);

            if (sent)
            {
                if (foregroundIsOurs)
                {
                    chords++;
                    keyDowns += 2; // Ctrl and the letter
                }
                else
                {
                    safeKeys++;
                    keyDowns += 1;
                }
            }
            else
            {
                rejectedSends++;
                hook.DiscardInjection();
            }

            _ = accepted;
            iterations++;
        }

        var elapsedSeconds = stopwatch.Elapsed.TotalSeconds;

        trace.Write(new TraceEvent
        {
            Run = "s7",
            Event = "hook-install",
            Round = round,
            Reason = "injection-summary",
            Detail =
                $"activateAccepted={(activated ? "yes" : "no")};chords={chords};safeKeys={safeKeys};" +
                $"acceptedKeyDowns={keyDowns};rejectedSends={rejectedSends};" +
                $"iterations={iterations};elapsedSeconds={elapsedSeconds:F2};" +
                $"foregroundWasOwnWindow={(ownWindow ? "yes" : "no")}",
        });

        return new InjectionResult(keyDowns, chords, safeKeys, ownWindow, rejectedSends, iterations, elapsedSeconds);
    }

    private static RawInjectionResult InjectForRaw(RawInputSource raw, int seconds, int perSecond, int backgroundPhaseSeconds)
    {
        using var editor = new EditTextWindow();
        editor.SetText("clipsprite rawinput sample");
        editor.SelectAll();

        // Phase 1 (backgroundSeconds): no activation, F24 only - inert everywhere, so
        // the keys land in whatever window the user has in front.
        var startedAt = Environment.TickCount64;
        var backgroundDeadline = startedAt + (backgroundPhaseSeconds * 1000L);

        // Phase 2: activate our own edit window and send the real chords.
        var activated = false;

        var deadline = Environment.TickCount64 + (seconds * 1000L);
        var interval = Math.Max(1, 1000 / perSecond);
        var keyDowns = 0;
        var chords = 0;
        var safeKeys = 0;
        var ownWindow = false;

        // Reception is attributed to the foreground owner that was in place when
        // the keys arrived, so "the sink still receives while another application
        // owns the foreground" is measured, not asserted.
        var ownKeyDowns = 0;
        var otherKeyDowns = 0;
        var lastWmInput = 0L;
        var lastRawKeyDowns = 0L;
        var lastForegroundWasOurs = false;
        var backgroundSeconds = 0.0;
        var ownSeconds = 0.0;
        var iterationStart = Environment.TickCount64;

        while (Environment.TickCount64 < deadline)
        {
            var inBackgroundPhase = Environment.TickCount64 < backgroundDeadline;

            if (!inBackgroundPhase && !activated)
            {
                activated = editor.TryActivate() && KeyInjector.GetForegroundWindowHandle() == editor.Handle;
            }

            var foregroundIsOurs = !inBackgroundPhase && KeyInjector.GetForegroundWindowHandle() == editor.Handle;
            ownWindow |= foregroundIsOurs;

            if (foregroundIsOurs)
            {
                editor.SetText("clipsprite rawinput sample");
                editor.SelectAll();
                _ = KeyInjector.SendCtrlC();
                chords++;
                keyDowns += 2;
            }
            else
            {
                _ = KeyInjector.SendKey(VkF24, out _);
                safeKeys++;
                keyDowns += 1;
            }

            Thread.Sleep(interval);

            var nowWmInput = raw.WmInputCount;
            var nowRawKeyDowns = raw.KeyDownCount;
            var deltaWm = nowWmInput - lastWmInput;
            var deltaKeys = nowRawKeyDowns - lastRawKeyDowns;

            if (lastForegroundWasOurs)
            {
                ownKeyDowns += (int)deltaKeys;
                ownSeconds += (Environment.TickCount64 - iterationStart) / 1000.0;
            }
            else
            {
                otherKeyDowns += (int)deltaKeys;
                backgroundSeconds += (Environment.TickCount64 - iterationStart) / 1000.0;
            }

            lastWmInput = nowWmInput;
            lastRawKeyDowns = nowRawKeyDowns;
            lastForegroundWasOurs = foregroundIsOurs;
            iterationStart = Environment.TickCount64;
            _ = deltaWm;
        }

        return new RawInjectionResult(
            activated, keyDowns, chords, safeKeys, ownWindow,
            ownKeyDowns, otherKeyDowns,
            ownSeconds, backgroundSeconds);
    }

    private sealed record RawInjectionResult(
        bool Activated,
        int KeyDowns,
        int Chords,
        int SafeKeys,
        bool ForegroundWasOwnWindow,
        int KeyDownsWhileForegroundOurs,
        int KeyDownsWhileForegroundOther,
        double SecondsForegroundOurs,
        double SecondsForegroundOther);

    private static RawInputPassResult RunRawInputPass(
        RawInputWindowKind kind,
        int seconds,
        int perSecond,
        int backgroundSeconds,
        JsonlTraceWriter trace)
    {
        using var raw = new RawInputSource(kind);
        var loopThread = new Thread(raw.RunMessageLoop, 512 * 1024) { IsBackground = true, Name = "rawinput-loop" };
        loopThread.Start();
        if (!raw.WaitUntilReady(TimeSpan.FromSeconds(10)))
        {
            throw new InvalidOperationException("raw input window was not created within 10 s");
        }

        trace.Write(new TraceEvent
        {
            Run = "s8",
            Event = "rawinput",
            Reason = "registered",
            Code = raw.RegistrationError,
            Detail = $"windowKind={(kind == RawInputWindowKind.MessageOnly ? "message-only" : "hidden-top-level")};registered={(raw.IsRegistered ? "yes" : "no")}",
        });

        var injected = InjectForRaw(raw, seconds, perSecond, 0);

        raw.RequestStop();
        loopThread.Join(5000);

        return new RawInputPassResult(
            Activated: injected.Activated,
            Kind: kind,
            RegistrationError: raw.RegistrationError,
            WmInput: raw.WmInputCount,
            KeyDowns: raw.KeyDownCount,
            KeyUps: raw.KeyUpCount,
            CtrlC: raw.CtrlCCount,
            CtrlX: raw.CtrlXCount,
            Sends: injected.KeyDowns,
            Chords: injected.Chords,
            ForegroundWasOwnWindow: injected.ForegroundWasOwnWindow,
            KeyDownsWhileForegroundOurs: injected.KeyDownsWhileForegroundOurs,
            KeyDownsWhileForegroundOther: injected.KeyDownsWhileForegroundOther,
            SecondsForegroundOurs: injected.SecondsForegroundOurs,
            SecondsForegroundOther: injected.SecondsForegroundOther);
    }

    private sealed record RawInputPassResult(
        bool Activated,
        RawInputWindowKind Kind,
        int RegistrationError,
        long WmInput,
        long KeyDowns,
        long KeyUps,
        long CtrlC,
        long CtrlX,
        int Sends,
        int Chords,
        bool ForegroundWasOwnWindow,
        int KeyDownsWhileForegroundOurs,
        int KeyDownsWhileForegroundOther,
        double SecondsForegroundOurs,
        double SecondsForegroundOther);

    private static void WriteCallbackSamples(KeyboardHook hook, JsonlTraceWriter trace, int round)
    {
        // Written after the round, never inside the callback: a trace write on the
        // hook thread would allocate and invalidate the zero-allocation proof.
        var durations = hook.CopyCallbackMicroseconds();
        const int Limit = 5000;
        var step = Math.Max(1, durations.Length / Limit);

        for (var i = 0; i < durations.Length; i += step)
        {
            trace.Write(new TraceEvent
            {
                Run = "s7",
                Event = "hook-callback",
                Round = round,
                Microseconds = durations[i],
                Injected = true,
            });
        }
    }

    private static JsonlTraceWriter OpenTrace(CommandLineOptions options, string run)
    {
        var outPath = options.Get("out", string.Empty);
        if (string.IsNullOrWhiteSpace(outPath))
        {
            throw new InvalidOperationException("--out <path.jsonl> is required");
        }

        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outPath))!);
        return new JsonlTraceWriter(outPath);
    }
}
