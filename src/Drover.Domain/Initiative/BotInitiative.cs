namespace Drover.Domain.Initiative;

public enum InitiativeLevel
{
    Draft,
    Suggest,
    Act,
    Off,
}


public enum InitiativeSource
{
    Conversations,
    Notes,
    ToolReads,
}


public enum UntrustedAction
{
    Ask,
    Allow,
}


public enum DreamApply
{
    Review,
    Auto,
}


public sealed record InitiativeQuietHours(TimeOnly Start, TimeOnly End, string TimeZone);


public sealed record InitiativeBudget(decimal? Cost = null, long? Tokens = null);


public sealed record InitiativeKinds(
    bool MorningBrief = true,
    bool HeadsUp = true,
    bool ReadyDraft = true);


/// <summary>One person's choices for how one bot may take initiative on their behalf.</summary>
public sealed class BotInitiative : ISpaceOwned, IAudienceScoped
{
    #region Properties

    public Guid SpaceId { get; set; }

    public Guid BotId { get; set; }

    public Guid AudienceUserId { get; set; }

    public InitiativeLevel Level { get; set; } = InitiativeLevel.Draft;

    public IReadOnlyList<InitiativeSource> Sources { get; set; } =
        [InitiativeSource.Conversations, InitiativeSource.Notes, InitiativeSource.ToolReads];

    public InitiativeQuietHours QuietHours { get; set; } = new(new(21, 0), new(7, 0), "UTC");

    public TimeOnly BriefTime { get; set; } = new(8, 0);

    public InitiativeBudget DailyBudget { get; set; } = new();

    public DateTimeOffset? NextCheckAt { get; set; }

    public DateTimeOffset? NextBriefAt { get; set; }

    public DateTimeOffset? PausedUntil { get; set; }

    public UntrustedAction ActAfterUntrusted { get; set; } = UntrustedAction.Ask;

    public IReadOnlyList<string> MutedTopics { get; set; } = [];

    public InitiativeKinds Kinds { get; set; } = new();

    public DreamApply DreamApply { get; set; } = DreamApply.Review;

    public DateTimeOffset UpdatedAt { get; set; }

    #endregion
}
