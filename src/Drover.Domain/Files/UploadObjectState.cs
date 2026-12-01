namespace Drover.Domain.Files;

/// <summary>Whether a tracked stored object is still being written, kept, or waiting to be removed.</summary>
public enum UploadObjectState
{
    Writing,
    Committed,
    DeletePending,
    Deleted,
}
