using System.Diagnostics;
using ClipSprite.Core.Clipboard;
using ClipSprite.Platform.Windows.Clipboard;
using ClipSprite.Platform.Windows.Input;
using ClipSprite.Spikes.M0.Cli;
using ClipSprite.Spikes.M0.Trace;

namespace ClipSprite.Spikes.M0.Scenarios;

/// <summary>
/// The six clipboard scenarios (s1..s6).
/// </summary>
/// <remarks>
/// Every scenario runs the same way: the message window and its pump live on the
/// main thread, the scenario body runs on a worker thread, and the window
/// procedure does nothing but pulse a semaphore. Clipboard reads therefore never
/// happen inside WM_CLIPBOARDUPDATE, which is exactly the constraint the spike
/// has to prove is workable.
/// </remarks>
public static class ClipboardScenarios
{
    private static readonly TimeSpan WorkerJoinTimeout = TimeSpan.FromMinutes(3);

    // s1 - manual observation window -----------------------------------------
    public static int Watch(CommandLineOptions options) => Run("watch", options, async context =>
    {
        var seconds = Math.Max(1, options.GetInt("seconds", 10));
        var copies = Math.Max(0, options.GetInt("copies", 1));
        var deadline = Environment.TickCount64 + (seconds * 1000L);
        var updates = 0;

        context.Signal.Drain();

        // A watch window is only evidence if something actually changes the
        // clipboard, so the run asks another process to copy once - the same shape
        // as any ordinary application putting text on the clipboard. The point of
        // the scenario is the count: one copy, one WM_CLIPBOARDUPDATE, no more.
        using var copier = copies > 0
            ? StartChild($"--role foreign-writer --text \"clipsprite watch sample\" --delay-ms 300")
            : null;

        while (Environment.TickCount64 < deadline)
        {
            if (!await context.Signal.WaitAsync(200).ConfigureAwait(false))
            {
                continue;
            }

            var sequence = ClipboardSequence.GetSequenceNumber();
            var ownerPid = ClipboardSequence.GetOwnerProcessId();
            var read = await context.Reader.ReadTextIgnoringPrivacyAsync(context.WindowHandle).ConfigureAwait(false);

            var update = context.NewEvent("clipboard-update");
            update.Sequence = sequence;
            update.OwnerPid = ownerPid;
            update.Suppressed = false;
            update.Reason = "guard-not-armed";
            ScenarioContext.ApplyRead(update, read, read.Text);
            update.Detail = "preview=" + TextPreview.Truncate(read.Text, 60);
            context.Emit(update);
            updates++;
        }

        copier?.WaitForExit(15000);

        context.Summary(
            $"seconds={seconds};copies={copies};updates={updates};expected={copies};" +
            $"notifications={context.Signal.Count};extras={updates - copies}");
    });

    // s1 - selection without copy must not notify ----------------------------
    public static int SelectOnly(CommandLineOptions options) => Run("s1", options, context =>
    {
        var repeat = Math.Max(1, options.GetInt("repeat", 20));

        context.Signal.Drain();
        var before = context.Signal.Count;
        var sequenceBefore = ClipboardSequence.GetSequenceNumber();

        // The edit control is created here, on the scenario thread, and is only
        // ever driven by SendMessage from this same thread: a cross-thread
        // SendMessage would wait for a pump the worker does not run, and WM_COPY
        // sent from another thread does not perform the copy at all.
        using var editor = new EditTextWindow();

        for (var i = 0; i < repeat; i++)
        {
            // A fresh string each round so a stale notification could not be
            // mistaken for this iteration's, and the selection really changes.
            editor.SetText($"clipsprite select-only sample {i}");
            editor.SelectAll();
            Thread.Sleep(400);
        }

        // Let any notification that was going to arrive arrive.
        Thread.Sleep(300);

        var notifications = context.Signal.Count - before;
        var sequenceDelta = ClipboardSequence.GetSequenceNumber() - sequenceBefore;
        context.Summary(
            $"iterations={repeat};notifications={notifications};expected=0;sequenceDelta={sequenceDelta}");
        return Task.CompletedTask;
    });

    // s2 - one copy, exactly one notification --------------------------------
    //
    // The stimulus is a first-class parameter (ADR-0003 #1): the scenario name
    // must match what actually produced the clipboard write.
    //   --stimulus wm-copy (default): S2a. Every copy is WM_COPY into the
    //     spike's own edit control - USER32's real write code, no keystroke.
    //   --stimulus ctrl+c: S2b-synthetic. Every copy is a SendInput Ctrl+C
    //     chord. There is NO silent WM_COPY fallback any more: an undelivered
    //     chord fails the iteration unless --allow-fallback is given, and a
    //     fallback is counted in wmCopySources and reported as fallbackUsed.
    //   --stimulus human: S2b. The spike installs a WH_KEYBOARD_LL hook and
    //     waits for a real (LLKHF_INJECTED == false) Ctrl+C from the operator;
    //     each observed chord is verified against the clipboard sequence
    //     number before it counts. No key within --timeout-seconds (default
    //     120) means UNCOVERED: pass=null, exit code 4.
    public static int CopyEdit(CommandLineOptions options) => Run("s2", options, context =>
    {
        var repeat = Math.Max(1, options.GetInt("repeat", 20));
        var stimulus = options.Get("stimulus", "wm-copy").ToLowerInvariant();
        var allowFallback = options.Has("allow-fallback");
        var timeoutSeconds = Math.Max(1, options.GetInt("timeout-seconds", 120));

        if (stimulus is not ("wm-copy" or "ctrl+c" or "human"))
        {
            context.Error("invalid-stimulus", $"stimulus={stimulus};allowed=wm-copy|ctrl+c|human");
            context.Summary(
                $"scenario=S2a;stimulus={stimulus};iterations=0;updates=0;textMatches=0;" +
                "duplicateUpdateGroups=0;ctrlCSources=0;wmCopySources=0;activationFailures=0;" +
                "fallbackUsed=no;pass=false;uncovered=no;errors=1;reason=invalid-stimulus");
            return Task.CompletedTask;
        }

        var scenario = stimulus == "human" ? "S2b" : "S2a";

        var updates = 0;
        var textMatches = 0;
        var sendInputFailures = 0;
        var activationFailures = 0;
        var multiNotifications = 0;
        var ctrlCSources = 0;
        var wmCopySources = 0;
        var fallbackUsed = false;

        context.Signal.Drain();

        using var editor = new EditTextWindow();

        if (stimulus == "human")
        {
            RunHumanCopy(context, editor, repeat, timeoutSeconds, ref updates, ref textMatches,
                ref multiNotifications, ref ctrlCSources);
        }
        else
        {
            for (var i = 0; i < repeat; i++)
            {
                var text = $"clipsprite copy sample #{i}";
                editor.SetText(text);
                editor.SelectAll();
                Thread.Sleep(150);

                var before = context.Signal.Count;

                // Which path produced the write is recorded per iteration; a
                // synthetic run must never mix paths.
                var accepted = 0u;
                var source = stimulus == "ctrl+c" ? "ctrl+c" : "wm-copy";

                if (stimulus == "ctrl+c")
                {
                    if (editor.TryActivate())
                    {
                        Thread.Sleep(50);

                        if (!KeyInjector.SendCtrlC(out accepted))
                        {
                            sendInputFailures++;
                            context.Error("send-input-rejected", $"iteration={i};accepted={accepted}");
                        }
                    }
                    else
                    {
                        activationFailures++;
                        context.Error("activate-failed", $"iteration={i}");
                    }

                    // A keystroke that reports success has still not necessarily copied:
                    // Windows only delivers it to the window that really owns the keyboard
                    // focus. The clipboard sequence number is the arbiter.
                    var sequenceBeforeCopy = ClipboardSequence.GetSequenceNumber();
                    var changed = false;

                    for (var wait = 0; wait < 500 && !changed; wait += 50)
                    {
                        Thread.Sleep(50);
                        if (ClipboardSequence.GetSequenceNumber() != sequenceBeforeCopy)
                        {
                            changed = true;
                        }
                    }

                    if (changed)
                    {
                        ctrlCSources++;
                    }
                    else if (allowFallback)
                    {
                        // Explicit fallback only: the operator asked for it, and it is
                        // still counted as a WM_COPY source, never as a ctrl+c one.
                        editor.Copy();
                        wmCopySources++;
                        fallbackUsed = true;
                        context.Error("ctrl-c-not-delivered", $"iteration={i};fallback=wm-copy;explicit=yes");
                    }
                    else
                    {
                        // No silent fallback: the iteration fails as-is. Replacing the
                        // missing chord with WM_COPY would report a copy that the
                        // stimulus under test never produced (ADR-0003 #1).
                        context.Error("ctrl-c-not-delivered", $"iteration={i};fallback=none");
                    }
                }
                else
                {
                    editor.Copy();
                    wmCopySources++;
                }

                var notified = context.Signal.Wait(2000);

                // Anything beyond the first notification for this copy is a duplicate.
                Thread.Sleep(250);
                var delta = context.Signal.Count - before;
                if (delta > 1)
                {
                    multiNotifications++;
                    context.Error("duplicate-update", $"iteration={i};delta={delta}");
                }

                var sequence = ClipboardSequence.GetSequenceNumber();
                var ownerPid = ClipboardSequence.GetOwnerProcessId();
                var read = context.ReadNow();

                var write = context.NewEvent("write");
                write.Sequence = sequence;
                write.OwnerPid = ownerPid;
                write.Code = (int)accepted;

                var textLength = editor.GetTextLength();
                var selection = editor.GetSelection();
                write.Detail =
                    $"source={source};iteration={i};textLength={textLength};selection={selection.Start},{selection.End}";
                context.Emit(write);

                var update = context.NewEvent("clipboard-update");
                update.Sequence = sequence;
                update.OwnerPid = ownerPid;
                update.Suppressed = false;
                update.Reason = notified ? "guard-not-armed" : "no-notification";
                ApplySyncRead(update, read);

                if (!notified)
                {
                    context.Error("no-clipboard-update", $"iteration={i};lastError={read.Error}");
                }
                else
                {
                    updates++;
                }

                if (read.Success && string.Equals(read.Text, text, StringComparison.Ordinal))
                {
                    textMatches++;
                    update.Detail = "text-match";
                }
                else
                {
                    update.Detail = read.Text is null ? "text-null" : "text-mismatch:" + TextPreview.Truncate(read.Text, 40);
                }

                context.Emit(update);
            }
        }

        var errorCount = context.ErrorCount;
        var verdict = stimulus == "human"
            ? CopyScenarioVerdict.EvaluateHuman(
                repeat, updates, textMatches, multiNotifications, ctrlCSources, wmCopySources,
                errorCount, uncovered: ctrlCSources == 0)
            : CopyScenarioVerdict.EvaluateSynthetic(
                repeat, updates, textMatches, multiNotifications, ctrlCSources, wmCopySources, errorCount);

        // Exit 4 is reserved for the uncovered human run; a failed verdict
        // still exits 0 - the run itself completed, the trace is the evidence.
        if (stimulus == "human" && verdict.Pass is null)
        {
            context.ExitCodeOverride = 4;
        }

        context.Summary(
            $"scenario={scenario};stimulus={stimulus};iterations={repeat};updates={updates};" +
            $"textMatches={textMatches};duplicateUpdateGroups={multiNotifications};" +
            $"ctrlCSources={ctrlCSources};wmCopySources={wmCopySources};" +
            $"activationFailures={activationFailures};sendInputFailures={sendInputFailures};" +
            $"fallbackUsed={(fallbackUsed ? "yes" : "no")};" +
            $"pass={(verdict.Pass is null ? "null" : verdict.Pass.Value ? "true" : "false")};" +
            $"uncovered={(verdict.Pass is null ? "yes" : "no")};errors={errorCount};" +
            $"reason={verdict.Reason};totalNotifications={context.Signal.Count}");
        return Task.CompletedTask;
    });

    // s2b human stimulus: wait for a real Ctrl+C, verify it, repeat ----------
    //
    // Runs on the scenario worker thread. The clipboard message window pumps
    // on the main thread as usual, so WM_CLIPBOARDUPDATE arrives through the
    // normal signal; this loop only pumps the edit window's own queue (the
    // human gesture is a real keyboard event, so nothing needs to be injected
    // into the edit control - it just has to stay visible and topmost).
    private static void RunHumanCopy(
        ScenarioContext context,
        EditTextWindow editor,
        int repeat,
        int timeoutSeconds,
        ref int updates,
        ref int textMatches,
        ref int multiNotifications,
        ref int ctrlCSources)
    {
        editor.SetTopmost();

        using var hook = new KeyboardHook();
        var installedSignal = new ManualResetEventSlim(false);
        var installed = false;
        var hookThread = new Thread(
            () =>
            {
                installed = hook.TryInstall();
                installedSignal.Set();
                hook.RunMessageLoop();
            },
            512 * 1024)
        {
            IsBackground = true,
            Name = "s2b-hook",
        };

        hookThread.Start();
        if (!installedSignal.Wait(TimeSpan.FromSeconds(15)) || !installed)
        {
            hook.RequestStop();
            hookThread.Join(2000);
            context.Error("hook-install-failed", $"installError={hook.InstallError}");
            return;
        }

        context.Emit(new TraceEvent
        {
            Run = context.Run,
            Event = "human-wait",
            SelfPid = context.SelfProcessId,
            Detail = $"repeat={repeat};timeoutSeconds={timeoutSeconds};windowTopmost=yes;hookInstalled=yes",
        });

        var deadline = Environment.TickCount64 + (timeoutSeconds * 1000L);

        for (var i = 0; i < repeat; i++)
        {
            var text = $"clipsprite human copy #{i}";
            editor.SetText(text);
            editor.SelectAll();
            editor.DrainMessages();

            var sequenceBefore = ClipboardSequence.GetSequenceNumber();
            var realCtrlCBefore = hook.RealCtrlCCount;
            var signalBefore = context.Signal.Count;

            Console.WriteLine($"S2b: please press Ctrl+C ({i + 1}/{repeat})");

            // Wait for the operator's real chord. The hook counts only
            // LLKHF_INJECTED == false key-downs into RealCtrlCCount, so an
            // injected keystroke can never satisfy this wait.
            var sawChord = false;
            while (Environment.TickCount64 < deadline)
            {
                editor.DrainMessages();

                if (hook.RealCtrlCCount > realCtrlCBefore)
                {
                    sawChord = true;
                    break;
                }

                Thread.Sleep(25);
            }

            if (!sawChord)
            {
                context.Emit(new TraceEvent
                {
                    Run = context.Run,
                    Event = "human-timeout",
                    SelfPid = context.SelfProcessId,
                    Detail = $"iteration={i};waitedSeconds={timeoutSeconds};realCtrlC={hook.RealCtrlCCount - realCtrlCBefore}",
                });
                break;
            }

            // The chord was observed at the hook level; the clipboard sequence
            // number is the arbiter that it really copied. Give the edit
            // control's own write a moment to land.
            var changed = false;
            for (var wait = 0; wait < 2000 && !changed; wait += 50)
            {
                editor.DrainMessages();
                if (ClipboardSequence.GetSequenceNumber() != sequenceBefore)
                {
                    changed = true;
                }

                Thread.Sleep(50);
            }

            if (!changed)
            {
                // A real chord that did not copy: the edit window lost focus to
                // another application between the wait and the keypress. Count
                // it as an error, not as a WM_COPY source - nothing synthetic
                // may stand in for the human gesture.
                context.Error("human-chord-did-not-copy", $"iteration={i};sequenceDelta=0");
                continue;
            }

            ctrlCSources++;

            var notified = context.Signal.Wait(2000);
            Thread.Sleep(250);
            var delta = context.Signal.Count - signalBefore;
            if (delta > 1)
            {
                multiNotifications++;
                context.Error("duplicate-update", $"iteration={i};delta={delta}");
            }

            var sequence = ClipboardSequence.GetSequenceNumber();
            var ownerPid = ClipboardSequence.GetOwnerProcessId();
            var read = context.ReadNow();

            var write = context.NewEvent("write");
            write.Sequence = sequence;
            write.OwnerPid = ownerPid;
            write.Detail = $"source=human;iteration={i};realCtrlC={hook.RealCtrlCCount}";
            context.Emit(write);

            var update = context.NewEvent("clipboard-update");
            update.Sequence = sequence;
            update.OwnerPid = ownerPid;
            update.Suppressed = false;
            update.Reason = notified ? "guard-not-armed" : "no-notification";
            ApplySyncRead(update, read);

            if (!notified)
            {
                context.Error("no-clipboard-update", $"iteration={i};lastError={read.Error}");
            }
            else
            {
                updates++;
            }

            if (read.Success && string.Equals(read.Text, text, StringComparison.Ordinal))
            {
                textMatches++;
                update.Detail = "text-match";
            }
            else
            {
                update.Detail = read.Text is null ? "text-null" : "text-mismatch:" + TextPreview.Truncate(read.Text, 40);
            }

            context.Emit(update);
        }

        hook.Uninstall();
        hook.RequestStop();
        hookThread.Join(5000);

        context.Emit(new TraceEvent
        {
            Run = context.Run,
            Event = "human-wait-end",
            SelfPid = context.SelfProcessId,
            Detail = $"realCtrlC={hook.RealCtrlCCount};realKeyDowns={hook.RealKeyDowns};ctrlCSources={ctrlCSources}",
        });
    }

    // s3 - the same text copied twice in a row --------------------------------
    public static int FixedRepeat(CommandLineOptions options) => Run("s3", options, async context =>
    {
        var rounds = Math.Max(1, options.GetInt("repeat", 10));
        var copies = Math.Max(1, options.GetInt("copies", 2));
        var fixedText = options.Get("text", "clipsprite repeated copy sample");

        var notifications = 0;
        var textMatches = 0;
        var overcountedGroups = 0;
        var copyRetries = 0;
        var fingerprints = new HashSet<string>(StringComparer.Ordinal);

        context.Signal.Drain();

        using var editor = new EditTextWindow();
        editor.SetText(fixedText);

        for (var round = 0; round < rounds; round++)
        {
            for (var copy = 0; copy < copies; copy++)
            {
                var before = context.Signal.Count;

                editor.SelectAll();

                // A WM_COPY issued while another process holds the clipboard returns
                // FALSE and produces no notification at all; the copy itself has to
                // be retried, not just the read that follows it.
                var copyAttempts = 0;
                var copied = editor.Copy();
                foreach (var delay in ClipboardRetryPolicy.DelaysMilliseconds)
                {
                    copyAttempts++;
                    if (copied)
                    {
                        break;
                    }

                    Thread.Sleep(delay);
                    editor.SelectAll();
                    copied = editor.Copy();
                }

                if (!copied)
                {
                    context.Error("copy-failed", $"round={round};copy={copy};attempts={copyAttempts}");
                }

                copyRetries += copyAttempts > 1 ? 1 : 0;

                var notified = context.Signal.Wait(2000);
                Thread.Sleep(200);

                var delta = context.Signal.Count - before;
                if (delta > 1)
                {
                    overcountedGroups++;
                }

                if (notified)
                {
                    notifications++;
                }

                // Read with the production ladder: a single OpenClipboard can lose a
                // race against any other process and return Unavailable.
                var read = await context.Reader.ReadTextIgnoringPrivacyAsync(context.WindowHandle).ConfigureAwait(false);
                var update = context.NewEvent("clipboard-update");
                update.Sequence = ClipboardSequence.GetSequenceNumber();
                update.OwnerPid = ClipboardSequence.GetOwnerProcessId();
                update.Suppressed = false;
                update.Reason = "guard-not-armed";
                ScenarioContext.ApplyRead(update, read, read.Text);

                if (read.Success && read.Text is not null && update.Fingerprint is not null)
                {
                    fingerprints.Add(update.Fingerprint);
                }

                if (read.Success && string.Equals(read.Text, fixedText, StringComparison.Ordinal))
                {
                    textMatches++;
                }

                update.Detail = $"round={round};copy={copy};notified={(notified ? "yes" : "no")};delta={delta}";
                context.Emit(update);
            }
        }

        var expected = rounds * copies;
        context.Summary(
            $"rounds={rounds};copiesPerRound={copies};iterations={expected};notifications={notifications};" +
            $"expected={expected};textMatches={textMatches};distinctFingerprints={fingerprints.Count};" +
            $"overcountedGroups={overcountedGroups};copyRetries={copyRetries}");
    });

    // s4 - our own write must suppress ---------------------------------------
    public static int SelfWrite(CommandLineOptions options) => Run("s4", options, async context =>
    {
        var repeat = Math.Max(1, options.GetInt("repeat", 20));
        var baseText = options.Get("text", "clipsprite self-write sample");

        var guard = ClipboardSequence.CreateGuard();
        var suppressed = 0;
        var byOwner = 0;
        var byNullOwner = 0;
        var notSuppressed = 0;
        var totalWriteAttempts = 0;
        var sequenceDeltas = new List<long>();

        context.Signal.Drain();

        for (var i = 0; i < repeat; i++)
        {
            var text = $"{baseText} #{i}";

            // Alternate the owner: the supported path (our message window) and the
            // unsupported one (NULL owner) so the trace shows both classifications.
            var useWindowOwner = i % 2 == 0;
            var ownerHandle = useWindowOwner ? context.WindowHandle : IntPtr.Zero;

            var sequenceBefore = ClipboardSequence.GetSequenceNumber();
            guard.Arm(sequenceBefore);

            var (write, writeAttempts) = ClipboardWriter.WriteTextWithRetry(text, ownerHandle);
            totalWriteAttempts += writeAttempts;

            var writeEvent = context.NewEvent("write");
            writeEvent.Sequence = write.SequenceAfter;
            writeEvent.OwnerPid = write.OwnerProcessId;
            writeEvent.Code = write.Error;
            writeEvent.Detail = $"owner={(useWindowOwner ? "window" : "null")};iteration={i};sequenceDelta={write.SequenceDelta};attempts={writeAttempts}";
            context.Emit(writeEvent);

            if (!write.Success)
            {
                context.Error("write-failed", $"iteration={i}", write.Error);
                continue;
            }

            var notified = await context.Signal.WaitAsync(2000).ConfigureAwait(false);
            var read = await context.Reader.ReadTextIgnoringPrivacyAsync(context.WindowHandle).ConfigureAwait(false);
            var currentSequence = ClipboardSequence.GetSequenceNumber();
            var ownerPid = ClipboardSequence.GetOwnerProcessId();

            var decision = guard.Evaluate(ownerPid, context.SelfProcessId, currentSequence);

            var update = context.NewEvent("clipboard-update");
            update.Sequence = currentSequence;
            update.OwnerPid = ownerPid;
            update.Suppressed = decision.Suppress;
            update.Reason = decision.Reason;
            ScenarioContext.ApplyRead(update, read, read.Text);
            update.Detail = $"owner={(useWindowOwner ? "window" : "null")};iteration={i};notified={(notified ? "yes" : "no")}";
            context.Emit(update);

            if (!notified)
            {
                context.Error("no-clipboard-update-after-write", $"iteration={i}");
            }

            sequenceDeltas.Add(currentSequence - sequenceBefore);

            if (decision.Suppress)
            {
                suppressed++;
                if (string.Equals(decision.Reason, "self-owner", StringComparison.Ordinal))
                {
                    byOwner++;
                }
                else if (string.Equals(decision.Reason, "self-null-owner", StringComparison.Ordinal))
                {
                    byNullOwner++;
                }
            }
            else
            {
                notSuppressed++;
            }
        }

        context.Summary(
            $"iterations={repeat};suppressed={suppressed};selfOwner={byOwner};selfNullOwner={byNullOwner};" +
            $"notSuppressed={notSuppressed};windowOwnerRounds={(repeat + 1) / 2};nullOwnerRounds={repeat / 2};" +
            $"writeAttempts={totalWriteAttempts};" +
            $"sequenceDeltas={string.Join('|', sequenceDeltas)}");
    });

    // s5 - another process writes, must be classified external ----------------
    public static int ForeignWrite(CommandLineOptions options) => Run("s5", options, async context =>
    {
        var repeat = Math.Max(1, options.GetInt("repeat", 20));
        var baseText = options.Get("text", "clipsprite foreign sample");

        // The guard stays idle: S5 asks what happens when another process writes
        // while we have nothing pending. Arming it here would be the collision case
        // instead (see the SelfWriteGuard remarks: an armed guard claims the next
        // NULL-owner write, whoever made it), not the external-write case.
        var guard = ClipboardSequence.CreateGuard();
        var classifiedForeign = 0;
        var misclassifiedSelf = 0;

        context.Signal.Drain();

        for (var i = 0; i < repeat; i++)
        {
            var text = $"{baseText} #{i}";

            using var child = StartChild($"--role foreign-writer --text \"{text}\" --delay-ms 200");
            var childLine = await ReadLineAsync(child, TimeSpan.FromSeconds(10)).ConfigureAwait(false);
            child.WaitForExit(10000);

            var notified = await context.Signal.WaitAsync(3000).ConfigureAwait(false);
            var read = await context.Reader.ReadTextIgnoringPrivacyAsync(context.WindowHandle).ConfigureAwait(false);
            var currentSequence = ClipboardSequence.GetSequenceNumber();
            var ownerPid = ClipboardSequence.GetOwnerProcessId();

            var decision = guard.Evaluate(ownerPid, context.SelfProcessId, currentSequence);

            var update = context.NewEvent("clipboard-update");
            update.Sequence = currentSequence;
            update.OwnerPid = ownerPid;
            update.Suppressed = decision.Suppress;
            update.Reason = decision.Reason;
            ScenarioContext.ApplyRead(update, read, read.Text);
            update.Detail = $"childPid={child.Id};iteration={i};notified={(notified ? "yes" : "no")};guardArmed=false";
            context.Emit(update);

            if (notified && read.Success && string.Equals(read.Text, text, StringComparison.Ordinal))
            {
                // The foreign payload really did land on the clipboard.
                if (decision.Suppress)
                {
                    misclassifiedSelf++;
                }
                else
                {
                    classifiedForeign++;
                }
            }
        }

        context.Summary(
            $"iterations={repeat};classifiedForeign={classifiedForeign};misclassifiedSelf={misclassifiedSelf};" +
            $"guardArmed=false;childResolution=null-owner");
    });

    // s6 - capture rate while another process holds the clipboard -------------
    public static int Busy(CommandLineOptions options) => Run("s6", options, async context =>
    {
        var holdLevels = ParseIntegerList(options.Get("hold-ms", "100,300,500,700,1000,1200"));
        var iterations = Math.Max(1, options.GetInt("iterations", 10));

        var perLevel = new List<string>();

        foreach (var hold in holdLevels)
        {
            var captured = 0;

            for (var i = 0; i < iterations; i++)
            {
                var text = $"clipsprite busy sample hold{hold} iteration{i}";

                context.Signal.Drain();

                using var child = StartChild($"--role busy-holder --text \"{text}\" --hold-ms {hold}");

                // The child writes first and takes the lock afterwards, so the
                // "written" line alone is not enough: reading on it would race the
                // lock and always succeed. Wait for the "holding" line, which the
                // child prints after OpenClipboard has returned.
                var writtenLine = await ReadLineAsync(child, TimeSpan.FromSeconds(10)).ConfigureAwait(false);
                var readyLine = await ReadLineAsync(child, TimeSpan.FromSeconds(10)).ConfigureAwait(false);

                var read = await context.Reader.ReadTextIgnoringPrivacyAsync(context.WindowHandle).ConfigureAwait(false);

                var update = context.NewEvent("clipboard-update");
                ScenarioContext.ApplyRead(update, read, read.Text);
                update.Suppressed = false;
                update.Reason = read.Success ? "captured" : "read-failed";
                update.OwnerPid = read.Success ? 0u : null;
                update.Detail =
                    $"holdMs={hold};iteration={i};attempts={read.Attempts};waitedMs={read.WaitedMilliseconds};" +
                    $"error={read.LastError};childWritten={(string.IsNullOrEmpty(writtenLine) ? "no" : "yes")};" +
                    $"childHolding={(readyLine.Contains("\"holding\"", StringComparison.Ordinal) ? "yes" : "no")};" +
                    $"childHeld={(readyLine.Contains("\"opened\":true", StringComparison.Ordinal) ? "yes" : "no")}";
                context.Emit(update);

                if (read.Success)
                {
                    captured++;
                }

                child.WaitForExit(15000);
            }

            perLevel.Add($"hold{hold}={captured}/{iterations}");
        }

        var budget = ClipboardRetryPolicy.TotalBudgetMilliseconds;
        context.Summary(
            $"holdLevels={holdLevels.Count};iterationsPerLevel={iterations};retryLadderTotalMs={budget};" +
            string.Join(';', perLevel));
    });

    // driver: run every scenario as its own process --------------------------
    public static int All(CommandLineOptions options)
    {
        var outDirectory = options.Get("out-dir", "artifacts/traces/task-0.2A");
        Directory.CreateDirectory(outDirectory);

        var plan = new (string Run, string Arguments)[]
        {
            ("s1", "clipboard watch --seconds 10"),
            ("s2", "clipboard select-only --repeat 5"),
            ("s3", "clipboard copy-edit --repeat 5"),
            ("s4", "clipboard self-write --repeat 6"),
            ("s5", "clipboard foreign-write --repeat 3"),
            ("s6", "clipboard busy --iterations 10"),
            ("s7", "keyboard hook --seconds 20"),
            ("s8", "keyboard rawinput --seconds 20"),
        };

        var failures = 0;
        foreach (var (run, arguments) in plan)
        {
            var outPath = Path.Combine(outDirectory, run, "events.jsonl");
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outPath))!);

            using var child = StartChild($"{arguments} --out \"{outPath}\"");
            child.StandardOutput.ReadToEnd();
            child.WaitForExit();

            Console.WriteLine($"{run}: exit {child.ExitCode} -> {outPath}");
            if (child.ExitCode != 0)
            {
                failures++;
            }
        }

        return failures == 0 ? 0 : 4;
    }

    private static void ApplySyncRead(
        TraceEvent traceEvent,
        (bool Success, string? Text, IReadOnlyList<string> Formats, int Error) read)
    {
        traceEvent.Formats = read.Formats.ToArray();
        traceEvent.Kind = read.Success ? "Text" : "Unavailable";

        if (read.Success && read.Text is not null)
        {
            traceEvent.Fingerprint = ClipboardFingerprint.Compute(
                ClipboardPayloadKind.Text,
                System.Text.Encoding.UTF8.GetBytes(read.Text));
        }
    }

    // shared plumbing --------------------------------------------------------
    private static int Run(string run, CommandLineOptions options, Func<ScenarioContext, Task> body)
    {
        var outPath = options.Get("out", string.Empty);
        if (string.IsNullOrWhiteSpace(outPath))
        {
            Console.Error.WriteLine("--out <path.jsonl> is required");
            return 2;
        }

        using var trace = new JsonlTraceWriter(outPath);
        using var window = new ClipboardMessageWindow($"ClipSpriteSpike-{run}");
        var signal = new ClipboardUpdateSignal();
        window.ClipboardUpdate += signal.Pulse;
        using var watcher = new ClipboardWatcher(window);

        var selfProcessId = (uint)Environment.ProcessId;

        if (!watcher.TryAttach(out var attachError))
        {
            trace.Write(new TraceEvent
            {
                Run = run,
                Event = "error",
                SelfPid = selfProcessId,
                Reason = "add-clipboard-format-listener-failed",
                Code = attachError,
            });
            trace.Write(new TraceEvent
            {
                Run = run,
                Event = "run-summary",
                SelfPid = selfProcessId,
                Detail = "aborted=add-clipboard-format-listener-failed",
            });
            return 3;
        }

        var context = new ScenarioContext(run, trace, signal, new ClipboardReader(), window.Handle, selfProcessId);

        context.Emit(new TraceEvent
        {
            Run = run,
            Event = "run-start",
            SelfPid = selfProcessId,
            Detail = $"window={window.Handle};thread={window.ThreadId};process={selfProcessId}",
        });

        var exitCode = 0;
        var worker = new Thread(() =>
        {
            try
            {
                body(context).GetAwaiter().GetResult();
            }
            catch (Exception ex)
            {
                exitCode = 4;
                context.Error("scenario-exception", ex.ToString());
            }
            finally
            {
                window.RequestStop();
            }
        })
        {
            IsBackground = true,
            Name = "scenario-" + run,
        };

        worker.Start();
        window.RunMessageLoop();

        if (!worker.Join(WorkerJoinTimeout))
        {
            exitCode = 5;
            context.Error("scenario-timeout", WorkerJoinTimeout.ToString());
        }

        trace.Flush();
        return context.ExitCodeOverride ?? exitCode;
    }

    private static Process StartChild(string arguments)
    {
        var executable = Environment.ProcessPath
            ?? throw new InvalidOperationException("cannot determine the spike executable path");

        // The spike is launched through the pinned host, so ProcessPath is
        // dotnet.exe: the child command line then has to lead with our assembly.
        var entryAssembly = Environment.GetCommandLineArgs()[0];
        var prefix = executable.EndsWith("dotnet.exe", StringComparison.OrdinalIgnoreCase) &&
                     entryAssembly.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)
            ? $"\"{entryAssembly}\" "
            : string.Empty;

        var startInfo = new ProcessStartInfo(executable, prefix + arguments)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };

        return Process.Start(startInfo) ?? throw new InvalidOperationException("child process did not start");
    }

    private static async Task<string> ReadLineAsync(Process process, TimeSpan timeout)
    {
        var lineTask = process.StandardOutput.ReadLineAsync();
        var completed = await Task.WhenAny(lineTask, Task.Delay(timeout)).ConfigureAwait(false);
        return completed == lineTask ? (await lineTask.ConfigureAwait(false) ?? string.Empty) : string.Empty;
    }

    private static List<int> ParseIntegerList(string value)
    {
        var levels = new List<int>();
        foreach (var part in value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (int.TryParse(part, out var parsed) && parsed >= 0)
            {
                levels.Add(parsed);
            }
        }

        if (levels.Count == 0)
        {
            levels.Add(0);
        }

        return levels;
    }
}
