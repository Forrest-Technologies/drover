namespace Drover.Presentation.ViewModels.Chat;

public enum InitiativePanelState
{
    Loading,
    Ready,
    Failed,
}


/// <summary>A person's initiative settings and editable game plan for one bot.</summary>
public sealed class InitiativeRailViewModel(
    DroverApi api,
    SessionState session,
    ILogger<InitiativeRailViewModel> logger) : ObservableObject
{
    #region Private Fields

    private BotInitiativeResponse? response;

    private Guid? shownBotId;

    private int? shownVersion;

    private string? saveProblem;

    private readonly ListWindow<PlanEntryBody> planWindow = new(entry => entry.Id.ToString());

    #endregion

    #region Properties

    public BotSummary Bot { get; set; } = null!;

    public int Version { get; set; }

    public InitiativePanelState State => (response, Problem) switch
    {
        (_, not null) => InitiativePanelState.Failed,
        (null, _) => InitiativePanelState.Loading,
        _ => InitiativePanelState.Ready,
    };

    public string? Problem { get; private set; }

    public string? SaveProblem => saveProblem;

    public bool Saving { get; private set; }

    public bool BotAllowed => response?.BotAllowed ?? true;

    public bool DeploymentAllowed => response?.DeploymentAllowed ?? true;

    public string Level { get; set; } = "draft";

    public bool Conversations { get; set; }

    public bool Notes { get; set; }

    public bool ToolReads { get; set; }

    public string QuietStart { get; set; } = "21:00";

    public string QuietEnd { get; set; } = "07:00";

    public string TimeZone { get; set; } = LocalTimeZone();

    public string BriefTime { get; set; } = "08:00";

    public string BudgetMode { get; set; } = "none";

    public string Budget { get; set; } = string.Empty;

    public string ActAfterUntrusted { get; private set; } = "ask";

    public IReadOnlyList<string> MutedTopics { get; private set; } = [];

    public InitiativeKindsBody Kinds { get; private set; } = new();

    public string DreamApply { get; private set; } = "review";

    public IReadOnlyList<PlanEntryBody> Plan { get; private set; } = [];

    public IReadOnlyList<PlanEntryBody> ShownPlan => planWindow.Shown;

    public bool HasEarlierPlanEntries => planWindow.Earlier > 0;

    public bool HasLaterPlanEntries => planWindow.Later > 0;

    public string SpendWords => (response?.Spend, response?.BudgetSpent) switch
    {
        ({ HasUnpricedCalls: true, Cost: { } cost } spend, _) =>
            $"""
            Today: {cost:0.00} {spend.Currency} and {spend.InputTokens + spend.OutputTokens:N0} tokens.
            Some model calls have no catalog price.
            """.ReplaceLineEndings(" "),
        ({ HasUnpricedCalls: true } spend, _) =>
            $"Today: {spend.InputTokens + spend.OutputTokens:N0} tokens. Some model calls have no catalog price.",
        ({ Cost: { } cost } spend, _) =>
            $"Today: {cost:0.00} {spend.Currency} and {spend.InputTokens + spend.OutputTokens:N0} tokens.",
        ({ } spend, _) =>
            $"Today: {spend.InputTokens + spend.OutputTokens:N0} tokens. This model has no catalog price.",
        _ => string.Empty,
    };

    public string BudgetSpentWords =>
        (response?.BudgetSpent, response?.DailyBudget.Cost, response?.Spend.HasUnpricedCalls) switch
        {
            (true, not null, true) =>
                "Some model calls have no catalog price, so the rest of today's cost budget is treated as spent.",
            (true, _, _) => "The daily budget is spent. New initiative passes wait until tomorrow.",
            _ => string.Empty,
        };

    public string Availability =>
        (DeploymentAllowed, BotAllowed) switch
        {
            (false, _) => "Initiative is off on this server.",
            (_, false) => $"An owner or admin turned initiative off for {Bot.Name}.",
            _ => string.Empty,
        };

    public string LevelLabel => $"How far {Bot.Name} may go";

    public static string[] LevelChoices { get; } = ["off", "suggest", "draft", "act"];

    public static string LevelName(string level, string botName = "the bot") => level switch
    {
        "off" => "Off",
        "suggest" => "Just tell me",
        "draft" => "Tell me and draft",
        "act" => $"Go ahead within what {botName} is allowed to do",
        _ => level,
    };

    public static string[] BudgetChoices { get; } = ["none", "cost", "tokens"];

    public static string BudgetName(string value) => value switch
    {
        "cost" => "Cost per day",
        "tokens" => "Tokens per day",
        _ => "No limit",
    };

    private Guid SpaceId =>
        session.Space?.Id ?? throw new InvalidOperationException("A signed-in person always has a space.");

    #endregion

    #region Public Methods

    public async Task ParametersSet()
    {
        if (shownBotId != Bot.Id || shownVersion != Version)
        {
            shownBotId = Bot.Id;
            shownVersion = Version;
            await Load();
        }
    }

    public async Task Load()
    {
        Problem = null;
        OnPropertyChanged(string.Empty);
        try
        {
            Show(await api.GetBotInitiative(SpaceId, Bot.Id, LocalTimeZone()));
        }
        catch (Exception exception) when (Failures.IsReportable(exception))
        {
            logger.LogWarning(
                exception,
                "A request to the server failed in the {Screen}",
                nameof(InitiativeRailViewModel));
            Problem = Failures.Sentence(exception);
        }

        OnPropertyChanged(string.Empty);
    }

    public async Task Save()
    {
        if (Saving || BuildRequest() is not { } request)
        {
            OnPropertyChanged(string.Empty);
            return;
        }

        Saving = true;
        saveProblem = null;
        OnPropertyChanged(string.Empty);
        try
        {
            Show(await api.SetBotInitiative(SpaceId, Bot.Id, request));
        }
        catch (Exception exception) when (Failures.IsReportable(exception))
        {
            logger.LogWarning(
                exception,
                "A request to the server failed in the {Screen}",
                nameof(InitiativeRailViewModel));
            saveProblem = Failures.Sentence(exception, "Check that the server is running.");
        }

        Saving = false;
        OnPropertyChanged(string.Empty);
    }

    public async Task Add(string list, string text)
    {
        try
        {
            await api.AddPlanEntry(SpaceId, Bot.Id, new(list, text));
            await Load();
        }
        catch (Exception exception) when (Failures.IsReportable(exception))
        {
            logger.LogWarning(
                exception,
                "A plan entry could not be added in the {Screen}",
                nameof(InitiativeRailViewModel));
            saveProblem = Failures.Sentence(exception);
            OnPropertyChanged(string.Empty);
        }
    }

    public async Task Change(PlanEntryBody entry, string list, string text)
    {
        try
        {
            await api.ChangePlanEntry(SpaceId, Bot.Id, entry.Id, new(list, text, entry.Due));
            await Load();
        }
        catch (Exception exception) when (Failures.IsReportable(exception))
        {
            logger.LogWarning(
                exception,
                "A plan entry could not be changed in the {Screen}",
                nameof(InitiativeRailViewModel));
            saveProblem = Failures.Sentence(exception);
            OnPropertyChanged(string.Empty);
        }
    }

    public async Task Remove(PlanEntryBody entry)
    {
        try
        {
            await api.RemovePlanEntry(SpaceId, Bot.Id, entry.Id);
            await Load();
        }
        catch (Exception exception) when (Failures.IsReportable(exception))
        {
            logger.LogWarning(
                exception,
                "A plan entry could not be removed in the {Screen}",
                nameof(InitiativeRailViewModel));
            saveProblem = Failures.Sentence(exception);
            OnPropertyChanged(string.Empty);
        }
    }

    public bool RevealEarlierPlanEntries()
    {
        var changed = planWindow.ShowEarlier();
        if (changed)
        {
            OnPropertyChanged(string.Empty);
        }

        return changed;
    }

    public bool RevealLaterPlanEntries()
    {
        var changed = planWindow.ShowLater();
        if (changed)
        {
            OnPropertyChanged(string.Empty);
        }

        return changed;
    }

    #endregion

    #region Private Methods

    private void Show(BotInitiativeResponse found)
    {
        response = found;
        Level = found.Level;
        Conversations = found.Sources.Contains("conversations");
        Notes = found.Sources.Contains("notes");
        ToolReads = found.Sources.Contains("tool_reads");
        QuietStart = found.QuietHours.Start;
        QuietEnd = found.QuietHours.End;
        TimeZone = found.QuietHours.TimeZone;
        BriefTime = found.BriefTime;
        (BudgetMode, Budget) = found.DailyBudget switch
        {
            { Cost: { } cost } => ("cost", cost.ToString(CultureInfo.InvariantCulture)),
            { Tokens: { } tokens } => ("tokens", tokens.ToString(CultureInfo.InvariantCulture)),
            _ => ("none", string.Empty),
        };
        ActAfterUntrusted = found.ActAfterUntrusted;
        MutedTopics = found.MutedTopics;
        Kinds = found.Kinds;
        DreamApply = found.DreamApply;
        Plan = found.Plan;
        planWindow.Show(Plan);
        Problem = null;
        saveProblem = null;
    }

    private UpdateInitiativeRequest? BuildRequest()
    {
        List<string> sources = [];
        if (Conversations)
        {
            sources.Add("conversations");
        }

        if (Notes)
        {
            sources.Add("notes");
        }

        if (ToolReads)
        {
            sources.Add("tool_reads");
        }

        DailyBudgetBody budget;
        switch (BudgetMode)
        {
            case "cost" when decimal.TryParse(Budget, NumberStyles.Number, CultureInfo.InvariantCulture, out var cost):
                budget = new(cost);
                break;
            case "tokens" when long.TryParse(
                Budget,
                NumberStyles.Integer,
                CultureInfo.InvariantCulture,
                out var tokens):
                budget = new(Tokens: tokens);
                break;
            case "none":
                budget = new();
                break;
            default:
                saveProblem = "Write a positive daily budget, or choose no limit.";
                return null;
        }

        return new(
            Level,
            sources,
            new(QuietStart, QuietEnd, TimeZone),
            BriefTime,
            budget,
            ActAfterUntrusted,
            MutedTopics,
            Kinds,
            DreamApply);
    }

    private static string LocalTimeZone() =>
        TimeZoneInfo.Local.HasIanaId ? TimeZoneInfo.Local.Id : "UTC";

    #endregion
}
