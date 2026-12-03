namespace Drover.Server.Tests;

public sealed class AnimatedLookEndpointTests(PostgresServer postgres) : AnimatedLookServerTestBase(postgres)
{
    #region Private Fields

    private readonly AnimatedImageGenerator generator = new();

    #endregion

    #region Public Methods

    [Fact]
    public async Task Describe_a_character_makes_one_picture_call_and_no_frame_calls()
    {
        var (client, _, spaceId) = await SeedOwner("animated-describe");
        var bot = await CreateBot(client, spaceId);
        var description = "a cheerful made-up robot in a square portrait";
        var offer = await Read<BotLookOffer>(
            await client.Get($"{Space(spaceId)}/bots/{bot.Id}/look/options"));
        var chosen = offer.ImageModels[0];

        var options = await Read<GeneratedBotLookOptions>(
            await client.Post(
                $"{Space(spaceId)}/bots/{bot.Id}/look/generate",
                new GenerateBotLookRequest(description, 1)
                {
                    ConnectionId = chosen.ConnectionId,
                    Model = chosen.Model,
                }));
        var callsForThePicture = generator.Requests.Count;
        var preview = await Read<AnimatedLookPreviewBody>(
            await client.Post(
                $"{Space(spaceId)}/bots/{bot.Id}/look/animation",
                new StartAnimatedLookRequest(description, options.Options[0].Data, null)));
        preview.States.Should().BeEmpty();
        preview.MissingStates.Should().BeEquivalentTo(BotLookStates.Run);

        preview = await MakeEveryState(client, spaceId, bot.Id, preview);

        callsForThePicture.Should().Be(1);
        generator.Requests.Should().ContainSingle("only the picture is made by the model, never a frame");
        generator.Requests[0].Prompt.Should().Contain(description, "the person's words reach the model as typed");
        generator.Requests[0].Prompt.Should().Contain(
            "head and shoulders",
            "the server asks for a headshot, so the cut-out has one subject to lift off its background");
        (await Files(spaceId, bot.Id)).Should().Be(0L, "a preview is not stored");
        (await Definition(client, spaceId, bot.Id)).Avatar.SheetFileId.Should().BeNull();

        var kept = await Read<BotDetail>(
            await client.Post(
                $"{Space(spaceId)}/bots/{bot.Id}/look/animation/{preview.Id}/accept",
                null));

        kept.Avatar.FileId.Should().NotBeNull();
        kept.Avatar.SheetFileId.Should().NotBeNull();
        kept.Avatar.Sheet.Should().NotBeNull();
        kept.Avatar.Sheet!.States.Keys.Should().BeEquivalentTo(BotLookStates.All);
        (await Files(spaceId, bot.Id)).Should().Be(2L);
        generator.Requests.Should().ContainSingle("accepting the animation calls no model");
    }

    [Fact]
    public async Task Discarding_a_preview_stores_nothing()
    {
        var (client, _, spaceId) = await SeedOwner("animated-discard");
        var bot = await CreateBot(client, spaceId);
        var picture = await Upload(client, spaceId, bot.Id, Portrait());
        var preview = await Read<AnimatedLookPreviewBody>(
            await client.Post(
                $"{Space(spaceId)}/bots/{bot.Id}/look/animation",
                new StartAnimatedLookRequest("a made-up robot", null, picture.Id)));
        preview = await MakeState(client, spaceId, bot.Id, preview.Id, BotLookStates.Rest);

        (await client.Delete($"{Space(spaceId)}/bots/{bot.Id}/look/animation/{preview.Id}")).StatusCode
            .Should().Be(HttpStatusCode.NoContent);

        (await Files(spaceId, bot.Id)).Should().Be(1L, "only the picture that was already stored remains");
        (await Definition(client, spaceId, bot.Id)).Avatar.SheetFileId.Should().BeNull();
    }

    [Fact]
    public async Task Drawing_a_state_again_gives_the_same_frames_makes_no_model_call_and_keeps_the_others()
    {
        var (client, _, spaceId) = await SeedOwner("animated-again");
        var bot = await CreateBot(client, spaceId);
        var picture = await Upload(client, spaceId, bot.Id, Portrait());
        var preview = await Read<AnimatedLookPreviewBody>(
            await client.Post(
                $"{Space(spaceId)}/bots/{bot.Id}/look/animation",
                new StartAnimatedLookRequest(null, null, picture.Id)));
        preview = await MakeState(client, spaceId, bot.Id, preview.Id, BotLookStates.Rest);
        var rest = State(preview, BotLookStates.Rest);
        preview = await MakeState(client, spaceId, bot.Id, preview.Id, BotLookStates.Thinking);
        var thinking = State(preview, BotLookStates.Thinking);

        preview = await MakeState(client, spaceId, bot.Id, preview.Id, BotLookStates.Thinking);

        generator.Requests.Should().BeEmpty("drawing a state calls no model");
        State(preview, BotLookStates.Thinking).Frames.Select(frame => frame.Data)
            .Should().Equal(thinking.Frames.Select(frame => frame.Data), "the same picture draws the same frames");
        State(preview, BotLookStates.Rest).Frames.Select(frame => frame.Data)
            .Should().Equal(rest.Frames.Select(frame => frame.Data), "the other state is not touched");
        preview.States.Should().HaveCount(2);
    }

    [Fact]
    public async Task Starting_an_animation_needs_no_image_model()
    {
        var (client, _, spaceId) = await SeedOwner("animated-no-model");
        var bot = await CreateBot(client, spaceId, withImageModel: false);
        var picture = await Upload(client, spaceId, bot.Id, Portrait());

        var preview = await Read<AnimatedLookPreviewBody>(
            await client.Post(
                $"{Space(spaceId)}/bots/{bot.Id}/look/animation",
                new StartAnimatedLookRequest(null, null, picture.Id)));
        preview = await MakeState(client, spaceId, bot.Id, preview.Id, BotLookStates.Thinking);

        State(preview, BotLookStates.Thinking).Frames.Should().NotBeEmpty();
        generator.Requests.Should().BeEmpty();
    }

    [Fact]
    public async Task An_uploaded_picture_becomes_a_stored_sheet_every_described_frame_lies_inside()
    {
        var (client, _, spaceId) = await SeedOwner("animated-end-to-end");
        var bot = await CreateBot(client, spaceId, withImageModel: false);
        var picture = await Upload(client, spaceId, bot.Id, Portrait());

        var preview = await Read<AnimatedLookPreviewBody>(
            await client.Post(
                $"{Space(spaceId)}/bots/{bot.Id}/look/animation",
                new StartAnimatedLookRequest(null, null, picture.Id)));
        preview = await MakeEveryState(client, spaceId, bot.Id, preview);
        preview.MissingStates.Should().BeEmpty();
        preview.States.Select(state => state.State).Should().BeEquivalentTo(BotLookStates.All);
        preview.States.Should().OnlyContain(state => state.Note == null, "this picture has one background to cut out");

        var kept = await Read<BotDetail>(
            await client.Post(
                $"{Space(spaceId)}/bots/{bot.Id}/look/animation/{preview.Id}/accept",
                null));

        var sheet = kept.Avatar.Sheet!;
        kept.Avatar.SheetFileId.Should().NotBeNull();
        kept.Avatar.FileId.Should().Be(picture.Id);
        sheet.States.Keys.Should().BeEquivalentTo(BotLookStates.All);

        var served = await client.Get($"{Space(spaceId)}/files/{kept.Avatar.SheetFileId}");
        served.StatusCode.Should().Be(HttpStatusCode.OK);
        served.Content.Headers.ContentType!.MediaType.Should().Be("image/png");
        served.Headers.CacheControl!.Private.Should().BeTrue();
        served.Headers.CacheControl.MaxAge.Should().BeGreaterThan(TimeSpan.Zero);
        var bytes = await served.Content.ReadAsByteArrayAsync(Token);
        using var image = SKBitmap.Decode(bytes);
        image.Should().NotBeNull();
        image.AlphaType.Should().NotBe(SKAlphaType.Opaque);

        var columns = image.Width / sheet.FrameWidth;
        columns.Should().BeGreaterThan(0);
        image.Width.Should().Be(columns * sheet.FrameWidth);
        image.Height.Should().Be(((image.Height + sheet.FrameHeight - 1) / sheet.FrameHeight) * sheet.FrameHeight);
        var rows = image.Height / sheet.FrameHeight;
        sheet.FrameWidth.Should().Be(sheet.FrameHeight);
        sheet.FrameWidth.Should().BeLessThanOrEqualTo(512, "the self-hosted preset's frame edge");

        foreach (var (state, frames) in sheet.States)
        {
            frames.Count.Should().BeInRange(1, 24, $"{state} stays within the frames-per-state rule");
            foreach (var frame in frames)
            {
                frame.Frame.Should().BeInRange(0, columns * rows - 1, $"{state} names a cell inside the sheet");
                frame.Milliseconds.Should().BeGreaterThan(0);
                var left = frame.Frame % columns * sheet.FrameWidth;
                var top = frame.Frame / columns * sheet.FrameHeight;
                (left + sheet.FrameWidth).Should().BeLessThanOrEqualTo(image.Width);
                (top + sheet.FrameHeight).Should().BeLessThanOrEqualTo(image.Height);
                image.GetPixel(left, top).Alpha.Should().Be(0, $"{state} frame {frame.Frame} has a clear corner");
                image.GetPixel(left + sheet.FrameWidth - 1, top).Alpha.Should().Be(0);
                image.GetPixel(left, top + sheet.FrameHeight - 1).Alpha.Should().Be(0);
                image.GetPixel(left + sheet.FrameWidth - 1, top + sheet.FrameHeight - 1).Alpha.Should().Be(0);
            }
        }

        image.GetPixel(0, 0).Alpha.Should().Be(0);
        image.GetPixel(image.Width - 1, 0).Alpha.Should().Be(0);
        image.GetPixel(0, image.Height - 1).Alpha.Should().Be(0);
        image.GetPixel(image.Width - 1, image.Height - 1).Alpha.Should().Be(0);
        ShowsSomething(image, sheet).Should().BeTrue("every state draws the head, not an empty frame");
        bytes.Length.Should().BeLessThan(25 * 1024 * 1024, "the sheet is within the file size rule");
        generator.Requests.Should().BeEmpty("no model drew a frame");
    }

    [Fact]
    public async Task A_sheet_over_a_policy_rule_is_refused_with_the_rule_named()
    {
        var (client, _, spaceId) = await SeedOwner("animated-over-rule");
        var bot = await CreateBot(client, spaceId);
        var sheet = await UploadSheet(client, spaceId, bot.Id, Png(320, 320));
        var description = ValidSheet();
        var states = description.States.ToDictionary(entry => entry.Key, entry => entry.Value);
        states[BotLookStates.Thinking] =
        [
            .. Enumerable.Range(0, 25).Select(index => new SpriteFrameBody(index, 200)),
        ];
        description = description with { States = states };

        var refused = await client.Put(
            $"{Space(spaceId)}/bots/{bot.Id}/definition",
            AvatarChange(sheet.Id, description));

        refused.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await refused.Content.ReadAsStringAsync(Token)).Should().Contain("MaxLookFramesPerState");
        (await Definition(client, spaceId, bot.Id)).Avatar.SheetFileId.Should().BeNull();
    }

    [Fact]
    public async Task A_sheet_from_another_space_cannot_be_set()
    {
        var (alice, _, aliceSpace) = await SeedOwner("animated-sheet-a");
        var (bob, _, bobSpace) = await SeedOwner("animated-sheet-b");
        var aliceBot = await CreateBot(alice, aliceSpace);
        var bobBot = await CreateBot(bob, bobSpace);
        var sheet = await UploadSheet(alice, aliceSpace, aliceBot.Id, Png(256, 128));

        var refused = await bob.Put(
            $"{Space(bobSpace)}/bots/{bobBot.Id}/definition",
            AvatarChange(sheet.Id, ValidSheet()));

        refused.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await Definition(bob, bobSpace, bobBot.Id)).Avatar.SheetFileId.Should().BeNull();
    }

    [Fact]
    public async Task A_realistic_portrait_can_be_the_starting_picture()
    {
        var (client, _, spaceId) = await SeedOwner("animated-portrait");
        var bot = await CreateBot(client, spaceId);
        var picture = await Upload(client, spaceId, bot.Id, Portrait());

        var preview = await Read<AnimatedLookPreviewBody>(
            await client.Post(
                $"{Space(spaceId)}/bots/{bot.Id}/look/animation",
                new StartAnimatedLookRequest("a realistic portrait of a made-up person", null, picture.Id)));
        var made = await MakeState(client, spaceId, bot.Id, preview.Id, BotLookStates.Rest);

        made.States.Should().ContainSingle(state => state.State == BotLookStates.Rest);
    }

    [Fact]
    public async Task A_real_named_person_is_refused_for_an_animated_look()
    {
        var (client, _, spaceId) = await SeedOwner("animated-named-person");
        var bot = await CreateBot(client, spaceId);
        var picture = await Upload(client, spaceId, bot.Id, Portrait());

        var refused = await client.Post(
            $"{Space(spaceId)}/bots/{bot.Id}/look/animation",
            new StartAnimatedLookRequest("a realistic portrait of Ada Lovelace", null, picture.Id));

        refused.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await refused.Content.ReadAsStringAsync(Token)).Should().Contain(
            "cannot generate a likeness of a real, named person");
        generator.Requests.Should().BeEmpty();
    }

    #endregion

    #region Overrides

    protected override void ConfigureServices(IServiceCollection services)
    {
        base.ConfigureServices(services);
        services.AddSingleton<IModelImageGenerator>(generator);
    }

    #endregion

    #region Private Helpers

    /// <summary>Whether every state's first cell holds some opaque pixels, so no state is an empty frame.</summary>
    private static bool ShowsSomething(SKBitmap image, SpriteSheetBody sheet)
    {
        var columns = image.Width / sheet.FrameWidth;
        return sheet.States.Values.All(frames =>
        {
            var left = frames[0].Frame % columns * sheet.FrameWidth;
            var top = frames[0].Frame / columns * sheet.FrameHeight;
            return Enumerable.Range(0, sheet.FrameHeight).Any(y =>
                Enumerable.Range(0, sheet.FrameWidth).Any(x => image.GetPixel(left + x, top + y).Alpha > 200));
        });
    }

    #endregion

    #region Nested Types

    private sealed class AnimatedImageGenerator : IModelImageGenerator
    {
        #region Properties

        public string Kind => ScriptedModelProvider.ConnectionKind;

        public Uri FixedAddress { get; } = new("https://images.example.test");

        public bool AcceptsReferenceImage => true;

        public List<ModelImageRequest> Requests { get; } = [];

        #endregion

        #region Interface Implementations

        public Task<ModelImageResult> Generate(
            ModelEndpoint connection,
            string? apiKey,
            ModelImageRequest request,
            CancellationToken cancellationToken)
        {
            Requests.Add(request);
            return Task.FromResult(
                new ModelImageResult(Portrait(), "image/png", ImageModel)
                {
                    Usage = new ModelImageUsage
                    {
                        InputTokens = 3,
                        OutputTokens = 5,
                        Cost = 0.02m,
                    },
                });
        }

        #endregion
    }

    #endregion
}
