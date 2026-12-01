namespace Drover.Data.Repositories;

/// <summary>One tool a bot may use, with the effective grant: the minimum along the bot's path to the nearest direct grant or the root.</summary>
public sealed record GrantedTool(Tool Tool, GrantEffect Effect);

/// <summary>The stored state of one built-in tool row, read without tracking to decide whether a space's built-ins need syncing.</summary>
public sealed record BuiltinToolState(string Name, string? Title, string DefinitionHash, ToolSensitivity Sensitivity, AvailabilityState State);

/// <summary>
/// The tool catalog and grants. Access is always decided through <see cref="ListGrantedTools"/> or
/// <see cref="FindEffectiveGrant"/>, which ask the database's <c>effective_grants</c> function; a grant row alone
/// never decides it. Runs inside the caller's tenant scope.
/// </summary>
public sealed class ToolRepository(DroverDbContext db)
{
    #region Private Fields

    private const long CatalogLockSeed = 0x44524F56_45520003;

    #endregion

    #region Public Methods

    public void Add(Tool tool) => db.Tools.Add(tool);

    public void Add(ToolGrant grant) => db.ToolGrants.Add(grant);

    /// <summary>
    /// Makes two changes to one space's catalog take turns until the transaction ends, so both cannot add the same
    /// tool. The lock is keyed by the space, so spaces never wait on each other.
    /// </summary>
    public Task LockCatalog(CancellationToken cancellationToken) =>
        db.Database.ExecuteSqlAsync(
            $"SELECT pg_advisory_xact_lock(hashtextextended(sys.current_space()::text, {CatalogLockSeed}))",
            cancellationToken);

    /// <summary>Gives an existing bot the new tool's default grant without overwriting a choice already stored.</summary>
    public async Task AddGrantToBotsWithout(Guid toolId, GrantEffect effect, CancellationToken cancellationToken)
    {
        var bots = await db.Bots.AsNoTracking()
            .Where(bot => !db.ToolGrants.Any(grant => grant.BotId == bot.Id && grant.ToolId == toolId))
            .Select(bot => bot.Id)
            .ToListAsync(cancellationToken);

        db.ToolGrants.AddRange(bots.Select(botId => new ToolGrant { BotId = botId, ToolId = toolId, Effect = effect }));
    }

    /// <summary>The space's built-in tool rows, tracked, so the caller can refresh them.</summary>
    public Task<List<Tool>> ListBuiltinTools(CancellationToken cancellationToken) =>
        db.Tools.Where(tool => tool.SourceKind == ToolSourceKind.Builtin).ToListAsync(cancellationToken);

    /// <summary>Every tool the bot has an effective grant for, whatever the effect.</summary>
    /// <summary>The tools that tool connections of this space have listed, by connection and name.</summary>
    public Task<List<Tool>> ListConnectionTools(CancellationToken cancellationToken) =>
        db.Tools.AsNoTracking()
            .Where(tool => tool.SourceKind != ToolSourceKind.Builtin)
            .OrderBy(tool => tool.ToolConnectionId)
            .ThenBy(tool => tool.Name)
            .ToListAsync(cancellationToken);

    /// <summary>
    /// The rows a bot holds itself, tracked. This is what an editor shows and changes. It never decides access: a row
    /// counts only as far as its grant path allows, which is what <see cref="ListEffectiveGrants"/> answers.
    /// </summary>
    public Task<List<ToolGrant>> ListOwnGrants(Guid botId, CancellationToken cancellationToken) =>
        db.ToolGrants.Where(grant => grant.BotId == botId).ToListAsync(cancellationToken);

    public void Remove(ToolGrant grant) => db.ToolGrants.Remove(grant);

    /// <summary>A tool by its name, built-in tools first when a server's tool has the same name.</summary>
    /// <summary>The name of every tool this space has, built in or listed by a tool connection.</summary>
    public Task<List<string>> ListAllToolNames(CancellationToken cancellationToken) =>
        db.Tools.AsNoTracking().Select(tool => tool.Name).Distinct().ToListAsync(cancellationToken);

    public Task<Tool?> FindToolByName(string name, CancellationToken cancellationToken) =>
        db.Tools.AsNoTracking()
            .Where(tool => tool.Name == name)
            .OrderBy(tool => tool.SourceKind)
            .FirstOrDefaultAsync(cancellationToken);

    /// <summary>The names of these tools, by id, for records that must name a tool a person can recognize.</summary>
    /// <summary>The hash of the tool's definition as the catalog holds it now. Null when the tool is gone.</summary>
    public Task<string?> FindDefinitionHash(Guid toolId, CancellationToken cancellationToken) =>
        db.Tools.AsNoTracking().Where(tool => tool.Id == toolId).Select(tool => (string?)tool.DefinitionHash).SingleOrDefaultAsync(cancellationToken);

    public Task<Dictionary<Guid, string>> ListToolNames(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken) =>
        db.Tools.AsNoTracking().Where(tool => ids.Contains(tool.Id)).ToDictionaryAsync(tool => tool.Id, tool => tool.Name, cancellationToken);

    public async Task<List<GrantedTool>> ListGrantedTools(Guid botId, CancellationToken cancellationToken)
    {
        var grants = await ListEffectiveGrants(botId, cancellationToken);
        var ids = grants.Keys.ToList();
        var tools = await db.Tools.AsNoTracking().Where(tool => ids.Contains(tool.Id)).ToListAsync(cancellationToken);
        return [.. tools.OrderBy(tool => tool.Name, StringComparer.Ordinal).Select(tool => new GrantedTool(tool, grants[tool.Id]))];
    }

    /// <summary>The bot's effective grant for one tool right now, or null when it has none.</summary>
    public async Task<GrantEffect?> FindEffectiveGrant(Guid botId, Guid toolId, CancellationToken cancellationToken) =>
        (await ListEffectiveGrants(botId, cancellationToken)).TryGetValue(toolId, out var effect) ? effect : null;

    /// <summary>What the bot may do with each tool after applying its grant path, by tool id.</summary>
    public async Task<Dictionary<Guid, GrantEffect>> ListEffectiveGrants(Guid botId, CancellationToken cancellationToken)
    {
        var rows = await db.Database
            .SqlQuery<EffectiveGrantRow>($"SELECT tool_id, effect FROM effective_grants({botId})")
            .ToListAsync(cancellationToken);
        return rows.ToDictionary(row => row.ToolId, row => Enum.Parse<GrantEffect>(row.Effect, ignoreCase: true));
    }

    /// <summary>The space's built-in tool states, read without tracking and without taking a catalog lock.</summary>
    public Task<List<BuiltinToolState>> ListBuiltinStates(CancellationToken cancellationToken) =>
        db.Tools.AsNoTracking()
            .Where(tool => tool.SourceKind == ToolSourceKind.Builtin)
            .Select(tool => new BuiltinToolState(tool.Name, tool.Title, tool.DefinitionHash, tool.Sensitivity, tool.State))
            .ToListAsync(cancellationToken);

    /// <summary>Writes pending catalog changes inside the caller's open tenant transaction so SQL grant queries see them.</summary>
    public Task SaveChanges(CancellationToken cancellationToken) => db.SaveChangesAsync(cancellationToken);

    #endregion

    #region Nested Types

    private sealed record EffectiveGrantRow(Guid ToolId, string Effect);

    #endregion
}
