namespace Drover.Engine.Files;

/// <summary>Why a resumable upload stopped, for the route to turn into a status.</summary>
public enum UploadProblem
{
    None,
    NotFound,
    Gone,
    Conflict,
    Refused,
    RateLimited,
    Assembling,
    Storage,
    BadRequest,
    LengthRequired,
    PreconditionFailed,
    UnsupportedMedia,
}

/// <summary>The committed point of one upload, with the deadline a client should trust.</summary>
public sealed record UploadView(
    Guid Id,
    long Offset,
    long? Length,
    bool LengthDeferred,
    DateTimeOffset ExpiresAt,
    int ChunkBytes);

/// <summary>What one resumable request came to. A missing upload carries no view, so the route adds no upload headers.</summary>
public sealed record UploadResult(
    UploadProblem Problem = UploadProblem.None,
    UploadView? View = null,
    StoredFile? File = null,
    string? Refusal = null,
    string? Detail = null,
    int? RetryAfterSeconds = null,
    bool Repeated = false);

/// <summary>
/// Resumable uploads. Each database transaction is short and closes before bytes move. Creation reserves nothing;
/// an accepted chunk reserves only its own bytes on the space total, kept on the session so a project upload's short
/// hold cannot take them back.
/// </summary>
public sealed partial class UploadSessionService(
    RunScopes scopes,
    IFileStore store,
    UploadRateGate rates,
    UploadAssemblyGate assembly,
    IOptions<DeploymentPolicyOptions> deployment,
    TimeProvider time,
    ILogger<UploadSessionService> logger)
{
    #region Private Fields

    private const int MaxSweep = 256;

    private static readonly TimeSpan AssemblyWait = TimeSpan.FromSeconds(20);

    private static readonly TimeSpan WriterLease = TimeSpan.FromMinutes(2);

    private static readonly TimeSpan FinalizerLease = TimeSpan.FromMinutes(5);

    #endregion

    #region Properties

    private DeploymentPolicy Rules => deployment.Value.Rules;

    private long MaxSpaceBytes => Rules.MaxSpaceFileMegabytes * 1024L * 1024;

    private TimeSpan IdleLifetime => TimeSpan.FromMinutes(Rules.UploadIdleMinutes);

    private TimeSpan AbsoluteLifetime => TimeSpan.FromHours(Rules.UploadAbsoluteHours);

    private long MemberStagedCap => Rules.MaxStagedUploadBytesPerMember == int.MaxValue
        ? long.MaxValue
        : Rules.MaxStagedUploadBytesPerMember;

    private long SpaceStagedCap
    {
        get
        {
            var fileCap = Rules.MaxFileBytes > long.MaxValue / 4 ? long.MaxValue : 4 * Rules.MaxFileBytes;
            return Math.Min(fileCap, MaxSpaceBytes / 4);
        }
    }

    private int ChunkBytes => DeploymentPolicy.ChunkBytesOf(Rules);

    #endregion

    #region Public Methods

    /// <summary>Opens an upload. A known length can be refused before any row exists. Nothing is reserved.</summary>
    public async Task<UploadResult> Create(
        Guid spaceId,
        Guid userId,
        Guid? threadId,
        Guid? projectId,
        string? name,
        long? length,
        bool defer,
        bool protocolOk,
        CancellationToken cancellationToken)
    {
        if (rates.RefuseCreate(userId, Rules.MaxUploadCreatesPerMinute, Rules.MaxUploadCreatesPerMinuteOverall) is { } retry)
        {
            return Limited(retry);
        }

        if (!protocolOk)
        {
            return new UploadResult(UploadProblem.PreconditionFailed);
        }

        if (threadId is null == projectId is null || defer == length is not null || length < 0)
        {
            return new UploadResult(UploadProblem.BadRequest);
        }

        if (length > Rules.MaxFileBytes)
        {
            return Refuse(FileRefusals.TooLarge, FileWords.TooLarge(length, Rules.MaxFileBytes));
        }

        var clean = FileService.CleanName(name);
        var now = time.GetUtcNow();
        return await scopes.For(spaceId, userId).Transact(
            async services => await OpenSession(
                services, spaceId, userId, threadId, projectId, clean, length, defer, now, cancellationToken),
            cancellationToken);
    }

    /// <summary>The committed offset. A past-due upload is expired to the caller and left for the sweep to release.</summary>
    public Task<UploadResult> Head(Guid spaceId, Guid userId, Guid sessionId, CancellationToken cancellationToken) =>
        scopes.For(spaceId, userId).Transact(
            async services =>
            {
                var opened = await Open(services, spaceId, userId, sessionId, expire: false, cancellationToken);
                if (opened.Result is not null)
                {
                    return opened.Result;
                }

                var session = opened.Session!;
                if (session.State is UploadSessionState.Aborted)
                {
                    return Missing();
                }

                if (session.State is UploadSessionState.Failed)
                {
                    return Refuse(session.Refusal ?? FileRefusals.LengthMismatch, FileWords.DidNotArriveWhole());
                }

                return new UploadResult(View: ViewOf(session));
            },
            cancellationToken);

    /// <summary>Drops an open upload and releases what it reserved.</summary>
    public async Task<UploadResult> Abort(Guid spaceId, Guid userId, Guid sessionId, CancellationToken cancellationToken)
    {
        List<Guid> pending = [];
        Guid audience = Guid.Empty;
        var result = await scopes.For(spaceId, userId).Transact(
            async services =>
            {
                var opened = await Open(services, spaceId, userId, sessionId, expire: true, cancellationToken);
                if (opened.Result is not null)
                {
                    return opened.Result;
                }

                var session = opened.Session!;
                if (session.State is UploadSessionState.Completed or UploadSessionState.Failed or UploadSessionState.Aborted)
                {
                    return Missing();
                }

                if (session.State is UploadSessionState.Completing && LeaseLive(session.FinalizerLeaseUntil))
                {
                    return Busy(session);
                }

                var released = session.ReservedBytes;
                await ReleaseAll(services, session, cancellationToken);
                session.State = UploadSessionState.Aborted;
                session.WriterAttemptId = null;
                session.WriterLeaseUntil = null;
                session.FinalizerLeaseUntil = null;
                pending = await MarkPending(services, session.Id, cancellationToken);
                audience = session.AudienceUserId;
                Audit(services, "upload.aborted", session, released, "aborted");
                logger.LogInformation("Upload {SessionId} was aborted and released {ByteCount} bytes", session.Id, released);
                return new UploadResult();
            },
            cancellationToken);
        await DeleteObjects(spaceId, audience, pending, cancellationToken);
        return result;
    }

    /// <summary>Expires due sessions and deletes objects already marked for removal. Each session is released once.</summary>
    public async Task<int> Sweep(CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var due = await scopes.WithoutTenant(
            services => services.GetRequiredService<UploadSessionRepository>().ListDue(now, MaxSweep, cancellationToken),
            cancellationToken);
        var expired = 0;

        foreach (var item in due)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (await ExpireDue(item, now, cancellationToken))
            {
                expired++;
            }
        }

        await DeleteClaimedObjects(now, cancellationToken);
        return expired;
    }

    #endregion

    #region Private Methods

    private async Task<UploadResult> OpenSession(
        IServiceProvider services,
        Guid spaceId,
        Guid userId,
        Guid? threadId,
        Guid? projectId,
        string name,
        long? length,
        bool defer,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var sessions = services.GetRequiredService<UploadSessionRepository>();
        await sessions.LockMember(userId, cancellationToken);
        await sessions.LockSpace(cancellationToken);

        ChatThread? thread = null;
        if (threadId is { } conversation)
        {
            thread = await services.GetRequiredService<ThreadRepository>().GetThreadForUpload(conversation, cancellationToken);
            if (thread is null)
            {
                return Missing();
            }
        }
        else if (await services.GetRequiredService<ProjectRepository>().FindProject(projectId!.Value, cancellationToken) is null
            || await services.GetRequiredService<AccountRepository>().FindRole(spaceId, userId, cancellationToken)
                is not (MembershipRole.Owner or MembershipRole.Admin))
        {
            return Missing();
        }

        var member = await sessions.MemberTotals(userId, cancellationToken);
        var spaceTotals = await sessions.SpaceTotals(cancellationToken);
        if (member.ActiveSessions >= Rules.MaxActiveUploadSessionsPerMember
            || spaceTotals.ActiveSessions >= Rules.MaxActiveUploadSessionsPerSpace)
        {
            return Refuse(FileRefusals.TooManyUploads, FileWords.TooManyUploads());
        }

        if (length is { } known)
        {
            var stored = await services.GetRequiredService<FileRepository>().GetStoredBytes(spaceId, cancellationToken);
            if (stored + known > MaxSpaceBytes)
            {
                return Refuse(FileRefusals.SpaceFull, FileWords.SpaceFull(Rules.MaxSpaceFileMegabytes));
            }

            if (member.StagedBytes + known > MemberStagedCap || spaceTotals.StagedBytes + known > SpaceStagedCap)
            {
                return Refuse(FileRefusals.StagedFull, FileWords.StagedFull());
            }
        }

        var session = new UploadSession
        {
            SpaceId = spaceId,
            AudienceUserId = thread?.AudienceUserId ?? Audience.Everyone,
            CreatorUserId = userId,
            ThreadId = thread?.Id,
            ProjectId = thread is null ? projectId : null,
            Name = name,
            LengthDeferred = defer,
            DeclaredLength = length,
            ChunkBytes = ChunkBytes,
            CreatedAt = now,
            IdleExpiresAt = now + IdleLifetime,
            AbsoluteExpiresAt = now + AbsoluteLifetime,
        };
        sessions.Add(session);
        logger.LogInformation("Upload {SessionId} opened", session.Id);
        return new UploadResult(View: ViewOf(session));
    }

    private async Task<Opened> Open(
        IServiceProvider services,
        Guid spaceId,
        Guid userId,
        Guid sessionId,
        bool expire,
        CancellationToken cancellationToken)
    {
        var session = await services.GetRequiredService<UploadSessionRepository>().GetForUpdate(sessionId, cancellationToken);
        if (session is null || session.CreatorUserId != userId || session.SpaceId != spaceId)
        {
            return Opened.Hide();
        }

        var place = await LoadDestination(services, session, userId, cancellationToken);
        if (place.Hidden)
        {
            return Opened.Hide();
        }

        var now = time.GetUtcNow();
        if (session.State is UploadSessionState.Expired || PastDue(session, now))
        {
            if (expire && session.State is UploadSessionState.Open or UploadSessionState.Completing)
            {
                await Expire(services, session, cancellationToken);
            }

            return new Opened(session, Gone(), place);
        }

        return new Opened(session, null, place);
    }

    private async Task<Destination> LoadDestination(
        IServiceProvider services,
        UploadSession session,
        Guid userId,
        CancellationToken cancellationToken)
    {
        if (session.ThreadId is { } threadId)
        {
            var thread = await services.GetRequiredService<ThreadRepository>().GetThreadForUpload(threadId, cancellationToken);
            if (thread is null)
            {
                return Destination.Hide();
            }

            var bot = await services.GetRequiredService<BotRepository>().FindBot(thread.BotId, cancellationToken);
            if (bot is null)
            {
                return Destination.Hide();
            }

            var abilities = await services.GetRequiredService<FileAbilityReader>().Read(bot, thread, cancellationToken);
            return new Destination(thread, abilities, bot.Name, false);
        }

        if (session.ProjectId is not { } projectId
            || await services.GetRequiredService<ProjectRepository>().FindProject(projectId, cancellationToken) is null
            || await services.GetRequiredService<AccountRepository>().FindRole(session.SpaceId, userId, cancellationToken)
                is not (MembershipRole.Owner or MembershipRole.Admin))
        {
            return Destination.Hide();
        }

        return new Destination(null, null, null, false);
    }

    private async Task<bool> ExpireDue(DueUploadSession item, DateTimeOffset now, CancellationToken cancellationToken)
    {
        List<Guid> pending = [];
        var expired = await scopes.For(item.SpaceId, item.AudienceUserId).Transact(
            async services =>
            {
                var session = await services.GetRequiredService<UploadSessionRepository>()
                    .GetForUpdate(item.SessionId, cancellationToken);
                if (session is null || !PastDue(session, now))
                {
                    return false;
                }

                pending = await Expire(services, session, cancellationToken);
                return true;
            },
            cancellationToken);
        await DeleteObjects(item.SpaceId, item.AudienceUserId, pending, cancellationToken);
        return expired;
    }

    private async Task<List<Guid>> Expire(IServiceProvider services, UploadSession session, CancellationToken cancellationToken)
    {
        if (session.State is not (UploadSessionState.Open or UploadSessionState.Completing))
        {
            return [];
        }

        var released = session.ReservedBytes;
        await ReleaseAll(services, session, cancellationToken);
        session.State = UploadSessionState.Expired;
        session.WriterAttemptId = null;
        session.WriterLeaseUntil = null;
        session.FinalizerLeaseUntil = null;
        Audit(services, "upload.expired", session, released, "expired");
        logger.LogInformation("Upload {SessionId} expired and released {ByteCount} bytes", session.Id, released);
        return await MarkPending(services, session.Id, cancellationToken);
    }

    private async Task DeleteClaimedObjects(DateTimeOffset now, CancellationToken cancellationToken)
    {
        var claimed = await scopes.WithoutTenant(
            services => services.GetRequiredService<UploadSessionRepository>()
                .ClaimObjectDeletions(now, MaxSweep, cancellationToken),
            cancellationToken);

        foreach (var item in claimed)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await DeleteKey(item.SpaceId, item.ObjectId);
            await scopes.For(item.SpaceId, item.AudienceUserId).Transact(
                async services =>
                {
                    var row = await services.GetRequiredService<UploadSessionRepository>()
                        .FindObject(item.ObjectId, cancellationToken);
                    if (row is { State: UploadObjectState.DeletePending })
                    {
                        row.State = UploadObjectState.Deleted;
                    }
                },
                cancellationToken);
        }
    }

    private static async Task ReleaseAll(IServiceProvider services, UploadSession session, CancellationToken cancellationToken)
    {
        if (session.ReservedBytes <= 0)
        {
            return;
        }

        await services.GetRequiredService<FileRepository>().ReleaseBytes(session.SpaceId, session.ReservedBytes, cancellationToken);
        session.ReservedBytes = 0;
    }

    private static async Task ReleaseInFlight(IServiceProvider services, UploadSession session, CancellationToken cancellationToken)
    {
        var inflight = session.ReservedBytes - session.CommittedOffset;
        if (inflight <= 0)
        {
            return;
        }

        await services.GetRequiredService<FileRepository>().ReleaseBytes(session.SpaceId, inflight, cancellationToken);
        session.ReservedBytes = session.CommittedOffset;
    }

    private static async Task<List<Guid>> MarkPending(IServiceProvider services, Guid sessionId, CancellationToken cancellationToken)
    {
        var rows = await services.GetRequiredService<UploadSessionRepository>().ListLiveObjects(sessionId, cancellationToken);
        List<Guid> pending = [];
        foreach (var row in rows)
        {
            if (row.State is not UploadObjectState.Deleted)
            {
                row.State = UploadObjectState.DeletePending;
                pending.Add(row.Id);
            }
        }

        return pending;
    }

    private async Task DeleteObjects(Guid spaceId, Guid audienceUserId, IReadOnlyList<Guid> ids, CancellationToken cancellationToken)
    {
        if (ids.Count == 0)
        {
            return;
        }

        foreach (var id in ids)
        {
            await DeleteKey(spaceId, id);
        }

        await scopes.For(spaceId, audienceUserId).Transact(
            async services =>
            {
                var repo = services.GetRequiredService<UploadSessionRepository>();
                foreach (var id in ids)
                {
                    var row = await repo.FindObject(id, CancellationToken.None);
                    if (row is { State: UploadObjectState.DeletePending })
                    {
                        row.State = UploadObjectState.Deleted;
                    }
                }
            },
            cancellationToken);
    }

    private async Task DeleteKey(Guid spaceId, Guid objectId)
    {
        try
        {
            await store.Delete(spaceId, FileStorageKeys.For(spaceId, objectId), CancellationToken.None);
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(
                "Deleting upload object {ObjectId} failed ({ExceptionType})",
                objectId,
                failure.GetType().Name);
        }
    }

    private static void Audit(IServiceProvider services, string action, UploadSession session, long bytes, string outcome) =>
        services.GetRequiredService<AuditLog>().RecordSystem(
            action,
            "upload_session",
            session.Id,
            new JsonObject
            {
                ["session_id"] = $"{session.Id}",
                ["bytes"] = bytes,
                ["outcome"] = outcome,
            });

    private bool PastDue(UploadSession session, DateTimeOffset now) =>
        session.State is UploadSessionState.Open or UploadSessionState.Completing
        && (session.IdleExpiresAt <= now || session.AbsoluteExpiresAt <= now);

    private bool LeaseLive(DateTimeOffset? until) => until is { } deadline && deadline > time.GetUtcNow();

    private static UploadView ViewOf(UploadSession session) => new(
        session.Id,
        session.CommittedOffset,
        session.DeclaredLength,
        session.LengthDeferred,
        session.IdleExpiresAt <= session.AbsoluteExpiresAt ? session.IdleExpiresAt : session.AbsoluteExpiresAt,
        session.ChunkBytes);

    private UploadResult Gone() =>
        new(UploadProblem.Gone, Refusal: FileRefusals.UploadExpired, Detail: FileWords.SessionExpired());

    private static UploadResult Missing() => new(UploadProblem.NotFound);

    private static UploadResult Limited(int retry) => new(UploadProblem.RateLimited, RetryAfterSeconds: retry);

    private static UploadResult Refuse(string code, string detail) =>
        new(UploadProblem.Refused, Refusal: code, Detail: detail);

    private static UploadResult Busy(UploadSession session) =>
        new(UploadProblem.Conflict, ViewOf(session), Refusal: FileRefusals.UploadBusy, Detail: FileWords.UploadBusy());

    private static UploadResult Offset(UploadSession session) =>
        new(UploadProblem.Conflict, ViewOf(session), Refusal: FileRefusals.OffsetConflict, Detail: FileWords.BadOffset());

    #endregion

    #region Nested Types

    private sealed record Opened(UploadSession? Session, UploadResult? Result, Destination? Place)
    {
        public static Opened Hide() => new(null, new UploadResult(UploadProblem.NotFound), null);
    }

    private sealed record Destination(ChatThread? Thread, FileAbilities? Abilities, string? BotName, bool Hidden)
    {
        public static Destination Hide() => new(null, null, null, true);
    }

    #endregion
}
