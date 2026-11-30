namespace Drover.Data.Tests.Seeders;

public sealed class RuleSuggestionSeeder : PlainSeeder<RuleSuggestion>
{
    #region Protected Methods

    protected override Dictionary<string, object?> Columns(SeedRow seed) => new()
    {
        ["id"] = Guid.CreateVersion7(),
        ["thread_id"] = seed.Parent("threads"),
        ["message_id"] = seed.Parent("messages"),
        ["bot_id"] = seed.Parent("bots"),
        ["user_id"] = seed.Placement.User,
        ["statement"] = "Always ask me before sending an email.",
        ["statement_key"] = new string('a', 64),
        ["checkpoint"] = "before_tool",
        ["effect"] = "ask",
        ["tool_scope"] = "changes",
        ["status"] = "waiting",
    };

    #endregion
}
