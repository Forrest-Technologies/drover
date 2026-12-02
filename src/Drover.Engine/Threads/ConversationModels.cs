namespace Drover.Engine.Threads;

/// <summary>A model and the connection through which a conversation answers.</summary>
public sealed record ConversationModelSelection(Guid ConnectionId, string Model);

/// <summary>An allowed model and the connection name shown to the person choosing it.</summary>
public sealed record ConversationModelCandidate(ModelCatalogEntry Entry, string Provider);

/// <summary>An offered chat model on a connection usable by the run's person, with its connection details.</summary>
public sealed record UsableModelCandidate(ModelConnection Connection, string Model, string DisplayName, ModelCatalogEntry? Entry = null);

/// <summary>The space's connections, those usable by the run's person, and their offered chat models.</summary>
public sealed record UsableModelsSnapshot(
    IReadOnlyList<ModelConnection> AllConnections,
    IReadOnlyList<ModelConnection> UsableConnections,
    IReadOnlyList<UsableModelCandidate> Models);

/// <summary>
/// The models a conversation with a bot may answer with in place of the bot's own. An older caller stays on the bot's
/// connection. A caller that opts in may choose an offered model on any connection in the space. Limits only narrow.
/// </summary>
public sealed class ConversationModels(
    ModelConnectionRepository connections,
    ModelConnectionCredentialRepository signIns,
    ModelCredentials credentials,
    ModelProviderCatalog providers,
    PolicyService policies,
    TenantContext tenant)
{
    #region Public Methods

    /// <summary>The models the bot's conversations may choose on its own connection, by name.</summary>
    public async Task<List<ModelCatalogEntry>> ListAllowed(Bot bot, CancellationToken cancellationToken)
    {
        var catalog = await connections.ListCatalog(bot.ModelConnectionId, cancellationToken);
        var budget = await Budget(bot, cancellationToken);
        return [.. catalog.Where(entry => entry.State is AvailabilityState.Available && Fits(entry.EffectivePricing, budget))];
    }

    /// <summary>Every offered chat model on a connection the run's person may use in this space.</summary>
    public async Task<UsableModelsSnapshot> ListUsableModels(CancellationToken cancellationToken)
    {
        var allConnections = await connections.ListConnections(cancellationToken);
        var usableSignIns = await UsableSignIns(allConnections, cancellationToken);
        List<ModelConnection> usableConnections = [.. allConnections.Where(connection => IsUsable(connection, usableSignIns))];
        var usableById = usableConnections.ToDictionary(connection => connection.Id);
        var catalog = await connections.ListAvailableCatalog(cancellationToken);
        List<UsableModelCandidate> models =
        [
            .. catalog
                .Where(entry => usableById.ContainsKey(entry.ModelConnectionId) && IsChatModel(entry))
                .Select(entry => new UsableModelCandidate(
                    usableById[entry.ModelConnectionId],
                    entry.Model,
                    string.IsNullOrWhiteSpace(entry.DisplayName) ? entry.Model : entry.DisplayName,
                    entry)),
        ];
        HashSet<Guid> connectionsWithCatalog = [.. models.Select(candidate => candidate.Connection.Id)];

        foreach (var connection in usableConnections)
        {
            if (connectionsWithCatalog.Contains(connection.Id) || string.IsNullOrWhiteSpace(connection.DefaultModel))
            {
                continue;
            }

            var defaultModel = connection.DefaultModel.Trim();

            if (await connections.FindCatalogEntry(connection.Id, defaultModel, cancellationToken) is null)
            {
                models.Add(new(connection, defaultModel, defaultModel));
            }
        }

        return new(allConnections, usableConnections, models);
    }

    /// <summary>Why a connection is not currently usable by the run's person, or null when it is.</summary>
    public async Task<string?> FindConnectionProblem(ModelConnection connection, CancellationToken cancellationToken)
    {
        if (ProviderProblem(connection) is { } refusal)
        {
            return refusal;
        }

        if (connection.Status is ConnectionStatus.Disabled)
        {
            return $"The model connection {connection.Name} is disabled.";
        }

        if (credentials.FindSignIn(connection.Kind) is not null && !await HasActiveSignIn(connection.Id, cancellationToken))
        {
            return $"Sign in to {connection.Name} before using its models.";
        }

        return null;
    }

    /// <summary>Every offered model the conversation may choose, with its connection's name.</summary>
    public async Task<List<ConversationModelCandidate>> ListAllowedAcrossConnections(
        Bot bot,
        CancellationToken cancellationToken)
    {
        var allConnections = await connections.ListConnections(cancellationToken);
        var usableSignIns = await UsableSignIns(allConnections, cancellationToken);
        var listedConnections = allConnections
            .Where(connection => IsUsable(connection, usableSignIns))
            .ToDictionary(connection => connection.Id);
        var catalog = await connections.ListAvailableCatalog(cancellationToken);
        var budget = await Budget(bot, cancellationToken);
        return
        [
            .. catalog
                .Where(entry => listedConnections.ContainsKey(entry.ModelConnectionId)
                    && IsChatModel(entry)
                    && Fits(entry.EffectivePricing, budget))
                .Select(entry => new ConversationModelCandidate(entry, listedConnections[entry.ModelConnectionId].Name)),
        ];
    }

    /// <summary>
    /// Why the conversation may not answer through <paramref name="connectionId"/> with <paramref name="model"/>,
    /// in words for the person who chose it. Null when it may.
    /// </summary>
    public async Task<string?> FindProblem(
        Bot bot,
        Guid connectionId,
        string model,
        bool allConnections,
        CancellationToken cancellationToken)
    {
        if (!allConnections && connectionId != bot.ModelConnectionId)
        {
            return $"{bot.Name} cannot answer with {model}: it is not one of the models on the bot's model connection.";
        }

        if (await connections.FindConnection(connectionId, cancellationToken) is not { } connection)
        {
            return "That model connection is not available in this space.";
        }

        if (allConnections && ProviderProblem(connection) is { } refusal)
        {
            return refusal;
        }

        if (allConnections && connection.Status is ConnectionStatus.Disabled)
        {
            return "That model connection is disabled.";
        }

        if (allConnections && credentials.FindSignIn(connection.Kind) is not null
            && !await HasActiveSignIn(connection.Id, cancellationToken))
        {
            return $"Sign in to {connection.Name} before using its models.";
        }

        var entry = await connections.FindCatalogEntry(connectionId, model, cancellationToken);

        if (entry is not { State: AvailabilityState.Available })
        {
            return allConnections
                ? "That model is not offered by that connection."
                : $"{bot.Name} cannot answer with {model}: it is not one of the models on the bot's model connection.";
        }

        if (allConnections && !IsChatModel(entry))
        {
            return "That model is for voice calls, not written conversations.";
        }

        var budget = await Budget(bot, cancellationToken);
        return Fits(entry.EffectivePricing, budget)
            ? null
            : $"{entry.DisplayName} could cost more in one run than this space lets a run cost ({budget.MaxCost:0.00} {entry.EffectivePricing.Currency}).";
    }

    /// <summary>
    /// The bot's settings with what the given model cannot honor turned off. A conversation that answers on another
    /// connection never loses that connection for the sake of one setting: the setting is dropped for that run instead.
    /// </summary>
    public async Task<ModelSettings> EffectiveSettings(
        Bot bot,
        Guid connectionId,
        string model,
        CancellationToken cancellationToken)
    {
        if (connectionId == bot.ModelConnectionId && string.Equals(model, bot.Model, StringComparison.Ordinal))
        {
            return bot.ModelSettings;
        }

        return await connections.FindCatalogEntry(connectionId, model, cancellationToken) is { } entry
            ? ModelSettingsRules.WithoutUnsupported(bot.ModelSettings, entry)
            : bot.ModelSettings;
    }

    /// <summary>
    /// The connection and model a run in the conversation answers with. A stored choice is checked again because a
    /// catalog, provider policy, or cost limit may have changed since it was made.
    /// </summary>
    public async Task<ConversationModelSelection> SelectionFor(
        ChatThread? thread,
        Bot bot,
        CancellationToken cancellationToken)
    {
        if (thread?.Model is not { } chosen)
        {
            return new(bot.ModelConnectionId, bot.Model);
        }

        var connectionId = thread.ModelConnectionId ?? bot.ModelConnectionId;
        return await FindProblem(
            bot,
            connectionId,
            chosen,
            allConnections: thread.ModelConnectionId is not null,
            cancellationToken) is null
            ? new(connectionId, chosen)
            : new(bot.ModelConnectionId, bot.Model);
    }

    #endregion

    #region Private Methods

    /// <summary>The most tokens one of the bot's runs may use, and the most a run tree in the space may cost.</summary>
    private async Task<(int MaxTokens, decimal MaxCost)> Budget(Bot bot, CancellationToken cancellationToken)
    {
        var tokens = (await policies.GetRuns(bot.SpaceId, cancellationToken)).NarrowedBy(bot.RunLimits).MaxTokens;
        var cost = (await policies.GetDelegation(bot.SpaceId, cancellationToken)).MaxCost;
        return (tokens, cost);
    }

    /// <summary>
    /// A model fits when a run that used every token it may at the model's higher price would still cost no more than
    /// the tree may. A model with no known price is taken on trust, as the bot editor takes a model the catalog does
    /// not know.
    /// </summary>
    private static bool Fits(ModelPricing pricing, (int MaxTokens, decimal MaxCost) budget) =>
        Math.Max(pricing.InputPerMillion ?? 0, pricing.OutputPerMillion ?? 0) * budget.MaxTokens / 1_000_000m <= budget.MaxCost;

    private static bool IsChatModel(ModelCatalogEntry entry) =>
        !entry.Traits.Contains("voice-only", StringComparer.Ordinal);

    private string? ProviderProblem(ModelConnection connection) =>
        credentials.FindSignIn(connection.Kind) is { } signIn
            ? credentials.FindRefusal(signIn)
            : providers.Resolve(connection.Kind).Refusal;

    private bool IsUsable(ModelConnection connection, HashSet<Guid> usableSignIns) =>
        connection.Status is not ConnectionStatus.Disabled
        && ProviderProblem(connection) is null
        && (credentials.FindSignIn(connection.Kind) is null || usableSignIns.Contains(connection.Id));

    private async Task<HashSet<Guid>> UsableSignIns(
        IReadOnlyCollection<ModelConnection> listed,
        CancellationToken cancellationToken)
    {
        List<Guid> ids = [.. listed.Where(connection => credentials.FindSignIn(connection.Kind) is not null)
            .Select(connection => connection.Id)];

        if (ids.Count == 0 || tenant.UserId is not { } userId || userId == Audience.Everyone)
        {
            return [];
        }

        return [.. (await signIns.ListCredentials(ids, cancellationToken))
            .Where(credential => credential.Status is ModelSignInStatus.Active)
            .Select(credential => credential.ModelConnectionId)];
    }

    private async Task<bool> HasActiveSignIn(Guid connectionId, CancellationToken cancellationToken) =>
        tenant.UserId is { } userId
        && userId != Audience.Everyone
        && await signIns.GetCredential(connectionId, userId, cancellationToken) is { Status: ModelSignInStatus.Active };

    #endregion
}
