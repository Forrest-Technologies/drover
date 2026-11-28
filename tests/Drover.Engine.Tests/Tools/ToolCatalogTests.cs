namespace Drover.Engine.Tests.Tools;

public sealed class ToolCatalogTests(PostgresServer postgres)
{
    #region Public Methods

    [Fact]
    public async Task An_existing_bot_gets_the_new_card_tool_once_and_keeps_a_later_deny()
    {
        await using var world = await RunWorld.Create(postgres, new ScriptedModel());
        await world.Read(async db =>
        {
            var tools = db.Tools.Where(tool => tool.Name == ConversationCards.ShowName);
            await db.ToolGrants.Where(grant => tools.Any(tool => tool.Id == grant.ToolId)).ExecuteDeleteAsync(RunWorld.Token);
            return await tools.ExecuteDeleteAsync(RunWorld.Token);
        });

        var toolId = await EnsureCardTool(world);
        var grant = await EffectiveGrant(world, toolId);
        grant.Should().Be(GrantEffect.Allow);

        await world.Grant(ConversationCards.ShowName, GrantEffect.Deny);
        (await EnsureCardTool(world)).Should().Be(toolId);
        (await EffectiveGrant(world, toolId)).Should().Be(GrantEffect.Deny);
    }

    #endregion

    #region Private Methods

    private static Task<Guid> EnsureCardTool(RunWorld world) =>
        world.Transact(async services => (await services.GetRequiredService<ToolCatalog>().EnsureBuiltins(RunWorld.Token))
            .Single(tool => tool.Name == ConversationCards.ShowName).Id);

    private static Task<GrantEffect?> EffectiveGrant(RunWorld world, Guid toolId) =>
        world.Transact(services => services.GetRequiredService<ToolRepository>().FindEffectiveGrant(world.BotId, toolId, RunWorld.Token));

    #endregion
}
