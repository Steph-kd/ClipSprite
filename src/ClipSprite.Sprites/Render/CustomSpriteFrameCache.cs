namespace ClipSprite.Sprites.Render;

/// <summary>
/// A small LRU of decoded custom sprites, keyed by the file's identity:
/// path + last write time + length (task M2-4I J-2).
/// </summary>
/// <remarks>
/// <para>
/// Rendering a custom sprite used to re-read and re-decode the file on every
/// frame, which made the settings sample and the overlay both stutter on an
/// uploaded picture (P-4). The cache holds <see cref="MaxEntries"/> decoded
/// sprites; a hit skips the read and the decode entirely, and replacing the
/// file changes its last-write time or length, which changes the key, which
/// misses - a stale frame can therefore never outlive the file it came from.
/// </para>
/// <para>
/// Entries are shared across renders: <see cref="SpriteFrame"/> bytes are
/// treated as immutable by every consumer (the renderer copies them into its
/// own <c>SKBitmap</c>), so no copy is made on <see cref="TryGet"/>.
/// </para>
/// </remarks>
internal sealed class CustomSpriteFrameCache : IDisposable
{
    /// <summary>The cache holds at most this many decoded sprites.</summary>
    public const int MaxEntries = 8;

    private readonly object _gate = new();
    private readonly LinkedList<KeyValuePair<string, DecodedSprite>> _entries = new();

    /// <summary>
    /// The cache key for one file version: path, last write time and length.
    /// Any change to the file - replaced, truncated, grown - produces a new key.
    /// </summary>
    public static string Key(string payloadPath, long lastWriteTicks, long length) =>
        FormattableString.Invariant($"{lastWriteTicks}|{length}|{payloadPath}");

    /// <summary>True when <paramref name="key"/> is cached; moves it to the most recent end.</summary>
    public bool TryGet(string key, out DecodedSprite sprite)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);

        lock (_gate)
        {
            var node = FindNode(key);
            if (node is null)
            {
                sprite = null!;
                return false;
            }

            _entries.Remove(node);
            _entries.AddFirst(node);
            sprite = node.Value.Value;
            return true;
        }
    }

    /// <summary>Caches <paramref name="sprite"/> under <paramref name="key"/>, evicting the oldest beyond <see cref="MaxEntries"/>.</summary>
    public void Put(string key, DecodedSprite sprite)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ArgumentNullException.ThrowIfNull(sprite);

        lock (_gate)
        {
            var existing = FindNode(key);
            if (existing is not null)
            {
                existing.Value = new KeyValuePair<string, DecodedSprite>(key, sprite);
                _entries.Remove(existing);
                _entries.AddFirst(existing);
                return;
            }

            _entries.AddFirst(new KeyValuePair<string, DecodedSprite>(key, sprite));
            while (_entries.Count > MaxEntries)
            {
                _entries.RemoveLast();
            }
        }
    }

    /// <summary>How many sprites are cached right now.</summary>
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

    /// <summary>Drops every entry. The decoded bytes are managed memory; clearing the list releases them.</summary>
    public void Dispose()
    {
        lock (_gate)
        {
            _entries.Clear();
        }
    }

    private LinkedListNode<KeyValuePair<string, DecodedSprite>>? FindNode(string key)
    {
        for (var node = _entries.First; node is not null; node = node.Next)
        {
            if (string.Equals(node.Value.Key, key, StringComparison.Ordinal))
            {
                return node;
            }
        }

        return null;
    }
}
