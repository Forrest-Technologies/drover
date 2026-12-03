namespace Drover.Ui.Components;

/// <summary>
/// What a bot's run looks like from outside, in the few facts that decide its animated look. A conversation, a crew
/// row and a handed-work card each know these, and each asks <see cref="BotLookDriver"/> what the head does.
/// </summary>
/// <param name="Working">A run is working now.</param>
/// <param name="WaitsForPerson">
/// The run waits for a person: a tool call awaits approval, the person is asked to take over the screen, or the bot
/// asked a question. Nothing else happens until they answer.
/// </param>
/// <param name="Failed">The last reply ended in a failure that is still the last word.</param>
/// <param name="Doing">What the working run does now: <see cref="AvatarState.Thinking"/>, <see cref="AvatarState.Writing"/> or <see cref="AvatarState.Tool"/>.</param>
/// <param name="LastRunEndedAt">When the bot's last run ended, or null when none is known.</param>
public readonly record struct BotLookFacts(
    bool Working = false,
    bool WaitsForPerson = false,
    bool Failed = false,
    AvatarState Doing = AvatarState.Thinking,
    DateTimeOffset? LastRunEndedAt = null);

/// <summary>
/// Chooses the state an animated look plays. A run that waits for a person is Waiting. A working run is what it does
/// (thinking, writing, a tool). Then a failed last reply is Failed, then Idle once ten minutes have passed since the
/// last run ended (or when the conversation is opened and no run ended in the last ten minutes), then Rest. Idle is a
/// display choice made here and nowhere on the server, so the time comes from an injected clock.
/// </summary>
public sealed class BotLookDriver(TimeProvider time)
{
    #region Constants

    /// <summary>How long after its last run a bot sits before its head shows Idle.</summary>
    public static readonly TimeSpan IdleAfter = TimeSpan.FromMinutes(10);

    #endregion

    #region Public Methods

    /// <summary>
    /// The head of one message of a conversation: Waiting while a call of its awaits approval or the person is asked to
    /// take over, a tool while one runs, then what the message is doing. A message that is done is at Rest. It has no
    /// clock, because Idle belongs to the bot and not to one message.
    /// </summary>
    public static AvatarState Of(ChatMessage message) =>
        message.Tools.Any(tool => tool.Phase is ToolPhase.WaitingForYou || tool.Takeover is { Waits: true }) ? AvatarState.Waiting
        : message.Tools.Any(tool => tool.IsLive) ? AvatarState.Tool
        : message switch
        {
            { Thinking: true } => AvatarState.Thinking,
            { Streaming: true } => AvatarState.Writing,
            _ => AvatarState.Rest,
        };

    /// <summary>The head of one lane of a run's timeline, from the events that are live or waiting in the lane.</summary>
    public static AvatarState Of(IReadOnlyCollection<TimelineEvent> lane)
    {
        if (lane.Any(item => item.State is TimelineState.Waiting))
        {
            return AvatarState.Waiting;
        }

        var live = lane.Where(item => item.State is TimelineState.Live).ToList();
        return live switch
        {
            _ when live.Any(item => item.Kind is TimelineKind.Tool) => AvatarState.Tool,
            _ when live.Any(item => item is { Kind: TimelineKind.Step, Writing: true }) => AvatarState.Writing,
            _ when live.Any(item => item.Kind is TimelineKind.Step) => AvatarState.Thinking,
            _ => AvatarState.Rest,
        };
    }

    public AvatarState StateOf(BotLookFacts facts)
    {
        if (facts.WaitsForPerson)
        {
            return AvatarState.Waiting;
        }

        if (facts.Working)
        {
            return facts.Doing is AvatarState.Writing or AvatarState.Tool ? facts.Doing : AvatarState.Thinking;
        }

        if (IdleSince(facts) is { } until && until <= TimeSpan.Zero)
        {
            return AvatarState.Idle;
        }

        return facts.Failed ? AvatarState.Failed : AvatarState.Rest;
    }

    /// <summary>
    /// How long until a bot that rests now shows Idle: zero when it already does, and null when it never will because
    /// a run works or waits, or a failure of unknown time stands. A screen asks this to know when to look again.
    /// </summary>
    public TimeSpan? UntilIdle(BotLookFacts facts) =>
        facts.WaitsForPerson || facts.Working ? null : IdleSince(facts);

    #endregion

    #region Private Methods

    private TimeSpan? IdleSince(BotLookFacts facts)
    {
        if (facts.LastRunEndedAt is not { } ended)
        {
            // Opened with no run in the last ten minutes. A failure with no known end is not a bot with no run.
            return facts.Failed ? null : TimeSpan.Zero;
        }

        var left = ended + IdleAfter - time.GetUtcNow();
        return left < TimeSpan.Zero ? TimeSpan.Zero : left;
    }

    #endregion
}
