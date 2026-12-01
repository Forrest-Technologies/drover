namespace Drover.Data.Repositories;

/// <summary>One member's open uploads and the bytes they have staged, across every space. Counts only.</summary>
public sealed record MemberUploadTotals(int ActiveSessions, long StagedBytes);

/// <summary>One space's open uploads and the bytes they have staged, every audience included. Counts only.</summary>
public sealed record SpaceUploadTotals(int ActiveSessions, long StagedBytes);

/// <summary>A session the sweeper should expire, named by ids only.</summary>
public sealed record DueUploadSession(Guid SpaceId, Guid AudienceUserId, Guid SessionId);

/// <summary>A stored object the sweeper should delete, named by ids only.</summary>
public sealed record DueUploadObject(Guid SpaceId, Guid AudienceUserId, Guid ObjectId);

/// <summary>
/// Resumable uploads. Runs inside the caller's tenant scope. Cross-space counts and the sweeper's id lists go
/// through audited functions in schema <c>sys</c>.
/// </summary>
public sealed class UploadSessionRepository(DroverDbContext db)
{
    #region Private Fields

    private const int MemberLockSeed = 821;

    private const int SpaceLockSeed = 822;

    private const int AccountingMark = 1;

    #endregion

    #region Public Methods

    public Task LockMember(Guid userId, CancellationToken cancellationToken) =>
        db.Database.ExecuteSqlAsync(
            $"SELECT pg_advisory_xact_lock(hashtextextended({userId}::text, {MemberLockSeed}))",
            cancellationToken);

    /// <summary>Call only after <see cref="LockMember"/>, so two members cannot lock a space and a member in opposite orders.</summary>
    public Task LockSpace(CancellationToken cancellationToken) =>
        db.Database.ExecuteSqlAsync(
            $"SELECT pg_advisory_xact_lock(hashtextextended(sys.current_space()::text, {SpaceLockSeed}))",
            cancellationToken);

    public async Task<MemberUploadTotals> MemberTotals(Guid userId, CancellationToken cancellationToken) =>
        await db.Database
            .SqlQuery<MemberUploadTotals>(
                $"SELECT active_sessions, staged_bytes FROM sys.member_upload_admission({userId})")
            .SingleAsync(cancellationToken);

    public async Task<SpaceUploadTotals> SpaceTotals(CancellationToken cancellationToken) =>
        await db.Database
            .SqlQuery<SpaceUploadTotals>(
                $"SELECT active_sessions, staged_bytes FROM sys.space_upload_accounting() /* {AccountingMark} */")
            .SingleAsync(cancellationToken);

    public void Add(UploadSession session) => db.UploadSessions.Add(session);

    public async Task<UploadSession?> GetForUpdate(Guid id, CancellationToken cancellationToken) =>
        (await db.UploadSessions
            .FromSql($"SELECT * FROM upload_sessions WHERE id = {id} FOR UPDATE")
            .ToListAsync(cancellationToken))
            .SingleOrDefault();

    public Task<UploadChunk?> LastChunk(Guid sessionId, CancellationToken cancellationToken) =>
        db.UploadChunks
            .Where(chunk => chunk.SessionId == sessionId)
            .OrderByDescending(chunk => chunk.Start)
            .FirstOrDefaultAsync(cancellationToken);

    public Task<List<UploadChunk>> ListChunks(Guid sessionId, CancellationToken cancellationToken) =>
        db.UploadChunks
            .Where(chunk => chunk.SessionId == sessionId)
            .OrderBy(chunk => chunk.Start)
            .ToListAsync(cancellationToken);

    public void Add(UploadChunk chunk) => db.UploadChunks.Add(chunk);

    public void Add(UploadObject item) => db.UploadObjects.Add(item);

    public Task<List<UploadObject>> ListLiveObjects(Guid sessionId, CancellationToken cancellationToken) =>
        db.UploadObjects
            .Where(item => item.SessionId == sessionId && item.State != UploadObjectState.Deleted)
            .ToListAsync(cancellationToken);

    public Task<UploadObject?> FindObject(Guid id, CancellationToken cancellationToken) =>
        db.UploadObjects.SingleOrDefaultAsync(item => item.Id == id, cancellationToken);

    public Task<List<DueUploadSession>> ListDue(DateTimeOffset asOf, int limit, CancellationToken cancellationToken) =>
        db.Database
            .SqlQuery<DueUploadSession>(
                $"SELECT space_id, audience_user_id, session_id FROM sys.upload_sessions_due({asOf}, {limit})")
            .ToListAsync(cancellationToken);

    public Task<List<DueUploadObject>> ClaimObjectDeletions(DateTimeOffset asOf, int limit, CancellationToken cancellationToken) =>
        db.Database
            .SqlQuery<DueUploadObject>(
                $"SELECT space_id, audience_user_id, object_id FROM sys.claim_upload_object_deletions({asOf}, {limit})")
            .ToListAsync(cancellationToken);

    #endregion
}
