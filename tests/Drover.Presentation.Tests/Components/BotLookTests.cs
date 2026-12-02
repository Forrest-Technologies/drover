namespace Drover.Presentation.Tests.Components;

public sealed class BotLookTests
{
    #region Public Methods

    [Fact]
    public void An_uploaded_picture_becomes_the_bots_look_everywhere_it_is_drawn()
    {
        var fileId = Guid.CreateVersion7();
        var bot = new BotSummary(
            Guid.CreateVersion7(),
            "Scout",
            "scout",
            string.Empty,
            Guid.Empty,
            "sample",
            "active",
            Avatar: new BotAvatarBody(null, fileId));
        var draft = BotDraft.From(
            new BotDetail(
                bot.Id,
                bot.Name,
                bot.Handle,
                bot.Avatar!,
                string.Empty,
                string.Empty,
                Guid.Empty,
                "sample",
                new ModelSettingsBody(null, null, null, "off", false),
                new MemorySettingsBody(false, "summarization", null, null),
                "none",
                new SandboxSettingsBody("off", [], null),
                [],
                "active",
                null,
                0,
                new BuildLimitsBody(null, null),
                new RunLimitsBody(null, null, null),
                null,
                null));
        var handover = new Handover(
            "Lead",
            new Dictionary<Guid, string> { [bot.Id] = bot.Name },
            Pictures: new Dictionary<Guid, string> { [bot.Id] = $"/files/{fileId}" });

        draft.Avatar.FileId.Should().Be(fileId);
        handover.PictureOf(bot.Id).Should().Be($"/files/{fileId}");
        BotLookState.PictureName(bot.Name).Should().Be("Scout's picture");
    }

    [Fact]
    public void Generate_without_an_image_model_names_what_is_missing()
    {
        var offer = new BotLookOffer(true, false, 4, 1024);

        offer.HasImageModel.Should().BeFalse();
        BotLookWords.MissingImageModel.Should().Be(
            "Generating a picture needs a model that makes images.");
    }

    [Fact]
    public void Generate_is_not_offered_when_the_server_does_not_allow_it()
    {
        var offer = new BotLookOffer(false, false, 4, 1024);

        offer.GenerationAllowed.Should().BeFalse();
        BotLookWords.GenerationNotAllowed.Should().Be(
            "This server does not allow generating pictures.");
    }

    [Fact]
    public void A_pictured_bot_shows_its_state_by_a_ring_and_in_words()
    {
        BotLookState.RingToken(AvatarState.Thinking).Should().Be("DvIon");
        BotLookState.RingToken(AvatarState.Writing).Should().Be("DvIon");
        BotLookState.RingToken(AvatarState.Tool).Should().Be("DvEmber");
        BotLookState.RingToken(AvatarState.Failed).Should().Be("DvDanger");
        BotLookState.RingToken(AvatarState.Rest).Should().BeNull();
        BotLookState.StateWords().Should().Equal(
            "Thinking",
            "Writing",
            "Running a tool",
            "Failed");
        BotLookState.CanShowPicture("/files/one", "/files/one").Should().BeFalse(
            "a picture that fails to load falls back to the character");
    }

    #endregion
}
