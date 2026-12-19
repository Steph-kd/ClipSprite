using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Text;

namespace ClipSprite.Platform.Windows.Uia;

/// <summary>
/// Reads the current text selection rectangle of a window through UI Automation.
/// </summary>
/// <remarks>
/// <para>
/// UIA is a cross-process COM call. Neither the call itself nor a
/// <see cref="CancellationToken"/> can interrupt a provider that has stopped
/// responding, so a token alone cannot bound the wait. The design here is
/// therefore: run the entire probe on a thread-pool thread (MTA, which is what
/// UIA wants - an <c>[STAThread]</c> caller would pay for COM marshalling on
/// every call), wait for it with a deadline on the calling thread, and on
/// deadline expiry abandon the task and return <c>Found=false</c>.
/// </para>
/// <para>
/// Abandoned probes are counted rather than awaited: an abandoned thread can
/// outlive the call for as long as the provider keeps it blocked, and the task
/// book requires that count to be reported.
/// </para>
/// <para>
/// This method never throws. Every failure mode comes back as a
/// <see cref="SelectionProbeResult"/> with a non-null
/// <see cref="SelectionProbeResult.FailureReason"/>.
/// </para>
/// </remarks>
public static class UiaSelectionProbe
{
    /// <summary>Default probe budget (task book Step 4.4).</summary>
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromMilliseconds(150);

    /// <summary>
    /// The process that owns <paramref name="hwnd"/>, for the self-target gate
    /// (task M2-4C, P0-A).
    /// </summary>
    /// <remarks>
    /// Returns 0 when the Win32 call fails: per <see cref="UiaTargetPolicy"/>,
    /// 0 means "unknown" and is deliberately NOT treated as self.
    /// </remarks>
    public static uint ResolveTargetProcessId(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero)
        {
            return 0;
        }

        return UiaNativeMethods.GetWindowThreadProcessId(hwnd, out var pid) == 0 ? 0u : pid;
    }

    /// <summary>
    /// Narrowest rectangle accepted as a selection.
    /// </summary>
    /// <remarks>
    /// A collapsed selection - a caret - is reported by UIA as a real range with
    /// a real rectangle, typically 1-2 px wide. Treating that as "the user
    /// selected something" would draw a halo around a caret, which is the same
    /// class of mistake as drawing one around a guess. Two pixels covers the
    /// thinnest legitimate vertical text selection while still rejecting a
    /// caret.
    /// </remarks>
    public const int MinimumSelectionExtentPx = 2;

    internal const string SourceTextPattern = "uia-textpattern";
    internal const string SourceSelectionPattern = "uia-selectionpattern";
    internal const string SourceNone = "uia";

    /// <summary>
    /// How a TextPattern selection's count is described. Deliberately not
    /// "line count": one visual line can come back as several rectangles.
    /// </summary>
    public const string RectangleCountSource =
        "rectangle count from GetBoundingRectangles(); not guaranteed visual line count";

    /// <summary>Why a degenerate selection has no count at all.</summary>
    public const string DegenerateRectangleCountSource =
        "not measured: the selection is degenerate";

    /// <summary>Why a SelectionPattern selection has no line count.</summary>
    public const string SelectionPatternCountSource =
        "SelectionPattern reports one bounding rectangle; the line count is not observable on this path";

    private static int _abandonedProbes;

    /// <summary>
    /// Probes abandoned because the deadline expired before the provider
    /// answered. These threads may still be blocked inside COM.
    /// </summary>
    public static int AbandonedProbeCount => Volatile.Read(ref _abandonedProbes);

    /// <summary>
    /// Tries to read the selection rectangle of <paramref name="hwnd"/> within
    /// <paramref name="timeout"/>.
    /// </summary>
    /// <param name="hwnd">Window handle owned by the application being probed.</param>
    /// <param name="timeout">Budget for the whole probe. Non-positive means <see cref="DefaultTimeout"/>.</param>
    /// <param name="cancellationToken">Observed before dispatch and during the wait.</param>
    public static SelectionProbeResult TryGetSelectionRect(
        IntPtr hwnd,
        TimeSpan timeout,
        CancellationToken cancellationToken) =>
        ToSelectionProbeResult(TryGetSelectionDetail(hwnd, timeout, cancellationToken));

    /// <summary>
    /// Projects a <see cref="SelectionProbeDetail"/> onto the narrower
    /// <see cref="SelectionProbeResult"/>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Deliberately a pure function of its argument: it performs no probing, so
    /// the two entry points cannot drift apart, and the rounding rule can be
    /// tested directly against a constructed detail instead of against whatever
    /// a live provider happens to answer on this run.
    /// </para>
    /// <para>
    /// The earlier test version compared the results of two independent probes
    /// for equality of <see cref="SelectionProbeResult.FailureReason"/>, which
    /// made a passing test depend on the machine answering
    /// <c>element-not-available</c> twice rather than <c>timeout</c> once - a
    /// property of the environment, not of this code. The projection is now
    /// testable without a probe at all.
    /// </para>
    /// <para>
    /// Public rather than internal because the test project has no
    /// <c>InternalsVisibleTo</c> grant and this task may not add one.
    /// </para>
    /// </remarks>
    public static SelectionProbeResult ToSelectionProbeResult(SelectionProbeDetail detail) =>
        new(
            detail.Found,
            (int)Math.Round(detail.UnionLeft, MidpointRounding.AwayFromZero),
            (int)Math.Round(detail.UnionTop, MidpointRounding.AwayFromZero),
            (int)Math.Round(detail.UnionWidth, MidpointRounding.AwayFromZero),
            (int)Math.Round(detail.UnionHeight, MidpointRounding.AwayFromZero),
            detail.Source,
            detail.ElapsedMicroseconds,
            detail.FailureReason);

    /// <summary>
    /// The detail-bearing entry point. Same deadline and threading contract as
    /// <see cref="TryGetSelectionRect"/>.
    /// </summary>
    /// <remarks>
    /// ADR-0004 sizes the sprite from the union height and needs the line count
    /// and font size to survive a degenerate selection, so those values must be
    /// measured by the probe rather than inferred by a caller from a rectangle.
    /// </remarks>
    public static SelectionProbeDetail TryGetSelectionDetail(
        IntPtr hwnd,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        var stopwatch = Stopwatch.StartNew();

        if (hwnd == IntPtr.Zero)
        {
            return SelectionProbeDetail.Empty("null-hwnd");
        }

        if (timeout <= TimeSpan.Zero)
        {
            timeout = DefaultTimeout;
        }

        if (cancellationToken.IsCancellationRequested)
        {
            return SelectionProbeDetail.Empty("cancelled");
        }

        var probe = Task.Run(() => RunProbe(hwnd), CancellationToken.None);

        int finished;
        using (var deadlineSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
        {
            var cancelled = Task.Delay(Timeout.Infinite, deadlineSource.Token);
            finished = Task.WaitAny(new[] { probe, cancelled }, timeout);
            deadlineSource.Cancel();
        }

        if (finished != 0)
        {
            Interlocked.Increment(ref _abandonedProbes);
            Forget(probe);
            return SelectionProbeDetail.Empty(finished < 0 ? "timeout" : "cancelled");
        }

        if (probe.Status != TaskStatus.RanToCompletion)
        {
            Forget(probe);
            return SelectionProbeDetail.Empty("probe-faulted");
        }

        return probe.Result with { ElapsedMicroseconds = ElapsedMicroseconds(stopwatch) };
    }

    /// <summary>
    /// Detaches a still-running probe so its eventual failure cannot surface as
    /// an unobserved task exception. It is deliberately not awaited: waiting is
    /// exactly what the deadline just refused to do.
    /// </summary>
    private static void Forget(Task<SelectionProbeDetail> probe) =>
        _ = probe.ContinueWith(
            static t => _ = t.Exception,
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);

    private static SelectionProbeDetail RunProbe(IntPtr hwnd)
    {
        var budgetWatch = Stopwatch.StartNew();
        const int SoftWalkBudgetMs = 120;

        AutomationElement root;
        try
        {
            root = AutomationElement.FromHandle(hwnd);
        }
        catch (ElementNotAvailableException)
        {
            return SelectionProbeDetail.Empty("element-not-available");
        }
        catch (COMException ex)
        {
            return SelectionProbeDetail.Empty("com:" + ex.HResult.ToString("X8", CultureInfo.InvariantCulture));
        }
        catch (Exception ex)
        {
            return SelectionProbeDetail.Empty("probe-exception:" + ex.GetType().Name);
        }

        if (root is null)
        {
            return SelectionProbeDetail.Empty("element-not-available");
        }

        // Prefer the focused element when it really belongs to the target window
        // (a WPF window is a single HWND, so the focused TextBox is a descendant
        // rather than a window of its own). In Chromium/Electron apps, the user
        // may focus a child element inside the Document while the TextPattern
        // lives on an ancestor Document node — so walk focused ancestors up too.
        var candidates = new List<AutomationElement>(12);
        var focused = TryFocusedElement();
        if (focused is not null && IsSameOrDescendant(root, focused))
        {
            candidates.Add(focused);
            AddAncestorsUpTo(focused, root, maxDepth: 12, candidates);
        }

        candidates.Add(root);

        var sawDegenerateRange = false;
        foreach (var candidate in candidates)
        {
            if (TryTextPatternDetail(candidate, out var textDetail))
            {
                return textDetail;
            }

            sawDegenerateRange |= textDetail.Degenerate;

            if (TrySelectionPatternDetail(candidate, out var selectionDetail))
            {
                return selectionDetail;
            }

            sawDegenerateRange |= selectionDetail.Degenerate;
        }

        // Fast jump into Chromium/Electron web renderer child HWNDs (e.g.
        // Chrome_RenderWidgetHostHWND). Their TextPattern document sits deep
        // behind toolbar/sidebar UIA nodes, so BFS from the top-level window
        // frequently hits its node/depth cap before reaching the selected text.
        foreach (var childHwnd in FindRenderWidgetChildHwnds(hwnd, maxCount: 8))
        {
            if (budgetWatch.ElapsedMilliseconds >= SoftWalkBudgetMs)
            {
                break;
            }

            AutomationElement? widgetRoot;
            try
            {
                widgetRoot = AutomationElement.FromHandle(childHwnd);
            }
            catch (ElementNotAvailableException)
            {
                continue;
            }
            catch (COMException)
            {
                continue;
            }

            if (widgetRoot is null)
            {
                continue;
            }

            if (TryTextPatternDetail(widgetRoot, out var widgetText))
            {
                return widgetText;
            }

            sawDegenerateRange |= widgetText.Degenerate;

            foreach (var doc in EnumerateDescendants(widgetRoot, budgetWatch, SoftWalkBudgetMs, maxNodes: 32, maxDepth: 6))
            {
                if (TryTextPatternDetail(doc, out var docText))
                {
                    return docText;
                }

                sawDegenerateRange |= docText.Degenerate;
            }
        }

        // The window itself often hosts no text: the selection lives in a child
        // control (a TextBox inside a WPF window, an edit control inside a
        // dialog). This also covers the case where the window is not the
        // focused one, so FocusedElement belongs to some other application.
        foreach (var descendant in EnumerateDescendants(root, budgetWatch, SoftWalkBudgetMs, maxNodes: 96, maxDepth: 10))
        {
            if (budgetWatch.ElapsedMilliseconds >= SoftWalkBudgetMs)
            {
                break;
            }

            if (TryTextPatternDetail(descendant, out var textDetail))
            {
                return textDetail;
            }

            sawDegenerateRange |= textDetail.Degenerate;

            if (TrySelectionPatternDetail(descendant, out var selectionDetail))
            {
                return selectionDetail;
            }

            sawDegenerateRange |= selectionDetail.Degenerate;
        }

        if (LooksElevated(hwnd))
        {
            return WithElementHeight(root, SelectionProbeDetail.Empty("uia-elevation-mismatch"));
        }

        return WithElementHeight(
            root,
            SelectionProbeDetail.Empty(sawDegenerateRange ? "degenerate-range" : "no-selection"));
    }

    private static void AddAncestorsUpTo(
        AutomationElement start,
        AutomationElement stopExclusive,
        int maxDepth,
        List<AutomationElement> target)
    {
        try
        {
            var walker = TreeWalker.ControlViewWalker;
            var current = walker.GetParent(start);
            for (var depth = 0; current is not null && depth < maxDepth; depth++)
            {
                if (current.Equals(stopExclusive))
                {
                    break;
                }

                target.Add(current);
                current = walker.GetParent(current);
            }
        }
        catch (ElementNotAvailableException)
        {
            // Stop walking on transient UIA tree change.
        }
        catch (COMException)
        {
            // Stop walking on provider error.
        }
    }

    private static List<IntPtr> FindRenderWidgetChildHwnds(IntPtr parentHwnd, int maxCount)
    {
        var matches = new List<IntPtr>();
        var buffer = new char[64];
        try
        {
            _ = UiaNativeMethods.EnumChildWindows(
                parentHwnd,
                (child, _) =>
                {
                    var len = UiaNativeMethods.GetClassNameW(child, buffer, buffer.Length);
                    if (len > 0)
                    {
                        var className = new ReadOnlySpan<char>(buffer, 0, len);
                        if (className.Equals("Chrome_RenderWidgetHostHWND".AsSpan(), StringComparison.OrdinalIgnoreCase)
                            || className.Equals("Internet Explorer_Server".AsSpan(), StringComparison.OrdinalIgnoreCase))
                        {
                            matches.Add(child);
                            if (matches.Count >= maxCount)
                            {
                                return false;
                            }
                        }
                    }

                    return true;
                },
                IntPtr.Zero);
        }
        catch (Exception)
        {
            // Child enumeration is best-effort only.
        }

        return matches;
    }

    /// <summary>
    /// Fills in the element height on a failed probe, so a caller that has to
    /// fall back to <c>ELEMENT_HEIGHT</c> has a measured value to use.
    /// </summary>
    private static SelectionProbeDetail WithElementHeight(AutomationElement root, SelectionProbeDetail detail)
    {
        var height = TryElementHeight(root);
        return height is null ? detail : detail with { ElementHeight = height };
    }

    /// <summary>The focused element's height, falling back to the window's own.</summary>
    private static double? TryElementHeight(AutomationElement root)
    {
        foreach (var element in new[] { TryFocusedElement(), root })
        {
            if (element is null)
            {
                continue;
            }

            try
            {
                var bounds = element.Current.BoundingRectangle;
                if (bounds.Height > 0)
                {
                    return bounds.Height;
                }
            }
            catch (ElementNotAvailableException)
            {
                // Try the next candidate.
            }
            catch (COMException)
            {
                // Try the next candidate.
            }
        }

        return null;
    }

    private static AutomationElement? TryFocusedElement()
    {
        try
        {
            return AutomationElement.FocusedElement;
        }
        catch (ElementNotAvailableException)
        {
            return null;
        }
        catch (COMException)
        {
            return null;
        }
    }

    /// <summary>
    /// Walks the control-view subtree under a window, breadth first.
    /// </summary>
    /// <remarks>
    /// Bounded on purpose. A UIA walk is a round trip to another process's
    /// provider, so an unbounded one could take longer than the caller's whole
    /// timeout budget and would turn a probe into a hang of its own. The limits
    /// are a node cap, a depth cap, and an early exit once the deadline inside
    /// the walk is spent - whichever comes first.
    /// </remarks>
    private static List<AutomationElement> EnumerateDescendants(
        AutomationElement root,
        Stopwatch budgetWatch,
        int softBudgetMs,
        int maxNodes = 64,
        int maxDepth = 8)
    {
        var found = new List<AutomationElement>();
        var queue = new Queue<(AutomationElement Element, int Depth)>();
        queue.Enqueue((root, 0));

        while (queue.Count > 0 && found.Count < maxNodes && budgetWatch.ElapsedMilliseconds < softBudgetMs)
        {
            var (element, depth) = queue.Dequeue();
            if (depth >= maxDepth)
            {
                continue;
            }

            AutomationElementCollection children;
            try
            {
                children = element.FindAll(TreeScope.Children, System.Windows.Automation.Condition.TrueCondition);
            }
            catch (ElementNotAvailableException)
            {
                continue;
            }
            catch (COMException)
            {
                continue;
            }

            foreach (AutomationElement child in children)
            {
                if (found.Count >= maxNodes)
                {
                    break;
                }

                found.Add(child);
                queue.Enqueue((child, depth + 1));
            }
        }

        return found;
    }

    /// <summary>
    /// Reads a <see cref="TextPattern"/> selection, keeping every rectangle the
    /// provider returned alongside their union.
    /// </summary>
    private static bool TryTextPatternDetail(AutomationElement element, out SelectionProbeDetail detail)
    {
        detail = SelectionProbeDetail.Empty("no-selection");

        try
        {
            if (!element.TryGetCurrentPattern(TextPattern.Pattern, out var raw) || raw is not TextPattern text)
            {
                return false;
            }

            var ranges = text.GetSelection();
            if (ranges is null || ranges.Length == 0)
            {
                return false;
            }

            var rawRects = ToSelectionRects(ranges[0].GetBoundingRectangles());
            var union = SelectionUnionCalculator.Combine(rawRects);

            if (!union.Found)
            {
                if (!union.Degenerate)
                {
                    // The range exists but reported no rectangles at all.
                    return false;
                }

                // A caret, or nothing but caret-sized fragments: the range
                // exists but no rectangle is big enough to be a selection.
                // Filtering happens in SelectionUnionCalculator, so this is the
                // same rule the SelectionPattern path and the descendant walk
                // apply - not a spike-only second pass.
                detail = SelectionProbeDetail.Empty("degenerate-range") with
                {
                    Degenerate = true,
                    Rectangles = rawRects,
                    FontSizePoints = TryFontSize(ranges[0]),
                    LineCountSource = DegenerateRectangleCountSource,
                };
                return false;
            }

            detail = new SelectionProbeDetail(
                Found: true,
                Source: SourceTextPattern,
                ElapsedMicroseconds: 0,
                FailureReason: null,
                Rectangles: rawRects,
                UnionLeft: union.Left,
                UnionTop: union.Top,
                UnionWidth: union.Width,
                UnionHeight: union.Height,
                FontSizePoints: TryFontSize(ranges[0]),
                // GetBoundingRectangles() returns rectangles, and a provider may
                // split one visual line into several of them. Reporting the
                // rectangle count as a line count would overstate the number of
                // lines, so the count stays null on this path and
                // SelectionProbeDetail.RectangleCount carries the real number.
                LineCount: null,
                LineCountSource: RectangleCountSource,
                ElementHeight: null,
                Degenerate: false);
            return true;
        }
        catch (ElementNotAvailableException)
        {
            return false;
        }
        catch (COMException)
        {
            return false;
        }
        catch (InvalidOperationException)
        {
            // TryGetCurrentPattern raced with the element going away.
            return false;
        }
    }

    private static bool TrySelectionPatternDetail(AutomationElement element, out SelectionProbeDetail detail)
    {
        detail = SelectionProbeDetail.Empty("no-selection");

        try
        {
            if (!element.TryGetCurrentPattern(SelectionPattern.Pattern, out var raw) || raw is not SelectionPattern selection)
            {
                return false;
            }

            var selected = selection.Current.GetSelection();
            if (selected is null || selected.Length == 0)
            {
                return false;
            }

            var bounds = selected[0].Current.BoundingRectangle;
            var single = new SelectionRect(bounds.Left, bounds.Top, bounds.Width, bounds.Height);

            // Same minimum-extent rule as the TextPattern path, through the same
            // function: this path used to accept anything with a non-zero area,
            // so a 1 px SelectionPattern rectangle would still have become a halo.
            var union = SelectionUnionCalculator.Combine([single]);
            if (!union.Found)
            {
                detail = SelectionProbeDetail.Empty("degenerate-range") with
                {
                    Degenerate = true,
                    Rectangles = [single],
                    LineCountSource = DegenerateRectangleCountSource,
                };
                return false;
            }

            detail = new SelectionProbeDetail(
                Found: true,
                Source: SourceSelectionPattern,
                ElapsedMicroseconds: 0,
                FailureReason: null,
                Rectangles: [single],
                UnionLeft: union.Left,
                UnionTop: union.Top,
                UnionWidth: union.Width,
                UnionHeight: union.Height,
                FontSizePoints: null,
                LineCount: null,
                LineCountSource: SelectionPatternCountSource,
                ElementHeight: null,
                Degenerate: false);
            return true;
        }
        catch (ElementNotAvailableException)
        {
            return false;
        }
        catch (COMException)
        {
            return false;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    /// <summary>The selection's font size in points, when the provider reports one.</summary>
    private static double? TryFontSize(TextPatternRange range)
    {
        try
        {
            var value = range.GetAttributeValue(TextPattern.FontSizeAttribute);
            return value is double points && points > 0 ? points : null;
        }
        catch (ElementNotAvailableException)
        {
            return null;
        }
        catch (COMException)
        {
            return null;
        }
    }

    private static IReadOnlyList<SelectionRect> ToSelectionRects(Rect[] bounds)
    {
        if (bounds is null || bounds.Length == 0)
        {
            return Array.Empty<SelectionRect>();
        }

        var list = new List<SelectionRect>(bounds.Length);
        foreach (var item in bounds)
        {
            list.Add(new SelectionRect(item.Left, item.Top, item.Width, item.Height));
        }

        return list;
    }

    private static bool IsSameOrDescendant(AutomationElement root, AutomationElement candidate)
    {
        try
        {
            var walker = TreeWalker.ControlViewWalker;
            AutomationElement? current = candidate;

            // Bounded walk: a pathological provider must not turn this into an
            // unbounded loop on the probe thread.
            for (var depth = 0; current is not null && depth < 64; depth++)
            {
                if (current.Equals(root))
                {
                    return true;
                }

                current = walker.GetParent(current);
            }

            return false;
        }
        catch (ElementNotAvailableException)
        {
            return false;
        }
        catch (COMException)
        {
            return false;
        }
    }

    /// <summary>
    /// Best-effort check for "the target runs elevated, so UIA answers nothing".
    /// </summary>
    /// <remarks>
    /// A non-elevated caller can still open a limited handle to an elevated
    /// process, but cannot open its token: that asymmetry is the signal.
    /// </remarks>
    private static bool LooksElevated(IntPtr hwnd)
    {
        _ = UiaNativeMethods.GetWindowThreadProcessId(hwnd, out var pid);
        if (pid == 0 || pid == (uint)Environment.ProcessId)
        {
            return false;
        }

        var process = UiaNativeMethods.OpenProcess(UiaNativeMethods.PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (process == IntPtr.Zero)
        {
            return Marshal.GetLastWin32Error() == UiaNativeMethods.ERROR_ACCESS_DENIED;
        }

        try
        {
            if (UiaNativeMethods.OpenProcessToken(process, UiaNativeMethods.TOKEN_QUERY, out var token))
            {
                _ = UiaNativeMethods.CloseHandle(token);
                return false;
            }

            return Marshal.GetLastWin32Error() == UiaNativeMethods.ERROR_ACCESS_DENIED;
        }
        finally
        {
            _ = UiaNativeMethods.CloseHandle(process);
        }
    }

    private static long ElapsedMicroseconds(Stopwatch stopwatch) =>
        (long)(stopwatch.Elapsed.TotalMilliseconds * 1000.0);
}
