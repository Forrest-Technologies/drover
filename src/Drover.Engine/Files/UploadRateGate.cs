namespace Drover.Engine.Files;

/// <summary>
/// Fixed one-minute windows for resumable uploads. A refused request still counts, and a create counts against the
/// person and the whole server. The clock is the app clock, so a test can move it.
/// </summary>
public sealed class UploadRateGate(TimeProvider time)
{
    #region Private Fields

    private readonly object gate = new();

    private readonly Dictionary<string, Window> windows = [];

    #endregion

    #region Public Methods

    /// <summary>Seconds to wait, or null when this create may proceed. Always records the person and the server.</summary>
    public int? RefuseCreate(Guid userId, int perPerson, int overall)
    {
        lock (gate)
        {
            var person = Hit($"create:{userId}", perPerson);
            var everyone = Hit("create:*", overall);
            if (person is null && everyone is null)
            {
                return null;
            }

            return Math.Max(person ?? 0, everyone ?? 0);
        }
    }

    /// <summary>Seconds to wait, or null when this patch may proceed. Replays and failures count.</summary>
    public int? RefusePatch(Guid userId, int perPerson)
    {
        lock (gate)
        {
            return Hit($"patch:{userId}", perPerson);
        }
    }

    #endregion

    #region Private Methods

    private int? Hit(string key, int limit)
    {
        var now = time.GetUtcNow();
        if (!windows.TryGetValue(key, out var window) || now - window.Start >= TimeSpan.FromMinutes(1))
        {
            window = new Window(now, 0);
        }

        window = window with { Count = window.Count + 1 };
        windows[key] = window;
        if (window.Count <= limit)
        {
            return null;
        }

        var retry = (int)Math.Ceiling((window.Start + TimeSpan.FromMinutes(1) - now).TotalSeconds);
        return Math.Max(retry, 1);
    }

    #endregion

    #region Nested Types

    private sealed record Window(DateTimeOffset Start, int Count);

    #endregion
}
