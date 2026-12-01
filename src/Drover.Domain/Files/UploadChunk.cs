namespace Drover.Domain.Files;

/// <summary>
/// One committed slice of an upload. <see cref="Start"/> is the offset it begins at, and <see cref="Sha256"/> is the
/// lowercase hex of those bytes alone. Replay compares a body with the chunk that ends at the committed offset.
/// </summary>
public sealed class UploadChunk : ISpaceOwned, IAudienceScoped
{
    #region Properties

    public Guid Id { get; set; } = Guid.CreateVersion7();

    public Guid SpaceId { get; set; }

    public Guid AudienceUserId { get; set; }

    public Guid SessionId { get; set; }

    public long Start { get; set; }

    public long Length { get; set; }

    public required string Sha256 { get; set; }

    public Guid ObjectId { get; set; }

    #endregion
}
