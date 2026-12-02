namespace Drover.Engine.Bots;

/// <summary>
/// Holds animated look previews in memory between the frames being made and the person accepting them. Nothing here
/// is a stored file or row, so discarding a preview leaves nothing behind, and a server restart only loses previews.
/// </summary>
public sealed class AnimatedLookPreviews(TimeProvider time)
{
    #region Private Fields

    private static readonly TimeSpan lifetime = TimeSpan.FromHours(1);

    private readonly ConcurrentDictionary<string, AnimatedLookPreview> previews = new(StringComparer.Ordinal);

    private readonly Lock gate = new();

    #endregion

    #region Public Methods

    public AnimatedLookPreview Start(
        Guid spaceId,
        Guid botId,
        Guid userId,
        string description,
        byte[] picture,
        string mediaType,
        Guid? pictureFileId,
        int pictureEdge,
        int edge,
        Guid? connectionId,
        string? model)
    {
        var id = Guid.CreateVersion7().ToString("N");
        var preview = new AnimatedLookPreview
        {
            Id = id,
            SpaceId = spaceId,
            BotId = botId,
            UserId = userId,
            Description = description,
            Picture = picture,
            MediaType = mediaType,
            PictureFileId = pictureFileId,
            PictureEdge = pictureEdge,
            Edge = edge,
            ConnectionId = connectionId,
            Model = model,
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

    public AnimatedLookPreview SetState(string id, AnimatedLookStateFrames state)
    {
        lock (gate)
        {
            var preview = previews[id];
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

    public required string Description { get; init; }

    public required byte[] Picture { get; init; }

    public required string MediaType { get; init; }

    public Guid? PictureFileId { get; init; }

    public required int PictureEdge { get; init; }

    public required int Edge { get; init; }

    public Guid? ConnectionId { get; init; }

    public string? Model { get; init; }

    public required Dictionary<string, AnimatedLookStateFrames> States { get; init; }

    public required DateTimeOffset ExpiresAt { get; init; }

    #endregion
}

/// <summary>One state's frames made for a preview, and whether its background was kept.</summary>
public sealed record AnimatedLookStateFrames(
    string State,
    IReadOnlyList<byte[]> Frames,
    int Milliseconds,
    bool KeptBackground);
