namespace Drover.Engine.Bots;

/// <summary>
/// Makes an animated look from an accepted picture and keeps a sheet only when the person accepts the preview. The
/// background is cut out once, each state is drawn from that cut-out one state at a time, and the states are laid
/// in one sheet. Nothing here calls a model, so it needs no image model, spends no credit and follows no image
/// generation rule.
/// </summary>
public sealed class AnimatedLookService(
    TenantScope scope,
    TenantContext tenant,
    BotRepository bots,
    FileRepository files,
    IFileStore store,
    BotAvatarService avatars,
    BotService botService,
    AnimatedLookPreviews previews,
    PolicyService policies,
    IOptions<DeploymentPolicyOptions> deployment,
    ILogger<AnimatedLookService> logger)
{
    #region Constants

    /// <summary>What a preview says when the picture's border was not one background, so it was kept whole.</summary>
    public const string KeptBackgroundNote = "This picture has a background.";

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

        using var cut = await Task.Run(() => PictureCutout.Cut(picture), cancellationToken);
        if (cut is null)
        {
            return (null, "The picture could not be read. Choose another.");
        }

        var preview = previews.Start(
            spaceId,
            botId,
            userId,
            picture,
            pictureFileId,
            pictureEdge,
            cut.Encode(),
            cut.KeptBackground);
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

        var (maximum, maxEdge) = await ReadLimits(spaceId, cancellationToken);
        var count = SheetComposer.FrameCount(named, maximum);
        if (count <= 0)
        {
            return (null, $"This server allows at most {maximum} frames for each state.");
        }

        var frames = await Task.Run(
            () =>
            {
                using var cut = PictureCut.FromPng(preview.Cutout, preview.KeptBackground);
                return cut is null
                    ? null
                    : SheetComposer.RenderState(cut, named, count, SheetComposer.EdgesWithin(maxEdge)[^1]);
            },
            cancellationToken);
        if (frames is null)
        {
            return (null, "The picture could not be read. Choose another.");
        }

        var updated = previews.SetState(
            previewId,
            new AnimatedLookStateFrames(named, frames, LookMotions.For(named).Milliseconds));
        return updated is null
            ? (null, "This animation preview is no longer open.")
            : (ToBody(updated), null);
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

        var (maximum, maxEdge) = await ReadLimits(spaceId, cancellationToken);
        var composed = await Task.Run(
            () =>
            {
                using var cut = PictureCut.FromPng(preview.Cutout, preview.KeptBackground);
                return cut is null
                    ? null
                    : SheetComposer.Compose(
                        cut,
                        [.. preview.States.Keys],
                        maxEdge,
                        maximum,
                        deployment.Value.Rules.MaxFileBytes);
            },
            cancellationToken);
        if (composed is null)
        {
            return (null, "The animation sheet is too large for this server. Choose a simpler picture.");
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

    private async Task<(int FramesPerState, int FrameEdge)> ReadLimits(
        Guid spaceId,
        CancellationToken cancellationToken)
    {
        await using var work = await scope.Begin(cancellationToken);
        var limits = (
            await policies.GetMaxLookFramesPerState(spaceId, cancellationToken),
            await policies.GetMaxLookFrameEdgePixels(spaceId, cancellationToken));
        await work.Commit(cancellationToken);
        return limits;
    }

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
                            preview.KeptBackground ? KeptBackgroundNote : null);
                    }),
            ],
            [.. BotLookStates.Run.Where(state => !preview.States.ContainsKey(state))]);

    #endregion
}
