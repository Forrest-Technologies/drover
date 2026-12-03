namespace Drover.Server.Tests;

/// <summary>An animated look is drawn from a picture, so a server that bans image generation still makes one.</summary>
public sealed class AnimatedLookWithoutImageGenerationTests(PostgresServer postgres)
    : AnimatedLookServerTestBase(postgres)
{
    #region Properties

    protected override IReadOnlyDictionary<string, string?> Settings => new Dictionary<string, string?>(base.Settings)
    {
        ["Drover:Policy:Rules:AllowImageGeneration"] = "false",
    };

    #endregion

    #region Public Methods

    [Fact]
    public async Task A_server_that_bans_image_generation_still_makes_and_keeps_an_animated_look()
    {
        var (client, _, spaceId) = await SeedOwner("animated-banned-generation");
        var bot = await CreateBot(client, spaceId, withImageModel: false);
        var picture = await Upload(client, spaceId, bot.Id, Portrait());

        var preview = await Read<AnimatedLookPreviewBody>(
            await client.Post(
                $"{Space(spaceId)}/bots/{bot.Id}/look/animation",
                new StartAnimatedLookRequest(null, null, picture.Id)));
        preview = await MakeEveryState(client, spaceId, bot.Id, preview);
        var kept = await Read<BotDetail>(
            await client.Post(
                $"{Space(spaceId)}/bots/{bot.Id}/look/animation/{preview.Id}/accept",
                null));

        kept.Avatar.Sheet!.States.Keys.Should().BeEquivalentTo(BotLookStates.All);
        kept.Avatar.SheetFileId.Should().NotBeNull();
    }

    [Fact]
    public async Task A_server_that_bans_image_generation_offers_no_picture_model()
    {
        var (client, _, spaceId) = await SeedOwner("animated-banned-offer");
        var bot = await CreateBot(client, spaceId);

        var offer = await Read<BotLookOffer>(
            await client.Get($"{Space(spaceId)}/bots/{bot.Id}/look/options"));

        offer.ImageModels.Should().BeEmpty();
    }

    #endregion
}
