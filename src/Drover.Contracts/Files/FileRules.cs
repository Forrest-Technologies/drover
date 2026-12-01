namespace Drover.Contracts.Files;

/// <summary>
/// The server's file size limit for uploads in a space, so screens agree with the server before uploading. The
/// resumable fields are absent on a server that only takes one request, and a client then sends the file that way.
/// </summary>
public sealed record FileRules(
    long MaxFileBytes,
    string? UploadProtocol = null,
    int? UploadChunkBytes = null,
    int? UploadIdleMinutes = null,
    int? UploadAbsoluteHours = null);
