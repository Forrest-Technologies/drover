namespace Drover.Engine.Bots;

/// <summary>
/// Holds animated look previews in memory between the frames being drawn and the person accepting them. Nothing here
/// is a stored file or row, so discarding a preview leaves nothing behind, and a server restart only loses previews.
/// </summary>
public sealed class AnimatedLookPreviews(TimeProvider time)
{
    #region Private Fields

    private static readonly TimeSpan lifetime = TimeSpan.FromHours(1);

    /// <summary>The most previews held at once, across every person. A new one beyond that replaces the oldest.</summary>
    public const int MostPreviews = 256;

    private readonly ConcurrentDictionary<string, AnimatedLookPreview> previews = new(StringComparer.Ordinal);

    private readonly Lock gate = new();

    #endregion

    #region Public Methods

    public AnimatedLookPreview Start(
        Guid spaceId,
        Guid botId,
        Guid userId,
        byte[] picture,
        Guid? pictureFileId,
        int pictureEdge,
        byte[] cutout,
        bool keptBackground)
    {
        var id = Guid.CreateVersion7().ToString("N");
        var preview = new AnimatedLookPreview
        {
            Id = id,
            SpaceId = spaceId,
            BotId = botId,
            UserId = userId,
            Picture = picture,
            PictureFileId = pictureFileId,
            PictureEdge = pictureEdge,
            Cutout = cutout,
            KeptBackground = keptBackground,
            States = [],
            ExpiresAt = time.GetUtcNow() + lifetime,
        };

        lock (gate)
        {
            var now = time.GetUtcNow();
            foreach (var stale in previews.Values.Where(candidate => candidate.ExpiresAt <= now))
            {
                previews.TryRemove(stale.Id, out _);
            }

            foreach (var older in previews.Values.Where(candidate =>
                candidate.SpaceId == spaceId && candidate.BotId == botId && candidate.UserId == userId))
            {
                previews.TryRemove(older.Id, out _);
            }

            previews[id] = preview;
            while (previews.Count > MostPreviews)
            {
                var oldest = previews.Values.Where(candidate => candidate.Id != id).MinBy(candidate => candidate.ExpiresAt);
                if (oldest is null || !previews.TryRemove(oldest.Id, out _))
                {
                    break;
                }
            }
        }

        return preview;
    }

    public AnimatedLookPreview? Find(Guid spaceId, Guid botId, Guid userId, string id)
    {
        if (!previews.TryGetValue(id, out var preview))
        {
            return null;
        }

        if (preview.ExpiresAt <= time.GetUtcNow())
        {
            previews.TryRemove(id, out _);
            return null;
        }

        return preview.SpaceId == spaceId && preview.BotId == botId && preview.UserId == userId
            ? preview
            : null;
    }

    /// <summary>Adds a state to a preview, or returns null when the preview was discarded, replaced or expired meanwhile.</summary>
    public AnimatedLookPreview? SetState(string id, AnimatedLookStateFrames state)
    {
        lock (gate)
        {
            if (!previews.TryGetValue(id, out var preview))
            {
                return null;
            }

            var states = preview.States.ToDictionary(entry => entry.Key, entry => entry.Value);
            states[state.State] = state;
            var updated = preview with { States = states };
            previews[id] = updated;
            return updated;
        }
    }

    public void Remove(string id) => previews.TryRemove(id, out _);

    #endregion
}

/// <summary>One preview of an animated look, before anything is stored.</summary>
public sealed record AnimatedLookPreview
{
    #region Properties

    public required string Id { get; init; }

    public required Guid SpaceId { get; init; }

    public required Guid BotId { get; init; }

    public required Guid UserId { get; init; }

    /// <summary>The picture as it was accepted, kept when the animation is, if it is not a file already.</summary>
    public required byte[] Picture { get; init; }

    public Guid? PictureFileId { get; init; }

    public required int PictureEdge { get; init; }

    /// <summary>The picture with its background taken out, as a PNG with alpha, cropped to the subject.</summary>
    public required byte[] Cutout { get; init; }

    /// <summary>True when the picture's border was not one background, so the whole picture is moved.</summary>
    public required bool KeptBackground { get; init; }

    public required Dictionary<string, AnimatedLookStateFrames> States { get; init; }

    public required DateTimeOffset ExpiresAt { get; init; }

    #endregion
}

/// <summary>One state's frames drawn for a preview, and how long each shows.</summary>
public sealed record AnimatedLookStateFrames(string State, IReadOnlyList<byte[]> Frames, int Milliseconds);
