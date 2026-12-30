using System.Diagnostics;
using System.Runtime.InteropServices;
using ClipSprite.Platform.Windows.Clipboard;

namespace ClipSprite.Platform.Windows.Input;

/// <summary>
/// A <c>WH_KEYBOARD_LL</c> hook that measures its own callback cost.
/// </summary>
/// <remarks>
/// This is the spike's answer to "can a global low-level keyboard hook be
/// installed and stay cheap?". Everything the callback does is deliberately
/// allocation-free and bounded: the parameters are read with
/// <see cref="Marshal.ReadInt32(IntPtr, int)"/> at the documented
/// <c>KBDLLHOOKSTRUCT</c> offsets instead of being marshalled into a struct,
/// samples go into arrays allocated up front, and nothing is written to a file
/// or a console from inside the callback. The allocation proof is
/// <see cref="GC.GetAllocatedBytesForCurrentThread"/> sampled at callback entry
/// and exit.
///
/// The hook procedure itself lives on a delegate field so the garbage collector
/// cannot move it out from under the OS, and it always calls
/// <c>CallNextHookEx</c>: a low-level hook that swallows keys silently breaks
/// the whole desktop.
/// </remarks>
public sealed class KeyboardHook : IDisposable
{
    /// <summary><c>WH_KEYBOARD_LL</c>.</summary>
    public const int WH_KEYBOARD_LL = 13;

    /// <summary><c>WM_KEYDOWN</c>.</summary>
    public const uint WM_KEYDOWN = 0x0100;

    /// <summary><c>WM_KEYUP</c>.</summary>
    public const uint WM_KEYUP = 0x0101;

    /// <summary><c>WM_SYSKEYDOWN</c>.</summary>
    public const uint WM_SYSKEYDOWN = 0x0104;

    /// <summary><c>WM_SYSKEYUP</c>.</summary>
    public const uint WM_SYSKEYUP = 0x0105;

    /// <summary><c>LLKHF_INJECTED</c>: the key came from <c>SendInput</c>, not a real keyboard.</summary>
    public const uint LLKHF_INJECTED = 0x00000010;

    private const ushort VkControl = 0x11;
    private const ushort VkLeftControl = 0xA2;
    private const ushort VkRightControl = 0xA3;
    private const ushort VkC = 0x43;
    private const ushort VkX = 0x58;
    private const ushort VkV = 0x56;
    private const ushort VkInsert = 0x2D;
    private const ushort VkDelete = 0x2E;
    private const ushort VkShift = 0x10;
    private const ushort VkMenu = 0x12;
    private const ushort VkLWin = 0x5B;
    private const ushort VkRWin = 0x5C;

    private readonly InputNativeMethods.HookProcDelegate _hookProcedure; // rooted: the OS keeps only the address
    private readonly long[] _callbackMicroseconds;
    private readonly long[] _allocatedBytes;
    private readonly long[] _dispatchMicroseconds;
    private readonly PendingInjection[] _pendingInjections;
    private readonly Stopwatch _clock = Stopwatch.StartNew();

    private IntPtr _hookHandle;
    private uint _hookThreadId;
    private int _nextSample;
    private long _totalSamples;
    private int _dispatchSampleCount;
    private int _pendingNext;
    private int _allocationViolations;
    private long _injectedKeyDowns;
    private long _realKeyDowns;
    private long _realCtrlCDown;
    private long _realCtrlXDown;
    private long _lastRealCtrlCTickMs;
    private long _lastRealCtrlXTickMs;
    private long _lastRealPasteTickMs;
    private long _ctrlCDown;
    private long _ctrlXDown;

    // Per-virtual-key injected key-down counters, so a surplus can be attributed
    // to a key code we never sent instead of being mistaken for a lost sample.
    // Fixed 256 slots: writing inside the callback must not allocate.
    private readonly int[] _injectedDownsByVirtualKey = new int[256];
    private bool _controlDown;
    private bool _disposed;

    /// <summary>Creates a hook that can retain <paramref name="sampleCapacity"/> callbacks.</summary>
    public KeyboardHook(int sampleCapacity = 16_384)
    {
        if (sampleCapacity <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(sampleCapacity));
        }

        _callbackMicroseconds = new long[sampleCapacity];
        _allocatedBytes = new long[sampleCapacity];
        _dispatchMicroseconds = new long[64];
        _pendingInjections = new PendingInjection[64];
        _hookProcedure = HookProcedure;
    }

    /// <summary>True once the hook is installed.</summary>
    public bool IsInstalled => _hookHandle != IntPtr.Zero;

    /// <summary>Win32 error of the last failed install (0 when the install succeeded).</summary>
    public int InstallError { get; private set; }

    /// <summary>Number of callback samples currently retained.</summary>
    public int SampleCount => (int)Math.Min(Interlocked.Read(ref _totalSamples), _callbackMicroseconds.Length);

    /// <summary>Callbacks measured in total, including the ones the ring overwrote.</summary>
    public long TotalCallbackCount => Interlocked.Read(ref _totalSamples);

    /// <summary>Oldest samples discarded because the ring was full.</summary>
    public int DroppedSamples => (int)Math.Max(0, Interlocked.Read(ref _totalSamples) - _callbackMicroseconds.Length);

    /// <summary>Key-down events reported as injected by the OS.</summary>
    public long InjectedKeyDowns => Interlocked.Read(ref _injectedKeyDowns);

    /// <summary>Key-down events that came from the physical keyboard while the hook was up.</summary>
    public long RealKeyDowns => Interlocked.Read(ref _realKeyDowns);

    /// <summary>Injected key-downs for one virtual-key code (trace/diagnostic only).</summary>
    public int InjectedKeyDownsFor(ushort virtualKey) =>
        virtualKey < 256 ? Volatile.Read(ref _injectedDownsByVirtualKey[virtualKey]) : 0;

    /// <summary>Every virtual-key code that produced injected key-downs, with counts.</summary>
    public string DescribeInjectedKeyDowns()
    {
        var parts = new List<string>();
        for (var key = 0; key < _injectedDownsByVirtualKey.Length; key++)
        {
            var count = Volatile.Read(ref _injectedDownsByVirtualKey[key]);
            if (count > 0)
            {
                parts.Add($"{key}:{count}");
            }
        }

        return string.Join(',', parts);
    }

    /// <summary>Injected Ctrl+C chords observed.</summary>
    public long CtrlCCount => Interlocked.Read(ref _ctrlCDown);

    /// <summary>
    /// Real (non-injected) Ctrl+C chords observed - the S2b stimulus counter.
    /// Only key-downs with <c>LLKHF_INJECTED</c> clear ever land here, so an
    /// injector can never raise it; the physical keyboard is the only source.
    /// </summary>
    public long RealCtrlCCount => Interlocked.Read(ref _realCtrlCDown);

    /// <summary>Injected Ctrl+X chords observed.</summary>
    public long CtrlXCount => Interlocked.Read(ref _ctrlXDown);

    /// <summary>Real (non-injected) Ctrl+X chords observed; same guarantee as <see cref="RealCtrlCCount"/>.</summary>
    public long RealCtrlXCount => Interlocked.Read(ref _realCtrlXDown);

    /// <summary>
    /// <see cref="Environment.TickCount64"/> of the last real Ctrl+C chord, or 0
    /// when the physical keyboard never produced one since install.
    /// </summary>
    public long LastRealCtrlCTickMs => Interlocked.Read(ref _lastRealCtrlCTickMs);

    /// <summary>Same as <see cref="LastRealCtrlCTickMs"/>, for Ctrl+X.</summary>
    public long LastRealCtrlXTickMs => Interlocked.Read(ref _lastRealCtrlXTickMs);

    /// <summary>
    /// Tick of the last real paste chord (Ctrl+V or Shift+Insert), or 0. A paste
    /// makes some programs rewrite the clipboard, and that rewrite must not be
    /// mistaken for a copy.
    /// </summary>
    public long LastRealPasteTickMs => Interlocked.Read(ref _lastRealPasteTickMs);

    /// <summary>Callbacks in which the hook thread allocated memory (must stay 0).</summary>
    public int AllocationViolations => Volatile.Read(ref _allocationViolations);

    /// <summary>Number of inject-to-callback delays that could be paired.</summary>
    public int DispatchSampleCount => Volatile.Read(ref _dispatchSampleCount);

    /// <summary>
    /// Installs the hook and blocks until the OS accepted it. Must be called on
    /// the thread that will pump messages (the low-level hook is thread-bound).
    /// </summary>
    /// <param name="forceFailure">
    /// When true the function reports a failure without calling
    /// <c>SetWindowsHookEx</c> at all - the S8 degraded-path branch. The injected
    /// error code is <c>ERROR_ACCESS_DENIED</c> so the caller exercises exactly the
    /// same handling as a real refusal.
    /// </param>
    public bool TryInstall(bool forceFailure = false)
    {
        if (forceFailure)
        {
            InstallError = Clipboard.NativeMethods.ERROR_ACCESS_DENIED;
            return false;
        }

        // A thread has no message queue until it asks for one, and the OS cannot
        // deliver low-level hook callbacks into a queue that does not exist yet.
        // One PeekMessage creates it; without this the hook installs, "works" for a
        // handful of keys and then goes silent.
        _ = NativeMethods.PeekMessage(out _, IntPtr.Zero, 0, 0, 0);

        _hookHandle = InputNativeMethods.SetWindowsHookExW(
            WH_KEYBOARD_LL,
            _hookProcedure,
            NativeMethods.GetModuleHandle(null),
            0);

        if (_hookHandle == IntPtr.Zero)
        {
            InstallError = Marshal.GetLastWin32Error();
            return false;
        }

        _hookThreadId = InputNativeMethods.GetCurrentThreadId();
        return true;
    }

    /// <summary>Unhooks. Safe to call from any thread.</summary>
    public void Uninstall()
    {
        var handle = Interlocked.Exchange(ref _hookHandle, IntPtr.Zero);
        if (handle != IntPtr.Zero)
        {
            _ = InputNativeMethods.UnhookWindowsHookEx(handle);
        }
    }

    /// <summary>
    /// Records that a synthetic key press is about to be sent, so the callback can
    /// report how long the system took to deliver it. The entry is matched by
    /// virtual-key code on the next injected key-down for that key.
    /// </summary>
    public void NoteInjection(ushort virtualKey)
    {
        var slot = _pendingNext % _pendingInjections.Length;
        _pendingInjections[slot] = new PendingInjection { VirtualKey = virtualKey, Timestamp = _clock.ElapsedTicks };
        _pendingNext = slot + 1;
    }

    /// <summary>
    /// Drops the pending injection recorded by the last <see cref="NoteInjection"/>.
    /// Used when <c>SendInput</c> was refused: the expected callback never comes, and
    /// leaving the entry behind would pair a later key with a stale timestamp and
    /// report a bogus dispatch delay.
    /// </summary>
    public void DiscardInjection()
    {
        var slot = (_pendingNext - 1 + _pendingInjections.Length) % _pendingInjections.Length;
        _pendingInjections[slot] = default;
        _pendingNext = slot;
    }

    /// <summary>Blocks, dispatching messages, until <see cref="RequestStop"/>.</summary>
    public void RunMessageLoop()
    {
        while (true)
        {
            var result = NativeMethods.GetMessage(out var message, IntPtr.Zero, 0, 0);
            if (result <= 0)
            {
                // Diagnostics, not behaviour: a hook thread that exits early is the
                // difference between "the OS never called us" and "we stopped asking".
                LoopExitReason = result;
                break;
            }

            _ = NativeMethods.TranslateMessage(ref message);
            _ = NativeMethods.DispatchMessage(ref message);
            LoopIterations++;
        }
    }

    /// <summary>Messages the hook thread dispatched.</summary>
    public long LoopIterations { get; private set; }

    /// <summary>GetMessage result that ended the loop (0 = WM_QUIT, -1 = error).</summary>
    public int LoopExitReason { get; private set; }

    /// <summary>Posts a quit message to the hook thread.</summary>
    public void RequestStop()
    {
        var threadId = _hookThreadId;
        if (threadId != 0)
        {
            _ = NativeMethods.PostThreadMessage(threadId, NativeMethods.WM_QUIT, IntPtr.Zero, IntPtr.Zero);
        }
    }

    /// <summary>Callback durations in microseconds, ascending. Copied for statistics.</summary>
    public long[] CopyCallbackMicroseconds()
    {
        var count = SampleCount;
        var copy = new long[count];
        Array.Copy(_callbackMicroseconds, copy, count);
        Array.Sort(copy);
        return copy;
    }

    /// <summary>Inject-to-callback delays in microseconds, ascending.</summary>
    public long[] CopyDispatchMicroseconds()
    {
        var count = Volatile.Read(ref _dispatchSampleCount);
        var copy = new long[Math.Min(count, _dispatchMicroseconds.Length)];
        Array.Copy(_dispatchMicroseconds, copy, copy.Length);
        Array.Sort(copy);
        return copy;
    }

    /// <summary>Largest allocation observed inside a single callback, in bytes.</summary>
    public long MaxCallbackAllocatedBytes()
    {
        var max = 0L;
        var count = SampleCount;
        for (var i = 0; i < count; i++)
        {
            if (_allocatedBytes[i] > max)
            {
                max = _allocatedBytes[i];
            }
        }

        return max;
    }

    /// <summary>Nearest-rank percentile of the measured callback durations.</summary>
    public long PercentileMicroseconds(double percentile)
    {
        var count = SampleCount;
        if (count == 0)
        {
            return 0;
        }

        var sorted = CopyCallbackMicroseconds();
        var rank = (int)Math.Ceiling(percentile / 100.0 * sorted.Length) - 1;
        return sorted[Math.Clamp(rank, 0, sorted.Length - 1)];
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Uninstall();
    }

    private static long TicksToMicroseconds(long ticks) =>
        (long)(ticks * 1_000_000.0 / Stopwatch.Frequency);

    private static bool KeyIsDown(int virtualKey) =>
        (InputNativeMethods.GetAsyncKeyState(virtualKey) & 0x8000) != 0;

    private IntPtr HookProcedure(int nCode, IntPtr wParam, IntPtr lParam)
    {
        var entry = Stopwatch.GetTimestamp();
        var allocatedBefore = GC.GetAllocatedBytesForCurrentThread();

        if (nCode >= 0)
        {
            const int VkOffset = 0;      // KBDLLHOOKSTRUCT.vkCode
            const uint FlagsOffset = 8;  // KBDLLHOOKSTRUCT.flags

            var message = (uint)wParam;
            var virtualKey = (ushort)Marshal.ReadInt32(lParam, VkOffset);
            var flags = (uint)Marshal.ReadInt32(lParam, (int)FlagsOffset);
            var injected = (flags & LLKHF_INJECTED) != 0;
            var isDown = message is WM_KEYDOWN or WM_SYSKEYDOWN;

            if (isDown)
            {
                if (injected)
                {
                    Interlocked.Increment(ref _injectedKeyDowns);

                    if (virtualKey < 256)
                    {
                        Interlocked.Increment(ref _injectedDownsByVirtualKey[virtualKey]);
                    }

                    ObserveInjected(virtualKey);
                }
                else
                {
                    Interlocked.Increment(ref _realKeyDowns);

                    // A real Ctrl press still has to update the modifier state, or
                    // a user pressing Ctrl+C would be counted as a bare C. The C
                    // key-down while Ctrl is held is the real chord S2b waits for.
                    if (virtualKey is VkControl or VkLeftControl or VkRightControl)
                    {
                        _controlDown = true;
                    }
                    else if (virtualKey is VkC or VkX or VkV or VkInsert or VkDelete)
                    {
                        // The flag alone can go stale: a Ctrl release the hook
                        // never saw (a lock screen, an elevated window) would
                        // leave it set and turn every later plain C into a
                        // "Ctrl+C". The physical state is the authority.
                        var ctrl = _controlDown && KeyIsDown(VkControl);
                        _controlDown = ctrl;
                        var shift = KeyIsDown(VkShift);
                        var alt = KeyIsDown(VkMenu);
                        var win = KeyIsDown(VkLWin) || KeyIsDown(VkRWin);

                        switch (ClipboardChord.Classify(virtualKey, ctrl, shift, alt, win))
                        {
                            case ClipboardChordKind.Copy:
                                Interlocked.Increment(ref _realCtrlCDown);
                                Interlocked.Exchange(ref _lastRealCtrlCTickMs, Environment.TickCount64);
                                break;
                            case ClipboardChordKind.Cut:
                                // The intent gate needs cut too: it also puts
                                // content on the clipboard, and the owner
                                // expects a celebration.
                                Interlocked.Increment(ref _realCtrlXDown);
                                Interlocked.Exchange(ref _lastRealCtrlXTickMs, Environment.TickCount64);
                                break;
                            case ClipboardChordKind.Paste:
                                Interlocked.Exchange(ref _lastRealPasteTickMs, Environment.TickCount64);
                                break;
                        }
                    }
                }
            }
            else if (message is WM_KEYUP or WM_SYSKEYUP)
            {
                if (virtualKey is VkControl or VkLeftControl or VkRightControl)
                {
                    _controlDown = false;
                }
            }
        }

        var allocatedAfter = GC.GetAllocatedBytesForCurrentThread();
        var exit = Stopwatch.GetTimestamp();

        Record(allocatedAfter - allocatedBefore, exit - entry);

        return InputNativeMethods.CallNextHookEx(IntPtr.Zero, nCode, wParam, lParam);
    }

    private void ObserveInjected(ushort virtualKey)
    {
        if (virtualKey is VkControl or VkLeftControl or VkRightControl)
        {
            _controlDown = true;
        }
        else if (_controlDown && virtualKey == VkC)
        {
            Interlocked.Increment(ref _ctrlCDown);
        }
        else if (_controlDown && virtualKey == VkX)
        {
            Interlocked.Increment(ref _ctrlXDown);
        }

        var now = _clock.ElapsedTicks;
        for (var i = 0; i < _pendingInjections.Length; i++)
        {
            var slot = ((_pendingNext - 1 - i) % _pendingInjections.Length + _pendingInjections.Length) % _pendingInjections.Length;
            ref var pending = ref _pendingInjections[slot];
            if (pending.VirtualKey != virtualKey)
            {
                continue;
            }

            var delay = TicksToMicroseconds(now - pending.Timestamp);
            pending.VirtualKey = 0;

            var index = Volatile.Read(ref _dispatchSampleCount);
            if (index < _dispatchMicroseconds.Length)
            {
                _dispatchMicroseconds[index] = delay;
                Volatile.Write(ref _dispatchSampleCount, index + 1);
            }

            break;
        }
    }

    private void Record(long allocatedBytes, long elapsedTicks)
    {
        // Fixed-size ring: a 60 s round at 40 chords/s is ~5k callbacks, but a busy
        // desktop can deliver far more, and the hook must never grow a collection
        // from inside the callback. The oldest sample is overwritten and counted.
        var index = _nextSample;
        _callbackMicroseconds[index] = TicksToMicroseconds(elapsedTicks);
        _allocatedBytes[index] = allocatedBytes;

        _nextSample = index + 1 == _callbackMicroseconds.Length ? 0 : index + 1;
        _ = Interlocked.Increment(ref _totalSamples);

        if (allocatedBytes != 0)
        {
            Interlocked.Increment(ref _allocationViolations);
        }
    }

    private struct PendingInjection
    {
        public ushort VirtualKey;
        public long Timestamp;
    }
}
