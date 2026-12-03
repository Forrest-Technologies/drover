namespace Drover.Server.Bots;

/// <summary>Uploads and removes a bot's picture, sheet and animation preview.</summary>
public static class BotLookEndpoints
{
    #region Public Methods

    public static IEndpointRouteBuilder MapBotLookEndpoints(this RouteGroupBuilder space)
    {
        var rules = ((IEndpointRouteBuilder)space).ServiceProvider
            .GetRequiredService<IOptions<DeploymentPolicyOptions>>()
            .Value
            .Rules;
        var looks = space.MapGroup("/bots/{botId:guid}/look").RequireSpaceRole(MembershipRole.Admin);
        looks.MapPost("/picture", UploadPicture)
            .WithBodyLimit(rules.MaxFileBytes, declared => FileWords.TooLarge(declared, rules.MaxFileBytes))
            .WithName("UploadBotPicture");
        looks.MapPost("/sheet", UploadSheet)
            .WithBodyLimit(rules.MaxFileBytes, declared => FileWords.TooLarge(declared, rules.MaxFileBytes))
            .WithName("UploadBotSheet");
        looks.MapDelete("/", RemovePicture).WithName("RemoveBotPicture");
        looks.MapDelete("/files/{fileId:guid}", RemoveUnkeptPicture).WithName("RemoveUnkeptBotPicture");
        looks.MapGet("/options", GetGenerationOptions).WithName("GetBotLookOptions");
        looks.MapPost("/generate", GenerateOptions).WithName("GenerateBotLookOptions");
        looks.MapPost("/animation", StartAnimation)
            .WithBodyLimit(rules.MaxFileBytes * 2L, declared => FileWords.TooLarge(declared, rules.MaxFileBytes * 2L))
            .WithName("StartBotAnimation");
        looks.MapPost("/animation/{previewId}/states/{state}", GenerateAnimationState)
            .WithName("GenerateBotAnimationState");
        looks.MapPost("/animation/{previewId}/accept", AcceptAnimation).WithName("AcceptBotAnimation");
        looks.MapDelete("/animation/{previewId}", DiscardAnimation).WithName("DiscardBotAnimation");
        looks.MapDelete("/animation", RemoveAnimation).WithName("RemoveBotAnimation");
        return space;
    }

    #endregion

    #region Endpoints

    private static async Task<Results<Created<FileResponse>, NotFound, ProblemHttpResult>> UploadPicture(
        Guid botId,
        HttpContext context,
        BotAvatarService avatars)
    {
        var access = context.GetSpaceAccess();
        var upload = await avatars.Upload(
            botId,
            context.Request.Body,
            access.SpaceId,
            access.UserId,
            context.RequestAborted);
        return upload switch
        {
            { File: { } file } => TypedResults.Created(
                $"/api/spaces/{access.SpaceId}/files/{file.Id}",
                file.ToResponse()),
            { Problem: FileProblem.NotFound } => TypedResults.NotFound(),
            _ => UploadProblem(upload),
        };
    }

    private static async Task<Results<Created<FileResponse>, NotFound, ProblemHttpResult>> UploadSheet(
        Guid botId,
        HttpContext context,
        BotAvatarService avatars)
    {
        var access = context.GetSpaceAccess();
        var upload = await avatars.UploadSheet(
            botId,
            context.Request.Body,
            access.SpaceId,
            access.UserId,
            context.RequestAborted);
        return upload switch
        {
            { File: { } file } => TypedResults.Created(
                $"/api/spaces/{access.SpaceId}/files/{file.Id}",
                file.ToResponse()),
            { Problem: FileProblem.NotFound } => TypedResults.NotFound(),
            _ => UploadProblem(upload),
        };
    }

    private static async Task<Results<NoContent, NotFound>> RemovePicture(
        Guid botId,
        HttpContext context,
        BotAvatarService avatars) =>
        await avatars.Remove(botId, context.RequestAborted) ? TypedResults.NoContent() : TypedResults.NotFound();

    private static async Task<Results<NoContent, NotFound>> RemoveUnkeptPicture(
        Guid botId,
        Guid fileId,
        HttpContext context,
        BotAvatarService avatars) =>
        await avatars.RemoveUpload(botId, fileId, context.RequestAborted)
            ? TypedResults.NoContent()
            : TypedResults.NotFound();

    private static async Task<Results<Ok<BotLookOffer>, NotFound>> GetGenerationOptions(
        Guid botId,
        HttpContext context,
        BotLookGenerationService generation) =>
        await generation.GetOffer(botId, context.RequestAborted) is { } offer
            ? TypedResults.Ok(offer)
            : TypedResults.NotFound();

    private static async Task<Results<Ok<GeneratedBotLookOptions>, NotFound, ProblemHttpResult>> GenerateOptions(
        Guid botId,
        GenerateBotLookRequest request,
        HttpContext context,
        BotLookGenerationService generation)
    {
        var result = await generation.Generate(botId, request, context.GetSpaceAccess().UserId, context.RequestAborted);
        if (result.Result is { } options)
        {
            return TypedResults.Ok(options);
        }

        return result.Problem is "Bot not found."
            ? TypedResults.NotFound()
            : TypedResults.Problem(title: result.Problem, statusCode: StatusCodes.Status400BadRequest);
    }

    private static async Task<Results<Ok<AnimatedLookPreviewBody>, NotFound, ProblemHttpResult>> StartAnimation(
        Guid botId,
        StartAnimatedLookRequest request,
        HttpContext context,
        AnimatedLookService animated)
    {
        var result = await animated.Start(botId, request, context.GetSpaceAccess().UserId, context.RequestAborted);
        return result.Preview is { } preview
            ? TypedResults.Ok(preview)
            : result.Problem is "Bot not found."
                ? TypedResults.NotFound()
                : TypedResults.Problem(title: result.Problem, statusCode: StatusCodes.Status400BadRequest);
    }

    private static async Task<Results<Ok<AnimatedLookPreviewBody>, NotFound, ProblemHttpResult>> GenerateAnimationState(
        Guid botId,
        string previewId,
        string state,
        HttpContext context,
        AnimatedLookService animated)
    {
        var result = await animated.GenerateState(
            botId,
            previewId,
            state,
            context.GetSpaceAccess().UserId,
            context.RequestAborted);
        return result.Preview is { } preview
            ? TypedResults.Ok(preview)
            : TypedResults.Problem(title: result.Problem, statusCode: StatusCodes.Status400BadRequest);
    }

    private static async Task<Results<Ok<BotDetail>, NotFound, ProblemHttpResult>> AcceptAnimation(
        Guid botId,
        string previewId,
        HttpContext context,
        AnimatedLookService animated)
    {
        var result = await animated.Accept(
            botId,
            previewId,
            context.GetSpaceAccess().UserId,
            context.RequestAborted);
        if (result.Detail is { } detail)
        {
            return TypedResults.Ok(detail);
        }

        return result.Problem is "Bot not found."
            ? TypedResults.NotFound()
            : TypedResults.Problem(title: result.Problem, statusCode: StatusCodes.Status400BadRequest);
    }

    private static Results<NoContent, NotFound> DiscardAnimation(
        Guid botId,
        string previewId,
        HttpContext context,
        AnimatedLookService animated) =>
        animated.Discard(botId, previewId, context.GetSpaceAccess().UserId)
            ? TypedResults.NoContent()
            : TypedResults.NotFound();

    private static async Task<Results<NoContent, NotFound>> RemoveAnimation(
        Guid botId,
        HttpContext context,
        AnimatedLookService animated) =>
        await animated.RemoveAnimation(botId, context.RequestAborted)
            ? TypedResults.NoContent()
            : TypedResults.NotFound();

    private static ProblemHttpResult UploadProblem(FileUpload upload) =>
        TypedResults.Problem(
            title: upload.Detail,
            statusCode: upload.Refusal switch
            {
                FileRefusals.TooLarge => StatusCodes.Status413PayloadTooLarge,
                FileRefusals.StorageUnavailable => StatusCodes.Status503ServiceUnavailable,
                _ => StatusCodes.Status422UnprocessableEntity,
            },
            extensions: new Dictionary<string, object?> { ["refusal"] = upload.Refusal });

    #endregion
}
