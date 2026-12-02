namespace Drover.Engine.Initiative;

public sealed record InitiativeSpend(
    decimal? Cost,
    string Currency,
    long InputTokens,
    long OutputTokens,
    bool HasUnpricedCalls);


public sealed record PersonInitiative(
    Bot Bot,
    BotInitiative Settings,
    PlanContent Plan,
    InitiativeSpend Spend,
    bool DeploymentAllowed);


public sealed record InitiativeEdit(
    InitiativeLevel Level,
    IReadOnlyList<InitiativeSource> Sources,
    InitiativeQuietHours QuietHours,
    TimeOnly BriefTime,
    InitiativeBudget DailyBudget,
    UntrustedAction ActAfterUntrusted,
    IReadOnlyList<string> MutedTopics,
    InitiativeKinds Kinds,
    DreamApply DreamApply);


/// <summary>
/// A person's initiative settings and daily use for one bot. No caller can name another audience: every method uses
/// the signed-in person from its arguments and database row-level security enforces the same rule.
/// </summary>
public sealed class InitiativeService(
    InitiativeRepository initiatives,
    BotRepository bots,
    UsageRepository usage,
    PolicyService policies,
    TimeProvider time)
{
    #region Public Methods

    public async Task<PersonInitiative?> Get(
        Guid botId,
        Guid userId,
        string timeZone,
        CancellationToken cancellationToken)
    {
        if (await bots.FindBot(botId, cancellationToken) is not { } bot)
        {
            return null;
        }

        var settings = await initiatives.FindSettings(botId, userId, cancellationToken)
            ?? Default(bot, userId, TryZone(timeZone).Id);
        var zone = TryZone(settings.QuietHours.TimeZone);
        var plan = (await initiatives.FindPlan(botId, userId, cancellationToken))?.Content ?? PlanContent.Empty;
        return new(
            bot,
            settings,
            plan,
            await Spend(botId, userId, zone, cancellationToken),
            policies.Deployment.AllowInitiative);
    }

    public async Task<PersonInitiative?> Set(
        Guid botId,
        Guid userId,
        InitiativeEdit edit,
        CancellationToken cancellationToken)
    {
        if (await bots.FindBot(botId, cancellationToken) is not { } bot)
        {
            return null;
        }

        var zone = TryZone(edit.QuietHours.TimeZone);
        var problem = FindProblem(edit);
        if (problem is not null)
        {
            throw new InitiativeException(problem);
        }

        await initiatives.Lock(botId, userId, cancellationToken);
        var settings = await initiatives.FindSettings(botId, userId, cancellationToken);
        if (settings is null)
        {
            settings = Default(bot, userId, zone.Id);
            initiatives.Add(settings);
        }

        settings.Level = edit.Level;
        settings.Sources = [.. edit.Sources.Distinct()];
        settings.QuietHours = edit.QuietHours with { TimeZone = zone.Id };
        settings.BriefTime = edit.BriefTime;
        settings.DailyBudget = edit.DailyBudget;
        settings.ActAfterUntrusted = edit.ActAfterUntrusted;
        settings.MutedTopics =
        [
            .. edit.MutedTopics
                .Select(NoteText.Flatten)
                .Where(text => text.Length > 0)
                .Distinct(StringComparer.Ordinal),
        ];
        settings.Kinds = edit.Kinds;
        settings.DreamApply = edit.DreamApply;
        settings.UpdatedAt = time.GetUtcNow();

        var plan = (await initiatives.FindPlan(botId, userId, cancellationToken))?.Content ?? PlanContent.Empty;
        return new(
            bot,
            settings,
            plan,
            await Spend(botId, userId, zone, cancellationToken),
            policies.Deployment.AllowInitiative);
    }

    public async Task<bool> IsEnabledFor(Bot bot, Guid userId, CancellationToken cancellationToken)
    {
        if (!policies.Deployment.AllowInitiative || !bot.InitiativeAllowed)
        {
            return false;
        }

        var settings = await initiatives.FindSettings(bot.Id, userId, cancellationToken);
        return settings is null || settings.Level is not InitiativeLevel.Off;
    }

    public async Task<RecalledPlan?> Recall(
        Bot bot,
        ChatThread thread,
        Guid userId,
        MemoryService memory,
        CancellationToken cancellationToken)
    {
        if (thread.AudienceUserId != userId || !await IsEnabledFor(bot, userId, cancellationToken))
        {
            return null;
        }

        var plan = await initiatives.FindPlan(bot.Id, userId, cancellationToken);
        var limit = memory.LimitsFor(bot.MemorySettings).NotesCharacters;
        return plan is null
            ? new([], limit)
            : new(
                [
                    .. Read(plan.Content, PlanList.Goals),
                    .. Read(plan.Content, PlanList.Upcoming),
                    .. Read(plan.Content, PlanList.Loops),
                    .. Read(plan.Content, PlanList.Ideas),
                ],
                limit);
    }

    public async Task<(BotInitiative Settings, InitiativeSpend Spend)?> Budget(
        Guid botId,
        Guid userId,
        CancellationToken cancellationToken)
    {
        var settings = await initiatives.FindSettings(botId, userId, cancellationToken)
            ?? await NewSettingsFor(botId, userId, cancellationToken);
        if (settings is null)
        {
            return null;
        }

        var zone = TryZone(settings.QuietHours.TimeZone);
        return (settings, await Spend(botId, userId, zone, cancellationToken));
    }

    public static bool Spent(InitiativeBudget budget, InitiativeSpend spend) =>
        budget.Cost is { } cost && (spend.HasUnpricedCalls || spend.Cost >= cost)
        || budget.Tokens is { } tokens && spend.InputTokens + spend.OutputTokens >= tokens;

    #endregion

    #region Private Methods

    private BotInitiative Default(Bot bot, Guid userId, string timeZone) => new()
    {
        SpaceId = bot.SpaceId,
        BotId = bot.Id,
        AudienceUserId = userId,
        QuietHours = new(new(21, 0), new(7, 0), timeZone),
        UpdatedAt = time.GetUtcNow(),
    };

    private async Task<BotInitiative?> NewSettingsFor(Guid botId, Guid userId, CancellationToken cancellationToken)
    {
        var bot = await bots.FindBot(botId, cancellationToken);
        return bot is null ? null : Default(bot, userId, "UTC");
    }

    private async Task<InitiativeSpend> Spend(
        Guid botId,
        Guid userId,
        TimeZoneInfo zone,
        CancellationToken cancellationToken)
    {
        var since = UsageService.Since(UsagePeriods.Today, zone, time.GetUtcNow());
        var currency = await usage.FindCurrency(botId, userId, since, cancellationToken) ?? "USD";
        var total = await usage.SumForBot(botId, userId, since, currency, cancellationToken);
        return new(
            total.PricedCalls == 0 && !total.IsEmpty ? null : total.Cost,
            currency,
            total.InputTokens,
            total.OutputTokens,
            total.UnpricedCalls > 0);
    }

    private static string? FindProblem(InitiativeEdit edit)
    {
        if (edit.DailyBudget is { Cost: not null, Tokens: not null })
        {
            return "Choose a daily budget in cost or tokens, not both.";
        }

        if (edit.DailyBudget.Cost is <= 0 || edit.DailyBudget.Tokens is <= 0)
        {
            return "Write a positive daily budget, or choose no limit.";
        }

        if (edit.Sources.Count == 0)
        {
            return "Choose at least one thing the planning pass may read.";
        }

        if (!TryZone(edit.QuietHours.TimeZone, out _))
        {
            return "Choose a known time zone for quiet hours.";
        }

        return null;
    }

    private static TimeZoneInfo TryZone(string name) =>
        TryZone(name, out var zone) ? zone : TimeZoneInfo.Utc;

    private static bool TryZone(string name, out TimeZoneInfo zone)
    {
        if (TimeZoneInfo.TryFindSystemTimeZoneById(
                string.IsNullOrWhiteSpace(name) ? "UTC" : name.Trim(),
                out var found))
        {
            zone = found;
            return true;
        }

        zone = TimeZoneInfo.Utc;
        return false;
    }

    private static IReadOnlyList<RecalledPlanEntry> Read(PlanContent content, PlanList list) =>
    [
        .. (list switch
        {
            PlanList.Goals => content.Goals,
            PlanList.Upcoming => content.Upcoming,
            PlanList.Loops => content.Loops,
            _ => content.Ideas,
        }).Select(entry => new RecalledPlanEntry(
            entry.Id,
            list,
            entry.Text,
            entry.Due,
            entry.Source,
            entry.SourceRef,
            entry.UpdatedAt)),
    ];

    #endregion
}


public sealed class InitiativeException(string message) : Exception(message);
