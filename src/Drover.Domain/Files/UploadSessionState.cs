namespace Drover.Domain.Files;

/// <summary>Where a resumable upload stands. A short chunk is still <see cref="Open"/> until completion or expiry.</summary>
public enum UploadSessionState
{
    Open,
    Completing,
    Completed,
    Failed,
    Aborted,
    Expired,
}
