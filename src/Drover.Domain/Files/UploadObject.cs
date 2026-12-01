namespace Drover.Domain.Files;

/// <summary>
/// A stored object an upload owns, recorded before any byte is written. Cleanup deletes these keys and never lists
/// the store. The storage key is <see cref="FileStorageKeys.For"/> of the space and <see cref="Id"/>.
/// </summary>
public sealed class UploadObject : ISpaceOwned, IAudienceScoped
{
    #region Properties

    public Guid Id { get; set; } = Guid.CreateVersion7();

    public Guid SpaceId { get; set; }

    public Guid AudienceUserId { get; set; }

    public Guid SessionId { get; set; }

    public UploadObjectRole Role { get; set; }

    public UploadObjectState State { get; set; } = UploadObjectState.Writing;

    public long ByteCount { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset? CleanupClaimUntil { get; set; }

    #endregion
}
