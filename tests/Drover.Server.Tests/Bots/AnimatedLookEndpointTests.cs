namespace Drover.Server.Tests;

public sealed class AnimatedLookEndpointTests(PostgresServer postgres) : ServerTestBase(postgres)
{
    #region Private Fields

    private const string ImageModel = "look-model";

    private readonly AnimatedImageGenerator generator = new();

    private readonly ScriptedModelProvider model = new(new ScriptedModel());

    #endregion

    #region Public Methods

    [Fact]
    public async Task Describe_a_character_stores_nothing_until_the_preview_is_accepted()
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
        var preview = await Read<AnimatedLookPreviewBody>(
            await client.Post(
                $"{Space(spaceId)}/bots/{bot.Id}/look/animation",
                new StartAnimatedLookRequest(description, options.Options[0].Data, null)
                {
                    ConnectionId = chosen.ConnectionId,
                    Model = chosen.Model,
                }));
        preview.States.Should().BeEmpty();
        preview.MissingStates.Should().BeEquivalentTo(BotLookStates.Run);

        foreach (var state in BotLookStates.Run)
        {
            preview = await Read<AnimatedLookPreviewBody>(
                await client.Post(
                    $"{Space(spaceId)}/bots/{bot.Id}/look/animation/{preview.Id}/states/{state}",
                    null));
        }

        generator.Requests
            .Where(request => request.Prompt.Contains("state.", StringComparison.Ordinal))
            .Should().OnlyContain(request =>
                request.Prompt.Contains(description, StringComparison.Ordinal) && request.Model == chosen.Model);
        (await Files(spaceId, bot.Id)).Should().Be(0L, "a preview is not stored");
        (await Definition(client, spaceId, bot.Id)).Avatar.SheetFileId.Should().BeNull();

        var kept = await Read<BotDetail>(
            await client.Post(
                $"{Space(spaceId)}/bots/{bot.Id}/look/animation/{preview.Id}/accept",
                null));

        kept.Avatar.FileId.Should().NotBeNull();
        kept.Avatar.SheetFileId.Should().NotBeNull();
        kept.Avatar.Sheet.Should().NotBeNull();
        kept.Avatar.Sheet!.States.Keys.Should().BeEquivalentTo(BotLookStates.Run);
        (await Files(spaceId, bot.Id)).Should().Be(2L);
    }

    [Fact]
    public async Task Discarding_a_preview_stores_nothing()
    {
        var (client, _, spaceId) = await SeedOwner("animated-discard");
        var bot = await CreateBot(client, spaceId);
        var picture = await Upload(client, spaceId, bot.Id, Png(96, 96));
        var preview = await Read<AnimatedLookPreviewBody>(
            await client.Post(
                $"{Space(spaceId)}/bots/{bot.Id}/look/animation",
                new StartAnimatedLookRequest("a made-up robot", null, picture.Id)));
        preview = await Read<AnimatedLookPreviewBody>(
            await client.Post(
                $"{Space(spaceId)}/bots/{bot.Id}/look/animation/{preview.Id}/states/{BotLookStates.Rest}",
                null));

        (await client.Delete($"{Space(spaceId)}/bots/{bot.Id}/look/animation/{preview.Id}")).StatusCode
            .Should().Be(HttpStatusCode.NoContent);

        (await Files(spaceId, bot.Id)).Should().Be(1L, "only the picture that was already stored remains");
        (await Definition(client, spaceId, bot.Id)).Avatar.SheetFileId.Should().BeNull();
    }

    [Fact]
    public async Task Make_again_redoes_one_state_and_keeps_the_others()
    {
        var (client, _, spaceId) = await SeedOwner("animated-again");
        var bot = await CreateBot(client, spaceId);
        var picture = await Upload(client, spaceId, bot.Id, Png(96, 96));
        var preview = await Read<AnimatedLookPreviewBody>(
            await client.Post(
                $"{Space(spaceId)}/bots/{bot.Id}/look/animation",
                new StartAnimatedLookRequest("a made-up robot", null, picture.Id)));

        preview = await Read<AnimatedLookPreviewBody>(
            await client.Post(
                $"{Space(spaceId)}/bots/{bot.Id}/look/animation/{preview.Id}/states/{BotLookStates.Rest}",
                null));
        var rest = State(preview, BotLookStates.Rest);

        preview = await Read<AnimatedLookPreviewBody>(
            await client.Post(
                $"{Space(spaceId)}/bots/{bot.Id}/look/animation/{preview.Id}/states/{BotLookStates.Thinking}",
                null));
        var thinking = State(preview, BotLookStates.Thinking);
        foreach (var other in BotLookStates.Run.Where(state =>
            state != BotLookStates.Rest && state != BotLookStates.Thinking))
        {
            preview = await Read<AnimatedLookPreviewBody>(
                await client.Post(
                    $"{Space(spaceId)}/bots/{bot.Id}/look/animation/{preview.Id}/states/{other}",
                    null));
        }

        var callsBeforeAgain = generator.Requests.Count;
        preview = await Read<AnimatedLookPreviewBody>(
            await client.Post(
                $"{Space(spaceId)}/bots/{bot.Id}/look/animation/{preview.Id}/states/{BotLookStates.Thinking}",
                null));

        generator.Requests.Count.Should().Be(callsBeforeAgain + thinking.Frames.Count);
        State(preview, BotLookStates.Rest).Frames.Should().Equal(rest.Frames, "the other state is not made again");
        State(preview, BotLookStates.Thinking).Frames.Should().NotBeEquivalentTo(thinking.Frames);
        generator.Requests
            .Where(request => request.Prompt.Contains(BotLookStates.Thinking, StringComparison.Ordinal))
            .Should().OnlyContain(request => request.Reference != null);

        var kept = await Read<BotDetail>(
            await client.Post(
                $"{Space(spaceId)}/bots/{bot.Id}/look/animation/{preview.Id}/accept",
                null));
        kept.Avatar.FileId.Should().Be(picture.Id);
        kept.Avatar.Sheet!.States.Keys.Should().Contain(BotLookStates.Rest).And.Contain(BotLookStates.Thinking);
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
        var picture = await Upload(client, spaceId, bot.Id, Png(96, 96));

        var preview = await Read<AnimatedLookPreviewBody>(
            await client.Post(
                $"{Space(spaceId)}/bots/{bot.Id}/look/animation",
                new StartAnimatedLookRequest("a realistic portrait of a made-up person", null, picture.Id)));
        var made = await Read<AnimatedLookPreviewBody>(
            await client.Post(
                $"{Space(spaceId)}/bots/{bot.Id}/look/animation/{preview.Id}/states/{BotLookStates.Rest}",
                null));

        made.States.Should().ContainSingle(state => state.State == BotLookStates.Rest);
    }

    [Fact]
    public async Task A_real_named_person_is_refused_for_an_animated_look()
    {
        var (client, _, spaceId) = await SeedOwner("animated-named-person");
        var bot = await CreateBot(client, spaceId);
        var picture = await Upload(client, spaceId, bot.Id, Png(96, 96));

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

    protected override void ConfigureServices(IServiceCollection services) =>
        services
            .AddSingleton<IModelClientProvider>(model)
            .AddSingleton<IModelImageGenerator>(generator);

    #endregion

    #region Private Helpers

    private static string Space(Guid spaceId) => $"/api/spaces/{spaceId}";

    private async Task<(ApiClient Client, Guid UserId, Guid SpaceId)> SeedOwner(string name)
    {
        var (email, password, userId, spaceId) = await SeedPerson(name);
        var client = NewClient();
        (await client.SignIn(email, password)).EnsureSuccessStatusCode();
        return (client, userId, spaceId);
    }

    private async Task<BotSummary> CreateBot(ApiClient client, Guid spaceId)
    {
        var connection = await Read<ModelConnectionSummary>(
            await client.Post(
                $"{Space(spaceId)}/model-connections",
                new CreateModelConnectionRequest(
                    ScriptedModelProvider.ConnectionKind,
                    "Scripted",
                    null,
                    null,
                    "scripted")));
        await using (var scope = Services.CreateAsyncScope())
        {
            var provider = scope.ServiceProvider;
            provider.GetRequiredService<TenantContext>().Set(spaceId, Guid.NewGuid());
            await using var work = await provider.GetRequiredService<TenantScope>().Begin(Token);
            provider.GetRequiredService<DroverDbContext>().ModelCatalog.Add(
                new ModelCatalogEntry
                {
                    ModelConnectionId = connection.Id,
                    Model = ImageModel,
                    DisplayName = ImageModel,
                    Capabilities = new ModelCapabilities { ImageGeneration = true },
                });
            await work.Commit(Token);
        }

        return await Read<BotSummary>(
            await client.Post(
                $"{Space(spaceId)}/bots",
                new CreateBotRequest("Helper", "Answer briefly.", connection.Id, null)));
    }

    private async Task<long> Files(Guid spaceId, Guid botId)
    {
        await using var scope = Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().Set(spaceId, Guid.NewGuid());
        await using var work = await scope.ServiceProvider.GetRequiredService<TenantScope>().Begin(Token);
        var count = await scope.ServiceProvider.GetRequiredService<DroverDbContext>()
            .Files.CountAsync(file => file.BotId == botId, Token);
        await work.Commit(Token);
        return count;
    }

    private static AnimatedLookStatePreview State(AnimatedLookPreviewBody preview, string state) =>
        preview.States.Single(candidate => candidate.State == state);

    private static async Task<FileResponse> Upload(
        ApiClient client,
        Guid spaceId,
        Guid botId,
        byte[] bytes)
    {
        var response = await client.PostContent(
            $"{Space(spaceId)}/bots/{botId}/look/picture",
            new ByteArrayContent(bytes));
        response.StatusCode.Should().Be(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Token));
        return (await response.Content.ReadFromJsonAsync<FileResponse>(Token))!;
    }

    private static async Task<FileResponse> UploadSheet(
        ApiClient client,
        Guid spaceId,
        Guid botId,
        byte[] bytes)
    {
        var response = await client.PostContent(
            $"{Space(spaceId)}/bots/{botId}/look/sheet",
            new ByteArrayContent(bytes));
        response.StatusCode.Should().Be(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Token));
        return (await response.Content.ReadFromJsonAsync<FileResponse>(Token))!;
    }

    private static async Task<BotDetail> Definition(ApiClient client, Guid spaceId, Guid botId) =>
        await Read<BotDetail>(await client.Get($"{Space(spaceId)}/bots/{botId}/definition"));

    private static UpdateBotRequest AvatarChange(Guid? sheetId, SpriteSheetBody? sheet) =>
        new(
            null,
            null,
            new BotAvatarBody(null, null, sheetId, sheet),
            null,
            null,
            null,
            null,
            null,
            null,
            null,
            null,
            null,
            null);

    private static SpriteSheetBody ValidSheet()
    {
        Dictionary<string, IReadOnlyList<SpriteFrameBody>> states = new()
        {
            [BotLookStates.Rest] = [new SpriteFrameBody(0, 500)],
            [BotLookStates.Thinking] = [new SpriteFrameBody(1, 200)],
            [BotLookStates.Writing] = [new SpriteFrameBody(2, 200)],
            [BotLookStates.Tool] = [new SpriteFrameBody(3, 160)],
            [BotLookStates.Waiting] = [new SpriteFrameBody(4, 400)],
            [BotLookStates.Idle] = [new SpriteFrameBody(5, 800)],
            [BotLookStates.Failed] = [new SpriteFrameBody(6, 300)],
        };
        return new SpriteSheetBody(64, 64, states);
    }

    private static async Task<T> Read<T>(HttpResponseMessage response)
    {
        response.IsSuccessStatusCode.Should().BeTrue(await response.Content.ReadAsStringAsync(Token));
        return (await response.Content.ReadFromJsonAsync<T>(Token))!;
    }

    private static byte[] Png(int width, int height)
    {
        using var bitmap = new SKBitmap(width, height, SKColorType.Bgra8888, SKAlphaType.Premul);
        bitmap.Erase(SKColors.CornflowerBlue);
        using var image = SKImage.FromBitmap(bitmap);
        using var encoded = image.Encode(SKEncodedImageFormat.Png, 100);
        return encoded.ToArray();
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
            var shade = (byte)(Requests.Count * 11 % 200 + 20);
            return Task.FromResult(
                new ModelImageResult(Frame(shade), "image/png", ImageModel)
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

        #region Private Methods

        private static byte[] Frame(byte shade)
        {
            using var bitmap = new SKBitmap(96, 96, SKColorType.Bgra8888, SKAlphaType.Premul);
            using (var canvas = new SKCanvas(bitmap))
            {
                canvas.Clear(SKColors.CornflowerBlue);
                using var paint = new SKPaint { Color = new SKColor(shade, 40, 120) };
                canvas.DrawCircle(48, 48, 20, paint);
                canvas.Flush();
            }

            using var image = SKImage.FromBitmap(bitmap);
            using var encoded = image.Encode(SKEncodedImageFormat.Png, 100);
            return encoded.ToArray();
        }

        #endregion
    }

    #endregion
}
