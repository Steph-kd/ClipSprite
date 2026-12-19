namespace ClipSprite.Sprites;

/// <summary>One frame's slice of the animation timeline.</summary>
/// <param name="FrameIndex">Index into <see cref="DecodedSprite.Frames"/>.</param>
/// <param name="StartTicks">Inclusive start, in <see cref="TimeSpan"/> ticks from the start of a cycle.</param>
/// <param name="EndTicks">Exclusive end, in ticks.</param>
public readonly record struct SpriteSegment(int FrameIndex, long StartTicks, long EndTicks)
{
    /// <summary>Length of the slice in ticks.</summary>
    public long DurationTicks => EndTicks - StartTicks;
}

/// <summary>
/// Decides which frame is showing at a given moment.
/// </summary>
/// <remarks>
/// <para>
/// Deliberately free of timers, threads and drawing: the compositor asks
/// "which frame?" on every present tick and this class answers from the clock
/// alone. That keeps the decision unit-testable at exact tick values instead of
/// at the mercy of a real animation loop, and it means a dropped present can
/// never make playback drift - the answer is a function of elapsed time, not of
/// how many frames have been shown.
/// </para>
/// <para>
/// "Drift" therefore has one honest meaning here: how far the reported frame can
/// lag the ideal schedule. It is bounded by how often the caller asks, never by
/// accumulated rounding, because no state accumulates across calls.
/// </para>
/// </remarks>
public sealed class SpritePlayer
{
    private readonly DecodedSprite _sprite;
    private readonly Func<long> _nowTicks;

    private long _originTicks;
    private bool _started;

    /// <summary>Creates a player over <paramref name="sprite"/>.</summary>
    /// <param name="sprite">The decoded sprite; must contain at least one frame.</param>
    /// <param name="nowTicks">
    /// The clock, in <see cref="TimeSpan"/> ticks (e.g. <c>() =&gt; Stopwatch.GetTimestamp()</c>
    /// converted, or a test's counter). Injected so playback is deterministic under test.
    /// </param>
    public SpritePlayer(DecodedSprite sprite, Func<long> nowTicks)
    {
        ArgumentNullException.ThrowIfNull(sprite);
        ArgumentNullException.ThrowIfNull(nowTicks);

        _sprite = sprite;
        _nowTicks = nowTicks;

        var segments = new List<SpriteSegment>(sprite.Frames.Count);
        long cursor = 0;
        for (var i = 0; i < sprite.Frames.Count; i++)
        {
            // A zero-duration frame would be unreachable (the next segment would
            // start at the same tick), so it is widened to one tick rather than
            // silently skipped: a skipped frame index would corrupt the mapping
            // between segment and frame.
            var length = Math.Max(1, sprite.Frames[i].Duration.Ticks);
            segments.Add(new SpriteSegment(i, cursor, cursor + length));
            cursor += length;
        }

        Segments = segments;
        CycleTicks = cursor;
        TotalTicks = sprite.LoopsForever || sprite.Frames.Count <= 1
            ? long.MaxValue
            : CycleTicks * (sprite.RepetitionCount + 1);
    }

    /// <summary>The timeline, in presentation order.</summary>
    public IReadOnlyList<SpriteSegment> Segments { get; }

    /// <summary>Length of one full cycle in ticks; 0 when there are no frames.</summary>
    public long CycleTicks { get; }

    /// <summary>
    /// Ticks until the animation stops on its last frame,
    /// or <see cref="long.MaxValue"/> when it never stops.
    /// </summary>
    public long TotalTicks { get; }

    /// <summary>True when the animation never ends.</summary>
    public bool LoopsForever => TotalTicks == long.MaxValue;

    /// <summary>Number of frames in the sprite.</summary>
    public int FrameCount => _sprite.Frames.Count;

    /// <summary>True when more than one frame will ever be shown.</summary>
    public bool IsAnimated => _sprite.Frames.Count > 1 && CycleTicks > 0;

    /// <summary>Re-anchors playback so the next query starts from tick 0 (e.g. on first show).</summary>
    public void Restart()
    {
        _started = false;
        _originTicks = 0;
    }

    /// <summary>Which frame to show right now, or -1 when the sprite has no frames.</summary>
    public int GetFrameIndex()
    {
        if (Segments.Count == 0)
        {
            return -1;
        }

        if (!_started)
        {
            _originTicks = _nowTicks();
            _started = true;
        }

        var now = _nowTicks();

        // A clock that went backwards (system time adjustment, or a test's
        // reset) must not produce a negative elapsed value; restart from here.
        if (now < _originTicks)
        {
            _originTicks = now;
        }

        return FrameIndexAt(now - _originTicks);
    }

    /// <summary>
    /// Which frame is showing <paramref name="elapsedTicks"/> after the start.
    /// Pure: depends only on its argument and the immutable timeline.
    /// </summary>
    public int FrameIndexAt(long elapsedTicks)
    {
        if (Segments.Count == 0)
        {
            return -1;
        }

        if (elapsedTicks <= 0)
        {
            return Segments[0].FrameIndex;
        }

        if (elapsedTicks >= TotalTicks)
        {
            return Segments[^1].FrameIndex;
        }

        var withinCycle = CycleTicks > 0 ? elapsedTicks % CycleTicks : 0;

        var low = 0;
        var high = Segments.Count - 1;
        while (low < high)
        {
            var mid = low + ((high - low + 1) / 2);
            if (Segments[mid].StartTicks <= withinCycle)
            {
                low = mid;
            }
            else
            {
                high = mid - 1;
            }
        }

        return Segments[low].FrameIndex;
    }

    /// <summary>True once a finite animation has run past its last cycle.</summary>
    public bool IsFinishedAt(long elapsedTicks) => !LoopsForever && elapsedTicks >= TotalTicks;
}
