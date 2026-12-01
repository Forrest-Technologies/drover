namespace Drover.Engine.Files;

public sealed partial class UploadSessionService
{
    #region Public Methods

    /// <summary>
    /// Stores one chunk, or acknowledges an exact replay of the previous one. A bad chunk leaves the committed offset
    /// where it was. A quota refusal ends the upload and releases every byte it reserved.
    /// </summary>
    public async Task<UploadResult> Append(
        Guid spaceId,
        Guid userId,
        Guid sessionId,
        long offset,
        string? checksumHeader,
        int? chunkLength,
        long? contentLength,
        bool contentTypeOk,
        bool lengthDeclared,
        bool protocolOk,
        Stream body,
        CancellationToken cancellationToken)
    {
        if (rates.RefusePatch(userId, Rules.MaxUploadPatchesPerMinute) is { } retry)
        {
            return Limited(retry);
        }

        if (!protocolOk)
        {
            return new UploadResult(UploadProblem.PreconditionFailed);
        }

        if (offset < 0 || lengthDeclared)
        {
            return new UploadResult(UploadProblem.BadRequest);
        }

        if (!contentTypeOk)
        {
            return new UploadResult(UploadProblem.UnsupportedMedia);
        }

        var declared = DeclaredCount(chunkLength, contentLength);
        if (declared.Result is not null)
        {
            return declared.Result;
        }

        if (ChecksumHex(checksumHeader) is not { } checksum)
        {
            return new UploadResult(UploadProblem.BadRequest);
        }

        var prepared = await PrepareAppend(
            spaceId,
            userId,
            sessionId,
            offset,
            declared.Count,
            checksum,
            cancellationToken);

        await DeleteObjects(spaceId, prepared.AudienceUserId, prepared.DeleteIds, cancellationToken);
        if (prepared.Result is not null)
        {
            return prepared.Result;
        }

        if (prepared.Replay)
        {
            return await Replay(spaceId, userId, sessionId, prepared, checksum, body, cancellationToken);
        }

        return await WriteChunk(spaceId, userId, sessionId, prepared, checksum, body, cancellationToken);
    }

    #endregion

    #region Private Methods

    private static (UploadResult? Result, int Count) DeclaredCount(int? chunkLength, long? contentLength)
    {
        if (chunkLength is null && contentLength is null)
        {
            return (new UploadResult(UploadProblem.LengthRequired), 0);
        }

        if (chunkLength is not null && contentLength is not null && chunkLength != contentLength)
        {
            return (new UploadResult(UploadProblem.BadRequest), 0);
        }

        var chosen = chunkLength ?? contentLength ?? 0;
        if (chosen is <= 0 or > int.MaxValue)
        {
            return (new UploadResult(UploadProblem.BadRequest), 0);
        }

        return (null, (int)chosen);
    }

    private static string? ChecksumHex(string? header)
    {
        if (string.IsNullOrWhiteSpace(header))
        {
            return null;
        }

        var parts = header.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 2 || !parts[0].Equals("sha256", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var buffer = new byte[32];
        return Convert.TryFromBase64String(parts[1], buffer, out var written) && written == 32
            ? Convert.ToHexStringLower(buffer)
            : null;
    }

    private async Task<PreparedAppend> PrepareAppend(
        Guid spaceId,
        Guid userId,
        Guid sessionId,
        long offset,
        int count,
        string checksum,
        CancellationToken cancellationToken) =>
        await scopes.For(spaceId, userId).Transact(
            async services =>
            {
                var opened = await Open(services, spaceId, userId, sessionId, expire: true, cancellationToken);
                if (opened.Result is not null || opened.Session is not { } session)
                {
                    return PreparedAppend.Stop(opened.Result ?? Missing(), opened.Session?.AudienceUserId ?? Guid.Empty);
                }

                if (session.State is not UploadSessionState.Open)
                {
                    return PreparedAppend.Stop(
                        session.State is UploadSessionState.Completing ? Busy(session) : Missing(),
                        session.AudienceUserId);
                }

                var repo = services.GetRequiredService<UploadSessionRepository>();
                await repo.LockMember(userId, cancellationToken);
                await repo.LockSpace(cancellationToken);

                List<Guid> deleting = [];
                if (LeaseLive(session.WriterLeaseUntil) && session.WriterAttemptId is not null)
                {
                    return PreparedAppend.Stop(Busy(session), session.AudienceUserId);
                }

                if (session.WriterAttemptId is { } stale)
                {
                    await ReleaseInFlight(services, session, cancellationToken);
                    deleting.Add(stale);
                    await MarkOne(services, stale, UploadObjectState.DeletePending, cancellationToken);
                    session.WriterAttemptId = null;
                    session.WriterLeaseUntil = null;
                }

                var last = await repo.LastChunk(session.Id, cancellationToken);
                if (last is not null && offset == last.Start)
                {
                    return new PreparedAppend(
                        null,
                        session.AudienceUserId,
                        deleting,
                        Guid.Empty,
                        count,
                        true,
                        last.Start,
                        last.Length,
                        last.Sha256,
                        false,
                        session.Name,
                        null,
                        null,
                        session.CommittedOffset);
                }

                if (offset != session.CommittedOffset || count > session.ChunkBytes)
                {
                    return PreparedAppend.Stop(offset != session.CommittedOffset ? Offset(session) : new UploadResult(UploadProblem.BadRequest), session.AudienceUserId, deleting);
                }

                if (last is not null && last.Length < session.ChunkBytes)
                {
                    return PreparedAppend.Stop(Offset(session), session.AudienceUserId, deleting);
                }

                if (session.DeclaredLength is { } declared && (offset >= declared || offset + count > declared))
                {
                    return PreparedAppend.Stop(Offset(session), session.AudienceUserId, deleting);
                }

                var finishesKnown = session.DeclaredLength is { } cap && offset + count == cap;
                if (!session.LengthDeferred && count < session.ChunkBytes && !finishesKnown)
                {
                    return PreparedAppend.Stop(Offset(session), session.AudienceUserId, deleting);
                }

                if (offset + count > Rules.MaxFileBytes)
                {
                    return PreparedAppend.Stop(
                        Refuse(FileRefusals.TooLarge, FileWords.TooLarge(offset + count, Rules.MaxFileBytes)),
                        session.AudienceUserId,
                        deleting);
                }

                var member = await repo.MemberTotals(userId, cancellationToken);
                var spaceTotals = await repo.SpaceTotals(cancellationToken);
                if (member.StagedBytes + count > MemberStagedCap || spaceTotals.StagedBytes + count > SpaceStagedCap)
                {
                    deleting.AddRange(await Fail(services, session, FileRefusals.StagedFull, cancellationToken));
                    return PreparedAppend.Stop(Refuse(FileRefusals.StagedFull, FileWords.StagedFull()), session.AudienceUserId, deleting);
                }

                var files = services.GetRequiredService<FileRepository>();
                if (!await files.ReserveBytes(spaceId, count, MaxSpaceBytes, cancellationToken))
                {
                    deleting.AddRange(await Fail(services, session, FileRefusals.SpaceFull, cancellationToken));
                    return PreparedAppend.Stop(
                        Refuse(FileRefusals.SpaceFull, FileWords.SpaceFull(Rules.MaxSpaceFileMegabytes)),
                        session.AudienceUserId,
                        deleting);
                }

                session.ReservedBytes += count;
                var attemptId = Guid.CreateVersion7();
                var now = time.GetUtcNow();
                repo.Add(new UploadObject
                {
                    Id = attemptId,
                    SpaceId = session.SpaceId,
                    AudienceUserId = session.AudienceUserId,
                    SessionId = session.Id,
                    Role = UploadObjectRole.Attempt,
                    State = UploadObjectState.Writing,
                    CreatedAt = now,
                });
                session.WriterAttemptId = attemptId;
                session.WriterLeaseUntil = now + WriterLease;
                return new PreparedAppend(
                    null,
                    session.AudienceUserId,
                    deleting,
                    attemptId,
                    count,
                    false,
                    0,
                    0,
                    checksum,
                    opened.Place?.Abilities is not null && offset == 0,
                    session.Name,
                    opened.Place?.BotName,
                    opened.Place?.Abilities,
                    offset);
            },
            cancellationToken);

    private async Task<UploadResult> Replay(
        Guid spaceId,
        Guid userId,
        Guid sessionId,
        PreparedAppend prepared,
        string checksum,
        Stream body,
        CancellationToken cancellationToken)
    {
        await using var counted = new AttemptBody(body, (int)prepared.ReplayLength, null);
        try
        {
            await Drain(counted, cancellationToken);
        }
        catch (Exception failure) when (failure is IOException or OperationCanceledException)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                throw;
            }

            logger.LogInformation(
                "Replay of upload {SessionId} stopped ({ExceptionType})",
                sessionId,
                failure.GetType().Name);
            return await CurrentOffset(spaceId, userId, sessionId, cancellationToken);
        }

        var same = !counted.Short && !counted.Surplus && counted.Hex() == prepared.ReplaySha && checksum == prepared.ReplaySha;
        return await scopes.For(spaceId, userId).Transact(
            async services =>
            {
                var opened = await Open(services, spaceId, userId, sessionId, expire: false, cancellationToken);
                if (opened.Result is not null || opened.Session is not { } session)
                {
                    return opened.Result ?? Missing();
                }

                var last = await services.GetRequiredService<UploadSessionRepository>().LastChunk(session.Id, cancellationToken);
                if (!same || last is null || last.Start != prepared.ReplayStart || last.Sha256 != prepared.ReplaySha)
                {
                    return Offset(session);
                }

                return new UploadResult(View: ViewOf(session));
            },
            cancellationToken);
    }

    private async Task<UploadResult> WriteChunk(
        Guid spaceId,
        Guid userId,
        Guid sessionId,
        PreparedAppend prepared,
        string checksum,
        Stream body,
        CancellationToken cancellationToken)
    {
        var inspector = prepared.Inspect ? new FileInspector() : null;
        await using var counted = new AttemptBody(body, prepared.Count, inspector);
        try
        {
            await store.Save(spaceId, FileStorageKeys.For(spaceId, prepared.AttemptId), counted, cancellationToken);
        }
        catch (FileStorageUnavailableException failure)
        {
            logger.LogWarning(
                "Upload {SessionId} could not store a chunk ({ExceptionType})",
                sessionId,
                failure.GetType().Name);
            await Undo(spaceId, userId, sessionId, prepared.AttemptId, cancellationToken);
            return new UploadResult(
                UploadProblem.Storage,
                Refusal: FileRefusals.StorageUnavailable,
                Detail: FileWords.StorageUnavailable);
        }
        catch (Exception failure) when (failure is IOException or OperationCanceledException)
        {
            await Undo(spaceId, userId, sessionId, prepared.AttemptId, CancellationToken.None);
            if (cancellationToken.IsCancellationRequested)
            {
                throw;
            }

            logger.LogInformation(
                "Upload {SessionId} stopped before the chunk was stored ({ExceptionType})",
                sessionId,
                failure.GetType().Name);
            return await CurrentOffset(spaceId, userId, sessionId, CancellationToken.None);
        }

        if (counted.Short || counted.Surplus)
        {
            await Undo(spaceId, userId, sessionId, prepared.AttemptId, cancellationToken);
            return await CurrentOffset(spaceId, userId, sessionId, cancellationToken);
        }

        var digest = counted.Hex();
        if (!digest.Equals(checksum, StringComparison.Ordinal))
        {
            await Undo(spaceId, userId, sessionId, prepared.AttemptId, cancellationToken);
            return await Checksum(spaceId, userId, sessionId, cancellationToken);
        }

        if (inspector is not null && prepared.Abilities is { } abilities)
        {
            var facts = inspector.Finish(prepared.Name);
            if (FileUses.RefusalFor(facts.Kind, abilities) is { } code)
            {
                await DeleteKey(spaceId, prepared.AttemptId);
                return await FailClosed(
                    spaceId,
                    userId,
                    sessionId,
                    code,
                    FileWords.CannotOpen(code, prepared.BotName ?? "The bot"),
                    cancellationToken);
            }
        }

        return await CommitChunk(spaceId, userId, sessionId, prepared, digest, cancellationToken);
    }

    private async Task<UploadResult> CommitChunk(
        Guid spaceId,
        Guid userId,
        Guid sessionId,
        PreparedAppend prepared,
        string digest,
        CancellationToken cancellationToken)
    {
        var committed = await scopes.For(spaceId, userId).Transact(
            async services =>
            {
                var session = await services.GetRequiredService<UploadSessionRepository>()
                    .GetForUpdate(sessionId, cancellationToken);
                if (session is null
                    || session.State is not UploadSessionState.Open
                    || session.CommittedOffset != prepared.Offset
                    || session.WriterAttemptId != prepared.AttemptId
                    || !LeaseLive(session.WriterLeaseUntil))
                {
                    await MarkOne(services, prepared.AttemptId, UploadObjectState.DeletePending, cancellationToken);
                    return false;
                }

                var row = await services.GetRequiredService<UploadSessionRepository>()
                    .FindObject(prepared.AttemptId, cancellationToken);
                if (row is null)
                {
                    return false;
                }

                session.CommittedOffset += prepared.Count;
                session.WriterAttemptId = null;
                session.WriterLeaseUntil = null;
                session.IdleExpiresAt = time.GetUtcNow() + IdleLifetime;
                row.Role = UploadObjectRole.Chunk;
                row.State = UploadObjectState.Committed;
                row.ByteCount = prepared.Count;
                services.GetRequiredService<UploadSessionRepository>().Add(new UploadChunk
                {
                    SpaceId = session.SpaceId,
                    AudienceUserId = session.AudienceUserId,
                    SessionId = session.Id,
                    Start = prepared.Offset,
                    Length = prepared.Count,
                    Sha256 = digest,
                    ObjectId = prepared.AttemptId,
                });
                logger.LogInformation(
                    "Upload {SessionId} stored {ByteCount} bytes at offset {Offset}",
                    session.Id,
                    prepared.Count,
                    prepared.Offset);
                return true;
            },
            cancellationToken);

        if (!committed)
        {
            await DeleteKey(spaceId, prepared.AttemptId);
            return await CurrentOffset(spaceId, userId, sessionId, cancellationToken);
        }

        return await Accepted(spaceId, userId, sessionId, cancellationToken);
    }

    private Task<UploadResult> Accepted(
        Guid spaceId,
        Guid userId,
        Guid sessionId,
        CancellationToken cancellationToken) =>
        scopes.For(spaceId, userId).Transact(
            async services =>
            {
                var session = await services.GetRequiredService<UploadSessionRepository>()
                    .GetForUpdate(sessionId, cancellationToken);
                return session is null ? Missing() : new UploadResult(View: ViewOf(session));
            },
            cancellationToken);

    private async Task Undo(Guid spaceId, Guid userId, Guid sessionId, Guid attemptId, CancellationToken cancellationToken)
    {
        await DeleteKey(spaceId, attemptId);
        await scopes.For(spaceId, userId).Transact(
            async services =>
            {
                var session = await services.GetRequiredService<UploadSessionRepository>()
                    .GetForUpdate(sessionId, CancellationToken.None);
                if (session is not null && session.WriterAttemptId == attemptId)
                {
                    await ReleaseInFlight(services, session, CancellationToken.None);
                    session.WriterAttemptId = null;
                    session.WriterLeaseUntil = null;
                }

                await MarkOne(services, attemptId, UploadObjectState.DeletePending, CancellationToken.None);
            },
            cancellationToken);
    }

    private async Task<UploadResult> FailClosed(
        Guid spaceId,
        Guid userId,
        Guid sessionId,
        string code,
        string detail,
        CancellationToken cancellationToken)
    {
        List<Guid> pending = [];
        Guid audience = Guid.Empty;
        var result = await scopes.For(spaceId, userId).Transact(
            async services =>
            {
                var session = await services.GetRequiredService<UploadSessionRepository>()
                    .GetForUpdate(sessionId, cancellationToken);
                if (session is null || session.State is not (UploadSessionState.Open or UploadSessionState.Completing))
                {
                    return Missing();
                }

                pending = await Fail(services, session, code, cancellationToken);
                audience = session.AudienceUserId;
                return Refuse(code, detail);
            },
            cancellationToken);
        await DeleteObjects(spaceId, audience, pending, cancellationToken);
        return result;
    }

    private static async Task<List<Guid>> Fail(
        IServiceProvider services,
        UploadSession session,
        string code,
        CancellationToken cancellationToken)
    {
        var released = session.ReservedBytes;
        await ReleaseAll(services, session, cancellationToken);
        session.State = UploadSessionState.Failed;
        session.Refusal = code;
        session.WriterAttemptId = null;
        session.WriterLeaseUntil = null;
        session.FinalizerLeaseUntil = null;
        Audit(services, "upload.refused", session, released, code);
        return await MarkPending(services, session.Id, cancellationToken);
    }

    private async Task<UploadResult> Checksum(Guid spaceId, Guid userId, Guid sessionId, CancellationToken cancellationToken) =>
        await scopes.For(spaceId, userId).Transact(
            async services =>
            {
                var opened = await Open(services, spaceId, userId, sessionId, expire: false, cancellationToken);
                if (opened.Result is not null || opened.Session is not { } session)
                {
                    return opened.Result ?? Missing();
                }

                return new UploadResult(
                    UploadProblem.Refused,
                    ViewOf(session),
                    Refusal: FileRefusals.ChecksumMismatch,
                    Detail: FileWords.DidNotArriveWhole());
            },
            cancellationToken);

    private Task<UploadResult> CurrentOffset(Guid spaceId, Guid userId, Guid sessionId, CancellationToken cancellationToken) =>
        scopes.For(spaceId, userId).Transact(
            async services =>
            {
                var opened = await Open(services, spaceId, userId, sessionId, expire: false, cancellationToken);
                if (opened.Result is not null || opened.Session is not { } session)
                {
                    return opened.Result ?? Missing();
                }

                return session.State is UploadSessionState.Open
                    ? Offset(session)
                    : new UploadResult(View: ViewOf(session));
            },
            cancellationToken);

    private static async Task MarkOne(
        IServiceProvider services,
        Guid objectId,
        UploadObjectState state,
        CancellationToken cancellationToken)
    {
        var row = await services.GetRequiredService<UploadSessionRepository>().FindObject(objectId, cancellationToken);
        if (row is not null && row.State is not UploadObjectState.Deleted)
        {
            row.State = state;
        }
    }

    private static async Task Drain(Stream body, CancellationToken cancellationToken)
    {
        var buffer = new byte[81920];
        while (await body.ReadAsync(buffer, cancellationToken) > 0)
        {
        }
    }

    #endregion

    #region Nested Types

    private sealed record PreparedAppend(
        UploadResult? Result,
        Guid AudienceUserId,
        IReadOnlyList<Guid> DeleteIds,
        Guid AttemptId,
        int Count,
        bool Replay,
        long ReplayStart,
        long ReplayLength,
        string? ReplaySha,
        bool Inspect,
        string Name,
        string? BotName,
        FileAbilities? Abilities,
        long Offset)
    {
        public static PreparedAppend Stop(UploadResult result, Guid audience, IReadOnlyList<Guid>? deleteIds = null) =>
            new(result, audience, deleteIds ?? [], Guid.Empty, 0, false, 0, 0, null, false, string.Empty, null, null, 0);
    }

    private sealed class AttemptBody(Stream inner, int expected, FileInspector? inspector) : Stream
    {
        #region Private Fields

        private readonly IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);

        private bool probed;

        #endregion

        #region Properties

        public int ReadCount { get; private set; }

        public bool Short { get; private set; }

        public bool Surplus { get; private set; }

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => ReadCount;
            set => throw new NotSupportedException();
        }

        #endregion

        #region Public Methods

        public string Hex() => Convert.ToHexStringLower(hash.GetHashAndReset());

        #endregion

        #region Overrides

        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

        public override int Read(Span<byte> buffer)
        {
            if (Done)
            {
                return 0;
            }

            if (ReadCount >= expected)
            {
                var extra = new byte[1];
                var more = inner.Read(extra);
                probed = true;
                Surplus = more > 0;
                return 0;
            }

            var read = inner.Read(buffer[..Room(buffer.Length)]);
            return Take(read, read == 0 ? [] : buffer[..read]);
        }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (Done)
            {
                return 0;
            }

            if (ReadCount >= expected)
            {
                return await Probe(cancellationToken);
            }

            var read = await inner.ReadAsync(buffer[..Room(buffer.Length)], cancellationToken);
            return Take(read == 0 ? 0 : read, buffer.Span);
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
                hash.Dispose();
            }

            base.Dispose(disposing);
        }

        #endregion

        #region Private Methods

        private bool Done => Short || Surplus || probed;

        private int Room(int asked) => Math.Min(asked, Math.Max(0, expected - ReadCount));

        private int Take(int read, ReadOnlySpan<byte> bytes)
        {
            if (read == 0 && ReadCount < expected)
            {
                Short = true;
                probed = true;
                return 0;
            }

            if (read > 0)
            {
                hash.AppendData(bytes[..read]);
                inspector?.Append(bytes[..read]);
                ReadCount += read;
            }

            return read;
        }

        private async ValueTask<int> Probe(CancellationToken cancellationToken)
        {
            var extra = new byte[1];
            var more = await inner.ReadAsync(extra, cancellationToken);
            probed = true;
            Surplus = more > 0;
            return 0;
        }

        #endregion
    }

    #endregion
}
