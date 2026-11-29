namespace DroverHand.Engine.Tests.Tools;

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

    [Fact]
    public async Task A_fourth_card_called_by_the_same_model_reply_is_refused()
    {
        const string Card = """{"kind":"choices","title":"Sample question","choices":["One","Two"]}""";
        var script = new ScriptedModel(
            [
                new ToolCallOutput("first", "conversation_show", Card),
                new ToolCallOutput("second", "conversation_show", Card),
                new ToolCallOutput("third", "conversation_show", Card),
                new ToolCallOutput("fourth", "conversation_show", Card),
            ],
            [new TextOutput("Choose an option.")]);
        await using var world = await RunWorld.Create(postgres, script);
        world.StartHost();
        var run = await world.Post(await world.NewThread(), "Show four cards.");
        await world.WaitForStatus(run, RunStatus.Completed);
        var results = await world.ReadToolCalls(run);

        results.Should().HaveCount(4).And.ContainSingle(call => call.IsError);
        results.Single(call => call.IsError).Result!.Value.GetRawText().Should().Contain("A reply can show at most 3 cards.");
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
