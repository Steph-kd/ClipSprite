using ClipSprite.Sprites.Render;

namespace ClipSprite.Sprites;

/// <summary>
/// Decodes and remembers the 32 px pictures the sprite picker shows.
/// </summary>
/// <remarks>
/// The cache key is the file path plus its last-write time, so replacing a file
/// in place invalidates the entry without a watcher. A failed decode is cached
/// as null on purpose: the picker may redraw a row many times, and retrying a
/// broken file on every pass is the expensive behaviour this type exists to
/// avoid.
/// </remarks>
public sealed class SpriteThumbnailCache
{
    private readonly Dictionary<string, Entry> _entries = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _gate = new();

    /// <summary>How many entries are currently remembered.</summary>
    public int Count
    {
        get
        {
            lock (_gate)
            {
                return _entries.Count;
            }
        }
    }

    /// <summary>How many calls were served from memory.</summary>
    public int Hits { get; private set; }

    /// <summary>How many calls had to read and decode the file.</summary>
    public int Misses { get; private set; }

    /// <summary>
    /// Returns a PNG thumbnail for a custom or built-in image sprite, or null for
    /// a system Emoji or an unreadable file.
    /// </summary>
    public byte[]? Get(SpriteDefinition sprite, int maxSidePx = 32)
    {
        ArgumentNullException.ThrowIfNull(sprite);

        if (sprite.IsBuiltInImage)
        {
            var keyBuiltIn = "builtin|" + sprite.Id + "|" + maxSidePx.ToString(System.Globalization.CultureInfo.InvariantCulture);
            lock (_gate)
            {
                if (_entries.TryGetValue(keyBuiltIn, out var cachedBuiltIn))
                {
                    Hits++;
                    return cachedBuiltIn.Png;
                }

                Misses++;
                var bytes = SpriteCatalog.ReadBuiltInImageBytes(sprite.PayloadPath);
                var png = bytes is null ? null : ThumbnailFactory.Create(bytes, maxSidePx);
                _entries[keyBuiltIn] = new Entry(png);
                return png;
            }
        }

        if (!sprite.IsCustom || string.IsNullOrWhiteSpace(sprite.PayloadPath))
        {
            return null;
        }

        long stamp;
        try
        {
            var info = new FileInfo(sprite.PayloadPath);
            if (!info.Exists)
            {
                return null;
            }

            stamp = info.LastWriteTimeUtc.Ticks;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return null;
        }

        var key = sprite.PayloadPath + "|" + stamp.ToString(System.Globalization.CultureInfo.InvariantCulture)
            + "|" + maxSidePx.ToString(System.Globalization.CultureInfo.InvariantCulture);

        lock (_gate)
        {
            if (_entries.TryGetValue(key, out var cached))
            {
                Hits++;
                return cached.Png;
            }

            Misses++;
            byte[]? png = null;
            try
            {
                png = ThumbnailFactory.Create(File.ReadAllBytes(sprite.PayloadPath), maxSidePx);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                png = null;
            }

            _entries[key] = new Entry(png);
            return png;
        }
    }

    /// <summary>Forgets every decoded picture.</summary>
    public void Clear()
    {
        lock (_gate)
        {
            _entries.Clear();
            Hits = 0;
            Misses = 0;
        }
    }

    private readonly record struct Entry(byte[]? Png);
}
