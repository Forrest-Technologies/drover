namespace Drover.Engine.Tests.Bots;

/// <summary>
/// A bot made beneath a parent while the space's catalog is still being seeded gets the card tool like every other
/// bot, so the card tool is offered on its very first run.
/// </summary>
public sealed class NewBotCardGrantTests(PostgresServer postgres)
{
    #region Public Methods

    [Fact]
    public async Task New_child_bot_receives_conversation_show_grant_when_builtins_are_seeded_during_creation()
    {
        var script = new ScriptedModel([new TextOutput("Ready.")]);
        await using var world = await RunWorld.Create(postgres, script);
        world.StartHost();
        await world.Read(async db =>
        {
            var tools = db.Tools.Where(tool => tool.Name == ConversationCards.ShowName);
            await db.ToolGrants.Where(grant => tools.Any(tool => tool.Id == grant.ToolId)).ExecuteDeleteAsync(RunWorld.Token);
            return await tools.ExecuteDeleteAsync(RunWorld.Token);
        });

        var childId = await world.NewBotBeneath(world.BotId, "Prospector");

        var toolId = await world.Read(db => db.Tools
            .Where(tool => tool.Name == ConversationCards.ShowName)
            .Select(tool => (Guid?)tool.Id)
            .SingleOrDefaultAsync(RunWorld.Token));
        toolId.Should().NotBeNull("creating the child seeds the card tool again");

        var grant = await world.Transact(services => services.GetRequiredService<ToolRepository>()
            .FindEffectiveGrant(childId, toolId!.Value, RunWorld.Token));
        grant.Should().Be(GrantEffect.Allow);

        var threadId = (await world.Transact(services => services.GetRequiredService<ThreadService>()
            .Create(childId, null, world.UserId, RunWorld.Token)))!.Id;
        var runId = await world.Post(threadId, "Say hello.");
        (await world.WaitForStatus(runId, RunStatus.Completed, RunStatus.Failed)).Status.Should().Be(RunStatus.Completed);

        world.Model.ToolsOffered[0].Should().Contain(BuiltinTool.ModelName(ConversationCards.ShowName));
    }

    #endregion
}
