namespace Drover.Engine.Files;

public sealed partial class UploadSessionService
{
    #region Public Methods

    /// <summary>
    /// Finishes an upload from the bytes already stored. The same completion returns the same file until that file
    /// is sent or removed. A wrong length or hash publishes nothing.
    /// </summary>
    public async Task<UploadResult> Complete(
        Guid spaceId,
        Guid userId,
        Guid sessionId,
        long length,
        string? sha256,
        CancellationToken cancellationToken)
    {
        if (length < 0
            || sha256 is not { Length: 64 }
            || sha256.Any(character => character is not ((>= '0' and <= '9') or (>= 'a' and <= 'f'))))
        {
            return new UploadResult(UploadProblem.BadRequest);
        }

        var claimed = await Claim(spaceId, userId, sessionId, length, sha256, cancellationToken);
        await DeleteObjects(spaceId, claimed.AudienceUserId, claimed.DeleteIds, cancellationToken);
        if (claimed.Result is not null)
        {
            return claimed.Result;
        }

        using var budget = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        budget.CancelAfter(AssemblyWait);
        var acquired = false;
        try
        {
            await assembly.Wait(budget.Token);
            acquired = true;
        }
        catch (OperationCanceledException expired) when (!cancellationToken.IsCancellationRequested)
        {
            await Abandon(spaceId, userId, sessionId, claimed, CancellationToken.None);
            return Assembling(expired);
        }
        catch (OperationCanceledException)
        {
            await Abandon(spaceId, userId, sessionId, claimed, CancellationToken.None);
            throw;
        }

        try
        {
            return await Finish(spaceId, userId, sessionId, claimed, sha256, cancellationToken);
        }
        finally
        {
            if (acquired)
            {
                assembly.Release();
            }
        }
    }

    #endregion

    #region Private Methods

    private async Task<AssemblyClaim> Claim(
        Guid spaceId,
        Guid userId,
        Guid sessionId,
        long length,
        string sha256,
        CancellationToken cancellationToken) =>
        await scopes.For(spaceId, userId).Transact(
            async services =>
            {
                var opened = await Open(services, spaceId, userId, sessionId, expire: true, cancellationToken);
                if (opened.Result is not null || opened.Session is not { } session)
                {
                    return AssemblyClaim.Stop(opened.Result ?? Missing(), opened.Session?.AudienceUserId ?? Guid.Empty);
                }

                if (session.State is UploadSessionState.Completed)
                {
                    return await Repeat(services, session, length, sha256, cancellationToken);
                }

                if (session.State is UploadSessionState.Completing && LeaseLive(session.FinalizerLeaseUntil))
                {
                    return AssemblyClaim.Stop(Busy(session), session.AudienceUserId);
                }

                if (session.State is not (UploadSessionState.Open or UploadSessionState.Completing))
                {
                    return AssemblyClaim.Stop(Missing(), session.AudienceUserId);
                }

                if (LeaseLive(session.WriterLeaseUntil))
                {
                    return AssemblyClaim.Stop(Busy(session), session.AudienceUserId);
                }

                var repo = services.GetRequiredService<UploadSessionRepository>();
                await repo.LockMember(userId, cancellationToken);
                await repo.LockSpace(cancellationToken);
                List<Guid> deleting = [];
                if (session.WriterAttemptId is { } stale)
                {
                    await ReleaseInFlight(services, session, cancellationToken);
                    deleting.Add(stale);
                    await MarkOne(services, stale, UploadObjectState.DeletePending, cancellationToken);
                    session.WriterAttemptId = null;
                    session.WriterLeaseUntil = null;
                }

                if (session.CommittedOffset != length || (session.DeclaredLength is { } declared && declared != length))
                {
                    deleting.AddRange(await Fail(services, session, FileRefusals.LengthMismatch, cancellationToken));
                    return AssemblyClaim.Stop(
                        Refuse(FileRefusals.LengthMismatch, FileWords.DidNotArriveWhole()),
                        session.AudienceUserId,
                        deleting);
                }

                var extraHeld = session.ReservedBytes - session.CommittedOffset;
                var needed = checked(2 * length);
                if (extraHeld < needed)
                {
                    var more = needed - extraHeld;
                    if (more > 0
                        && !await services.GetRequiredService<FileRepository>()
                            .ReserveBytes(spaceId, more, MaxSpaceBytes, cancellationToken))
                    {
                        if (session.State is UploadSessionState.Completing)
                        {
                            session.State = UploadSessionState.Open;
                            session.FinalizerLeaseUntil = null;
                        }

                        return AssemblyClaim.Stop(
                            Refuse(FileRefusals.SpaceFull, FileWords.SpaceFull(Rules.MaxSpaceFileMegabytes)),
                            session.AudienceUserId,
                            deleting);
                    }

                    session.ReservedBytes += more;
                }

                var now = time.GetUtcNow();
                var leaseUntil = now + FinalizerLease;
                var fileId = Guid.CreateVersion7();
                session.State = UploadSessionState.Completing;
                session.FinalizerLeaseUntil = leaseUntil;
                repo.Add(new UploadObject
                {
                    Id = fileId,
                    SpaceId = session.SpaceId,
                    AudienceUserId = session.AudienceUserId,
                    SessionId = session.Id,
                    Role = UploadObjectRole.Assembly,
                    State = UploadObjectState.Writing,
                    CreatedAt = now,
                });
                var chunks = await repo.ListChunks(session.Id, cancellationToken);
                return new AssemblyClaim(
                    null,
                    session.AudienceUserId,
                    deleting,
                    fileId,
                    leaseUntil,
                    length,
                    [.. chunks.Select(chunk => chunk.ObjectId)],
                    session.Name,
                    opened.Place?.BotName,
                    opened.Place?.Abilities);
            },
            cancellationToken);

    private async Task<AssemblyClaim> Repeat(
        IServiceProvider services,
        UploadSession session,
        long length,
        string sha256,
        CancellationToken cancellationToken)
    {
        if (session.CompletedFileId is not { } fileId)
        {
            return AssemblyClaim.Stop(Missing(), session.AudienceUserId);
        }

        var file = await services.GetRequiredService<FileRepository>().FindFile(fileId, cancellationToken);
        var eligible = file is not null && (file.ProjectId is not null || file.MessageId is null);
        var same = file is not null
            && file.Size == length
            && file.Sha256.Equals(sha256, StringComparison.Ordinal);
        return !eligible || !same
            ? AssemblyClaim.Stop(Missing(), session.AudienceUserId)
            : new AssemblyClaim(
                new UploadResult(View: ViewOf(session), File: file, Repeated: true),
                session.AudienceUserId,
                [],
                file.Id,
                session.FinalizerLeaseUntil ?? time.GetUtcNow(),
                length,
                [],
                session.Name,
                null,
                null);
    }

    private async Task<UploadResult> Finish(
        Guid spaceId,
        Guid userId,
        Guid sessionId,
        AssemblyClaim claimed,
        string sha256,
        CancellationToken cancellationToken)
    {
        var key = FileStorageKeys.For(spaceId, claimed.FileId);
        var inspector = new FileInspector();
        await using var chunks = new ChunkSource(store, spaceId, claimed.ChunkIds);
        await using var metered = new MeteredStream(chunks, claimed.Length, inspector);
        FileFacts? facts = null;
        string? digest = null;

        try
        {
            await store.Save(spaceId, key, metered, cancellationToken);
            facts = inspector.Finish(claimed.Name);
            digest = metered.FinishHash();
        }
        catch (FileStorageUnavailableException failure)
        {
            logger.LogWarning(
                "Upload {SessionId} could not be assembled ({ExceptionType})",
                sessionId,
                failure.GetType().Name);
            await Abandon(spaceId, userId, sessionId, claimed, CancellationToken.None);
            return new UploadResult(
                UploadProblem.Storage,
                Refusal: FileRefusals.StorageUnavailable,
                Detail: FileWords.StorageUnavailable);
        }
        catch (Exception failure) when (failure is IOException or OperationCanceledException)
        {
            await Abandon(spaceId, userId, sessionId, claimed, CancellationToken.None);
            if (cancellationToken.IsCancellationRequested)
            {
                throw;
            }

            logger.LogInformation(
                "Upload {SessionId} stopped while it was checked ({ExceptionType})",
                sessionId,
                failure.GetType().Name);
            return new UploadResult(
                UploadProblem.Storage,
                Refusal: FileRefusals.StorageUnavailable,
                Detail: FileWords.StorageUnavailable);
        }

        if (metered.BytesRead != claimed.Length || !digest!.Equals(sha256, StringComparison.Ordinal))
        {
            var code = metered.BytesRead == claimed.Length ? FileRefusals.HashMismatch : FileRefusals.LengthMismatch;
            await DeleteKey(spaceId, claimed.FileId);
            return await FailClosed(spaceId, userId, sessionId, code, FileWords.DidNotArriveWhole(), cancellationToken);
        }

        if (claimed.Abilities is { } abilities && FileUses.RefusalFor(facts!.Kind, abilities) is { } refusal)
        {
            await DeleteKey(spaceId, claimed.FileId);
            return await FailClosed(
                spaceId,
                userId,
                sessionId,
                refusal,
                FileWords.CannotOpen(refusal, claimed.BotName ?? "The bot"),
                cancellationToken);
        }

        var note = facts!.Kind is FileKind.Document
            ? await ReadingNote(spaceId, key, claimed.FileId, facts.ContentType, claimed.Abilities?.ModelReadsImages ?? false, cancellationToken)
            : null;
        return await Publish(spaceId, userId, sessionId, claimed, facts, digest, note, cancellationToken);
    }

    private async Task<UploadResult> Publish(
        Guid spaceId,
        Guid userId,
        Guid sessionId,
        AssemblyClaim claimed,
        FileFacts facts,
        string digest,
        string? note,
        CancellationToken cancellationToken)
    {
        List<Guid> pending = [];
        Guid audience = claimed.AudienceUserId;
        var result = await scopes.For(spaceId, userId).Transact(
            async services =>
            {
                var opened = await Open(services, spaceId, userId, sessionId, expire: false, cancellationToken);
                var session = opened.Session;
                if (session is null)
                {
                    return Missing();
                }

                if (session.State is not UploadSessionState.Completing
                    || session.FinalizerLeaseUntil != claimed.LeaseUntil
                    || session.CompletedFileId is not null)
                {
                    await MarkOne(services, claimed.FileId, UploadObjectState.DeletePending, cancellationToken);
                    pending = [claimed.FileId];
                    return opened.Result ?? Busy(session);
                }

                if (opened.Result is not null || opened.Place is not { Hidden: false } place)
                {
                    await AbandonInTransaction(services, session, claimed, cancellationToken);
                    return opened.Result ?? Missing();
                }

                var slack = session.ReservedBytes - claimed.Length;
                if (slack > 0)
                {
                    await services.GetRequiredService<FileRepository>().ReleaseBytes(spaceId, slack, cancellationToken);
                    session.ReservedBytes -= slack;
                }

                var now = time.GetUtcNow();
                var file = new StoredFile
                {
                    Id = claimed.FileId,
                    SpaceId = spaceId,
                    AudienceUserId = place.Thread?.AudienceUserId ?? Audience.Everyone,
                    StorageKey = FileStorageKeys.For(spaceId, claimed.FileId),
                    ThreadId = place.Thread?.Id,
                    ProjectId = place.Thread is null ? session.ProjectId : null,
                    Name = claimed.Name,
                    ContentType = facts.ContentType,
                    Size = claimed.Length,
                    Sha256 = digest,
                    CreatedByUserId = userId,
                    Width = facts.Width,
                    Height = facts.Height,
                    Preview = facts.Preview,
                    ReadingNote = note,
                    CreatedAt = now,
                };
                services.GetRequiredService<FileRepository>().Add(file);
                session.State = UploadSessionState.Completed;
                session.CompletedFileId = file.Id;
                session.FinalizerLeaseUntil = null;
                session.ReservedBytes = file.Size;
                var assemblyRow = await services.GetRequiredService<UploadSessionRepository>()
                    .FindObject(claimed.FileId, cancellationToken);
                if (assemblyRow is not null)
                {
                    assemblyRow.State = UploadObjectState.Deleted;
                    assemblyRow.ByteCount = file.Size;
                }

                pending = await MarkPending(services, session.Id, cancellationToken);
                pending.Remove(claimed.FileId);
                audience = session.AudienceUserId;
                Audit(services, "upload.completed", session, file.Size, "completed");
                logger.LogInformation("Upload {SessionId} stored file {FileId} of {ByteCount} bytes", session.Id, file.Id, file.Size);
                return new UploadResult(View: ViewOf(session), File: file);
            },
            cancellationToken);
        await DeleteObjects(spaceId, audience, pending, cancellationToken);
        return result;
    }

    private async Task Abandon(
        Guid spaceId,
        Guid userId,
        Guid sessionId,
        AssemblyClaim claimed,
        CancellationToken cancellationToken)
    {
        await DeleteKey(spaceId, claimed.FileId);
        await scopes.For(spaceId, userId).Transact(
            async services =>
            {
                var session = await services.GetRequiredService<UploadSessionRepository>()
                    .GetForUpdate(sessionId, CancellationToken.None);
                if (session is not null)
                {
                    await AbandonInTransaction(services, session, claimed, CancellationToken.None);
                }
            },
            cancellationToken);
    }

    private static async Task AbandonInTransaction(
        IServiceProvider services,
        UploadSession session,
        AssemblyClaim claimed,
        CancellationToken cancellationToken)
    {
        if (session.State is UploadSessionState.Completing
            && session.FinalizerLeaseUntil == claimed.LeaseUntil
            && session.CompletedFileId is null)
        {
            var extra = session.ReservedBytes - session.CommittedOffset;
            if (extra > 0)
            {
                await services.GetRequiredService<FileRepository>().ReleaseBytes(session.SpaceId, extra, cancellationToken);
                session.ReservedBytes -= extra;
            }

            session.State = UploadSessionState.Open;
            session.FinalizerLeaseUntil = null;
        }

        await MarkOne(services, claimed.FileId, UploadObjectState.DeletePending, cancellationToken);
    }

    private async Task<string?> ReadingNote(
        Guid spaceId,
        string key,
        Guid fileId,
        string contentType,
        bool modelReadsImages,
        CancellationToken cancellationToken)
    {
        await using var content = await store.Open(spaceId, key, cancellationToken);
        if (content is null)
        {
            return null;
        }

        using var copy = new MemoryStream();
        await content.CopyToAsync(copy, cancellationToken);

        try
        {
            var limits = new DocumentLimits(Rules.MaxDocumentPages, RunFiles.MaxTextCharacters, 0);
            var read = DocumentReader.Read(copy.ToArray(), contentType, limits);
            return DocumentWords.ForPerson(read, RunFiles.MaxTextCharacters, modelReadsImages);
        }
        catch (DocumentUnreadableException unreadable)
        {
            logger.LogInformation(
                "Document {FileId} could not be read: {Failure}",
                fileId,
                unreadable.InnerException?.GetType().Name);
            return DocumentWords.Unreadable(unreadable.Message);
        }
    }

    private static UploadResult Assembling(OperationCanceledException expired) =>
        new(UploadProblem.Assembling, RetryAfterSeconds: expired.CancellationToken.IsCancellationRequested ? 2 : 2);

    #endregion

    #region Nested Types

    private sealed record AssemblyClaim(
        UploadResult? Result,
        Guid AudienceUserId,
        IReadOnlyList<Guid> DeleteIds,
        Guid FileId,
        DateTimeOffset LeaseUntil,
        long Length,
        IReadOnlyList<Guid> ChunkIds,
        string Name,
        string? BotName,
        FileAbilities? Abilities)
    {
        public static AssemblyClaim Stop(UploadResult result, Guid audience, IReadOnlyList<Guid>? deleteIds = null) =>
            new(result, audience, deleteIds ?? [], Guid.Empty, DateTimeOffset.UnixEpoch, 0, [], string.Empty, null, null);
    }

    private sealed class ChunkSource(IFileStore store, Guid spaceId, IReadOnlyList<Guid> chunkIds) : Stream
    {
        #region Private Fields

        private int index = -1;

        private Stream? current;

        #endregion

        #region Properties

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        #endregion

        #region Overrides

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            while (true)
            {
                if (current is null)
                {
                    index++;
                    if (index >= chunkIds.Count)
                    {
                        return 0;
                    }

                    current = await store.Open(spaceId, FileStorageKeys.For(spaceId, chunkIds[index]), cancellationToken)
                        ?? Stream.Null;
                }

                var read = await current.ReadAsync(buffer, cancellationToken);
                if (read > 0)
                {
                    return read;
                }

                await current.DisposeAsync();
                current = null;
            }
        }

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                current?.Dispose();
            }

            base.Dispose(disposing);
        }

        #endregion
    }

    #endregion
}
