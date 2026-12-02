namespace Drover.Engine.Bots;

/// <summary>Stores and removes space-wide picture files for a bot look.</summary>
public sealed class BotAvatarService(
    TenantScope scope,
    BotRepository bots,
    FileRepository files,
    IFileStore store,
    IOptions<DeploymentPolicyOptions> deployment,
    TimeProvider time,
    ILogger<BotAvatarService> logger)
{
    #region Private Fields

    private const string PictureName = "bot-picture.png";

    #endregion

    #region Properties

    private DeploymentPolicy Rules => deployment.Value.Rules;

    #endregion

    #region Public Methods

    public async Task<FileUpload> Upload(
        Guid botId,
        Stream content,
        Guid spaceId,
        Guid userId,
        CancellationToken cancellationToken)
    {
        await using (var check = await scope.Begin(cancellationToken))
        {
            if (await bots.FindBot(botId, cancellationToken) is null)
            {
                return new FileUpload(null, FileProblem.NotFound);
            }

            await check.Commit(cancellationToken);
        }

        var source = await Read(content, Rules.MaxFileBytes, cancellationToken);
        if (source is null)
        {
            return new FileUpload(
                null,
                FileProblem.Refused,
                FileRefusals.TooLarge,
                FileWords.TooLarge(null, Rules.MaxFileBytes));
        }

        var clean = AvatarImage.Clean(source, Rules.MaxFileBytes);
        if (clean.Bytes is not { } bytes)
        {
            return new FileUpload(null, FileProblem.Refused, FileRefusals.InvalidPicture, clean.Refusal);
        }

        var id = Guid.CreateVersion7();
        var key = FileStorageKeys.For(spaceId, id);
        try
        {
            await using var copy = new MemoryStream(bytes, writable: false);
            await store.Save(spaceId, key, copy, cancellationToken);
        }
        catch (FileStorageUnavailableException failure)
        {
            logger.LogWarning(failure, "The picture for bot {BotId} could not be stored", botId);
            return new FileUpload(
                null,
                FileProblem.Refused,
                FileRefusals.StorageUnavailable,
                "DroverHand could not store this picture. Contact the server administrator.");
        }
        catch
        {
            await store.Delete(spaceId, key, CancellationToken.None);
            throw;
        }

        try
        {
            StoredFile? file = null;
            FileUpload? refused = null;
            await using (var work = await scope.Begin(cancellationToken))
            {
                if (await bots.FindBot(botId, cancellationToken) is null)
                {
                    refused = new FileUpload(null, FileProblem.NotFound);
                }
                else if (!await files.ReserveBytes(
                    spaceId,
                    bytes.Length,
                    Rules.MaxSpaceFileMegabytes * 1024L * 1024,
                    cancellationToken))
                {
                    refused = new FileUpload(
                        null,
                        FileProblem.Refused,
                        FileRefusals.SpaceFull,
                        FileWords.SpaceFull(Rules.MaxSpaceFileMegabytes));
                }
                else
                {
                    file = new StoredFile
                    {
                        Id = id,
                        SpaceId = spaceId,
                        AudienceUserId = Audience.Everyone,
                        StorageKey = key,
                        BotId = botId,
                        Name = PictureName,
                        ContentType = "image/png",
                        Size = bytes.Length,
                        Sha256 = Convert.ToHexStringLower(SHA256.HashData(bytes)),
                        CreatedByUserId = userId,
                        Width = clean.Edge,
                        Height = clean.Edge,
                        CreatedAt = time.GetUtcNow(),
                    };
                    files.Add(file);
                    await work.Commit(cancellationToken);
                }
            }

            if (refused is not null)
            {
                await store.Delete(spaceId, key, CancellationToken.None);
                return refused;
            }

            logger.LogInformation("Stored picture {FileId} for bot {BotId}", id, botId);
            return new FileUpload(file!);
        }
        catch
        {
            await store.Delete(spaceId, key, CancellationToken.None);
            throw;
        }
    }

    public async Task<bool> Remove(Guid botId, CancellationToken cancellationToken)
    {
        await using var work = await scope.Begin(cancellationToken);
        var bot = await bots.GetBotForUpdate(botId, cancellationToken);
        if (bot is null)
        {
            return false;
        }

        if (bot.Avatar.FileId is not { } fileId)
        {
            await work.Commit(cancellationToken);
            return true;
        }

        bot.Avatar = bot.Avatar with { FileId = null };
        if (!await bots.AvatarUsedByAnotherBot(botId, fileId, cancellationToken)
            && await files.FindFile(fileId, cancellationToken) is { BotId: not null } file)
        {
            files.Remove(file);
            await files.ReleaseBytes(file.SpaceId, file.Size, cancellationToken);
        }

        await work.Commit(cancellationToken);
        return true;
    }

    public async Task<bool> RemoveUpload(
        Guid botId,
        Guid fileId,
        CancellationToken cancellationToken)
    {
        await using var work = await scope.Begin(cancellationToken);
        if (await bots.FindBot(botId, cancellationToken) is null
            || await files.FindFile(fileId, cancellationToken) is not { BotId: var owner } file
            || owner != botId
            || await bots.AvatarUsesFile(fileId, cancellationToken))
        {
            return false;
        }

        files.Remove(file);
        await files.ReleaseBytes(file.SpaceId, file.Size, cancellationToken);
        await work.Commit(cancellationToken);
        return true;
    }

    #endregion

    #region Private Methods

    private static async Task<byte[]?> Read(
        Stream source,
        int maxBytes,
        CancellationToken cancellationToken)
    {
        using var held = new MemoryStream(Math.Min(maxBytes, 1024 * 1024));
        var buffer = new byte[81920];
        var total = 0;

        while (true)
        {
            var read = await source.ReadAsync(
                buffer.AsMemory(0, Math.Min(buffer.Length, maxBytes + 1 - total)),
                cancellationToken);
            if (read == 0)
            {
                return held.ToArray();
            }

            total += read;
            if (total > maxBytes)
            {
                return null;
            }

            await held.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
        }
    }

    #endregion
}
