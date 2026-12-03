namespace Drover.Native.Controls;

/// <summary>
/// What the avatar picture cache keeps and what it lets go of. Each picture costs its pixels. A picture over the
/// bound for one picture is never kept, and when the pictures kept pass their total or their count the least recently
/// used go first. Nothing here is drawn, so it can be checked without a window.
/// </summary>
internal sealed class PictureLedger(long maxPixelsEach, long maxPixelsTotal, int maxEntries)
{
    #region Private Fields

    private readonly Dictionary<string, (long Pixels, long Used)> kept = [with(StringComparer.Ordinal)];

    private long used;

    #endregion

    #region Properties

    public long Pixels => kept.Values.Sum(entry => entry.Pixels);

    public int Count => kept.Count;

    #endregion

    #region Public Methods

    /// <summary>Whether a picture of this many pixels may be kept at all.</summary>
    public bool Allows(long pixels) => pixels > 0 && pixels <= maxPixelsEach;

    /// <summary>
    /// Keeps a picture, or notes it used again, and returns the pictures that no longer fit, least recently used first.
    /// The picture just kept is never among them.
    /// </summary>
    public IReadOnlyList<string> Keep(string key, long pixels)
    {
        kept[key] = (pixels, ++used);
        List<string> dropped = [];
        while (kept.Count > 1 && (kept.Count > maxEntries || Pixels > maxPixelsTotal))
        {
            var oldest = kept.Where(entry => entry.Key != key).MinBy(entry => entry.Value.Used).Key;
            kept.Remove(oldest);
            dropped.Add(oldest);
        }

        return dropped;
    }

    /// <summary>Notes a kept picture as used now, so it outlasts the ones not used.</summary>
    public void Touch(string key)
    {
        if (kept.TryGetValue(key, out var entry))
        {
            kept[key] = (entry.Pixels, ++used);
        }
    }

    public bool Contains(string key) => kept.ContainsKey(key);

    public void Drop(string key) => kept.Remove(key);

    #endregion
}
