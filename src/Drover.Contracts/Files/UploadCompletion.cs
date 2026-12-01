namespace Drover.Contracts.Files;

/// <summary>
/// The client's claim that an upload is finished: the whole file's length, and its SHA-256 in lowercase hex. The
/// server hashes the stored chunks and keeps the file only when both agree.
/// </summary>
public sealed record UploadCompletion(long Length, string Sha256);
