namespace Drover.Engine.Bots;

/// <summary>
/// Makes an animated look from an accepted picture, one state at a time, and keeps a sheet only when the person
/// accepts the preview. Generation follows <c>AllowImageGeneration</c> and spends the space's model credit.
/// </summary>
public sealed class AnimatedLookService(
    TenantScope scope,
    TenantContext tenant,
    BotRepository bots,
    FileRepository files,
    IFileStore store,
    BotLookGenerationService generation,
    BotAvatarService avatars,
    BotService botService,
    AnimatedLookPreviews previews,
    PolicyService policies,
    IOptions<DeploymentPolicyOptions> deployment,
    ILogger<AnimatedLookService> logger)
{
    #region Private Fields

    private const string FrameSize = "1024x1024";

    #endregion

    #region Public Methods

    public async Task<(AnimatedLookPreviewBody? Preview, string? Problem)> Start(
        Guid botId,
        StartAnimatedLookRequest request,
        Guid userId,
        CancellationToken cancellationToken)
    {
        var spaceId = tenant.SpaceId ?? throw new InvalidOperationException("Animated looks need a space.");
        Bot? bot = null;
        StoredFile? stored = null;
        var maxFrameEdge = 0;

        await using (var work = await scope.Begin(cancellationToken))
        {
            bot = await bots.FindBot(botId, cancellationToken);
            if (bot is null)
            {
                return (null, "Bot not found.");
            }

            var fileId = string.IsNullOrWhiteSpace(request.Picture)
                ? request.PictureFileId ?? bot.Avatar.FileId
                : null;
            if (fileId is { } id)
            {
                stored = await files.FindFile(id, cancellationToken);
            }

            maxFrameEdge = await policies.GetMaxLookFrameEdgePixels(spaceId, cancellationToken);
            await work.Commit(cancellationToken);
        }

        if (bot is null)
        {
            return (null, "Bot not found.");
        }

        var description = request.Description?.Trim() ?? string.Empty;
        if (description.Length > BotLookGenerationService.MaxDescriptionCharacters)
        {
            return (null, $"Write a description of up to {BotLookGenerationService.MaxDescriptionCharacters} characters.");
        }

        if (RealPersonLook.Refuses(description))
        {
            return (
                null,
                string.Join(
                    ' ',
                    [
                        "DroverHand cannot generate a likeness of a real, named person.",
                        "Describe a made-up person or character.",
                    ]));
        }

        var (picture, pictureFileId, pictureEdge, problem) = string.IsNullOrWhiteSpace(request.Picture)
            ? await ReadStoredPicture(spaceId, stored, cancellationToken)
            : ReadSentPicture(request.Picture);
        if (problem is not null)
        {
            return (null, problem);
        }

        if (picture is null)
        {
            return (null, "Choose a picture for the animation.");
        }

        var edge = Math.Max(
            1,
            Math.Min(BotPicture.Edge, maxFrameEdge));
        var preview = previews.Start(
            spaceId,
            botId,
            userId,
            description,
            picture,
            "image/png",
            pictureFileId,
            pictureEdge,
            edge,
            request.ConnectionId,
            request.Model);
        return (ToBody(preview), null);
    }

    public async Task<(AnimatedLookPreviewBody? Preview, string? Problem)> GenerateState(
        Guid botId,
        string previewId,
        string state,
        Guid userId,
        CancellationToken cancellationToken)
    {
        var spaceId = tenant.SpaceId ?? throw new InvalidOperationException("Animated looks need a space.");
        var preview = previews.Find(spaceId, botId, userId, previewId);
        if (preview is null)
        {
            return (null, "This animation preview is no longer open.");
        }

        if (BotLookStates.Read(state) is not { } named)
        {
            return (null, $"Choose a state the sheet holds, not {state}.");
        }

        var maximum = 0;
        await using (var work = await scope.Begin(cancellationToken))
        {
            maximum = await policies.GetMaxLookFramesPerState(spaceId, cancellationToken);
            await work.Commit(cancellationToken);
        }

        var count = Math.Min(AnimatedLookFrames.Desired(named), maximum);
        if (count <= 0)
        {
            return (null, $"This server allows at most {maximum} frames for each state.");
        }

        var model = new ModelReferenceImage(preview.Picture, preview.MediaType);
        List<byte[]> frames = [];
        var keptBackground = false;
        for (var index = 0; index < count; index++)
        {
            var (generated, failure) = await generation.GenerateFrame(
                botId,
                preview.Description,
                AnimatedLookFrames.Prompt(preview.Description, named, index, count),
                FrameSize,
                userId,
                preview.ConnectionId,
                preview.Model,
                model,
                cancellationToken);
            if (failure is not null)
            {
                logger.LogWarning("Making {State} for bot {BotId} failed: {Failure}", named, botId, failure);
                return (null, $"Drover could not make the frames. {failure}");
            }

            var clean = AnimatedFrameImage.Clean(
                generated!.Data,
                deployment.Value.Rules.MaxFileBytes,
                preview.Edge);
            if (clean.Bytes is not { } bytes)
            {
                return (null, $"Drover could not make the frames. {clean.Refusal}");
            }

            frames.Add(bytes);
            keptBackground |= clean.KeptBackground;
        }

        var updated = previews.SetState(
            previewId,
            new AnimatedLookStateFrames(named, frames, AnimatedLookFrames.Milliseconds(named), keptBackground));
        return (ToBody(updated), null);
    }

    public async Task<(BotDetail? Detail, string? Problem)> Accept(
        Guid botId,
        string previewId,
        Guid userId,
        CancellationToken cancellationToken)
    {
        var spaceId = tenant.SpaceId ?? throw new InvalidOperationException("Animated looks need a space.");
        var preview = previews.Find(spaceId, botId, userId, previewId);
        if (preview is null)
        {
            return (null, "This animation preview is no longer open.");
        }

        var missing = BotLookStates.Run.Where(state => !preview.States.ContainsKey(state)).ToList();
        if (missing.Count > 0)
        {
            return (null, $"The animation is not ready. Make the frames for {missing[0]}.");
        }

        var ordered = BotLookStates.All
            .Where(preview.States.ContainsKey)
            .Select(state => new AnimatedStateFrames(
                state,
                preview.States[state].Frames,
                preview.States[state].Milliseconds))
            .ToList();
        var composed = SheetComposer.Compose(ordered, preview.Edge, deployment.Value.Rules.MaxFileBytes);
        if (composed is null)
        {
            return (null, "The animation sheet is too large. Make fewer frames.");
        }

        var pictureId = preview.PictureFileId;
        var storedPicture = false;
        if (pictureId is null)
        {
            var picture = await avatars.StorePicture(
                botId,
                preview.Picture,
                preview.PictureEdge,
                spaceId,
                userId,
                cancellationToken);
            if (picture.File is not { } pictureFile)
            {
                return (null, picture.Detail);
            }

            pictureId = pictureFile.Id;
            storedPicture = true;
        }

        var sheet = await avatars.StoreSheet(
            botId,
            composed.Bytes,
            composed.Width,
            composed.Height,
            spaceId,
            userId,
            cancellationToken);
        if (sheet.File is not { } sheetFile)
        {
            if (storedPicture && pictureId is { } failedPicture)
            {
                await avatars.RemoveUpload(botId, failedPicture, CancellationToken.None);
            }

            return (null, sheet.Detail);
        }

        var change = await Save(botId, pictureId, sheetFile.Id, composed.Sheet, userId, cancellationToken);
        if (change.Problem is not null || change.View is null)
        {
            await avatars.RemoveUpload(botId, sheetFile.Id, CancellationToken.None);
            if (storedPicture && pictureId is { } failedPicture)
            {
                await avatars.RemoveUpload(botId, failedPicture, CancellationToken.None);
            }

            return (null, change.Problem ?? "Bot not found.");
        }

        previews.Remove(previewId);
        logger.LogInformation("Animated look accepted for bot {BotId} as sheet {SheetId}", botId, sheetFile.Id);
        return (change.View!.ToDetail(), null);
    }

    public bool Discard(Guid botId, string previewId, Guid userId)
    {
        var spaceId = tenant.SpaceId ?? throw new InvalidOperationException("Animated looks need a space.");
        if (previews.Find(spaceId, botId, userId, previewId) is null)
        {
            return false;
        }

        previews.Remove(previewId);
        return true;
    }

    public Task<bool> RemoveAnimation(Guid botId, CancellationToken cancellationToken) =>
        avatars.RemoveAnimation(botId, cancellationToken);

    #endregion

    #region Private Methods

    private async Task<BotChange> Save(
        Guid botId,
        Guid? pictureId,
        Guid sheetId,
        SpriteSheet sheet,
        Guid userId,
        CancellationToken cancellationToken)
    {
        await using var work = await scope.Begin(cancellationToken);
        if (await botService.FindBotView(botId, cancellationToken) is not { } current)
        {
            return BotChange.NotFound;
        }

        var avatar = new BotAvatarBody(
            current.Bot.Avatar.Emoji,
            pictureId,
            sheetId,
            sheet.ToBody());
        var request = new UpdateBotRequest(
            null,
            null,
            avatar,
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
        var change = await botService.Update(
            botId,
            request.ToEdit(current),
            AuditActor.Person(userId),
            cancellationToken);
        if (change.Problem is null)
        {
            await work.Commit(cancellationToken);
        }

        return change;
    }

    private async Task<(byte[]? Picture, Guid? FileId, int Edge, string? Problem)> ReadStoredPicture(
        Guid spaceId,
        StoredFile? stored,
        CancellationToken cancellationToken)
    {
        if (stored is null)
        {
            return (null, null, 0, "Choose a picture of this bot for the animation.");
        }

        if (stored.BotId is null
            || stored.Width is not { } width
            || stored.Height is not { } height
            || width != height
            || stored.ContentType is not ("image/png" or "image/jpeg" or "image/webp"))
        {
            return (null, null, 0, "Choose a square picture of a bot in this space for the animation.");
        }

        await using var content = await store.Open(spaceId, stored.StorageKey, cancellationToken);
        if (content is null)
        {
            return (null, null, 0, "Drover could not read this picture. Choose another.");
        }

        using var held = new MemoryStream();
        await content.CopyToAsync(held, cancellationToken);
        var clean = AvatarImage.Clean(held.ToArray(), deployment.Value.Rules.MaxFileBytes);
        return clean.Bytes is { } bytes
            ? (bytes, stored.Id, clean.Edge, null)
            : (null, null, 0, clean.Refusal);
    }

    private (byte[]? Picture, Guid? FileId, int Edge, string? Problem) ReadSentPicture(string picture)
    {
        var buffer = new byte[picture.Length];
        if (!Convert.TryFromBase64String(picture, buffer, out var written))
        {
            return (null, null, 0, "Choose a picture for the animation.");
        }

        var sent = buffer[..written];
        var clean = AvatarImage.Clean(sent, deployment.Value.Rules.MaxFileBytes);
        return clean.Bytes is { } bytes
            ? (bytes, null, clean.Edge, null)
            : (null, null, 0, clean.Refusal);
    }

    private static AnimatedLookPreviewBody ToBody(AnimatedLookPreview preview) =>
        new(
            preview.Id,
            [
                .. BotLookStates.All
                    .Where(preview.States.ContainsKey)
                    .Select(state =>
                    {
                        var frames = preview.States[state];
                        return new AnimatedLookStatePreview(
                            state,
                            [.. frames.Frames.Select(bytes => new GeneratedLookFrame("image/png", Convert.ToBase64String(bytes)))],
                            frames.Milliseconds,
                            frames.KeptBackground ? "This state has a background." : null);
                    }),
            ],
            [.. BotLookStates.Run.Where(state => !preview.States.ContainsKey(state))]);

    #endregion
}
