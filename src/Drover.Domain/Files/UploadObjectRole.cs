namespace Drover.Domain.Files;

/// <summary>What a tracked stored object is for. The row exists before the bytes are written, so cleanup never lists the store.</summary>
public enum UploadObjectRole
{
    Attempt,
    Chunk,
    Assembly,
}
