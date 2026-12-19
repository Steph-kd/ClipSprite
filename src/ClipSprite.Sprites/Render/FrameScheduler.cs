namespace ClipSprite.Sprites.Render;

/// <summary>
/// Decides which frame of an animated sprite is showing at a given instant.
/// </summary>
/// <remarks>
/// <para>
/// A plain function of elapsed time, not a state machine with a timer: the
/// renderer can be asked for any instant, including one in the past, and gets
/// the same answer every time. That is what makes the mid-animation screenshot
/// in this round's evidence reproducible.
/// </para>
/// <para>
/// <c>RepetitionCount</c> is the codec's own value and is honoured as-is:
/// <c>-1</c> loops forever, <c>0</c> plays once, and <c>n</c> plays
/// <c>n + 1</c> times. After the last play the final frame is held rather than
/// snapping back to the first, because a sprite that vanished mid-blink would
/// look like a glitch.
/// </para>
/// </remarks>
public static class FrameScheduler
{
    /// <summary>Milliseconds one full pass through the frames takes.</summary>
    public static long CycleMilliseconds(IReadOnlyList<SpriteFrame> frames)
    {
        ArgumentNullException.ThrowIfNull(frames);

        var total = 0L;
        foreach (var frame in frames)
        {
            total += FrameMilliseconds(frame);
        }

        return total;
    }

    /// <summary>How long the whole animation runs, repetitions included.</summary>
    public static long TotalMilliseconds(IReadOnlyList<SpriteFrame> frames, int repetitionCount)
    {
        var cycle = CycleMilliseconds(frames);

        if (cycle <= 0 || repetitionCount < 0)
        {
            // Forever, or a still image: there is no end to report.
            return cycle;
        }

        return cycle * (repetitionCount + 1L);
    }

    /// <summary>Index of the frame showing at <paramref name="elapsedMs"/>.</summary>
    public static int FrameIndexAt(IReadOnlyList<SpriteFrame> frames, int repetitionCount, long elapsedMs)
    {
        ArgumentNullException.ThrowIfNull(frames);

        if (frames.Count == 0)
        {
            throw new ArgumentException("an animation needs at least one frame", nameof(frames));
        }

        if (frames.Count == 1)
        {
            return 0;
        }

        var cycle = CycleMilliseconds(frames);
        if (cycle <= 0)
        {
            // Every delay is zero, so there is no animation to index into.
            return 0;
        }

        long position;

        if (repetitionCount < 0)
        {
            position = PositiveModulo(elapsedMs, cycle);
        }
        else
        {
            var total = cycle * (repetitionCount + 1L);
            if (elapsedMs >= total)
            {
                return frames.Count - 1;
            }

            position = PositiveModulo(elapsedMs, cycle);
        }

        var boundary = 0L;
        for (var index = 0; index < frames.Count; index++)
        {
            boundary += FrameMilliseconds(frames[index]);
            if (position < boundary)
            {
                return index;
            }
        }

        return frames.Count - 1;
    }

    private static long FrameMilliseconds(SpriteFrame frame)
    {
        var milliseconds = frame.Duration.TotalMilliseconds;
        return milliseconds <= 0 ? 0L : (long)Math.Round(milliseconds, MidpointRounding.AwayFromZero);
    }

    private static long PositiveModulo(long value, long modulus)
    {
        if (value <= 0)
        {
            return 0;
        }

        var remainder = value % modulus;
        return remainder < 0 ? remainder + modulus : remainder;
    }
}
