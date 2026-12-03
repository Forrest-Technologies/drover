namespace Drover.Server.Tests;

/// <summary>What the animated look tests share: a signed-in owner, a bot, a portrait and the stored files.</summary>
public abstract class AnimatedLookServerTestBase(PostgresServer postgres) : ServerTestBase(postgres)
{
    #region Private Fields

    private readonly ScriptedModelProvider model = new(new ScriptedModel());

    #endregion

    #region Constants

    protected const string ImageModel = "look-model";

    #endregion

    #region Overrides

    protected override void ConfigureServices(IServiceCollection services) =>
        services.AddSingleton<IModelClientProvider>(model);

    #endregion

    #region Test Setup

    protected static string Space(Guid spaceId) => $"/api/spaces/{spaceId}";

    protected async Task<(ApiClient Client, Guid UserId, Guid SpaceId)> SeedOwner(string name)
    {
        var (email, password, userId, spaceId) = await SeedPerson(name);
        var client = NewClient();
        (await client.SignIn(email, password)).EnsureSuccessStatusCode();
        return (client, userId, spaceId);
    }

    /// <summary>A bot on a scripted connection. The connection offers an image model only when asked.</summary>
    protected async Task<BotSummary> CreateBot(ApiClient client, Guid spaceId, bool withImageModel = true)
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
        if (withImageModel)
        {
            await using var scope = Services.CreateAsyncScope();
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

    protected async Task<long> Files(Guid spaceId, Guid botId)
    {
        await using var scope = Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().Set(spaceId, Guid.NewGuid());
        await using var work = await scope.ServiceProvider.GetRequiredService<TenantScope>().Begin(Token);
        var count = await scope.ServiceProvider.GetRequiredService<DroverDbContext>()
            .Files.CountAsync(file => file.BotId == botId, Token);
        await work.Commit(Token);
        return count;
    }

    protected static AnimatedLookStatePreview State(AnimatedLookPreviewBody preview, string state) =>
        preview.States.Single(candidate => candidate.State == state);

    protected static async Task<FileResponse> Upload(ApiClient client, Guid spaceId, Guid botId, byte[] bytes)
    {
        var response = await client.PostContent(
            $"{Space(spaceId)}/bots/{botId}/look/picture",
            new ByteArrayContent(bytes));
        response.StatusCode.Should().Be(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Token));
        return (await response.Content.ReadFromJsonAsync<FileResponse>(Token))!;
    }

    protected static async Task<FileResponse> UploadSheet(ApiClient client, Guid spaceId, Guid botId, byte[] bytes)
    {
        var response = await client.PostContent(
            $"{Space(spaceId)}/bots/{botId}/look/sheet",
            new ByteArrayContent(bytes));
        response.StatusCode.Should().Be(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Token));
        return (await response.Content.ReadFromJsonAsync<FileResponse>(Token))!;
    }

    protected static async Task<BotDetail> Definition(ApiClient client, Guid spaceId, Guid botId) =>
        await Read<BotDetail>(await client.Get($"{Space(spaceId)}/bots/{botId}/definition"));

    protected static async Task<T> Read<T>(HttpResponseMessage response)
    {
        response.IsSuccessStatusCode.Should().BeTrue(await response.Content.ReadAsStringAsync(Token));
        return (await response.Content.ReadFromJsonAsync<T>(Token))!;
    }

    protected static async Task<AnimatedLookPreviewBody> MakeState(
        ApiClient client,
        Guid spaceId,
        Guid botId,
        string previewId,
        string state) =>
        await Read<AnimatedLookPreviewBody>(
            await client.Post($"{Space(spaceId)}/bots/{botId}/look/animation/{previewId}/states/{state}", null));

    protected static async Task<AnimatedLookPreviewBody> MakeEveryState(
        ApiClient client,
        Guid spaceId,
        Guid botId,
        AnimatedLookPreviewBody preview)
    {
        foreach (var state in BotLookStates.All)
        {
            preview = await MakeState(client, spaceId, botId, preview.Id, state);
        }

        return preview;
    }

    /// <summary>
    /// A head and shoulders on a graded wall, the way a picture of a bot looks: a plain subject the cut-out can lift
    /// off its background.
    /// </summary>
    protected static byte[] Portrait(int edge = 256)
    {
        using var bitmap = new SKBitmap(edge, edge, SKColorType.Bgra8888, SKAlphaType.Premul);
        using (var canvas = new SKCanvas(bitmap))
        {
            using (var wall = new SKPaint())
            {
                wall.Shader = SKShader.CreateLinearGradient(
                    new SKPoint(0, 0),
                    new SKPoint(edge, edge),
                    [new SKColor(205, 222, 238), new SKColor(168, 190, 214)],
                    SKShaderTileMode.Clamp);
                canvas.DrawRect(new SKRect(0, 0, edge, edge), wall);
            }

            using var shirt = new SKPaint { Color = new SKColor(52, 84, 140), IsAntialias = true };
            canvas.DrawRoundRect(new SKRect(edge * 0.14f, edge * 0.72f, edge * 0.86f, edge * 1.1f), edge * 0.2f, edge * 0.2f, shirt);
            using var skin = new SKPaint { Color = new SKColor(226, 170, 132), IsAntialias = true };
            canvas.DrawOval(new SKRect(edge * 0.3f, edge * 0.16f, edge * 0.7f, edge * 0.72f), skin);
            using var eye = new SKPaint { Color = new SKColor(40, 32, 30), IsAntialias = true };
            canvas.DrawCircle(edge * 0.42f, edge * 0.4f, edge * 0.025f, eye);
            canvas.DrawCircle(edge * 0.58f, edge * 0.4f, edge * 0.025f, eye);
            canvas.Flush();
        }

        using var image = SKImage.FromBitmap(bitmap);
        using var encoded = image.Encode(SKEncodedImageFormat.Png, 100);
        return encoded.ToArray();
    }

    protected static byte[] Png(int width, int height)
    {
        using var bitmap = new SKBitmap(width, height, SKColorType.Bgra8888, SKAlphaType.Premul);
        bitmap.Erase(SKColors.CornflowerBlue);
        using var image = SKImage.FromBitmap(bitmap);
        using var encoded = image.Encode(SKEncodedImageFormat.Png, 100);
        return encoded.ToArray();
    }

    protected static UpdateBotRequest AvatarChange(Guid? sheetId, SpriteSheetBody? sheet) =>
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

    protected static SpriteSheetBody ValidSheet()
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

    #endregion
}
