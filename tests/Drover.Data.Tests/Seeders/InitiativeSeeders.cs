namespace Drover.Data.Tests.Seeders;

public sealed class BotInitiativeSeeder : PlainSeeder<BotInitiative>
{
    public override bool ForOnePersonOnly => true;

    protected override Dictionary<string, object?> Columns(SeedRow seed) =>
        new() { ["bot_id"] = seed.Parent("bots") };
}


public sealed class BotPlanSeeder : PlainSeeder<BotPlan>
{
    public override bool ForOnePersonOnly => true;

    protected override Dictionary<string, object?> Columns(SeedRow seed) =>
        new() { ["bot_id"] = seed.Parent("bots") };
}
