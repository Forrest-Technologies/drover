namespace Drover.Domain.Files;

/// <summary>
/// One resumable upload. Creation reserves no bytes. Each accepted chunk adds its own reservation on the space total,
/// kept on this row so a project upload's short hold cannot reclaim it. The audience is the conversation's, or
/// everyone for a project file.
/// </summary>
public sealed class UploadSession : ISpaceOwned, IAudienceScoped
{
    #region Properties

    public Guid Id { get; set; } = Guid.CreateVersion7();

    public Guid SpaceId { get; set; }

    public Guid AudienceUserId { get; set; }

    public Guid CreatorUserId { get; set; }

    public Guid? ThreadId { get; set; }

    public Guid? ProjectId { get; set; }

    public required string Name { get; set; }

    public UploadSessionState State { get; set; } = UploadSessionState.Open;

    public long? DeclaredLength { get; set; }

    public bool LengthDeferred { get; set; }

    public long CommittedOffset { get; set; }

    public long ReservedBytes { get; set; }

    public int ChunkBytes { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset IdleExpiresAt { get; set; }

    public DateTimeOffset AbsoluteExpiresAt { get; set; }

    public Guid? WriterAttemptId { get; set; }

    public DateTimeOffset? WriterLeaseUntil { get; set; }

    public DateTimeOffset? FinalizerLeaseUntil { get; set; }

    public Guid? CompletedFileId { get; set; }

    public string? Refusal { get; set; }

    public DateTimeOffset? CleanupClaimUntil { get; set; }

    #endregion
}
