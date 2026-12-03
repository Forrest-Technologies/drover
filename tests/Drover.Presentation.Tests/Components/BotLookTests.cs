namespace Drover.Presentation.Tests.Components;

/// <summary>
/// The bot look section and the places a look is drawn, against a stand-in server: the choice of character, picture,
/// or generated options, and the words and state a pictured bot shows. Every name and value is made up.
/// </summary>
public sealed class BotLookTests : WorkspaceTest
{
    #region Private Fields

    private static readonly Guid connectionId = Guid.Parse("0196f1a0-0000-7000-8000-000000000003");

    private static readonly Guid botId = Guid.Parse("0196f1a0-0000-7000-8000-000000000004");

    private static readonly Guid threadId = Guid.Parse("0196f1a0-0000-7000-8000-000000000005");

    private static readonly string space = $"/api/spaces/{SpaceId}";

    #endregion

    #region Properties

    private static ModelConnectionSummary Connection { get; } =
        new(connectionId, "Sample connection", "venice", null, true, "connected", "sample-default", [], null, null);

    #endregion

    #region Public Methods

    [Fact]
    public async Task Look_card_lists_only_image_capable_models_when_choosing()
    {
        BotLookModel[] models =
        [
            new(connectionId, "picture-one", "Sample picture one", "Sample connection"),
            new(Guid.Parse("0196f1a0-0000-7000-8000-000000000006"),
                "picture-two", "Sample picture two", "Other connection"),
        ];
        Server.Answer("GET", $"{space}/bots/{botId}/look/options", new BotLookOffer(true, true, 4, 1024)
        {
            ImageModels = models,
        });
        var editor = NewEditor(Server.CreateApi(), Bot(null));
        await editor.Open(botId, "look");
        editor.IsOpen(BotEditorViewModel.LookSection).Should().BeTrue();
        await editor.LookPart.Load();
        editor.LookPart.ChooseMode(LookSectionViewModel.Generate);

        editor.LookPart.ImageModels.Should().Equal(models);
        editor.LookPart.CanChooseImageModel.Should().BeTrue();
        editor.LookPart.MadeWith.Should().Be("Made with Sample picture one");
        editor.LookPart.ChooseImageModel(models[1]);
        editor.LookPart.ImageModel.Should().Be(models[1]);
        editor.LookPart.MadeWith.Should().Be("Made with Sample picture two");
        editor.LookPart.ChooseImageModel(new(connectionId, "sample-chat", "Sample chat", "Sample connection"));
        editor.LookPart.ImageModel.Should().Be(models[1], "a chat model is not in the server's image offer");

        Server.Answer("POST", $"{space}/bots/{botId}/look/generate", new GeneratedBotLookOptions([]));
        editor.LookPart.Description = "A made-up robot";
        await editor.LookPart.GenerateOptions();
        var sent = Server.Requests.Last(request => request.Method == "POST");
        JsonSerializer.Deserialize<GenerateBotLookRequest>(sent.Body, JsonSerializerOptions.Web)!.Should().BeEquivalentTo(
            new GenerateBotLookRequest("A made-up robot", 4)
            {
                ConnectionId = models[1].ConnectionId,
                Model = models[1].Model,
            });
    }

    [Theory]
    [InlineData(true, false, true)]
    [InlineData(true, true, false)]
    [InlineData(false, false, false)]
    public async Task Look_card_names_providers_to_add_only_when_no_connection_makes_images(
        bool allowed, bool hasImages, bool showsProviders)
    {
        BotLookProvider[] providers = [new("openai", "OpenAI"), new("gemini", "Google Gemini"), new("venice", "Venice")];
        Server.Answer("GET", $"{space}/bots/{botId}/look/options", new BotLookOffer(allowed, hasImages, 4, 1024)
        {
            Providers = providers,
        });
        var editor = NewEditor(Server.CreateApi(), Bot(null));
        await editor.Open(botId, null);
        await editor.LookPart.Load();
        editor.LookPart.ChooseMode(LookSectionViewModel.Generate);

        editor.LookPart.ProvidersToAdd.Should().Equal(showsProviders ? providers : []);
        editor.LookPart.ProvidersToAdd.Should().NotContain(provider => provider.Kind == "openai_signin");
        Addresses.AddModelConnection("gemini").Should().Be("/models?add=gemini");
    }

    [Fact]
    public async Task An_uploaded_picture_becomes_the_bots_look_everywhere_it_is_drawn()
    {
        var fileId = Guid.CreateVersion7();
        var marshal = Bot(fileId);
        var thread = MainThread();
        AnswerWorkspace(marshal, thread);
        var api = Server.CreateApi();
        var address = api.FileAddress(SpaceId, fileId);
        var editor = NewEditor(api, marshal);

        await editor.Open(botId, null);
        await editor.LookPart.Load();

        editor.LookPart.Mode.Should().Be(LookSectionViewModel.Picture);
        editor.PictureAddress.Should().Be(address);
        var crew = new BotListViewModel(api, Session, Navigator, Toasts, NullLogger<BotListViewModel>.Instance);
        crew.PictureOf(marshal).Should().Be(address);

        await Go("/");

        await Until(() => Talk.MainPane!.List.BotPicture.Should().Be(address));
        Talk.PictureOf(marshal).Should().Be(address);

        editor.LookPart.ChooseMode(LookSectionViewModel.Character);

        editor.LookPart.Mode.Should().Be(LookSectionViewModel.Character);
        editor.Draft!.Avatar.FileId.Should().BeNull("switching back to the character clears the picture");
        editor.PictureAddress.Should().BeNull();
    }

    [Fact]
    public async Task Generate_without_an_image_model_names_what_is_missing()
    {
        var marshal = Bot(null);
        var api = Server.CreateApi();
        Server.Answer("GET", $"{space}/bots/{botId}/look/options", new BotLookOffer(true, false, 4, 1024));
        var editor = NewEditor(api, marshal);
        await editor.Open(botId, null);
        await editor.LookPart.Load();

        editor.LookPart.ChooseMode(LookSectionViewModel.Generate);

        editor.LookPart.Offer!.HasImageModel.Should().BeFalse();
        editor.LookPart.MissingImageModel.Should().BeTrue();
        editor.LookPart.CanGenerate.Should().BeFalse("there is no model to ask for a picture");
        BotLookWords.MissingImageModel.Should().Be(
            "Generating a picture needs a model that makes images.");
        Addresses.Models.Should().Be("/models", "the sentence offers the way to connect a model");
    }

    [Fact]
    public async Task Generate_is_not_offered_when_the_server_does_not_allow_it()
    {
        var marshal = Bot(null);
        var api = Server.CreateApi();
        Server.Answer("GET", $"{space}/bots/{botId}/look/options", new BotLookOffer(false, false, 4, 1024));
        var editor = NewEditor(api, marshal);
        await editor.Open(botId, null);
        await editor.LookPart.Load();

        editor.LookPart.ChooseMode(LookSectionViewModel.Generate);

        editor.LookPart.Offer!.GenerationAllowed.Should().BeFalse();
        editor.LookPart.GenerationNotAllowed.Should().BeTrue();
        editor.LookPart.CanGenerate.Should().BeFalse("the description field and button are not shown");
        BotLookWords.GenerationNotAllowed.Should().Be(
            "This server does not allow generating pictures.");
    }

    [Fact]
    public async Task An_animation_starts_from_a_picture_when_the_server_offers_no_image_model()
    {
        var fileId = Guid.CreateVersion7();
        var api = Server.CreateApi();
        Server.Answer("GET", $"{space}/bots/{botId}/look/options", new BotLookOffer(false, false, 4, 1024));
        AnswerAnimation();
        var editor = NewEditor(api, Bot(fileId));
        await editor.Open(botId, null);
        await editor.LookPart.Load();
        editor.LookPart.ChooseMode(LookSectionViewModel.Animated);

        editor.LookPart.CanStartFromPicture.Should().BeTrue("the picture is drawn on the server, which needs no image model");
        editor.LookPart.CanDescribe.Should().BeFalse("describing a character does need one");
        editor.LookPart.GenerationNotAllowed.Should().BeFalse("a bot with a picture to animate is not told about generation");
        await editor.LookPart.StartFromPicture();

        editor.LookPart.AnimationProblem.Should().BeNull();
        editor.LookPart.PreviewOpen.Should().BeTrue();
        editor.LookPart.AnimatedStates.Select(state => state.State).Should().Equal(BotLookStates.All);
        var sent = Server.Requests.Where(request => request.Path.EndsWith("/look/animation", StringComparison.Ordinal)).Single();
        JsonSerializer.Deserialize<StartAnimatedLookRequest>(sent.Body, JsonSerializerOptions.Web)!
            .PictureFileId.Should().Be(fileId);
        sent.Body.Should().NotContainEquivalentOf("connectionId").And.NotContainEquivalentOf("\"model\"");
        Server.Requests.Where(request => request.Path.Contains("/states/", StringComparison.Ordinal))
            .Select(request => request.Path[(request.Path.LastIndexOf('/') + 1)..])
            .Should().Equal(BotLookStates.All);
        Server.Requests.Should().NotContain(request => request.Path.EndsWith("/look/generate", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_bot_with_no_picture_is_told_that_describing_a_character_needs_a_model()
    {
        var api = Server.CreateApi();
        Server.Answer("GET", $"{space}/bots/{botId}/look/options", new BotLookOffer(true, false, 4, 1024));
        var editor = NewEditor(api, Bot(null));
        await editor.Open(botId, null);
        await editor.LookPart.Load();
        editor.LookPart.ChooseMode(LookSectionViewModel.Animated);

        editor.LookPart.CanStartFromPicture.Should().BeFalse("there is no picture to animate");
        editor.LookPart.MissingImageModel.Should().BeTrue();
    }

    [Fact]
    public async Task The_in_use_view_plays_a_states_own_frames_and_falls_back_for_a_sheet_without_it()
    {
        var api = Server.CreateApi();
        var editor = NewEditor(api, Bot(Guid.CreateVersion7()));
        await editor.Open(botId, null);
        SpriteSheetBody sheet = new(
            64,
            64,
            new Dictionary<string, IReadOnlyList<SpriteFrameBody>>
            {
                [BotLookStates.Rest] = [new(0, 1000)],
                [BotLookStates.Writing] = [new(1, 110), new(2, 110)],
                [BotLookStates.Yes] = [new(3, 80), new(4, 80)],
            });
        editor.Edit(draft => draft.Avatar = draft.Avatar with { SheetFileId = Guid.CreateVersion7(), Sheet = sheet });

        editor.LookPart.AnimationFrames(BotLookStates.Yes).Select(frame => frame.Frame).Should().Equal(3, 4);
        editor.LookPart.AnimationFrames(BotLookStates.Talking).Select(frame => frame.Frame).Should().Equal(
            1,
            2);
        editor.LookPart.AnimationFrames(BotLookStates.No).Select(frame => frame.Frame).Should().Equal(0);
    }

    [Fact]
    public void A_pictured_bot_shows_its_state_by_a_ring_and_in_words()
    {
        BotLookState.RingToken(AvatarState.Thinking).Should().Be("DvIon");
        BotLookState.RingToken(AvatarState.Writing).Should().Be("DvIon");
        BotLookState.RingToken(AvatarState.Tool).Should().Be("DvEmber");
        BotLookState.RingToken(AvatarState.Failed).Should().Be("DvDanger");
        BotLookState.RingToken(AvatarState.Rest).Should().BeNull("at rest there is no ring");
        BotLookState.CanShowPicture("/files/one", "/files/one").Should().BeFalse(
            "a picture that fails to load falls back to the character");
    }

    [Fact]
    public void A_pictured_bots_name_carries_its_state()
    {
        BotLookState.PictureName("Scout", AvatarState.Rest).Should().Be(
            "Scout's picture",
            "nothing is added at rest");
        BotLookState.PictureName("Scout", AvatarState.Thinking).Should().Be("Scout's picture, thinking");
        BotLookState.PictureName("Scout", AvatarState.Writing).Should().Be("Scout's picture, writing");
        BotLookState.PictureName("Scout", AvatarState.Tool).Should().Be("Scout's picture, running a tool");
        BotLookState.PictureName("Scout", AvatarState.Failed).Should().Be("Scout's picture, failed");
    }

    #endregion

    #region Private Methods

    private static BotSummary Bot(Guid? fileId) =>
        new(
            botId,
            "Scout",
            "scout",
            string.Empty,
            connectionId,
            "sample-default",
            "active",
            Avatar: new BotAvatarBody(null, fileId));

    private static ThreadSummary MainThread() =>
        new(threadId, botId, "Main", false, DateTimeOffset.UnixEpoch, null);

    private static BotDetail Detail(BotSummary bot) => new(
        bot.Id,
        bot.Name,
        bot.Handle,
        bot.Avatar!,
        string.Empty,
        string.Empty,
        connectionId,
        "sample-default",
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
        null);

    private BotEditorViewModel NewEditor(DroverApi api, BotSummary bot)
    {
        AnswerEditor(bot);
        return new(api, Session, Navigator, Toasts, NullLogger<BotEditorViewModel>.Instance);
    }

    private void AnswerEditor(BotSummary bot)
    {
        Server.Answer("GET", $"{space}/bots/{botId}/definition", Detail(bot));
        Server.Answer("GET", $"{space}/model-connections", (ModelConnectionSummary[])[Connection]);
        Server.Answer("GET", $"{space}/bots", (BotSummary[])[bot]);
    }

    // The server draws a state at once and returns every state drawn so far.
    private void AnswerAnimation()
    {
        const string Id = "preview-one";
        Server.Answer(
            "POST",
            $"{space}/bots/{botId}/look/animation",
            new AnimatedLookPreviewBody(Id, [], BotLookStates.Run));
        for (var index = 0; index < BotLookStates.All.Count; index++)
        {
            var made = BotLookStates.All.Take(index + 1).ToList();
            Server.Answer(
                "POST",
                $"{space}/bots/{botId}/look/animation/{Id}/states/{BotLookStates.All[index]}",
                new AnimatedLookPreviewBody(
                    Id,
                    [.. made.Select(state => new AnimatedLookStatePreview(state, [new("image/png", "AAAA")], 100))],
                    [.. BotLookStates.Run.Where(state => !made.Contains(state))]));
        }
    }

    private void AnswerWorkspace(BotSummary bot, ThreadSummary thread)
    {
        AnswerEditor(bot);
        Server.Answer("GET", $"{space}/bots/{botId}/look/options", new BotLookOffer(true, true, 4, 1024));
        Server.Answer("GET", $"{space}/bots/{botId}/threads", (ThreadSummary[])[thread]);
        Server.Answer("PUT", $"{space}/bots/{botId}/main-thread", thread);
        Server.Answer("GET", $"{space}/threads/{threadId}", thread);
        Server.Answer("GET", $"{space}/threads/{threadId}/messages", Array.Empty<MessageResponse>());
    }

    #endregion
}
