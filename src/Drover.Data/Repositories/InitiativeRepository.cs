namespace Drover.Data.Repositories;

/// <summary>Per-person initiative settings and game plans, inside the caller's tenant scope.</summary>
public sealed class InitiativeRepository(DroverDbContext db)
{
    #region Private Fields

    private const long PlanLockSeed = 0x44524F56_4552544E;

    #endregion

    #region Public Methods

    public Task<BotInitiative?> FindSettings(Guid botId, Guid audienceUserId, CancellationToken cancellationToken) =>
        db.BotInitiative.SingleOrDefaultAsync(
            setting => setting.BotId == botId && setting.AudienceUserId == audienceUserId,
            cancellationToken);

    public Task<BotPlan?> FindPlan(Guid botId, Guid audienceUserId, CancellationToken cancellationToken) =>
        db.BotPlans.SingleOrDefaultAsync(
            plan => plan.BotId == botId && plan.AudienceUserId == audienceUserId,
            cancellationToken);

    public void Add(BotInitiative setting) => db.BotInitiative.Add(setting);

    public void Add(BotPlan plan) => db.BotPlans.Add(plan);

    /// <summary>Serializes updates to one person's settings and plan through the transaction.</summary>
    public Task Lock(Guid botId, Guid audienceUserId, CancellationToken cancellationToken) =>
        db.Database.ExecuteSqlAsync(
            $"""
            SELECT pg_advisory_xact_lock(
                hashtextextended({botId}::text || {audienceUserId}::text, {PlanLockSeed}))
            """,
            cancellationToken);

    #endregion
}
